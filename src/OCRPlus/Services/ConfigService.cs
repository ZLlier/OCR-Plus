using System.Text.Json;

namespace OCRPlus.Services;

public static class ConfigService
{
    public const string ConfigFileName = "config.json";
    public const string BackupFileName = "config.json.bak";

    /// <summary>
    /// 加载配置，查找顺序（防丢失的三层保险）：
    /// 1. 配置目录 config.json
    /// 2. 配置目录 config.json.bak（上一份有效备份，自动恢复）
    /// 3. %APPDATA%\OCRPlus\config.json（目录迁移兜底）
    /// 从备份/迁移位置恢复时尝试写回主配置；写回失败不影响返回，也不破坏原备份。
    /// 全部失败则返回默认配置。
    /// </summary>
    public static AppConfig Load() => Load(AppPaths.ConfigDir, AppPaths.AppDataDir);

    public static AppConfig Load(string configDir, string? appDataDir = null)
    {
        var mainPath = Path.Combine(configDir, ConfigFileName);
        var main = TryLoadFile(mainPath);
        if (main != null) return main;

        var candidates = new List<string> { Path.Combine(configDir, BackupFileName) };
        if (!string.IsNullOrEmpty(appDataDir))
            candidates.Add(Path.Combine(appDataDir, ConfigFileName));

        foreach (var candidate in candidates)
        {
            var cfg = TryLoadFile(candidate);
            if (cfg != null)
            {
                TryRestore(cfg, configDir);
                return cfg;
            }
        }
        return new AppConfig();
    }

    public static void Save(AppConfig cfg) => Save(cfg, AppPaths.ConfigDir);

    /// <summary>
    /// 保存配置：
    /// 1. 同目录写临时文件并回读校验（DPAPI 解密 + 反序列化）；
    /// 2. 仅在主配置有效时才用主配置轮换备份（损坏的主配置不覆盖已有备份）；
    /// 3. 原子替换主配置。
    /// 首次保存不产生备份；从备份恢复时不会轮换备份。
    /// </summary>
    public static void Save(AppConfig cfg, string configDir)
    {
        Directory.CreateDirectory(configDir);
        var mainPath = Path.Combine(configDir, ConfigFileName);
        var bakPath = Path.Combine(configDir, BackupFileName);
        var tmpPath = Path.Combine(configDir, ConfigFileName + ".tmp");

        var json = JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true });
        var bytes = Dpapi.Protect(json);

        try
        {
            File.WriteAllBytes(tmpPath, bytes);

            // 验证临时文件可读（可解密且可反序列化）后才允许替换
            if (TryLoadFile(tmpPath) == null)
                throw new IOException("配置写入校验失败");

            // 仅用有效主配置轮换备份
            if (File.Exists(mainPath) && TryLoadFile(mainPath) != null)
            {
                var bakTmp = bakPath + ".tmp";
                try
                {
                    File.Copy(mainPath, bakTmp, overwrite: true);
                    File.Move(bakTmp, bakPath, overwrite: true);
                }
                catch
                {
                    // 备份轮换失败不阻塞主配置保存，保留旧备份
                    TryDelete(bakTmp);
                }
            }

            File.Move(tmpPath, mainPath, overwrite: true);
        }
        finally
        {
            TryDelete(tmpPath);
        }
    }

    private static void TryRestore(AppConfig cfg, string configDir)
    {
        try
        {
            Save(cfg, configDir);
        }
        catch (Exception ex)
        {
            // 恢复写入失败：保留原备份，下次启动仍可从备份读出；日志仅记录异常类型
            DiagLog.Log("config_restore", errorCode: ex.GetType().Name);
        }
    }

    private static AppConfig? TryLoadFile(string file)
    {
        if (!File.Exists(file)) return null;
        try
        {
            var json = Dpapi.Unprotect(File.ReadAllBytes(file));
            return JsonSerializer.Deserialize<AppConfig>(json);
        }
        catch
        {
            return null; // 损坏则尝试下一个候选
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // 清理临时文件失败不阻塞
        }
    }
}