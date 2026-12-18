using System.IO;
using OCRPlus.Providers;
using OCRPlus.Services;

namespace OCRPlus.Tests;

/// <summary>S1：诊断日志默认关闭、仅记录元数据、任何流程都不写入正文。</summary>
public class DiagLogTests : IDisposable
{
    private readonly TempDirectory _dir = new();
    private readonly bool _oldEnabled;
    private readonly string _oldPath;

    public DiagLogTests()
    {
        _oldEnabled = DiagLog.Enabled;
        _oldPath = DiagLog.LogFilePath;
    }

    public void Dispose()
    {
        DiagLog.Enabled = _oldEnabled;
        DiagLog.LogFilePath = _oldPath;
        _dir.Dispose();
    }

    [Fact]
    public void Default_IsDisabled_UnlessEnvironmentEnablesIt()
    {
        if (Environment.GetEnvironmentVariable("OCRPLUS_DIAG") == "1") return;
        Assert.False(_oldEnabled);
    }

    [Fact]
    public void Disabled_DoesNotWriteFile()
    {
        DiagLog.Enabled = false;
        DiagLog.LogFilePath = _dir.File("diag.log");
        DiagLog.Log("ocr", 10, 5, "p", "ok");
        Assert.False(File.Exists(_dir.File("diag.log")));
    }

    [Fact]
    public void Enabled_WritesOnlyMetadata()
    {
        DiagLog.Enabled = true;
        DiagLog.LogFilePath = _dir.File("diag.log");
        DiagLog.Log("ocr", 123, 45, "百度智能云", "17");

        var text = File.ReadAllText(_dir.File("diag.log"));
        Assert.Contains("op=ocr", text);
        Assert.Contains("durationMs=123", text);
        Assert.Contains("length=45", text);
        Assert.Contains("provider=百度智能云", text);
        Assert.Contains("errorCode=17", text);
    }

    [Fact]
    public async Task AllFlows_NeverLogClipboardOrTextContentOrRawExceptions()
    {
        DiagLog.Enabled = true;
        DiagLog.LogFilePath = _dir.File("diag.log");

        const string ocrMarker = "OCR_SECRET_MARKER_9F3A";
        const string errMarker = "RAW_ERROR_MARKER_7C2B";
        const string transMarker = "TRANS_SECRET_MARKER_5D1E";
        const string selMarker = "SEL_SECRET_MARKER_3A8B";

        // OCR 成功 / 服务商错误 / 未处理异常 / 取消 / 超时
        using (var ocr = new OcrService())
        {
            var okProvider = new FakeOcrProvider { Handler = (_, _) => Task.FromResult(ocrMarker) };
            var ok = await ocr.Start(new byte[] { 1 }, okProvider).Task;
            Assert.Equal(OcrOutcome.Success, ok.Outcome);
            Assert.Equal(ocrMarker, ok.Text);

            var errProvider = new FakeOcrProvider
            {
                Handler = (_, _) => throw new ProviderException("17", $"MESSAGE_{errMarker}"),
            };
            var err = await ocr.Start(new byte[] { 1 }, errProvider).Task;
            Assert.Equal(OcrOutcome.Error, err.Outcome);
            Assert.Contains(errMarker, err.ErrorMessage); // UI 可显示，但日志不得记录

            var rawErrProvider = new FakeOcrProvider
            {
                Handler = (_, _) => throw new InvalidOperationException(errMarker),
            };
            var raw = await ocr.Start(new byte[] { 1 }, rawErrProvider).Task;
            Assert.Equal(OcrOutcome.Error, raw.Outcome);

            var cancelGate = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var cancelProvider = new FakeOcrProvider { Handler = (_, _) => cancelGate.Task };
            var pending = ocr.Start(new byte[] { 1 }, cancelProvider);
            await Task.Delay(30);
            ocr.CancelCurrent();
            var cancelled = await pending.Task;
            Assert.Equal(OcrOutcome.Cancelled, cancelled.Outcome);

            var timeoutProvider = new FakeOcrProvider { Handler = (_, _) => new TaskCompletionSource<string>().Task };
            var timedOut = await ocr.Start(new byte[] { 1 }, timeoutProvider, TimeSpan.FromMilliseconds(80)).Task;
            Assert.Equal(OcrOutcome.Timeout, timedOut.Outcome);
        }

        // 翻译成功 / 失败 / 取消
        using (var trans = new TranslationService())
        {
            var okProvider = new FakeTranslateProvider { Handler = (_, _, _, _) => Task.FromResult(transMarker) };
            var ok = await trans.Start(transMarker, "en", "zh", okProvider).Task;
            Assert.Equal(TranslationOutcome.Success, ok.Outcome);
            Assert.Equal(transMarker, ok.Text);

            var errProvider = new FakeTranslateProvider
            {
                Handler = (_, _, _, _) => throw new ProviderException("54001", $"TR_{errMarker}"),
            };
            var err = await trans.Start(selMarker, "en", "zh", errProvider).Task;
            Assert.Equal(TranslationOutcome.Error, err.Outcome);
            Assert.Contains(errMarker, err.ErrorMessage);

            var gate = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var cancelProvider = new FakeTranslateProvider { Handler = (_, _, _, _) => gate.Task };
            var pending = trans.Start(selMarker, "en", "zh", cancelProvider);
            trans.CancelCurrent();
            var cancelled = await pending.Task;
            Assert.Equal(TranslationOutcome.Cancelled, cancelled.Outcome);
        }

        // 划词捕获：成功 / 未复制 / 空文本 / 取消
        uint seq = 0;
        string? clip = null;
        var captured = await TranslationService.CaptureSelectionAsync(
            () => seq,
            () => { seq++; clip = selMarker; },
            () => clip,
            CancellationToken.None,
            timeoutMs: 80, pollIntervalMs: 10);
        Assert.True(captured.Succeeded);

        var noCopy = await TranslationService.CaptureSelectionAsync(
            () => seq, () => { }, () => clip, CancellationToken.None,
            timeoutMs: 60, pollIntervalMs: 10);
        Assert.False(noCopy.Succeeded);

        var emptySeq = 100;
        var empty = await TranslationService.CaptureSelectionAsync(
            () => (uint)emptySeq, () => emptySeq++, () => "",
            CancellationToken.None, timeoutMs: 60, pollIntervalMs: 10, textRetries: 2);
        Assert.False(empty.Succeeded);

        using var cts = new CancellationTokenSource();
        var cancelCapture = TranslationService.CaptureSelectionAsync(
            () => (uint)emptySeq, () => { }, () => clip, cts.Token,
            timeoutMs: 1000, pollIntervalMs: 20, textRetries: 2);
        cts.CancelAfter(40);
        var cancelledCapture = await cancelCapture;
        Assert.False(cancelledCapture.Succeeded);
        Assert.Equal("cancelled", cancelledCapture.Status);

        // 检查日志：有元数据，无任何正文/原始异常信息
        var log = File.ReadAllText(_dir.File("diag.log"));
        Assert.Contains("op=ocr", log);
        Assert.Contains("op=translate", log);
        Assert.Contains("op=selection", log);
        Assert.Contains("errorCode=ok", log);
        Assert.Contains("errorCode=17", log);
        Assert.Contains("errorCode=54001", log);
        Assert.Contains("errorCode=timeout", log);
        Assert.Contains("errorCode=cancelled", log);

        Assert.DoesNotContain(ocrMarker, log);
        Assert.DoesNotContain(errMarker, log);
        Assert.DoesNotContain(transMarker, log);
        Assert.DoesNotContain(selMarker, log);
        Assert.DoesNotContain("MESSAGE_RAW_ERROR_MARKER", log);
        Assert.DoesNotContain("TR_RAW_ERROR_MARKER", log);
    }
}