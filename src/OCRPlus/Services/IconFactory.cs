using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace OCRPlus.Services;

/// <summary>
/// v1.6.2 应用图标（用户选定 A：扫描框 + 文字行）：
/// 蓝色渐变圆角方形底 + 白色取景框四角 + 三行文字线 + 右下暖色识别点。
/// 运行时绘制托盘图标，窗口/任务栏使用 csproj ApplicationIcon 嵌入的多尺寸 .ico。
/// </summary>
public static class IconFactory
{
    public static Icon CreateTrayIcon()
    {
        using var large = DrawIconBitmap(128);
        using var bmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(large, new Rectangle(0, 0, 32, 32));
        }
        var handle = bmp.GetHicon();
        try
        {
            return (Icon)Icon.FromHandle(handle).Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    /// <summary>按 256 视图坐标绘制图标到指定像素尺寸（供托盘与小尺寸复用）。</summary>
    internal static Bitmap DrawIconBitmap(int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);
        float s = size / 256f;
        g.ScaleTransform(s, s);

        using (var bgPath = RoundedRect(new RectangleF(8, 8, 240, 240), 58f))
        using (var bg = new LinearGradientBrush(new PointF(20, 20), new PointF(236, 236),
                   Color.FromArgb(0x4F, 0x8D, 0xFF), Color.FromArgb(0x1D, 0x4E, 0xD8)))
        {
            bg.InterpolationColors = new ColorBlend
            {
                Colors = new[]
                {
                    Color.FromArgb(0x4F, 0x8D, 0xFF),
                    Color.FromArgb(0x2F, 0x6B, 0xFF),
                    Color.FromArgb(0x1D, 0x4E, 0xD8),
                },
                Positions = new[] { 0f, 0.55f, 1f },
            };
            g.FillPath(bg, bgPath);
            // 顶部柔和高光
            using var hi = new LinearGradientBrush(new RectangleF(8, 8, 240, 118),
                Color.FromArgb(72, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), LinearGradientMode.Vertical);
            g.FillPath(hi, bgPath);
        }

        using (var pen = new Pen(Color.White, 17f))
        {
            pen.StartCap = LineCap.Round;
            pen.EndCap = LineCap.Round;
            pen.LineJoin = LineJoin.Round;
            void Corner(params PointF[] pts)
            {
                g.DrawLines(pen, pts);
                using var cap = new SolidBrush(Color.White);
                float r = 8.5f;
                foreach (var p in new[] { pts[0], pts[^1] })
                    g.FillEllipse(cap, p.X - r, p.Y - r, r * 2, r * 2);
            }
            Corner(new PointF(78, 98), new PointF(78, 74), new PointF(84, 68), new PointF(108, 68));
            Corner(new PointF(178, 158), new PointF(178, 182), new PointF(172, 188), new PointF(148, 188));
            Corner(new PointF(178, 98), new PointF(178, 74), new PointF(172, 68), new PointF(148, 68));
            Corner(new PointF(78, 158), new PointF(78, 182), new PointF(84, 188), new PointF(108, 188));
        }

        using (var white = new SolidBrush(Color.White))
        {
            FillRounded(g, white, new RectangleF(98, 100, 64, 15), 7.5f);
            FillRounded(g, white, new RectangleF(98, 130, 44, 15), 7.5f);
            FillRounded(g, white, new RectangleF(98, 160, 56, 15), 7.5f);
        }

        using (var gold = new SolidBrush(Color.FromArgb(0xFB, 0xBF, 0x24)))
            g.FillEllipse(gold, 179, 179, 24, 24);
        return bmp;
    }

    private static void FillRounded(Graphics g, Brush brush, RectangleF rect, float radius)
    {
        using var path = RoundedRect(rect, radius);
        g.FillPath(brush, path);
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = radius * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);
}