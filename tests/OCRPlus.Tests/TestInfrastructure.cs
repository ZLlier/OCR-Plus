using System.IO;
using System.Net.Http;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using OCRPlus.Providers;
using OCRPlus.Services;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace OCRPlus.Tests;

internal static class TestUtil
{
    public static string NewKey() => Guid.NewGuid().ToString("N");

    public static void RunSta(Action action)
    {
        Exception? captured = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { captured = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (captured != null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(captured).Throw();
    }

    public static void EnsureApp()
    {
        if (System.Windows.Application.Current == null)
        {
            var app = new OCRPlus.App();
            app.InitializeComponent();
        }
    }

    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}

internal sealed class TempDirectory : IDisposable
{
    public string Path { get; }

    public TempDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ocrplus_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try { Directory.Delete(Path, true); } catch { }
    }
}

internal sealed class FakeHttpHandler : HttpMessageHandler
{
    public Func<HttpRequestMessage, string, CancellationToken, Task<HttpResponseMessage>> Responder { get; set; }
    public List<string> Urls { get; } = new();

    public FakeHttpHandler(Func<HttpRequestMessage, string, CancellationToken, Task<HttpResponseMessage>> responder)
        => Responder = responder;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string url = request.RequestUri?.ToString() ?? "";
        lock (Urls) Urls.Add(url);
        return await Responder(request, url, cancellationToken);
    }
}

internal sealed class FakeOcrProvider : IOcrProvider
{
    public string Name { get; set; } = "fake-ocr";
    public string ProfileId { get; set; } = OcrProfileCatalog.BaiduGeneralBasic;
    public Func<byte[], CancellationToken, Task<string>> Handler { get; set; } = (_, _) => Task.FromResult("");
    public Func<CancellationToken, Task<string>> ValidateHandler { get; set; } = _ => Task.FromResult("凭据有效");
    public Func<byte[], CancellationToken, Task<string>> TestHandler { get; set; } = (_, _) => Task.FromResult("接口测试通过");
    public int Calls;
    public int ValidateCalls;
    public int TestCalls;
    public List<CancellationToken> Tokens { get; } = new();

    public Task<string> RecognizeAsync(byte[] imagePng, CancellationToken ct)
    {
        Interlocked.Increment(ref Calls);
        lock (Tokens) Tokens.Add(ct);
        return Handler(imagePng, ct);
    }

    public Task<string> ValidateCredentialsAsync(CancellationToken ct)
    {
        Interlocked.Increment(ref ValidateCalls);
        return ValidateHandler(ct);
    }

    public Task<string> TestProfileAsync(byte[] sampleImagePng, CancellationToken ct)
    {
        Interlocked.Increment(ref TestCalls);
        return TestHandler(sampleImagePng, ct);
    }
}

internal sealed class FakeTranslateProvider : ITranslateProvider
{
    public string Name { get; set; } = "fake-translate";
    public Func<string, string, string, CancellationToken, Task<string>> Handler { get; set; } =
        (_, _, _, _) => Task.FromResult("");
    public List<(string Text, string From, string To)> Calls { get; } = new();
    public List<CancellationToken> Tokens { get; } = new();

    public Task<string> TranslateAsync(string text, string from, string to, CancellationToken ct)
    {
        lock (Calls) Calls.Add((text, from, to));
        lock (Tokens) Tokens.Add(ct);
        return Handler(text, from, to, ct);
    }

    public Task<string> TestAsync(CancellationToken ct) => Task.FromResult("ok");
}

internal sealed class TestClipboardBackend : IClipboardBackend
{
    public uint Sequence;
    public string? Text;
    public byte[]? ImagePng { get; set; }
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

    public byte[]? GetImagePng() => ImagePng;
}