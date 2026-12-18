using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace OCRPlus.Services;

/// <summary>单个显示器的物理像素边界与有效 DPI（用于检测布局/缩放变化）。</summary>
public sealed record MonitorLayout(Rectangle Bounds, uint DpiX, uint DpiY, bool IsPrimary);

/// <summary>当前显示器布局快照（物理像素）；Signature 用于判断布局或缩放是否变化。</summary>
public sealed class ScreenLayoutInfo
{
    public Rectangle VirtualScreen { get; }
    public IReadOnlyList<MonitorLayout> Monitors { get; }
    public string Signature { get; }

    public ScreenLayoutInfo(Rectangle virtualScreen, IEnumerable<MonitorLayout> monitors)
    {
        VirtualScreen = virtualScreen;
        var sorted = monitors
            .OrderBy(m => m.Bounds.X)
            .ThenBy(m => m.Bounds.Y)
            .ThenBy(m => m.Bounds.Width)
            .ThenBy(m => m.Bounds.Height)
            .ThenBy(m => m.DpiX)
            .ThenBy(m => m.DpiY)
            .ThenBy(m => m.IsPrimary)
            .ToList();
        Monitors = sorted;
        Signature = $"{virtualScreen.X},{virtualScreen.Y},{virtualScreen.Width},{virtualScreen.Height}|" +
                    string.Join("|", sorted.Select(m =>
                        $"{m.Bounds.X},{m.Bounds.Y},{m.Bounds.Width},{m.Bounds.Height},{m.DpiX},{m.DpiY},{(m.IsPrimary ? 1 : 0)}"));
    }

    /// <summary>读取当前所有显示器的物理边界与有效 DPI（PerMonitorV2 进程下为物理像素）。</summary>
    public static ScreenLayoutInfo CaptureCurrent()
    {
        var monitors = new List<MonitorLayout>();
        MonitorEnumProc callback = (IntPtr hMonitor, IntPtr hdc, ref RECT lprc, IntPtr data) =>
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(hMonitor, ref info))
            {
                uint dpiX = 96, dpiY = 96;
                try
                {
                    if (GetDpiForMonitor(hMonitor, 0, out uint x, out uint y) != 0 || x == 0 || y == 0)
                    {
                        dpiX = 96;
                        dpiY = 96;
                    }
                    else
                    {
                        dpiX = x;
                        dpiY = y;
                    }
                }
                catch
                {
                    dpiX = 96;
                    dpiY = 96;
                }
                var bounds = Rectangle.FromLTRB(info.rcMonitor.Left, info.rcMonitor.Top,
                    info.rcMonitor.Right, info.rcMonitor.Bottom);
                monitors.Add(new MonitorLayout(bounds, dpiX, dpiY, (info.dwFlags & 1) != 0));
            }
            return true;
        };
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
        Rectangle virtualScreen = Native.VirtualScreenBounds();
        if (monitors.Count == 0)
            monitors.Add(new MonitorLayout(virtualScreen, 96, 96, true));
        return new ScreenLayoutInfo(virtualScreen, monitors);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref RECT lprc, IntPtr dwData);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip,
        MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType,
        out uint dpiX, out uint dpiY);
}

public enum RegionRecallStatus
{
    Ok,
    None,
    LayoutChanged,
    OutOfBounds,
}

public sealed record RegionRecallResult(RegionRecallStatus Status, Rectangle Region, string Message);

/// <summary>
/// F3 固定区域重复识别：
/// - 只在当前进程内存中保存最近一次有效框选的物理像素矩形与显示器布局信息（不保存旧图片）；
/// - 首次使用/重启后、布局或缩放变化、区域越界时返回不可复用状态，由调用方要求重新框选；
/// - 真正取图时重新抓取当前屏幕，不复用旧图片。
/// </summary>
public sealed class ScreenshotRegionService
{
    private sealed record SavedRegion(Rectangle Region, ScreenLayoutInfo Layout);

    private readonly Func<ScreenLayoutInfo> _layoutProvider;
    private readonly Func<Rectangle, byte[]> _capture;
    private SavedRegion? _saved;

    public ScreenshotRegionService()
        : this(ScreenLayoutInfo.CaptureCurrent, CaptureScreenRegion)
    {
    }

    internal ScreenshotRegionService(Func<ScreenLayoutInfo> layoutProvider, Func<Rectangle, byte[]> capture)
    {
        _layoutProvider = layoutProvider ?? throw new ArgumentNullException(nameof(layoutProvider));
        _capture = capture ?? throw new ArgumentNullException(nameof(capture));
    }

    public ScreenLayoutInfo CurrentLayout() => _layoutProvider();

    /// <summary>记住最近一次有效框选（普通截图或截图翻译）；区域无效时不覆盖旧状态。</summary>
    public bool Remember(Rectangle region)
    {
        var layout = _layoutProvider();
        return Remember(region, layout);
    }

    public bool Remember(Rectangle region, ScreenLayoutInfo layout)
    {
        if (region.Width < 2 || region.Height < 2) return false;
        if (!layout.VirtualScreen.Contains(region)) return false;
        _saved = new SavedRegion(region, layout);
        return true;
    }

    /// <summary>检查保存的区域当前是否可复用；不截屏、不修改旧状态。</summary>
    public RegionRecallResult PrepareRecall()
    {
        var current = _layoutProvider();
        if (_saved == null)
            return new RegionRecallResult(RegionRecallStatus.None, default,
                "尚未记录上次框选区域，请先框选");
        var region = _saved.Region;
        if (region.Width < 2 || region.Height < 2 || !current.VirtualScreen.Contains(region))
            return new RegionRecallResult(RegionRecallStatus.OutOfBounds, default,
                "上次区域已超出当前屏幕范围，请重新框选");
        if (!string.Equals(_saved.Layout.Signature, current.Signature, StringComparison.Ordinal))
            return new RegionRecallResult(RegionRecallStatus.LayoutChanged, default,
                "屏幕布局或缩放已变化，请重新框选");
        return new RegionRecallResult(RegionRecallStatus.Ok, region, "");
    }

    /// <summary>重新抓取当前屏幕指定区域（每次调用实时截屏，不缓存图片）。</summary>
    public byte[] CapturePng(Rectangle region)
    {
        if (region.Width < 2 || region.Height < 2)
            throw new ArgumentException("截屏区域无效", nameof(region));
        return _capture(region);
    }

    public void Clear() => _saved = null;

    /// <summary>默认截屏实现：GDI+ 直接抓取当前屏幕物理像素区域（支持虚拟桌面负坐标）。</summary>
    public static byte[] CaptureScreenRegion(Rectangle region)
    {
        using var bmp = new Bitmap(region.Width, region.Height, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(bmp);
        g.CopyFromScreen(region.X, region.Y, 0, 0, region.Size);
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }
}