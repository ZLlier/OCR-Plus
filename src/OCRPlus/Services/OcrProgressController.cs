using System.Diagnostics;

namespace OCRPlus.Services;

public enum OcrProgressStage
{
    None,
    Basic,
    Detailed,
    LongRunning,
}

public sealed record OcrProgressTiming(
    int BasicDelayMs = OcrProgressTimeline.BasicDelayMs,
    int DetailedDelayMs = OcrProgressTimeline.DetailedDelayMs,
    int LongDelayMs = OcrProgressTimeline.LongDelayMs,
    int TickMs = 100);

public sealed record OcrProgressReport(
    OcrProgressStage Stage,
    string DisplayName,
    long ElapsedMs,
    string? Notice,
    bool ShowCancel,
    bool ShowRetry);

public interface IOcrProgressView
{
    void ShowProgress(OcrProgressReport report);
    void HideProgress();
}

/// <summary>识别进度阶段阈值：&lt;300ms 不显示；300ms～&lt;2s 基础提示；2s～&lt;8s 显示产品与已用时间+取消；≥8s 提示耗时较长可取消/重试。</summary>
public static class OcrProgressTimeline
{
    public const int BasicDelayMs = 300;
    public const int DetailedDelayMs = 2000;
    public const int LongDelayMs = 8000;

    public static OcrProgressStage StageFor(long elapsedMs) => StageFor(elapsedMs, new OcrProgressTiming());

    public static OcrProgressStage StageFor(long elapsedMs, OcrProgressTiming timing)
    {
        if (elapsedMs < 0) elapsedMs = 0;
        if (elapsedMs < timing.BasicDelayMs) return OcrProgressStage.None;
        if (elapsedMs < timing.DetailedDelayMs) return OcrProgressStage.Basic;
        if (elapsedMs < timing.LongDelayMs) return OcrProgressStage.Detailed;
        return OcrProgressStage.LongRunning;
    }
}

/// <summary>
/// 单次 OCR 请求的延迟进度提示会话：
/// - 在达到阈值前不显示，快速完成不闪窗；
/// - 每个会话有独立取消令牌，旧请求的计时器不会清除/影响新请求的提示；
/// - 视图调用保持在创建会话的同步上下文（UI 线程）执行。
/// </summary>
public sealed class OcrProgressSession : IDisposable
{
    private readonly IOcrProgressView _view;
    private readonly OcrProgressTiming _timing;
    private readonly SynchronizationContext? _sync;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _gate = new();
    private string _displayName;
    private string? _notice;
    private OcrProgressStage _lastStage = OcrProgressStage.None;
    private long _lastReportedElapsed = -1;
    private bool _disposed;

    public OcrProgressSession(IOcrProgressView view, string displayName, OcrProgressTiming? timing = null,
        SynchronizationContext? syncContext = null)
    {
        _view = view ?? throw new ArgumentNullException(nameof(view));
        _displayName = displayName;
        _timing = timing ?? new OcrProgressTiming();
        _sync = syncContext ?? SynchronizationContext.Current;
    }

    /// <summary>在 UI 线程调用启动计时器（异步循环，不阻塞调用方）。</summary>
    public void Start()
    {
        if (_sync != null && SynchronizationContext.Current != _sync)
            SynchronizationContext.SetSynchronizationContext(_sync);
        _ = RunAsync(_cts.Token);
    }

    /// <summary>备用接口切换时更新提示中的实际产品与原因；可在任意线程调用。</summary>
    public void UpdateProvider(string displayName, string? notice = null)
    {
        bool active;
        lock (_gate)
        {
            if (_disposed) return;
            _displayName = displayName;
            if (!string.IsNullOrEmpty(notice)) _notice = notice;
            active = _lastStage != OcrProgressStage.None;
        }
        if (!active) return;
        PostToContext(() =>
        {
            OcrProgressStage stage;
            long elapsed;
            lock (_gate)
            {
                if (_disposed || _lastStage == OcrProgressStage.None) return;
                stage = _lastStage;
                elapsed = Math.Max(0, _lastReportedElapsed);
            }
            // 立即刷新当前阶段的提示，使进度提示显示实际服务商与产品
            Publish(stage, elapsed);
        });
    }

    private async Task RunAsync(CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            while (!ct.IsCancellationRequested)
            {
                if (!IsDisposed())
                {
                    long elapsed = sw.ElapsedMilliseconds;
                    var stage = OcrProgressTimeline.StageFor(elapsed, _timing);
                    if (stage != OcrProgressStage.None)
                    {
                        bool publish;
                        lock (_gate)
                        {
                            publish = !_disposed &&
                                      (stage != _lastStage || stage >= OcrProgressStage.Detailed ||
                                       elapsed - _lastReportedElapsed >= _timing.TickMs);
                        }
                        if (publish)
                        {
                            PostToContext(() =>
                            {
                                long currentElapsed = sw.ElapsedMilliseconds;
                                var currentStage = OcrProgressTimeline.StageFor(currentElapsed, _timing);
                                if (currentStage != OcrProgressStage.None)
                                    Publish(currentStage, currentElapsed);
                            });
                        }
                    }
                }

                long now = sw.ElapsedMilliseconds;
                int delay;
                if (now < _timing.BasicDelayMs)
                    delay = (int)Math.Max(1, _timing.BasicDelayMs - now);
                else
                    delay = Math.Max(1, _timing.TickMs);
                await Task.Delay(delay, ct); // 保留同步上下文
            }
        }
        catch (OperationCanceledException)
        {
            // 会话结束：由 Dispose 调用 HideProgress
        }
    }

    private void Publish(OcrProgressStage stage, long elapsedMs)
    {
        OcrProgressReport report;
        lock (_gate)
        {
            if (_disposed) return;
            _lastStage = stage;
            _lastReportedElapsed = elapsedMs;
            report = BuildReportLocked(stage, elapsedMs);
        }
        _view.ShowProgress(report);
    }

    private void PostToContext(Action action)
    {
        if (_sync != null && SynchronizationContext.Current != _sync)
        {
            _sync.Post(_ =>
            {
                if (!IsDisposed()) action();
            }, null);
        }
        else
        {
            if (!IsDisposed()) action();
        }
    }

    private OcrProgressReport BuildReportLocked(OcrProgressStage stage, long elapsedMs) => new(
        stage,
        _displayName,
        elapsedMs,
        _notice,
        ShowCancel: stage is OcrProgressStage.Detailed or OcrProgressStage.LongRunning,
        ShowRetry: stage == OcrProgressStage.LongRunning);

    private bool IsDisposed()
    {
        lock (_gate) return _disposed;
    }

    public void Dispose()
    {
        bool wasDisposed;
        lock (_gate)
        {
            wasDisposed = _disposed;
            _disposed = true;
        }
        if (wasDisposed) return;
        _cts.Cancel();
        try
        {
            if (_sync != null && SynchronizationContext.Current != _sync)
                _sync.Post(_ => HideViewSafe(), null);
            else
                HideViewSafe();
        }
        finally
        {
            _cts.Dispose();
        }
    }

    private void HideViewSafe()
    {
        try { _view.HideProgress(); } catch { /* UI 已关闭时忽略 */ }
    }
}