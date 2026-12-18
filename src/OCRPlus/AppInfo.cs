using System.Reflection;

namespace OCRPlus;

/// <summary>应用版本信息（用于界面显示，便于区分新旧构建）。</summary>
public static class AppInfo
{
    public static string Version =>
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "?";
}
