using System.Windows;
using System.Windows.Controls;
using OCRPlus.Services;
using OCRPlus.Windows;

namespace OCRPlus.Tests;

/// <summary>v1.4.0 识别进度：阶段阈值、延迟显示/取消/重试、旧会话不影响新会话、进度窗交互。</summary>
public class OcrProgressTests
{
    private sealed class RecordingView : IOcrProgressView
    {
        public readonly List<OcrProgressReport> Reports = new();
        public int Hides;

        public void ShowProgress(OcrProgressReport report)
        {
            lock (Reports) Reports.Add(report);
        }

        public void HideProgress() => Interlocked.Increment(ref Hides);

        public OcrProgressReport[] Snapshot()
        {
            lock (Reports) return Reports.ToArray();
        }
    }

    private static async Task WaitUntil(Func<bool> condition, int timeoutMs = 3000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.ElapsedMilliseconds > timeoutMs)
                throw new TimeoutException("等待进度阶段超时");
            await Task.Delay(10);
        }
    }

    [Theory]
    [InlineData(0, OcrProgressStage.None)]
    [InlineData(100, OcrProgressStage.None)]
    [InlineData(299, OcrProgressStage.None)]
    [InlineData(300, OcrProgressStage.Basic)]
    [InlineData(500, OcrProgressStage.Basic)]
    [InlineData(1999, OcrProgressStage.Basic)]
    [InlineData(2000, OcrProgressStage.Detailed)]
    [InlineData(3000, OcrProgressStage.Detailed)]
    [InlineData(7999, OcrProgressStage.Detailed)]
    [InlineData(8000, OcrProgressStage.LongRunning)]
    [InlineData(9000, OcrProgressStage.LongRunning)]
    public void Timeline_Thresholds_MatchRequirement(long elapsedMs, OcrProgressStage expected)
    {
        Assert.Equal(expected, OcrProgressTimeline.StageFor(elapsedMs));
    }

    [Fact]
    public async Task Session_ScalesThroughStages_UpdatesProvider_AndDisposesCleanly()
    {
        var view = new RecordingView();
        var timing = new OcrProgressTiming(BasicDelayMs: 30, DetailedDelayMs: 100, LongDelayMs: 200, TickMs: 10);
        var session = new OcrProgressSession(view, "百度智能云 · 通用文字识别（标准版）", timing);
        try
        {
            session.Start();

            await WaitUntil(() => view.Snapshot().Any(r => r.Stage == OcrProgressStage.Basic));
            var basic = view.Snapshot().First(r => r.Stage == OcrProgressStage.Basic);
            Assert.Equal("百度智能云 · 通用文字识别（标准版）", basic.DisplayName);
            Assert.False(basic.ShowCancel);
            Assert.False(basic.ShowRetry);

            await WaitUntil(() => view.Snapshot().Any(r => r.Stage == OcrProgressStage.Detailed));
            var detailed = view.Snapshot().Last(r => r.Stage == OcrProgressStage.Detailed);
            Assert.True(detailed.ShowCancel);
            Assert.False(detailed.ShowRetry);
            Assert.True(detailed.ElapsedMs >= timing.DetailedDelayMs);

            await WaitUntil(() => view.Snapshot().Any(r => r.Stage == OcrProgressStage.LongRunning));
            var longRunning = view.Snapshot().Last(r => r.Stage == OcrProgressStage.LongRunning);
            Assert.True(longRunning.ShowCancel);
            Assert.True(longRunning.ShowRetry);

            session.UpdateProvider("腾讯云 · 通用文字识别（高精度版，GeneralAccurateOCR）",
                "主接口返回错误 17，已切换备用接口");
            await WaitUntil(() => view.Snapshot().Any(r =>
                r.DisplayName.Contains("GeneralAccurateOCR") && r.Notice != null));
            var updated = view.Snapshot().Last(r => r.DisplayName.Contains("GeneralAccurateOCR"));
            Assert.Contains("已切换备用接口", updated.Notice);
            Assert.Equal(OcrProgressStage.LongRunning, updated.Stage);
        }
        finally
        {
            session.Dispose();
        }
        await WaitUntil(() => view.Hides >= 1);
        Assert.True(view.Hides >= 1);
        int countAfterDispose = view.Snapshot().Length;
        await Task.Delay(60);
        Assert.Equal(countAfterDispose, view.Snapshot().Length);
    }

    [Fact]
    public async Task FastRequest_DisposedBeforeBasicDelay_NeverShows()
    {
        var view = new RecordingView();
        var timing = new OcrProgressTiming(BasicDelayMs: 200, DetailedDelayMs: 400, LongDelayMs: 800, TickMs: 10);
        var session = new OcrProgressSession(view, "百度智能云 · 通用文字识别（标准版）", timing);
        session.Start();
        await Task.Delay(20); // 模拟 100ms 内完成（远小于 300ms 阈值）
        session.Dispose();
        await WaitUntil(() => view.Hides >= 1);
        Assert.Empty(view.Snapshot());
        Assert.True(view.Hides >= 1);
    }

    [Fact]
    public async Task OldSessionDisposed_DoesNotHideOrClearNewSession()
    {
        var timing = new OcrProgressTiming(BasicDelayMs: 20, DetailedDelayMs: 100, LongDelayMs: 200, TickMs: 10);
        var viewOld = new RecordingView();
        var viewNew = new RecordingView();
        var oldSession = new OcrProgressSession(viewOld, "旧任务", timing);
        oldSession.Start();
        await WaitUntil(() => viewOld.Snapshot().Any(r => r.Stage == OcrProgressStage.Basic));

        var newSession = new OcrProgressSession(viewNew, "新任务", timing);
        newSession.Start();
        try
        {
            await WaitUntil(() => viewNew.Snapshot().Any(r => r.Stage == OcrProgressStage.Basic));
            oldSession.Dispose();
            await Task.Delay(60);
            await WaitUntil(() => viewOld.Hides >= 1);
            // 旧会话清理自己的视图，不影响新会话继续显示
            Assert.True(viewOld.Hides >= 1);
            Assert.Equal(0, viewNew.Hides);
            Assert.NotEmpty(viewNew.Snapshot());
        }
        finally
        {
            newSession.Dispose();
        }
        await WaitUntil(() => viewNew.Hides >= 1);
        Assert.True(viewNew.Hides >= 1);
    }

    [Fact]
    public void ProgressWindow_ShowsStages_RaisesCancelAndRetryOnce()
    {
        TestUtil.RunSta(() =>
        {
            TestUtil.EnsureApp();

            int cancelCalls = 0;
            var w1 = new OcrProgressWindow(null, () => cancelCalls++, () => { });
            Assert.False(w1.ShowActivated); // 显示时不抢占活动窗口焦点
            Assert.False(w1.Focusable);
            try
            {
                w1.ShowProgress(new OcrProgressReport(OcrProgressStage.Basic,
                    "百度智能云 · 通用文字识别（标准版）", 500, null, false, false));
                Assert.True(w1.IsVisible);
                Assert.Equal("识别中…", ((TextBlock)w1.FindName("MessageText")).Text);
                Assert.Equal(Visibility.Collapsed, ((TextBlock)w1.FindName("DetailText")).Visibility);
                Assert.Equal(Visibility.Collapsed, ((StackPanel)w1.FindName("ButtonPanel")).Visibility);

                w1.ShowProgress(new OcrProgressReport(OcrProgressStage.Detailed,
                    "腾讯云 · 通用文字识别（高精度版，GeneralAccurateOCR）", 3000, null, true, false));
                var detail = (TextBlock)w1.FindName("DetailText");
                var cancelBtn = (Button)w1.FindName("CancelBtn");
                var retryBtn = (Button)w1.FindName("RetryBtn");
                Assert.Equal(Visibility.Visible, detail.Visibility);
                Assert.Contains("腾讯云", detail.Text);
                Assert.Contains("3.0 秒", detail.Text);
                Assert.Equal(Visibility.Visible, cancelBtn.Visibility);
                Assert.Equal(Visibility.Collapsed, retryBtn.Visibility);
                Assert.Equal(Visibility.Visible, ((StackPanel)w1.FindName("ButtonPanel")).Visibility);

                cancelBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                cancelBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(1, cancelCalls);

                w1.ShowProgress(new OcrProgressReport(OcrProgressStage.LongRunning,
                    "腾讯云 · 通用文字识别（高精度版，GeneralAccurateOCR）", 9000,
                    "主接口返回错误 17，已切换备用接口", true, true));
                Assert.Contains("耗时较长", ((TextBlock)w1.FindName("MessageText")).Text);
                Assert.Contains("已切换备用接口", detail.Text);
                Assert.Equal(Visibility.Visible, retryBtn.Visibility);
            }
            finally
            {
                w1.HideProgress();
            }
            Assert.False(w1.IsVisible);

            int retryCalls = 0;
            var w2 = new OcrProgressWindow(null, () => { }, () => retryCalls++);
            try
            {
                w2.ShowProgress(new OcrProgressReport(OcrProgressStage.LongRunning,
                    "百度智能云 · 通用文字识别（标准版）", 9000, null, true, true));
                var retryBtn2 = (Button)w2.FindName("RetryBtn");
                retryBtn2.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                retryBtn2.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(1, retryCalls);
            }
            finally
            {
                w2.HideProgress();
            }
        });
    }
}