using System.Text.Json;
using OCRPlus.Providers;

namespace OCRPlus.Services;

public enum ConfigLoadStatus
{
    Ok,
    Missing,
    Corrupt,
    Unsupported,
}

public sealed class ConfigLoadResult
{
    public ConfigLoadStatus Status { get; init; }
    public AppConfig? Config { get; init; }
    public string? Error { get; init; }
    public string? Warning { get; init; }
    public bool Migrated { get; init; }
    public bool Ok => Status == ConfigLoadStatus.Ok && Config != null;
}

public sealed class RecoveryCandidate
{
    public string SourceKind { get; init; } = "";
    public string Path { get; init; } = "";
    public DateTime LastWriteTime { get; init; }
    public AppConfig Config { get; init; } = new();
}

public sealed class ConfigValidationException : Exception
{
    public ConfigValidationException(string message) : base(message) { }
}

public static class ConfigService
{
    public const string ConfigFileName = "config.json";
    public const string BackupFileName = "config.json.bak";
    public const string TempFileName = "config.json.tmp";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>
    /// 读取主配置（C1.1）：
    /// - 主配置可读时只使用主配置，绝不静默回退到旧备份或旧目录配置；
    /// - 主配置缺失返回 Missing；损坏/无法解密返回 Corrupt；版本或接口 ID 不受支持返回 Unsupported；
    /// - 旧版配置先在内存迁移（R1），校验通过后按 C1 原子保存（不创建备份轮换文件）。
    /// </summary>
    public static ConfigLoadResult LoadMain(string configDir)
    {
        var mainPath = Path.Combine(configDir, ConfigFileName);
        if (!File.Exists(mainPath))
            return new ConfigLoadResult { Status = ConfigLoadStatus.Missing };

        var result = ReadFileAsResult(mainPath);
        if (result.Status != ConfigLoadStatus.Ok || result.Config == null || !result.Migrated)
            return result;

        try
        {
            Save(result.Config, configDir);
            return result;
        }
        catch (Exception ex)
        {
            DiagLog.Log("config_save", errorCode: ex.GetType().Name);
            return new ConfigLoadResult
            {
                Status = ConfigLoadStatus.Ok,
                Config = result.Config,
                Migrated = true,
                Warning = $"配置已从旧版本升级，但写入磁盘失败：{ex.Message}。本次运行使用内存中的升级结果，请检查程序目录写权限。",
            };
        }
    }

    public static ConfigLoadResult LoadMain() => LoadMain(AppPaths.ConfigDir);

    /// <summary>查找可用于兼容恢复的旧备份文件与旧目录配置；只返回校验有效的候选，不做任何写入。</summary>
    public static List<RecoveryCandidate> FindRecoveryCandidates(string configDir, string? appDataDir = null)
    {
        var candidates = new List<RecoveryCandidate>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        seen.Add(Path.GetFullPath(Path.Combine(configDir, ConfigFileName)));

        void TryAdd(string path, string sourceKind)
        {
            try
            {
                var full = Path.GetFullPath(path);
                if (!seen.Add(full) || !File.Exists(path)) return;
                var read = ReadFileAsResult(path);
                if (read.Status == ConfigLoadStatus.Ok && read.Config != null)
                {
                    candidates.Add(new RecoveryCandidate
                    {
                        SourceKind = sourceKind,
                        Path = path,
                        LastWriteTime = File.GetLastWriteTime(path),
                        Config = read.Config,
                    });
                }
            }
            catch
            {
                // 单个候选不可读时跳过
            }
        }

        TryAdd(Path.Combine(configDir, BackupFileName), "旧备份文件");
        if (!string.IsNullOrEmpty(appDataDir))
            TryAdd(Path.Combine(appDataDir, ConfigFileName), "旧目录配置");
        return candidates;
    }

    /// <summary>新建默认配置（当前版本 2，默认接口 baidu.general-basic）。</summary>
    public static AppConfig CreateDefault()
    {
        var norm = ConfigMigration.Normalize(new AppConfig());
        return norm.Config ?? new AppConfig();
    }

    public static void Save(AppConfig cfg) => Save(cfg, AppPaths.ConfigDir);

    /// <summary>
    /// 保存配置（C1.1）：
    /// 1. 校验并迁移到当前配置版本；
    /// 2. 同目录写临时文件并回读校验（DPAPI 解密 + 反序列化 + 迁移校验）；
    /// 3. 原子替换主配置。
    /// 不创建/轮换 config.json.bak；失败时保留原主配置并清理本次临时文件。
    /// </summary>
    public static void Save(AppConfig cfg, string configDir)
    {
        var norm = ConfigMigration.Normalize(cfg);
        if (norm.Config == null)
            throw new ConfigValidationException(norm.Error ?? "配置无效");

        Directory.CreateDirectory(configDir);
        string mainPath = Path.Combine(configDir, ConfigFileName);
        string tmpPath = Path.Combine(configDir, TempFileName);

        var json = JsonSerializer.Serialize(norm.Config, JsonOptions);
        var bytes = Dpapi.Protect(json);

        try
        {
            File.WriteAllBytes(tmpPath, bytes);

            // 回读校验：临时文件必须可解密、可反序列化且通过迁移/校验
            if (!VerifyBytes(File.ReadAllBytes(tmpPath)))
                throw new IOException("配置写入校验失败");

            File.Move(tmpPath, mainPath, overwrite: true);
        }
        finally
        {
            TryDelete(tmpPath);
        }
    }

    /// <summary>导出等场景的保护路径检查：不得覆盖程序配置、旧备份或其临时文件。</summary>
    public static bool IsProtectedPath(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var dirs = new[] { AppPaths.ConfigDir, AppPaths.AppDataDir };
            var names = new[]
            {
                ConfigFileName, BackupFileName, TempFileName, BackupFileName + ".tmp",
                "ocr_history.dat", "ocr_history.dat.tmp", "ocr_history.dat.bak",
            };
            foreach (var dir in dirs)
            {
                foreach (var name in names)
                {
                    try
                    {
                        if (string.Equals(full, Path.GetFullPath(Path.Combine(dir, name)), StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                    catch { /* 路径格式无效时忽略该项 */ }
                }
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>读取并校验单个配置文件的原始字节/JSON，供导入恢复与内部读取复用。</summary>
    internal static ConfigLoadResult ReadFileAsResult(string path)
    {
        if (!File.Exists(path))
            return new ConfigLoadResult { Status = ConfigLoadStatus.Missing };

        AppConfig? cfg;
        try
        {
            var json = Dpapi.Unprotect(File.ReadAllBytes(path));
            cfg = JsonSerializer.Deserialize<AppConfig>(json);
        }
        catch
        {
            return new ConfigLoadResult { Status = ConfigLoadStatus.Corrupt, Error = "配置文件损坏或无法解密" };
        }

        if (cfg == null)
            return new ConfigLoadResult { Status = ConfigLoadStatus.Corrupt, Error = "配置文件内容为空或格式无效" };

        var norm = ConfigMigration.Normalize(cfg);
        if (!norm.Ok)
            return new ConfigLoadResult { Status = ConfigLoadStatus.Unsupported, Error = norm.Error };

        return new ConfigLoadResult { Status = ConfigLoadStatus.Ok, Config = norm.Config, Migrated = norm.Migrated };
    }

    internal static bool VerifyBytes(byte[] dpapiProtectedBytes)
    {
        try
        {
            var json = Dpapi.Unprotect(dpapiProtectedBytes);
            var cfg = JsonSerializer.Deserialize<AppConfig>(json);
            return cfg != null && ConfigMigration.Normalize(cfg).Ok;
        }
        catch
        {
            return false;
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