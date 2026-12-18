using System.Diagnostics;
using OCRPlus.Providers;
using OCRPlus.Services;

namespace OCRPlus.Tests;

/// <summary>S3：OCR 请求序号、取消、超时、乱序与错误分类（模拟 Provider）。</summary>
public class OcrServiceTests
{
    [Fact]
    public async Task Success_ReturnsTextProviderAndDuration()
    {
        using var service = new OcrService();
        var provider = new FakeOcrProvider
        {
            Name = "mock-ocr",
            Handler = async (_, _) => { await Task.Delay(25); return "recognized"; },
        };
        var result = await service.Start(new byte[] { 1 }, provider).Task;

        Assert.Equal(OcrOutcome.Success, result.Outcome);
        Assert.Equal("recognized", result.Text);
        Assert.Equal("mock-ocr", result.ProviderName);
        Assert.True(result.DurationMs >= 15);
        Assert.Null(result.ErrorCode);
    }

    [Fact]
    public async Task WhitespaceResult_IsEmpty()
    {
        using var service = new OcrService();
        var provider = new FakeOcrProvider { Handler = (_, _) => Task.FromResult("  \n\t ") };
        var result = await service.Start(new byte[] { 1 }, provider).Task;

        Assert.Equal(OcrOutcome.Empty, result.Outcome);
        Assert.Equal("", result.Text);
    }

    [Fact]
    public async Task ProviderException_MapsToErrorWithCode()
    {
        using var service = new OcrService();
        var provider = new FakeOcrProvider
        {
            Handler = (_, _) => throw new ProviderException("17", "百度OCR错误 17：limit"),
        };
        var result = await service.Start(new byte[] { 1 }, provider).Task;

        Assert.Equal(OcrOutcome.Error, result.Outcome);
        Assert.Equal("17", result.ErrorCode);
        Assert.Equal("百度OCR错误 17：limit", result.ErrorMessage);
    }

    [Fact]
    public async Task GenericException_MapsToErrorWithTypeNameAsCode()
    {
        using var service = new OcrService();
        var provider = new FakeOcrProvider
        {
            Handler = (_, _) => throw new InvalidOperationException("boom"),
        };
        var result = await service.Start(new byte[] { 1 }, provider).Task;

        Assert.Equal(OcrOutcome.Error, result.Outcome);
        Assert.Equal(nameof(InvalidOperationException), result.ErrorCode);
        Assert.Equal("boom", result.ErrorMessage);
    }

    [Fact]
    public async Task NewerRequest_CancelsOlder_SlowOldDoesNotOverwriteFastNew()
    {
        using var service = new OcrService();
        var gateA = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        int call = 0;
        var provider = new FakeOcrProvider
        {
            Handler = (_, ct) =>
            {
                if (Interlocked.Increment(ref call) == 1)
                    return gateA.Task.WaitAsync(ct);
                return Task.FromResult("B");
            },
        };

        var reqA = service.Start(new byte[] { 1 }, provider);
        var reqB = service.Start(new byte[] { 2 }, provider);

        var resB = await reqB.Task;
        Assert.Equal(OcrOutcome.Success, resB.Outcome);
        Assert.Equal("B", resB.Text);
        Assert.True(service.IsCurrent(reqB.Id));
        Assert.False(service.IsCurrent(reqA.Id));

        gateA.TrySetResult("A");
        var resA = await reqA.Task;
        Assert.Equal(OcrOutcome.Cancelled, resA.Outcome);
        Assert.Equal("", resA.Text);
        Assert.Equal("B", resB.Text);
    }

    [Fact]
    public async Task LateError_FromSupersededRequest_IsIgnoredAsCancelled()
    {
        using var service = new OcrService();
        var gateA = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        int call = 0;
        var provider = new FakeOcrProvider
        {
            Handler = (_, ct) =>
            {
                if (Interlocked.Increment(ref call) == 1)
                    return gateA.Task; // 忽略取消令牌，迟到抛错
                return Task.FromResult("B-ok");
            },
        };

        var reqA = service.Start(new byte[] { 1 }, provider);
        var reqB = service.Start(new byte[] { 2 }, provider);
        var resB = await reqB.Task;
        Assert.Equal(OcrOutcome.Success, resB.Outcome);

        gateA.TrySetException(new InvalidOperationException("late failure"));
        var resA = await reqA.Task;
        Assert.Equal(OcrOutcome.Cancelled, resA.Outcome);
        Assert.Null(resA.ErrorMessage);
        Assert.Null(resA.ErrorCode);
    }

    [Fact]
    public async Task ProviderIgnoringCancellation_LateSuccessStillBlocked()
    {
        using var service = new OcrService();
        var gateA = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        int call = 0;
        var tokens = new List<CancellationToken>();
        var provider = new FakeOcrProvider
        {
            Handler = (_, ct) =>
            {
                lock (tokens) tokens.Add(ct);
                if (Interlocked.Increment(ref call) == 1)
                    return gateA.Task; // 完全忽略 ct
                return Task.FromResult("B");
            },
        };

        var reqA = service.Start(new byte[] { 1 }, provider);
        var reqB = service.Start(new byte[] { 2 }, provider);
        var resB = await reqB.Task;
        Assert.Equal(OcrOutcome.Success, resB.Outcome);

        // A 的取消信号已传给服务商
        Assert.True(tokens[0].IsCancellationRequested);

        // 即使服务商迟到返回成功，也必须被拦截
        gateA.TrySetResult("A-late");
        var resA = await reqA.Task;
        Assert.Equal(OcrOutcome.Cancelled, resA.Outcome);
        Assert.Equal("", resA.Text);
    }

    [Fact]
    public async Task CancelCurrent_ReturnsCancelled_AndSignalsProvider()
    {
        using var service = new OcrService();
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new FakeOcrProvider
        {
            Handler = async (_, ct) =>
            {
                started.TrySetResult(true);
                await Task.Delay(Timeout.Infinite, ct);
                return "never";
            },
        };

        var req = service.Start(new byte[] { 1 }, provider);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        service.CancelCurrent();
        var res = await req.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(OcrOutcome.Cancelled, res.Outcome);
        Assert.True(provider.Tokens.Count > 0 && provider.Tokens[0].IsCancellationRequested);
    }

    [Fact]
    public async Task Timeout_ReturnsTimeoutPromptly_EvenWhenProviderIgnoresCancellation()
    {
        using var service = new OcrService();
        var never = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new FakeOcrProvider { Handler = (_, _) => never.Task };

        var sw = Stopwatch.StartNew();
        var result = await service.Start(new byte[] { 1 }, provider, TimeSpan.FromMilliseconds(100)).Task;
        sw.Stop();

        Assert.Equal(OcrOutcome.Timeout, result.Outcome);
        Assert.True(sw.ElapsedMilliseconds < 2000, $"timeout took {sw.ElapsedMilliseconds}ms");
        Assert.True(provider.Tokens.Count > 0 && provider.Tokens[0].IsCancellationRequested);
    }

    [Fact]
    public async Task ProviderHonoringCancellation_TimeoutMapsToTimeout()
    {
        using var service = new OcrService();
        var provider = new FakeOcrProvider
        {
            Handler = async (_, ct) =>
            {
                await Task.Delay(Timeout.Infinite, ct);
                return "never";
            },
        };
        var result = await service.Start(new byte[] { 1 }, provider, TimeSpan.FromMilliseconds(60)).Task;
        Assert.Equal(OcrOutcome.Timeout, result.Outcome);
    }
}