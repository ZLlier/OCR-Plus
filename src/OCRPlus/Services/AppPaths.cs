namespace OCRPlus.Services;

/// <summary>
/// 配置存放位置：优先 exe 同目录（便携模式），
/// 无写权限时回退到 %APPDATA%\OCRPlus。
/// </summary>
public static class AppPaths
{
    public static string ConfigDir { get; } = ResolveConfigDir();

    public static string ConfigFile => Path.Combine(ConfigDir, "config.json");

    /// <summary>上一份配置的备份（保存时自动生成，加载失败/缺失时用于恢复）。</summary>
    public static string BackupFile => Path.Combine(ConfigDir, "config.json.bak");

    /// <summary>F4 OCR 历史记录（独立 DPAPI 加密文件，仅保存成功识别原文/时间/来源动作）。</summary>
    public static string HistoryFile => Path.Combine(ConfigDir, "ocr_history.dat");

    /// <summary>回退目录（exe 目录不可写时使用）。</summary>
    public static string AppDataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OCRPlus");

    private static string ResolveConfigDir()
    {
        var baseDir = AppContext.BaseDirectory;
        try
        {
            var probe = Path.Combine(baseDir, ".write_test");
            File.WriteAllText(probe, "t");
            File.Delete(probe);
            return baseDir;
        }
        catch
        {
            Directory.CreateDirectory(AppDataDir);
            return AppDataDir;
        }
    }
}
