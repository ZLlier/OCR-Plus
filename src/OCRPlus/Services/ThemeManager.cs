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
            ["PanelBg2"] = "#1A263B",
            ["HeaderBg"] = "#121D30",
            ["Border"] = "#2B3A52",
            ["BorderSoft"] = "#223048",
            ["TextPrimary"] = "#DCE5F2",
            ["TextSecondary"] = "#A9B7CC",
            ["TextMuted"] = "#8291A8",
            ["Accent"] = "#6FA6FF",
            ["AccentHover"] = "#8AB8FF",
            ["AccentSoft"] = "#1E3152",
            ["PrimaryBg"] = "#3B6CCB",
            ["PrimaryHover"] = "#4A7DDC",
            ["PrimaryText"] = "#F5F8FF",
            ["ButtonBg"] = "#223149",
            ["ButtonHover"] = "#2C3F5C",
            ["ButtonBorder"] = "#354968",
            ["InputBg"] = "#101B2E",
            ["InputBorder"] = "#344966",
            ["ChipBg"] = "#20365A",
            ["ChipText"] = "#A9C8F4",
            ["Success"] = "#3CCB9F",
            ["Danger"] = "#F28B82",
            ["Warning"] = "#E9B85C",
            ["SelectionBg"] = "#20365C",
            ["ScrollThumb"] = "#3A4E6E",
            ["ScrollThumbHover"] = "#4C6489",
        }
        : new Dictionary<string, string>
        {
            ["AppBg"] = "#F5F7FB",
            ["PanelBg"] = "#FFFFFF",
            ["PanelBg2"] = "#F8FAFC",
            ["HeaderBg"] = "#FAFBFD",
            ["Border"] = "#D8E1EC",
            ["BorderSoft"] = "#E8EEF5",
            ["TextPrimary"] = "#172033",
            ["TextSecondary"] = "#465266",
            ["TextMuted"] = "#5F6E82",
            ["Accent"] = "#245FD1",
            ["AccentHover"] = "#1D4FB5",
            ["AccentSoft"] = "#EAF1FF",
            ["PrimaryBg"] = "#245FD1",
            ["PrimaryHover"] = "#1D4FB5",
            ["PrimaryText"] = "#FFFFFF",
            ["ButtonBg"] = "#EEF2F8",
            ["ButtonHover"] = "#E2E9F3",
            ["ButtonBorder"] = "#D3DDE9",
            ["InputBg"] = "#FFFFFF",
            ["InputBorder"] = "#CFD9E6",
            ["ChipBg"] = "#EAF1FF",
            ["ChipText"] = "#295BA8",
            ["Success"] = "#0A7D63",
            ["Danger"] = "#C53030",
            ["Warning"] = "#9A5B00",
            ["SelectionBg"] = "#EAF1FF",
            ["ScrollThumb"] = "#B8C4D4",
            ["ScrollThumbHover"] = "#9EACBF",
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