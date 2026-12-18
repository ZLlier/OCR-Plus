using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace OCRPlus.Services;

/// <summary>
/// 运行时绘制托盘/窗口图标（蓝色圆底 + 白色 "O+"），
/// 避免额外打包 .ico 资源。
/// </summary>
public static class IconFactory
{
    public static Icon CreateTrayIcon()
    {
        using var bmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var bg = new SolidBrush(Color.FromArgb(0x2D, 0x6C, 0xDF));
            g.FillEllipse(bg, 0, 0, 32, 32);

            using var pen = new Pen(Color.White, 3.2f);
            pen.StartCap = LineCap.Round;
            pen.EndCap = LineCap.Round;
            // "O"
            g.DrawEllipse(pen, 5, 4, 15, 15);
            // "+" 的横
            g.DrawLine(pen, 23.5f, 12, 29, 12);
            // "+" 的竖
            g.DrawLine(pen, 26.25f, 9.25f, 26.25f, 14.75f);
        }

        // FromHandle 生成的图标与位图句柄绑定，Clone 拷贝一份后释放句柄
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

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);
}
