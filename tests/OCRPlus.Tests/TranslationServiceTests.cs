using OCRPlus.Providers;
using OCRPlus.Services;

namespace OCRPlus.Tests;

/// <summary>S4：翻译请求取消/乱序/错误与划词异步捕获（模拟 Provider，无云端请求）。</summary>
public class TranslationServiceTests
{
    [Fact]
    public async Task Success_ReturnsTranslationAndMetadata()
    {
        using var service = new TranslationService();
        var provider = new FakeTranslateProvider
        {
            Name = "mock-translate",
            Handler = (text, from, to, _) => Task.FromResult($"{to}:{text}"),
        };
        var result = await service.Start("hello", "en", "zh", provider).Task;

        Assert.Equal(TranslationOutcome.Success, result.Outcome);
        Assert.Equal("zh:hello", result.Text);
        Assert.Equal("mock-translate", result.ProviderName);
        Assert.True(result.DurationMs >= 0);
        Assert.Single(provider.Calls);
        Assert.Equal(("hello", "en", "zh"), provider.Calls[0]);
    }

    [Fact]
    public async Task ProviderException_MapsToErrorWithCode()
    {
        using var service = new TranslationService();
        var provider = new FakeTranslateProvider
        {
            Handler = (_, _, _, _) => throw new ProviderException("54001", "认证失败"),
        };
        var result = await service.Start("hello", "en", "zh", provider).Task;

        Assert.Equal(TranslationOutcome.Error, result.Outcome);
        Assert.Equal("54001", result.ErrorCode);
        Assert.Equal("认证失败", result.ErrorMessage);
        Assert.Equal("", result.Text);
    }

    [Fact]
    public async Task GenericException_MapsToErrorWithTypeName()
    {
        using var service = new TranslationService();
        var provider = new FakeTranslateProvider
        {
            Handler = (_, _, _, _) => throw new InvalidOperationException("boom"),
        };
        var result = await service.Start("hello", "en", "zh", provider).Task;

        Assert.Equal(TranslationOutcome.Error, result.Outcome);
        Assert.Equal(nameof(InvalidOperationException), result.ErrorCode);
        Assert.Equal("boom", result.ErrorMessage);
    }

    [Fact]
    public async Task NewRequest_SupersedesOld_LateOldResultIgnored()
    {
        using var service = new TranslationService();
        var gateOld = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        int call = 0;
        var provider = new FakeTranslateProvider
        {
            Handler = (_, _, _, ct) =>
            {
                if (Interlocked.Increment(ref call) == 1)
                    return gateOld.Task; // 忽略取消令牌
                return Task.FromResult("NEW");
            },
        };

        var reqOld = service.Start("old", "en", "zh", provider);
        var reqNew = service.Start("new", "en", "zh", provider);

        var resNew = await reqNew.Task;
        Assert.Equal(TranslationOutcome.Success, resNew.Outcome);
        Assert.Equal("NEW", resNew.Text);
        Assert.True(service.IsCurrent(reqNew.Id));
        Assert.False(service.IsCurrent(reqOld.Id));

        // 旧请求的取消信号已传入服务商
        Assert.True(provider.Tokens[0].IsCancellationRequested);

        gateOld.TrySetResult("OLD");
        var resOld = await reqOld.Task;
        Assert.Equal(TranslationOutcome.Cancelled, resOld.Outcome);
        Assert.Equal("", resOld.Text);
    }

    [Fact]
    public async Task LateError_FromSupersededRequest_IsIgnoredAsCancelled()
    {
        using var service = new TranslationService();
        var gateOld = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        int call = 0;
        var provider = new FakeTranslateProvider
        {
            Handler = (_, _, _, _) =>
            {
                if (Interlocked.Increment(ref call) == 1)
                    return gateOld.Task;
                return Task.FromResult("NEW");
            },
        };

        var reqOld = service.Start("old", "en", "zh", provider);
        var reqNew = service.Start("new", "en", "zh", provider);
        Assert.Equal(TranslationOutcome.Success, (await reqNew.Task).Outcome);

        gateOld.TrySetException(new ProviderException("54001", "late error"));
        var resOld = await reqOld.Task;
        Assert.Equal(TranslationOutcome.Cancelled, resOld.Outcome);
        Assert.Null(resOld.ErrorMessage);
    }

    [Fact]
    public async Task CancelCurrent_ReturnsCancelledAndSignalsProvider()
    {
        using var service = new TranslationService();
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new FakeTranslateProvider
        {
            Handler = async (_, _, _, ct) =>
            {
                started.TrySetResult(true);
                await Task.Delay(Timeout.Infinite, ct);
                return "never";
            },
        };

        var req = service.Start("hello", "en", "zh", provider);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        service.CancelCurrent();
        var res = await req.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(TranslationOutcome.Cancelled, res.Outcome);
        Assert.True(provider.Tokens.Count > 0 && provider.Tokens[0].IsCancellationRequested);
    }

    [Fact]
    public async Task CaptureSelection_Success_ReturnsText()
    {
        const string marker = "SELECTED_TEXT_123";
        uint seq = 0;
        string? clip = null;
        var result = await TranslationService.CaptureSelectionAsync(
            () => seq,
            () => { seq++; clip = marker; },
            () => clip,
            CancellationToken.None,
            timeoutMs: 200, pollIntervalMs: 10);

        Assert.True(result.Succeeded);
        Assert.Equal(marker, result.Text);
        Assert.Equal("ok", result.Status);
    }

    [Fact]
    public async Task CaptureSelection_NoCopyTimeout_ReturnsNoCopyWithoutText()
    {
        const string stale = "STALE_CLIPBOARD";
        uint seq = 5;
        var result = await TranslationService.CaptureSelectionAsync(
            () => seq,
            () => { /* 目标程序未复制，序号不变 */ },
            () => stale,
            CancellationToken.None,
            timeoutMs: 80, pollIntervalMs: 10);

        Assert.False(result.Succeeded);
        Assert.Null(result.Text);
        Assert.Equal("no_copy", result.Status);
    }

    [Fact]
    public async Task CaptureSelection_EmptyText_ReturnsEmptyWithoutText()
    {
        uint seq = 0;
        var result = await TranslationService.CaptureSelectionAsync(
            () => seq,
            () => seq++, // 序列变化但读到空文本
            () => "",
            CancellationToken.None,
            timeoutMs: 60, pollIntervalMs: 10, textRetries: 2);

        Assert.False(result.Succeeded);
        Assert.Null(result.Text);
        Assert.Equal("empty", result.Status);
    }

    [Fact]
    public async Task CaptureSelection_TextAppearsAfterRetries_ReturnsText()
    {
        uint seq = 0;
        int reads = 0;
        var result = await TranslationService.CaptureSelectionAsync(
            () => seq,
            () => seq++,
            () => Interlocked.Increment(ref reads) >= 2 ? "DELAYED_TEXT" : "",
            CancellationToken.None,
            timeoutMs: 100, pollIntervalMs: 10, textRetries: 5);

        Assert.True(result.Succeeded);
        Assert.Equal("DELAYED_TEXT", result.Text);
        Assert.Equal("ok", result.Status);
    }

    [Fact]
    public async Task CaptureSelection_Cancelled_ReturnsCancelledWithoutText()
    {
        uint seq = 0;
        using var cts = new CancellationTokenSource();
        var task = TranslationService.CaptureSelectionAsync(
            () => seq,
            () => { },
            () => "SHOULD_NOT_RETURN",
            cts.Token,
            timeoutMs: 5000, pollIntervalMs: 20, textRetries: 5);
        cts.CancelAfter(40);
        var result = await task;

        Assert.False(result.Succeeded);
        Assert.Null(result.Text);
        Assert.Equal("cancelled", result.Status);
    }
}