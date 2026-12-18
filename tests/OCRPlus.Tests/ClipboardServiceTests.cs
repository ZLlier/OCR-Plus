using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using OCRPlus.Services;

namespace OCRPlus.Tests;

/// <summary>S3：剪贴板序号检测、写入反馈与占用场景（真实 STA 读写 + 模拟占用）。</summary>
public class ClipboardServiceTests
{
    private sealed class FakeClipboardBackend : IClipboardBackend
    {
        public uint Sequence;
        public string? Text;
        public bool Busy;
        public int SetAttempts;

        public uint GetSequenceNumber() => Sequence;

        public void SetText(string text)
        {
            SetAttempts++;
            if (Busy) throw new COMException("CLIPBRD_E_CANT_OPEN");
            Sequence++;
            Text = text;
        }

        public string? GetText() => Text;

        public byte[]? GetImagePng() => null;
    }

    private static void RunStaWithClipboard(Action action)
    {
        TestUtil.RunSta(() =>
        {
            string? origText = null;
            byte[]? origPng = null;
            try
            {
                if (System.Windows.Clipboard.ContainsText())
                    origText = System.Windows.Clipboard.GetText();
                else if (System.Windows.Clipboard.ContainsImage())
                {
                    var src = System.Windows.Clipboard.GetImage();
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(src));
                    using var ms = new MemoryStream();
                    enc.Save(ms);
                    origPng = ms.ToArray();
                }
            }
            catch { /* 备份失败不影响测试 */ }

            try
            {
                action();
            }
            finally
            {
                try
                {
                    if (origText != null)
                        System.Windows.Clipboard.SetText(origText);
                    else if (origPng != null)
                    {
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.StreamSource = new MemoryStream(origPng);
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.EndInit();
                        bmp.Freeze();
                        System.Windows.Clipboard.SetImage(bmp);
                    }
                    else
                    {
                        System.Windows.Clipboard.Clear();
                    }
                }
                catch { /* 恢复失败不影响测试结果 */ }
            }
        });
    }

    [Fact]
    public void SetText_ReadText_ChangesSequence()
    {
        RunStaWithClipboard(() =>
        {
            string marker = "OCRPLUS_TEST_" + Guid.NewGuid().ToString("N");
            uint before = ClipboardService.GetSequenceNumber();
            Assert.True(ClipboardService.TrySetText(marker));
            uint after = ClipboardService.GetSequenceNumber();
            Assert.NotEqual(before, after);
            Assert.Equal(marker, ClipboardService.GetText());
        });
    }

    [Fact]
    public void TrySetTextIfUnchanged_WhenUnchanged_Writes()
    {
        RunStaWithClipboard(() =>
        {
            Assert.True(ClipboardService.TrySetText("BASE"));
            uint seq = ClipboardService.GetSequenceNumber();

            var status = ClipboardService.TrySetTextIfUnchanged("OCR_RESULT", seq);
            Assert.Equal(ClipboardWriteStatus.Written, status);
            Assert.Equal("OCR_RESULT", ClipboardService.GetText());
        });
    }

    [Fact]
    public void TrySetTextIfUnchanged_WhenUserCopiedDuringRecognition_KeepsNewContent()
    {
        RunStaWithClipboard(() =>
        {
            // 识别开始时：剪贴板为 BASE，记录序号
            Assert.True(ClipboardService.TrySetText("BASE"));
            uint seqAtStart = ClipboardService.GetSequenceNumber();

            // 识别期间用户复制了 C
            Assert.True(ClipboardService.TrySetText("USER_COPY_C"));

            // 自动复制前检查：序号已变 => 不覆盖，保留 C
            var status = ClipboardService.TrySetTextIfUnchanged("OCR_RESULT", seqAtStart);
            Assert.Equal(ClipboardWriteStatus.Changed, status);
            Assert.Equal("USER_COPY_C", ClipboardService.GetText());
        });
    }

    [Fact]
    public void TrySetText_WhenClipboardPersistentlyBusy_ReturnsFalse_KeepsContent()
    {
        var fake = new FakeClipboardBackend { Sequence = 10, Text = "KEEP_ME", Busy = true };
        ClipboardService.Backend = fake;
        try
        {
            bool ok = ClipboardService.TrySetText("SHOULD_FAIL");
            Assert.False(ok);
            Assert.Equal(6, fake.SetAttempts);
            Assert.Equal("KEEP_ME", fake.Text);
            Assert.Equal("KEEP_ME", ClipboardService.GetText());
        }
        finally
        {
            ClipboardService.ResetBackendForTests();
        }
    }

    [Fact]
    public void TrySetTextIfUnchanged_WhenClipboardPersistentlyBusy_ReturnsFailed_KeepsContent()
    {
        var fake = new FakeClipboardBackend { Sequence = 7, Text = "KEEP_ME", Busy = true };
        ClipboardService.Backend = fake;
        try
        {
            var status = ClipboardService.TrySetTextIfUnchanged("OCR_RESULT", 7);
            Assert.Equal(ClipboardWriteStatus.Failed, status);
            Assert.Equal("KEEP_ME", fake.Text);
            Assert.True(fake.SetAttempts >= 1);
        }
        finally
        {
            ClipboardService.ResetBackendForTests();
        }
    }

    [Fact]
    public void TrySetTextIfUnchanged_WhenBusyThenUserCopies_ReturnsChanged()
    {
        // 写入重试全部失败期间若剪贴板被其它操作更新，也归为 Changed
        var fake = new FakeClipboardBackend { Sequence = 1, Text = "OLD", Busy = true };
        ClipboardService.Backend = fake;
        try
        {
            var task = Task.Run(() =>
            {
                Thread.Sleep(80);
                // 其它程序写入新内容（模拟用户复制），剪贴板保持占用
                fake.Sequence = 2;
                fake.Text = "USER_NEW";
            });

            var status = ClipboardService.TrySetTextIfUnchanged("OCR_RESULT", 1);
            task.Wait(2000);

            Assert.Equal(ClipboardWriteStatus.Changed, status);
            Assert.Equal("USER_NEW", fake.Text);
        }
        finally
        {
            ClipboardService.ResetBackendForTests();
        }
    }

    [Fact]
    public void GetImagePng_WhenClipboardHasOnlyText_ReturnsNull()
    {
        RunStaWithClipboard(() =>
        {
            Assert.True(ClipboardService.TrySetText("only text"));
            Assert.Null(ClipboardService.GetImagePng());
        });
    }
}