using System.Diagnostics;
using OCRPlus.Providers;

namespace OCRPlus.Services;

public enum TranslationOutcome
{
    Success,
    Cancelled,
    Error,
}

public sealed class TranslationResult
{
    public TranslationOutcome Outcome { get; init; }
    public string Text { get; init; } = "";
    public string ProviderName { get; init; } = "";
    public long DurationMs { get; init; }
    public string? ErrorMessage { get; init; }
    public string? ErrorCode { get; init; }
}

public sealed class TranslationRequest
{
    public long Id { get; }
    public Task<TranslationResult> Task { get; internal set; } = null!;

    internal TranslationRequest(long id) => Id = id;
}

public sealed class SelectionCaptureResult
{
    public string? Text { get; init; }
    /// <summary>ok / no_copy / empty / cancelled</summary>
    public string Status { get; init; } = "";
    public long DurationMs { get; init; }
    public bool Succeeded => !string.IsNullOrEmpty(Text);
}

/// <summary>
/// 翻译请求调度与划词捕获：
/// - Start：统一取消旧请求、请求序号校验、耗时统计与错误分类（划词、结果窗、截图翻译复用）
/// - CaptureSelectionAsync：可取消的异步等待（无 UI 线程同步 Sleep），只通过委托访问剪贴板
/// 诊断日志仅记录类型/耗时/长度/错误码，不记录原文或译文。
/// </summary>
public sealed class TranslationService : IDisposable
{
    private readonly object _gate = new();
    private long _latestId;
    private CancellationTokenSource? _latestCts;
    private bool _disposed;

    /// <summary>开始一次翻译：递增请求序号并取消上一个请求。仅最新请求的结果有效。</summary>
    public TranslationRequest Start(string text, string fromCode, string toCode, ITranslateProvider provider)
    {
        var cts = new CancellationTokenSource();
        TranslationRequest request;
        CancellationTokenSource? previous;
        lock (_gate)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(TranslationService));
            previous = _latestCts;
            _latestId++;
            _latestCts = cts;
            request = new TranslationRequest(_latestId);
        }
        previous?.Cancel();
        request.Task = RunAsync(request.Id, text, fromCode, toCode, provider, cts.Token);
        return request;
    }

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

    private async Task<TranslationResult> RunAsync(long id, string text, string fromCode, string toCode,
        ITranslateProvider provider, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        string providerName = "";
        try { providerName = provider.Name; } catch { /* 名称获取失败不影响流程 */ }

        try
        {
            Task<string> task = provider.TranslateAsync(text, fromCode, toCode, ct);
            _ = task.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            // WaitAsync：服务商忽略取消令牌时，新请求/取消也能立即替换旧请求
            string result = await task.WaitAsync(ct).ConfigureAwait(false);
            sw.Stop();
            if (!IsCurrent(id) || ct.IsCancellationRequested)
                return MakeResult(TranslationOutcome.Cancelled, null, providerName, sw.ElapsedMilliseconds, text.Length, "cancelled");
            return MakeResult(TranslationOutcome.Success, result, providerName, sw.ElapsedMilliseconds, text.Length, "ok");
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            return MakeResult(TranslationOutcome.Cancelled, null, providerName, sw.ElapsedMilliseconds, text.Length, "cancelled");
        }
        catch (Exception ex)
        {
            sw.Stop();
            if (!IsCurrent(id) || ct.IsCancellationRequested)
                return MakeResult(TranslationOutcome.Cancelled, null, providerName, sw.ElapsedMilliseconds, text.Length, "cancelled");
            string code = ex is ProviderException pe ? pe.ErrorCode : ex.GetType().Name;
            return MakeResult(TranslationOutcome.Error, null, providerName, sw.ElapsedMilliseconds, text.Length, code, ex.Message);
        }
    }

    private static TranslationResult MakeResult(TranslationOutcome outcome, string? text, string providerName,
        long durationMs, int sourceLength, string errorCode, string? errorMessage = null)
    {
        var result = new TranslationResult
        {
            Outcome = outcome,
            Text = text ?? "",
            ProviderName = providerName,
            DurationMs = durationMs,
            ErrorMessage = errorMessage,
            ErrorCode = outcome == TranslationOutcome.Error ? errorCode : null,
        };
        // 仅记录元数据（类型/耗时/长度/服务商/错误码），不记录原文或译文
        DiagLog.Log("translate", durationMs, sourceLength, providerName, errorCode);
        return result;
    }

    /// <summary>
    /// 捕获当前选中的文本（划词）：触发复制后异步等待剪贴板序号变化，再读取文本。
    /// - 必须由调用方在 STA/UI 线程调用；委托内部的剪贴板访问因此留在 STA 线程；
    /// - 等待过程为可取消的异步等待（不阻塞 UI 线程）；
    /// - 复制超时（序号未变）、文本为空或请求被取消时返回 Succeeded=false，调用方不得发送翻译请求；
    /// - 日志只记录耗时/长度/状态，不记录文本内容。
    /// </summary>
    public static async Task<SelectionCaptureResult> CaptureSelectionAsync(
        Func<uint> getSequence,
        Action simulateCopy,
        Func<string?> getText,
        CancellationToken ct,
        int timeoutMs = 900,
        int pollIntervalMs = 60,
        int textRetries = 8)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            ct.ThrowIfCancellationRequested();
            uint seqBefore = getSequence();
            simulateCopy();

            uint seqAfter = seqBefore;
            int steps = Math.Max(1, timeoutMs / Math.Max(1, pollIntervalMs));
            for (int i = 0; i < steps && seqAfter == seqBefore; i++)
            {
                await Task.Delay(pollIntervalMs, ct); // 保持调用方上下文（UI/STA 线程）
                ct.ThrowIfCancellationRequested();
                seqAfter = getSequence();
            }

            if (seqAfter == seqBefore)
                return Finish(status: "no_copy", text: null, sw.ElapsedMilliseconds);

            string? text = null;
            for (int i = 0; i < textRetries && string.IsNullOrEmpty(text); i++)
            {
                ct.ThrowIfCancellationRequested();
                text = getText();
                if (string.IsNullOrEmpty(text))
                    await Task.Delay(pollIntervalMs, ct);
            }

            if (string.IsNullOrWhiteSpace(text))
                return Finish(status: "empty", text: null, sw.ElapsedMilliseconds);

            return Finish(status: "ok", text: text, sw.ElapsedMilliseconds);
        }
        catch (OperationCanceledException)
        {
            return Finish(status: "cancelled", text: null, sw.ElapsedMilliseconds);
        }
    }

    private static SelectionCaptureResult Finish(string status, string? text, long durationMs)
    {
        var result = new SelectionCaptureResult
        {
            Text = status == "ok" ? text : null,
            Status = status,
            DurationMs = durationMs,
        };
        DiagLog.Log("selection", durationMs, result.Text?.Length, null, status);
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