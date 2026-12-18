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

public sealed class OcrFallbackInfo
{
    public string FromProfileId { get; init; } = "";
    public string FromDisplayName { get; init; } = "";
    public string ToProfileId { get; init; } = "";
    public string ToDisplayName { get; init; } = "";
    public string ErrorCode { get; init; } = "";
    public string Reason { get; init; } = "";
    public string Notice { get; init; } = "";
}

/// <summary>一次 OCR 请求的开始参数：场景、主接口/备用接口及服务商实例在请求开始时固定。</summary>
public sealed class OcrInvocation
{
    public OcrScene Scene { get; init; } = OcrScene.Default;
    public string PrimaryProfileId { get; init; } = "";
    public IOcrProvider Primary { get; init; } = null!;
    public string? FallbackProfileId { get; init; }
    public IOcrProvider? Fallback { get; init; }
    public Action<OcrFallbackInfo>? OnFallback { get; init; }
}

public sealed class OcrResult
{
    public OcrOutcome Outcome { get; init; }
    public string Text { get; init; } = "";
    public string ProviderName { get; init; } = "";
    public string ProfileId { get; init; } = "";
    public string ProviderDisplayName { get; init; } = "";
    public OcrScene Scene { get; init; }
    public long DurationMs { get; init; }
    public string? ErrorMessage { get; init; }
    public string? ErrorCode { get; init; }
    public bool UsedFallback { get; init; }
    public string? PrimaryProfileId { get; init; }
    public string? PrimaryDisplayName { get; init; }
    public string? PrimaryErrorCode { get; init; }
    public string? FallbackNotice { get; init; }
    public int Attempts { get; init; }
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
/// R3：每个请求最多执行一次备用切换，仅在主接口返回已核实的额度/配额错误码时触发，
/// 取消、超时、空结果、参数/鉴权/响应异常等均不切换。
/// </summary>
public sealed class OcrService : IDisposable
{
    private readonly object _gate = new();
    private long _latestId;
    private CancellationTokenSource? _latestCts;
    private bool _disposed;

    /// <summary>单次识别默认超时。</summary>
    public TimeSpan DefaultTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>开始一次识别（单服务商，兼容旧调用）：递增请求序号并取消上一个请求。</summary>
    public OcrRequest Start(byte[] imagePng, IOcrProvider provider, TimeSpan? timeout = null)
    {
        return Start(imagePng, new OcrInvocation
        {
            Scene = OcrScene.Default,
            PrimaryProfileId = provider.ProfileId,
            Primary = provider,
        }, timeout);
    }

    /// <summary>开始一次识别（主/备用路由）：递增请求序号并取消上一个请求。返回的 Id 用于 IsCurrent 校验。</summary>
    public OcrRequest Start(byte[] imagePng, OcrInvocation invocation, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(invocation);
        if (invocation.Primary == null) throw new ArgumentException("缺少主 OCR 服务商", nameof(invocation));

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
        request.Task = RunAsync(request.Id, imagePng, invocation, cts, timeout ?? DefaultTimeout);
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

    private async Task<OcrResult> RunAsync(long id, byte[] imagePng, OcrInvocation inv,
        CancellationTokenSource requestCts, TimeSpan timeout)
    {
        var totalSw = Stopwatch.StartNew();
        using var timeoutCts = new CancellationTokenSource();
        if (timeout > TimeSpan.Zero && timeout != Timeout.InfiniteTimeSpan)
            timeoutCts.CancelAfter(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(requestCts.Token, timeoutCts.Token);

        string primaryDisplay = DisplayName(inv.PrimaryProfileId, inv.Primary);
        var primaryAttempt = await RunAttemptAsync(id, imagePng, inv.Primary, inv.PrimaryProfileId,
            requestCts, timeoutCts, linked.Token);

        // 只有主接口明确返回允许清单内的额度/配额错误、存在不同的备用接口且任务仍有效时才切换一次
        bool canFallback =
            primaryAttempt.Outcome == OcrOutcome.Error &&
            inv.Fallback != null &&
            !string.IsNullOrWhiteSpace(inv.FallbackProfileId) &&
            !string.Equals(inv.Fallback.ProfileId, inv.Primary.ProfileId, StringComparison.Ordinal) &&
            OcrFallbackPolicy.IsSwitchable(inv.PrimaryProfileId, primaryAttempt.ErrorCode);

        if (canFallback)
        {
            // 切换前检查取消/超时/被替代：取消后不再上传图片，备用失败立即结束
            if (!IsCurrent(id) || requestCts.IsCancellationRequested)
            {
                totalSw.Stop();
                return MakeFinalResult(OcrOutcome.Cancelled, "", inv, inv.PrimaryProfileId, primaryDisplay,
                    inv.Primary.Name, primaryAttempt.ErrorCode, null, false, null, null, null, null, 1, totalSw.ElapsedMilliseconds);
            }
            if (timeoutCts.IsCancellationRequested)
            {
                totalSw.Stop();
                return MakeFinalResult(OcrOutcome.Timeout, "", inv, inv.PrimaryProfileId, primaryDisplay,
                    inv.Primary.Name, null, null, false, null, null, null, null, 1, totalSw.ElapsedMilliseconds);
            }

            string fallbackProfileId = inv.FallbackProfileId!;
            IOcrProvider fb = inv.Fallback!;
            string fallbackDisplay = DisplayName(fallbackProfileId, fb);
            string notice = $"主接口「{primaryDisplay}」返回错误 {primaryAttempt.ErrorCode}（额度/配额限制），已切换到备用接口「{fallbackDisplay}」";
            var fallbackInfo = new OcrFallbackInfo
            {
                FromProfileId = inv.PrimaryProfileId,
                FromDisplayName = primaryDisplay,
                ToProfileId = fallbackProfileId,
                ToDisplayName = fallbackDisplay,
                ErrorCode = primaryAttempt.ErrorCode ?? "",
                Reason = "额度/配额限制",
                Notice = notice,
            };
            try { inv.OnFallback?.Invoke(fallbackInfo); } catch { /* UI 通知失败不影响切换规则 */ }

            if (!IsCurrent(id) || requestCts.IsCancellationRequested)
            {
                totalSw.Stop();
                return MakeFinalResult(OcrOutcome.Cancelled, "", inv, inv.PrimaryProfileId, primaryDisplay,
                    inv.Primary.Name, primaryAttempt.ErrorCode, null, false, null, null, null, null, 1, totalSw.ElapsedMilliseconds);
            }
            if (timeoutCts.IsCancellationRequested)
            {
                totalSw.Stop();
                return MakeFinalResult(OcrOutcome.Timeout, "", inv, inv.PrimaryProfileId, primaryDisplay,
                    inv.Primary.Name, null, null, false, null, null, null, null, 1, totalSw.ElapsedMilliseconds);
            }

            var fallbackAttempt = await RunAttemptAsync(id, imagePng, fb, fallbackProfileId,
                requestCts, timeoutCts, linked.Token);
            totalSw.Stop();
            return MakeFinalResult(
                fallbackAttempt.Outcome,
                fallbackAttempt.Text,
                inv,
                fallbackProfileId,
                fallbackDisplay,
                fb.Name,
                fallbackAttempt.ErrorCode,
                fallbackAttempt.ErrorMessage,
                true,
                inv.PrimaryProfileId,
                primaryDisplay,
                primaryAttempt.ErrorCode,
                notice,
                2,
                totalSw.ElapsedMilliseconds);
        }

        totalSw.Stop();
        return MakeFinalResult(
            primaryAttempt.Outcome,
            primaryAttempt.Text,
            inv,
            inv.PrimaryProfileId,
            primaryDisplay,
            inv.Primary.Name,
            primaryAttempt.ErrorCode,
            primaryAttempt.ErrorMessage,
            false,
            null,
            null,
            null,
            null,
            1,
            totalSw.ElapsedMilliseconds);
    }

    private sealed record AttemptResult(
        OcrOutcome Outcome, string Text, string? ErrorCode, string? ErrorMessage);

    private async Task<AttemptResult> RunAttemptAsync(long id, byte[] imagePng, IOcrProvider provider,
        string profileId, CancellationTokenSource requestCts, CancellationTokenSource timeoutCts,
        CancellationToken linkedToken)
    {
        var sw = Stopwatch.StartNew();
        string providerName = "";
        try { providerName = provider.Name; } catch { /* 名称获取失败不影响流程 */ }

        AttemptResult result;
        try
        {
            // 取消信号传入服务商调用
            Task<string> callTask = provider.RecognizeAsync(imagePng, linkedToken);
            _ = callTask.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);

            // WaitAsync：即使服务商忽略取消/超时令牌，也能立即返回；其迟到结果被丢弃
            string text = await callTask.WaitAsync(linkedToken).ConfigureAwait(false);
            sw.Stop();

            if (!IsCurrent(id) || requestCts.IsCancellationRequested)
                result = new AttemptResult(OcrOutcome.Cancelled, "", null, null);
            else if (timeoutCts.IsCancellationRequested)
                result = new AttemptResult(OcrOutcome.Timeout, "", null, null);
            else if (string.IsNullOrWhiteSpace(text))
                result = new AttemptResult(OcrOutcome.Empty, "", null, null);
            else
                result = new AttemptResult(OcrOutcome.Success, text, null, null);

            string code = result.Outcome switch
            {
                OcrOutcome.Success => "ok",
                OcrOutcome.Empty => "empty",
                OcrOutcome.Cancelled => "cancelled",
                OcrOutcome.Timeout => "timeout",
                _ => "ok",
            };
            DiagLog.Log("ocr", sw.ElapsedMilliseconds, result.Text.Length, providerName, code, profileId);
            return result;
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            // 被新请求替代/取消优先于超时；超时由 timeoutCts 区分
            if (!IsCurrent(id) || requestCts.IsCancellationRequested)
            {
                result = new AttemptResult(OcrOutcome.Cancelled, "", null, null);
                DiagLog.Log("ocr", sw.ElapsedMilliseconds, 0, providerName, "cancelled", profileId);
                return result;
            }
            result = timeoutCts.IsCancellationRequested
                ? new AttemptResult(OcrOutcome.Timeout, "", null, null)
                : new AttemptResult(OcrOutcome.Cancelled, "", null, null);
            string code = result.Outcome == OcrOutcome.Timeout ? "timeout" : "cancelled";
            DiagLog.Log("ocr", sw.ElapsedMilliseconds, 0, providerName, code, profileId);
            return result;
        }
        catch (TimeoutException)
        {
            sw.Stop();
            result = new AttemptResult(OcrOutcome.Timeout, "", null, null);
            DiagLog.Log("ocr", sw.ElapsedMilliseconds, 0, providerName, "timeout", profileId);
            return result;
        }
        catch (Exception ex)
        {
            sw.Stop();
            // 已取消/已被新请求替代：迟到错误不报错；超时按 timeout 分类
            if (!IsCurrent(id) || requestCts.IsCancellationRequested)
            {
                result = new AttemptResult(OcrOutcome.Cancelled, "", null, null);
                DiagLog.Log("ocr", sw.ElapsedMilliseconds, 0, providerName, "cancelled", profileId);
                return result;
            }
            if (timeoutCts.IsCancellationRequested)
            {
                result = new AttemptResult(OcrOutcome.Timeout, "", null, null);
                DiagLog.Log("ocr", sw.ElapsedMilliseconds, 0, providerName, "timeout", profileId);
                return result;
            }

            string code = ex is ProviderException pe ? pe.ErrorCode : ex.GetType().Name;
            result = new AttemptResult(OcrOutcome.Error, "", code, ex.Message);
            DiagLog.Log("ocr", sw.ElapsedMilliseconds, 0, providerName, code, profileId);
            return result;
        }
    }

    private static OcrResult MakeFinalResult(OcrOutcome outcome, string text, OcrInvocation inv,
        string profileId, string displayName, string providerName, string? errorCode, string? errorMessage,
        bool usedFallback, string? primaryProfileId, string? primaryDisplayName, string? primaryErrorCode,
        string? fallbackNotice, int attempts, long totalDurationMs)
    {
        return new OcrResult
        {
            Outcome = outcome,
            Text = outcome == OcrOutcome.Success ? text : "",
            ProviderName = providerName,
            ProfileId = profileId,
            ProviderDisplayName = displayName,
            Scene = inv.Scene,
            DurationMs = totalDurationMs,
            ErrorMessage = outcome is OcrOutcome.Error or OcrOutcome.Empty or OcrOutcome.Timeout ? errorMessage : null,
            ErrorCode = outcome == OcrOutcome.Error ? errorCode : null,
            UsedFallback = usedFallback,
            PrimaryProfileId = primaryProfileId,
            PrimaryDisplayName = primaryDisplayName,
            PrimaryErrorCode = primaryErrorCode,
            FallbackNotice = fallbackNotice,
            Attempts = attempts,
        };
    }

    private static string DisplayName(string profileId, IOcrProvider provider)
    {
        if (!string.IsNullOrWhiteSpace(profileId) && OcrProfileCatalog.TryGet(profileId, out _))
            return OcrProfileCatalog.FullDisplayName(profileId);
        try { return provider.Name; } catch { return profileId; }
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