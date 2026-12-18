using System.Diagnostics;
using OCRPlus.Providers;

namespace OCRPlus.Services;

public enum OcrOutcome
{
    Success,
    Empty,
    Cancelled,
    Timeout,
    Error,
}

public sealed class OcrResult
{
    public OcrOutcome Outcome { get; init; }
    public string Text { get; init; } = "";
    public string ProviderName { get; init; } = "";
    public long DurationMs { get; init; }
    public string? ErrorMessage { get; init; }
    public string? ErrorCode { get; init; }
}

public sealed class OcrRequest
{
    public long Id { get; }
    public Task<OcrResult> Task { get; internal set; } = null!;

    internal OcrRequest(long id) => Id = id;
}

/// <summary>
/// OCR 请求调度：统一管理请求序号、取消、超时与耗时统计。
/// 仅最新请求可产生有效结果；旧请求（含服务商忽略取消后的迟到结果）一律归为 Cancelled。
/// </summary>
public sealed class OcrService : IDisposable
{
    private readonly object _gate = new();
    private long _latestId;
    private CancellationTokenSource? _latestCts;
    private bool _disposed;

    /// <summary>单次识别默认超时。</summary>
    public TimeSpan DefaultTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>开始一次识别：递增请求序号并取消上一个请求。返回的 Id 用于 IsCurrent 校验。</summary>
    public OcrRequest Start(byte[] imagePng, IOcrProvider provider, TimeSpan? timeout = null)
    {
        var cts = new CancellationTokenSource();
        OcrRequest request;
        CancellationTokenSource? previous;
        lock (_gate)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(OcrService));
            previous = _latestCts;
            _latestId++;
            _latestCts = cts;
            request = new OcrRequest(_latestId);
        }
        previous?.Cancel();
        request.Task = RunAsync(request.Id, imagePng, provider, cts, timeout ?? DefaultTimeout);
        return request;
    }

    /// <summary>该请求是否仍是最新请求（未被新请求替代）。</summary>
    public bool IsCurrent(long requestId)
    {
        lock (_gate) return requestId == _latestId;
    }

    public void CancelCurrent()
    {
        CancellationTokenSource? cts;
        lock (_gate) cts = _latestCts;
        cts?.Cancel();
    }

    private async Task<OcrResult> RunAsync(long id, byte[] imagePng, IOcrProvider provider,
        CancellationTokenSource requestCts, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        string providerName = "";
        try { providerName = provider.Name; } catch { /* 名称获取失败不影响流程 */ }

        using var timeoutCts = new CancellationTokenSource();
        if (timeout > TimeSpan.Zero && timeout != Timeout.InfiniteTimeSpan)
            timeoutCts.CancelAfter(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(requestCts.Token, timeoutCts.Token);

        try
        {
            // 取消信号传入服务商调用
            Task<string> callTask = provider.RecognizeAsync(imagePng, linked.Token);
            _ = callTask.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);

            // WaitAsync：即使服务商忽略取消/超时令牌，也能立即返回；其迟到结果被丢弃
            string text = await callTask.WaitAsync(linked.Token).ConfigureAwait(false);
            sw.Stop();

            if (!IsCurrent(id) || requestCts.IsCancellationRequested)
                return MakeResult(OcrOutcome.Cancelled, null, providerName, sw.ElapsedMilliseconds, "cancelled");
            if (timeoutCts.IsCancellationRequested)
                return MakeResult(OcrOutcome.Timeout, null, providerName, sw.ElapsedMilliseconds, "timeout");
            if (string.IsNullOrWhiteSpace(text))
                return MakeResult(OcrOutcome.Empty, null, providerName, sw.ElapsedMilliseconds, "empty");
            return MakeResult(OcrOutcome.Success, text, providerName, sw.ElapsedMilliseconds, "ok");
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            bool timedOut = timeoutCts.IsCancellationRequested && !requestCts.IsCancellationRequested;
            return timedOut
                ? MakeResult(OcrOutcome.Timeout, null, providerName, sw.ElapsedMilliseconds, "timeout")
                : MakeResult(OcrOutcome.Cancelled, null, providerName, sw.ElapsedMilliseconds, "cancelled");
        }
        catch (TimeoutException)
        {
            sw.Stop();
            return MakeResult(OcrOutcome.Timeout, null, providerName, sw.ElapsedMilliseconds, "timeout");
        }
        catch (Exception ex)
        {
            sw.Stop();
            // 已取消/已被新请求替代：迟到错误不报错
            if (!IsCurrent(id) || requestCts.IsCancellationRequested)
                return MakeResult(OcrOutcome.Cancelled, null, providerName, sw.ElapsedMilliseconds, "cancelled");
            if (timeoutCts.IsCancellationRequested)
                return MakeResult(OcrOutcome.Timeout, null, providerName, sw.ElapsedMilliseconds, "timeout");

            string code = ex is ProviderException pe ? pe.ErrorCode : ex.GetType().Name;
            return MakeResult(OcrOutcome.Error, null, providerName, sw.ElapsedMilliseconds, code, ex.Message);
        }
    }

    private static OcrResult MakeResult(OcrOutcome outcome, string? text, string providerName,
        long durationMs, string errorCode, string? errorMessage = null)
    {
        var result = new OcrResult
        {
            Outcome = outcome,
            Text = text ?? "",
            ProviderName = providerName,
            DurationMs = durationMs,
            ErrorMessage = errorMessage,
            ErrorCode = outcome == OcrOutcome.Error ? errorCode : null,
        };
        // 仅记录元数据（类型/耗时/长度/服务商/错误码），不记录正文
        DiagLog.Log("ocr", durationMs, result.Text.Length, providerName, errorCode);
        return result;
    }

    public void Dispose()
    {
        CancellationTokenSource? cts;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            cts = _latestCts;
        }
        cts?.Cancel();
    }
}