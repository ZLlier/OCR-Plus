using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;

namespace OCRPlus.Services;

public enum ClipboardWriteStatus
{
    /// <summary>写入成功。</summary>
    Written,
    /// <summary>请求期间剪贴板已被其它操作更新，已保留新内容不覆盖。</summary>
    Changed,
    /// <summary>多次重试后仍无法写入（剪贴板持续被占用）。</summary>
    Failed,
}

/// <summary>剪贴板底层实现（生产环境使用系统剪贴板，测试可替换为模拟实现）。</summary>
internal interface IClipboardBackend
{
    uint GetSequenceNumber();
    void SetText(string text);
    string? GetText();
    byte[]? GetImagePng();
}

internal sealed class SystemClipboardBackend : IClipboardBackend
{
    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    public uint GetSequenceNumber() => GetClipboardSequenceNumber();

    public void SetText(string text) => System.Windows.Clipboard.SetText(text);

    public string? GetText() =>
        System.Windows.Clipboard.ContainsText() ? System.Windows.Clipboard.GetText() : null;

    public byte[]? GetImagePng()
    {
        if (!System.Windows.Clipboard.ContainsImage()) return null;
        var source = System.Windows.Clipboard.GetImage();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }
}

/// <summary>
/// 剪贴板读写（带重试，剪贴板被其他程序占用时短暂等待）。
/// 生产环境使用 WPF 系统剪贴板：需在 STA（UI）线程调用。
/// </summary>
public static class ClipboardService
{
    private const int RetryCount = 6;
    private const int RetryDelayMs = 60;

    internal static IClipboardBackend Backend { get; set; } = new SystemClipboardBackend();

    /// <summary>剪贴板序号：每次剪贴板内容变化都会递增。</summary>
    public static uint GetSequenceNumber() => Backend.GetSequenceNumber();

    /// <summary>写入文本（带重试）；成功返回 true，剪贴板持续被占用时返回 false。</summary>
    public static bool TrySetText(string text)
    {
        bool ok = false;
        Retry(() =>
        {
            Backend.SetText(text);
            ok = true;
        });
        return ok;
    }

    /// <summary>
    /// 仅当剪贴板序号仍等于 expectedSequence（期间无其它复制）时才写入识别文本。
    /// 序号已变化时保留新内容并返回 Changed；写入失败返回 Failed。
    /// </summary>
    public static ClipboardWriteStatus TrySetTextIfUnchanged(string text, uint expectedSequence)
    {
        if (Backend.GetSequenceNumber() != expectedSequence) return ClipboardWriteStatus.Changed;
        if (TrySetText(text)) return ClipboardWriteStatus.Written;
        // 写入失败期间若剪贴板已被其它操作更新，也归为 Changed（保留新内容）
        return Backend.GetSequenceNumber() != expectedSequence ? ClipboardWriteStatus.Changed : ClipboardWriteStatus.Failed;
    }

    public static string? GetText()
    {
        string? result = null;
        Retry(() => result = Backend.GetText());
        return result;
    }

    /// <summary>取剪贴板图片，编码为 PNG 字节；无图片返回 null。</summary>
    public static byte[]? GetImagePng()
    {
        byte[]? result = null;
        Retry(() => result = Backend.GetImagePng());
        return result;
    }

    private static void Retry(Action action)
    {
        for (int i = 0; i < RetryCount; i++)
        {
            try
            {
                action();
                return;
            }
            catch (COMException)
            {
                Thread.Sleep(RetryDelayMs);
            }
        }
    }

    internal static void ResetBackendForTests() => Backend = new SystemClipboardBackend();
}