using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace OCRPlus.Services;

/// <summary>
/// v1.6.2 主题管理：浅色 / 深色 / 跟随系统（读取 Windows AppsUseLightTheme 并定时刷新）。
/// 主题颜色写入 Application.Resources 的动态资源键，窗口 XAML 通过 DynamicResource 自动跟随切换。
/// </summary>
public static class ThemeManager
{
    public const string FollowSystem = "System";
    public const string Light = "Light";
    public const string Dark = "Dark";

    private static DispatcherTimer? _timer;
    private static string _currentSetting = FollowSystem;

    public static bool IsDark { get; private set; }
    public static event Action? ThemeChanged;

    public static string Normalize(string? theme) =>
        string.Equals(theme, Dark, StringComparison.OrdinalIgnoreCase) ? Dark
        : string.Equals(theme, Light, StringComparison.OrdinalIgnoreCase) ? Light
        : FollowSystem;

    public static string DisplayName(string? theme) => Normalize(theme) switch
    {
        Dark => "深色",
        Light => "浅色",
        _ => "跟随系统",
    };

    public static bool IsSystemDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int value) return value == 0;
        }
        catch
        {
            // 读取失败按浅色处理
        }
        return false;
    }

    public static void Apply(string? themeSetting)
    {
        _currentSetting = Normalize(themeSetting);
        bool dark = _currentSetting == Dark || (_currentSetting == FollowSystem && IsSystemDark());
        IsDark = dark;
        var resources = System.Windows.Application.Current?.Resources;
        if (resources != null)
        {
            foreach (var (key, hex) in Palette(dark))
                resources[key] = new SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex));
        }
        EnsureTimer();
        ApplyWindowChromeAll();
        ThemeChanged?.Invoke();
    }

    public static void RefreshSystemThemeIfNeeded()
    {
        if (_currentSetting != FollowSystem) return;
        bool dark = IsSystemDark();
        if (dark != IsDark) Apply(FollowSystem);
    }

    private static void EnsureTimer()
    {
        if (_timer == null)
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _timer.Tick += (_, _) => RefreshSystemThemeIfNeeded();
        }
        if (_currentSetting == FollowSystem)
        {
            if (!_timer.IsEnabled) _timer.Start();
        }
        else
        {
            _timer.Stop();
        }
    }

    public static System.Windows.Media.Brush Brush(string key)
    {
        if (System.Windows.Application.Current?.TryFindResource(key) is System.Windows.Media.Brush b) return b;
        return System.Windows.Media.Brushes.Gray;
    }

    public static void SetForeground(UIElement element, string key)
    {
        switch (element)
        {
            case System.Windows.Controls.TextBlock tb:
                tb.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, key);
                break;
            case System.Windows.Controls.Control c:
                c.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, key);
                break;
            case System.Windows.Controls.Border border:
                border.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty, key);
                break;
        }
    }

    internal static IReadOnlyDictionary<string, string> Palette(bool dark) => dark
        ? new Dictionary<string, string>
        {
            ["AppBg"] = "#0F172A",
            ["PanelBg"] = "#162033",
            ["PanelBg2"] = "#1B2840",
            ["HeaderBg"] = "#121D31",
            ["Border"] = "#2A3850",
            ["BorderSoft"] = "#223048",
            ["TextPrimary"] = "#E6EDF8",
            ["TextSecondary"] = "#A7B4C9",
            ["TextMuted"] = "#71819A",
            ["Accent"] = "#5B9CFF",
            ["AccentHover"] = "#7CB0FF",
            ["AccentSoft"] = "#1E3152",
            ["ButtonBg"] = "#22314A",
            ["ButtonHover"] = "#2C3F5E",
            ["ButtonBorder"] = "#344664",
            ["InputBg"] = "#111C30",
            ["InputBorder"] = "#334664",
            ["ChipBg"] = "#22385A",
            ["ChipText"] = "#9CC0F5",
            ["Success"] = "#34D399",
            ["Danger"] = "#F87171",
            ["Warning"] = "#FBBF24",
            ["SelectionBg"] = "#1E3152",
        }
        : new Dictionary<string, string>
        {
            ["AppBg"] = "#F7F9FC",
            ["PanelBg"] = "#FFFFFF",
            ["PanelBg2"] = "#F8FAFD",
            ["HeaderBg"] = "#F8FAFD",
            ["Border"] = "#E2E9F2",
            ["BorderSoft"] = "#EDF1F6",
            ["TextPrimary"] = "#1B2433",
            ["TextSecondary"] = "#5E6B7E",
            ["TextMuted"] = "#8B97A9",
            ["Accent"] = "#2F6BFF",
            ["AccentHover"] = "#1F5BBF",
            ["AccentSoft"] = "#EAF1FF",
            ["ButtonBg"] = "#F1F4F9",
            ["ButtonHover"] = "#E3EAF4",
            ["ButtonBorder"] = "#DDE5F0",
            ["InputBg"] = "#FFFFFF",
            ["InputBorder"] = "#D5DEEA",
            ["ChipBg"] = "#EEF4FD",
            ["ChipText"] = "#486A96",
            ["Success"] = "#0F9D78",
            ["Danger"] = "#D64545",
            ["Warning"] = "#C27803",
            ["SelectionBg"] = "#EAF1FF",
        };

    // ---------- Windows 标题栏深色模式（Win10 2004+ / Win11） ----------
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    public static void ApplyWindowChrome(System.Windows.Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            int dark = IsDark ? 1 : 0;
            _ = DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
            _ = DwmSetWindowAttribute(hwnd, 19, ref dark, sizeof(int)); // 旧版本兼容
        }
        catch
        {
            // 系统不支持时忽略
        }
    }

    private static void ApplyWindowChromeAll()
    {
        var app = System.Windows.Application.Current;
        if (app == null || !app.Dispatcher.CheckAccess()) return;
        foreach (System.Windows.Window w in app.Windows)
        {
            if (w.IsLoaded) ApplyWindowChrome(w);
        }
    }
}