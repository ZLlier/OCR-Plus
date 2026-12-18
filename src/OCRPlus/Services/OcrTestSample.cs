using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Text;

namespace OCRPlus.Services;

/// <summary>
/// 内置 OCR 接口测试样图（R2）：运行时用 GDI+ 生成一张清晰、无敏感信息的文字样图。
/// 用于「测试此接口」实际调用所选产品，校验其确实返回识别文字。
/// </summary>
public static class OcrTestSample
{
    private static readonly Lazy<byte[]> LazyPng = new(CreatePng, LazyThreadSafetyMode.ExecutionAndPublication);

    public static byte[] Png => LazyPng.Value;

    /// <summary>
    /// 校验是否为完整的 PNG（签名、IHDR 尺寸、各 chunk 边界与 IEND 末尾一致），
    /// 防止用截断/无效样图误判接口测试通过。
    /// </summary>
    public static bool IsValidPng(byte[]? png)
    {
        if (png == null || png.Length < 8 + 25 + 12) return false;
        ReadOnlySpan<byte> signature = stackalloc byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        if (!png.AsSpan(0, 8).SequenceEqual(signature)) return false;

        int pos = 8;
        bool sawIhdr = false, sawIend = false;
        while (pos + 12 <= png.Length)
        {
            uint length = ((uint)png[pos] << 24) | ((uint)png[pos + 1] << 16) |
                          ((uint)png[pos + 2] << 8) | png[pos + 3];
            if (length > int.MaxValue || pos + 12L + length > png.Length) return false;
            string type = Encoding.ASCII.GetString(png, pos + 4, 4);
            if (pos == 8)
            {
                if (type != "IHDR" || length < 13) return false;
                int width = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
                int height = (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23];
                if (width <= 0 || height <= 0) return false;
                sawIhdr = true;
            }
            pos += 12 + (int)length;
            if (type == "IEND")
            {
                if (length != 0) return false;
                sawIend = true;
                break;
            }
        }
        return sawIhdr && sawIend && pos == png.Length;
    }

    private static byte[] CreatePng()
    {
        using var bmp = new Bitmap(640, 180, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.White);
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using var font = new Font("Arial", 54, FontStyle.Bold, GraphicsUnit.Pixel);
            using var brush = new SolidBrush(Color.Black);
            g.DrawString("OCR TEST 12345", font, brush, 34, 54);
        }

        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }
}