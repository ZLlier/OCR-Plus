using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace OCRPlus.Services;

/// <summary>
/// 原生系统度量与窗口操作。
/// 截图/悬浮窗定位统一使用物理像素（虚拟桌面坐标），与 DPI 缩放解耦。
/// </summary>
internal static class Native
{
    public const int SmXVirtualScreen = 76;
    public const int SmYVirtualScreen = 77;
    public const int SmCxVirtualScreen = 78;
    public const int SmCyVirtualScreen = 79;
    private const int MonitorDefaultToNearest = 2;
    private const int MdtEffectiveDpi = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct PointNative { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RectNative { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetCursorPos")]
    private static extern bool GetCursorPosNative(out PointNative lpPoint);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(PointNative pt, uint dwFlags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RectNative rect);

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();

    public static readonly IntPtr HwndTopmost = new(-1);
    public const uint SwpShowWindow = 0x0040;
    public const uint SwpNoActivate = 0x0010;

    /// <summary>等待桌面窗口管理器完成一次合成刷新（隐藏本程序浮窗后截屏前使用）。</summary>
    public static void FlushComposition()
    {
        try { DwmFlush(); } catch { /* 无 DWM 环境忽略 */ }
    }

    /// <summary>整个虚拟桌面在物理像素下的边界（多显示器时为并集，可能包含负坐标）。</summary>
    public static Rectangle VirtualScreenBounds() => new(
        GetSystemMetrics(SmXVirtualScreen),
        GetSystemMetrics(SmYVirtualScreen),
        GetSystemMetrics(SmCxVirtualScreen),
        GetSystemMetrics(SmCyVirtualScreen));

    public static bool GetCursorPos(out Point pt)
    {
        bool ok = GetCursorPosNative(out PointNative p);
        pt = new Point(p.X, p.Y);
        return ok;
    }

    /// <summary>取指定物理屏幕点所在显示器的 DPI 缩放（1.0 = 100%）。</summary>
    public static double DpiScaleAt(int x, int y)
    {
        var monitor = MonitorFromPoint(new PointNative { X = x, Y = y }, MonitorDefaultToNearest);
        if (GetDpiForMonitor(monitor, MdtEffectiveDpi, out uint dpiX, out _) == 0 && dpiX > 0)
            return dpiX / 96.0;
        return 1.0;
    }

    /// <summary>
    /// 把悬浮窗放在锚点（选区/光标/结果窗）旁：优先右侧，右侧放不下依次尝试
    /// 左侧、下方、上方，全部放不下则尽量居中于锚点并钳制在虚拟屏幕内。
    /// 锚点与候选位置均为物理像素；Left/Top 按目标显示器 DPI 换算回 DIP。
    /// </summary>
    public static void PlaceNear(System.Windows.Window win, Rectangle? anchor)
    {
        double ax, ay;
        if (anchor is { } r)
        {
            ax = r.Right;
            ay = r.Top;
        }
        else
        {
            GetCursorPos(out var p);
            ax = p.X;
            ay = p.Y;
        }
        double dpi = DpiScaleAt((int)ax, (int)ay);
        var vs = VirtualScreenBounds();
        double w = win.Width * dpi;
        double h = win.Height * dpi;
        double gap = 12 * dpi;

        var candidates = new (double x, double y)[]
        {
            (ax + gap, ay),              // 右侧（对齐锚点顶部）
            (ax - w - gap, ay),          // 左侧
            (ax, ay + h + gap),          // 下方（对齐锚点左缘）
            (ax, ay - h - gap),          // 上方
        };
        foreach (var (cx, cy) in candidates)
        {
            if (cx >= vs.Left && cx + w <= vs.Right && cy >= vs.Top && cy + h <= vs.Bottom)
            {
                win.Left = (cx - vs.X) / dpi;
                win.Top = (cy - vs.Y) / dpi;
                return;
            }
        }
        // 兜底：居中于锚点，钳制在屏幕内
        double cx2 = Math.Clamp(ax - w / 2, vs.Left, Math.Max(vs.Left, vs.Right - w));
        double cy2 = Math.Clamp(ay - h / 2, vs.Top, Math.Max(vs.Top, vs.Bottom - h));
        win.Left = (cx2 - vs.X) / dpi;
        win.Top = (cy2 - vs.Y) / dpi;
    }

    /// <summary>把悬浮窗约束在虚拟屏幕内（物理像素换算）。</summary>
    public static void ClampToScreen(System.Windows.Window win)
    {
        double dpi = System.Windows.Media.VisualTreeHelper.GetDpi(win).DpiScaleX;
        var vs = VirtualScreenBounds();
        double physLeft = vs.X + win.Left * dpi;
        double physTop = vs.Y + win.Top * dpi;
        double physRight = physLeft + win.ActualWidth * dpi;
        double physBottom = physTop + win.ActualHeight * dpi;

        if (physRight > vs.Right) win.Left = (vs.Right - win.ActualWidth * dpi - 8 - vs.X) / dpi;
        if (physBottom > vs.Bottom) win.Top = (vs.Bottom - win.ActualHeight * dpi - 8 - vs.Y) / dpi;
        if (physLeft < vs.Left) win.Left = (vs.Left + 8 - vs.X) / dpi;
        if (physTop < vs.Top) win.Top = (vs.Top + 8 - vs.Y) / dpi;
    }

    /// <summary>取 WPF 窗口当前的物理屏幕矩形。</summary>
    public static Rectangle WindowRect(System.Windows.Window win)
    {
        GetWindowRect(new WindowInteropHelper(win).Handle, out var r);
        return new Rectangle(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
    }
}
