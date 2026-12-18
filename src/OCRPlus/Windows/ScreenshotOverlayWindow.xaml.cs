using System.Drawing;
using System.Drawing.Imaging;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OCRPlus.Services;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Color = System.Drawing.Color;
using Pen = System.Drawing.Pen;
using PixelFormat = System.Drawing.Imaging.PixelFormat;
using Point = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;

namespace OCRPlus.Windows;

/// <summary>截图选区结果：识别图片(PNG) + 选区物理屏幕矩形（虚拟桌面坐标）。</summary>
public sealed class ScreenshotResult
{
    public byte[] ImagePng { get; }
    public Rectangle ScreenBounds { get; }

    public ScreenshotResult(byte[] png, Rectangle screenBounds)
    {
        ImagePng = png;
        ScreenBounds = screenBounds;
    }
}

/// <summary>
/// 全屏选区遮罩。
/// 关键设计：坐标、截图、裁剪、选区绘制全部在物理像素空间完成——
/// 遮罩/选区直接画进冻结画面位图，由 Image 原样显示（1:1），
/// 与 WPF 的 DPI 换算完全解耦，任何缩放组合下选框都精确跟随鼠标。
/// 窗口位置/尺寸在布局完成后用 SetWindowPos 以物理像素锁定。
/// Esc 通过全局热键截获（不依赖窗口焦点），右键亦可取消。
/// </summary>
public partial class ScreenshotOverlayWindow : Window
{
    private static readonly IntPtr HwndTopmost = new(-1);
    private const uint SwpShowWindow = 0x0040;
    private const uint SwpNoActivate = 0x0010;

    private Bitmap? _screen;          // 原始冻结画面（物理像素）
    private Bitmap? _display;         // 叠加了遮罩与选区的显示画面
    private Rectangle _screenBounds;  // 虚拟桌面物理边界
    private Point _start, _end;       // 物理像素（虚拟桌面坐标）
    private bool _dragging;
    private bool _closed;
    private Rectangle? _lastSel;
    private HwndSource? _hwndSource;
    private HotkeyManager? _escHotkey;

    public event EventHandler<ScreenshotResult>? RegionSelected;
    public event EventHandler? Cancelled;

    public ScreenshotOverlayWindow()
    {
        InitializeComponent();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;

        _screenBounds = Native.VirtualScreenBounds();
        CaptureScreen();

        // 先按 WPF 的 DIP 体系给出尺寸，让 WPF 内部状态一致（避免布局阶段自动改尺寸）
        double dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX;
        Left = _screenBounds.X / dpi;
        Top = _screenBounds.Y / dpi;
        Width = _screenBounds.Width / dpi;
        Height = _screenBounds.Height / dpi;

        // 遮罩期间全局截获 Esc：即使遮罩窗未取得键盘焦点也能退出
        _hwndSource = HwndSource.FromHwnd(hwnd);
        if (_hwndSource != null) _hwndSource.AddHook(WndProc);
        _escHotkey = new HotkeyManager(hwnd);
        _escHotkey.Register("Escape", Cancel, out _);

        // 初次布局完成后，以物理像素精确锁定窗口位置与尺寸（最终权威）
        Loaded += (_, _) =>
        {
            Native.SetWindowPos(hwnd, HwndTopmost,
                _screenBounds.X, _screenBounds.Y, _screenBounds.Width, _screenBounds.Height,
                SwpShowWindow | SwpNoActivate);
        };
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _closed = true;
        _escHotkey?.Dispose();
        if (_hwndSource != null) _hwndSource.RemoveHook(WndProc);
        _screen?.Dispose();
        _display?.Dispose();
        _view = null;
        // 遮罩关闭后主动回收一次（后台执行，避免拖拽重绘的瞬时缓冲滞留）
        _ = Task.Run(() =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        });
    }

    private void CaptureScreen()
    {
        // 用 24bpp 不透明位图：避免 32bpp 的 alpha 通道问题（预乘解释成黑）
        _screen = new Bitmap(_screenBounds.Width, _screenBounds.Height, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(_screen);
        g.CopyFromScreen(_screenBounds.X, _screenBounds.Y, 0, 0, _screen.Size);

        // 初始化显示缓冲（_display 与 WriteableBitmap 全程复用，避免每帧新建 BitmapSource 导致内存堆积）
        _display = new Bitmap(_screen.Width, _screen.Height, PixelFormat.Format24bppRgb);
        using (var g2 = Graphics.FromImage(_display))
            g2.DrawImage(_screen, 0, 0);
        EnsureView();
        PushDisplay();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (e.LeftButton != MouseButtonState.Pressed) return;
        Native.GetCursorPos(out _start);
        _end = _start;
        _dragging = true;
        RedrawSelection();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_dragging) return;
        Native.GetCursorPos(out _end);
        RedrawSelection();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_dragging) return;
        _dragging = false;
        Native.GetCursorPos(out _end);

        var rect = Normalize(_start, _end);
        if (rect.Width < 2 || rect.Height < 2)
        {
            Close();
            return;
        }
        RegionSelected?.Invoke(this, new ScreenshotResult(CropPng(rect), rect));
        Close();
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        Cancel();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Cancel();
        }
    }

    private void Cancel()
    {
        if (_closed) return;
        Cancelled?.Invoke(this, EventArgs.Empty);
        Close();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x0312) // WM_HOTKEY
            handled = _escHotkey?.OnHotKeyMessage(wParam.ToInt32()) ?? false;
        return IntPtr.Zero;
    }

    /// <summary>
    /// 把遮罩与选区合成进不透明的显示位图（物理像素）：
    /// 底层为原始冻结画面，仅对选区外部四条矩形压暗，再画蓝色边框。
    /// 全程无 alpha 合成、无 DPI 换算，选框与鼠标位置精确一致。
    /// </summary>
    private void RedrawSelection()
    {
        var rect = Normalize(_start, _end);
        if (_display != null && rect == _lastSel) return;
        _lastSel = rect;

        if (_display == null || _display.Size != _screen!.Size)
        {
            _display?.Dispose();
            _display = new Bitmap(_screen.Width, _screen.Height, PixelFormat.Format24bppRgb);
        }

        using (var g = Graphics.FromImage(_display!))
        {
            g.DrawImage(_screen, 0, 0, _display.Width, _display.Height);

            // 只压暗选区外部（上/下/左/右四条），选区内部保持原亮度
            int x = Math.Clamp(rect.X - _screenBounds.X, 0, _display.Width);
            int y = Math.Clamp(rect.Y - _screenBounds.Y, 0, _display.Height);
            int w = _display.Width, h = _display.Height;
            int rw = Math.Clamp(rect.Width, 0, w);
            int rh = Math.Clamp(rect.Height, 0, h);

            using var dim = new SolidBrush(Color.FromArgb(130, 0, 0, 0));
            g.FillRectangle(dim, 0, 0, w, y);                                    // 上
            g.FillRectangle(dim, 0, Math.Min(y + rh, h), w, h - Math.Min(y + rh, h)); // 下
            g.FillRectangle(dim, 0, y, x, rh);                                    // 左
            g.FillRectangle(dim, Math.Min(x + rw, w), y, w - Math.Min(x + rw, w), rh); // 右

            using var pen = new Pen(Color.FromArgb(0x2D, 0x6C, 0xDF), 2f);
            g.DrawRectangle(pen, x, y, rw, rh);
        }

        PushDisplay();
    }

    private WriteableBitmap? _view;

    /// <summary>创建/复用显示缓冲（WriteableBitmap），只在尺寸变化时重建。</summary>
    private void EnsureView()
    {
        if (_view == null || _view.PixelWidth != _screen!.Width || _view.PixelHeight != _screen.Height)
        {
            _view = new WriteableBitmap(_screen.Width, _screen.Height, 96, 96, PixelFormats.Bgr24, null);
            ScreenImage.Source = _view;
        }
    }

    /// <summary>把 GDI+ 绘制的 _display 像素写回 WriteableBitmap（就地更新，无每帧分配）。</summary>
    private void PushDisplay()
    {
        EnsureView();
        var rect = new Rectangle(0, 0, _display!.Width, _display.Height);
        var data = _display.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            _view!.WritePixels(new Int32Rect(0, 0, _display.Width, _display.Height),
                data.Scan0, data.Stride * _display.Height, data.Stride);
        }
        finally
        {
            _display.UnlockBits(data);
        }
    }

    private static Rectangle Normalize(Point a, Point b) => new(
        Math.Min(a.X, b.X), Math.Min(a.Y, b.Y),
        Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    /// <summary>从原始冻结画面裁剪（不含遮罩与选框）。</summary>
    private byte[] CropPng(Rectangle r)
    {
        int x = Math.Clamp(r.X - _screenBounds.X, 0, _screen!.Width - 1);
        int y = Math.Clamp(r.Y - _screenBounds.Y, 0, _screen.Height - 1);
        int w = Math.Clamp(r.Width, 1, _screen.Width - x);
        int h = Math.Clamp(r.Height, 1, _screen.Height - y);
        using var crop = _screen.Clone(new Rectangle(x, y, w, h), PixelFormat.Format32bppArgb);
        using var ms = new MemoryStream();
        crop.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }
}
