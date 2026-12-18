namespace OCRPlus.Services;

/// <summary>
/// 诊断日志（正式版默认关闭）。
/// 启用后仅记录操作类型、耗时、长度、服务商和错误码；
/// 不记录剪贴板内容、识别文本、原文、译文或异常正文。
/// 启用方式：环境变量 OCRPLUS_DIAG=1，或运行时设置 Enabled = true。
/// 说明：旧版日志 %TEMP%\ocrplus_translate.log 可能含有文本片段，
/// 本程序不会读取它，升级后可手动删除。
/// </summary>
internal static class DiagLog
{
    private static readonly object Gate = new();

    /// <summary>默认关闭（仅当环境变量 OCRPLUS_DIAG=1 时启用）。</summary>
    public static bool Enabled { get; set; } =
        string.Equals(Environment.GetEnvironmentVariable("OCRPLUS_DIAG"), "1", StringComparison.Ordinal);

    public static string LogFilePath { get; set; } =
        Path.Combine(Path.GetTempPath(), "ocrplus_diag.log");

    /// <summary>
    /// 记录一条脱敏诊断事件。参数均为元数据（操作类型/耗时/长度/服务商/错误码/接口 ID），不得传入正文。
    /// 操作类型区分：ocr（识别调用）、ocr_auth（鉴权）、ocr_test（接口测试）、translate、selection 等。
    /// </summary>
    public static void Log(string operation, long? durationMs = null, int? length = null,
        string? provider = null, string? errorCode = null, string? interfaceId = null)
    {
        if (!Enabled) return;
        try
        {
            var parts = new List<string>
            {
                DateTime.Now.ToString("HH:mm:ss.fff"),
                "op=" + operation,
            };
            if (durationMs is { } d) parts.Add("durationMs=" + d);
            if (length is { } l) parts.Add("length=" + l);
            if (!string.IsNullOrEmpty(provider)) parts.Add("provider=" + provider);
            if (!string.IsNullOrEmpty(interfaceId)) parts.Add("iface=" + interfaceId);
            if (!string.IsNullOrEmpty(errorCode)) parts.Add("errorCode=" + errorCode);

            lock (Gate)
            {
                File.AppendAllText(LogFilePath, string.Join(" ", parts) + "\n");
            }
        }
        catch
        {
            // 诊断日志写入失败不影响主流程
        }
    }
}