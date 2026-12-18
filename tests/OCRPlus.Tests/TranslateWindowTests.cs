using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using OCRPlus.Providers;
using OCRPlus.Services;
using OCRPlus.Windows;

namespace OCRPlus.Tests;

#pragma warning disable xUnit1031 // STA 测试内已通过 DispatcherFrame 等待任务完成，GetResult 不会阻塞 UI

/// <summary>F2 / 交互：翻译窗原文总字数、超过 100 字展开/收起（全文复制/翻译）、失败保留原文与仅重试翻译。</summary>
public class TranslateWindowTests
{
    private static void PumpUntil(Func<bool> condition, int timeoutMs = 4000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.ElapsedMilliseconds > timeoutMs)
                throw new TimeoutException("等待翻译任务完成超时");
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,
                new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(5);
        }
    }

    [Fact]
    public void SourceCount_ExpandCollapse_FullTextRetry_OnlyRetriesTranslation()
    {
        TestUtil.RunSta(() =>
        {
            TestUtil.EnsureApp();
            SynchronizationContext.SetSynchronizationContext(
                new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var clipboard = new TestClipboardBackend();
            ClipboardService.Backend = clipboard;
            try
            {
                var controller = new AppController();
                int translateCalls = 0;
                string fullText = string.Concat(Enumerable.Repeat("人工智能正在改变工作方式。", 12));
                Assert.True(fullText.Length > 100);
                var provider = new FakeTranslateProvider
                {
                    Handler = (_, _, _, _) =>
                    {
                        if (Interlocked.Increment(ref translateCalls) == 1)
                            throw new ProviderException("500", "模拟翻译失败");
                        return Task.FromResult("完整译文");
                    },
                };
                var w = new TranslateWindow(controller, _ => provider);
                try
                {
                    var task = w.ShowWithAsync(fullText, null,
                        "OCR：百度智能云 · 通用文字识别（标准版）",
                        "主接口返回错误 17，已切换备用接口");
                    PumpUntil(() => task.IsCompleted);
                    task.GetAwaiter().GetResult();

                    // 初始翻译失败：展示错误但不是译文；原文完整保留且可复制；提供重试翻译
                    Assert.Equal(1, translateCalls);
                    Assert.Equal(fullText, provider.Calls[0].Text);
                    var srcHeader = (TextBlock)w.FindName("SrcHeaderText");
                    var srcText = (TextBlock)w.FindName("SrcText");
                    var srcOrigin = (TextBlock)w.FindName("SrcOriginText");
                    var toggleBtn = (Button)w.FindName("ToggleSrcBtn");
                    var retryBtn = (Button)w.FindName("RetryBtn");
                    var copyBtn = (Button)w.FindName("CopyBtn");
                    var copySrcBtn = (Button)w.FindName("CopySrcBtn");
                    var dstText = (TextBlock)w.FindName("DstText");

                    Assert.Equal($"原文 · {fullText.Length} 字", srcHeader.Text);
                    Assert.Equal(Visibility.Visible, toggleBtn.Visibility);
                    Assert.Equal("展开", toggleBtn.Content);
                    Assert.Equal(fullText[..100] + "…", srcText.Text);
                    Assert.Equal(Visibility.Visible, srcOrigin.Visibility);
                    Assert.Contains("OCR：百度智能云", srcOrigin.Text);
                    Assert.Contains("已切换备用接口", srcOrigin.Text);
                    Assert.Equal("模拟翻译失败", dstText.Text);
                    Assert.Equal(Visibility.Visible, retryBtn.Visibility);
                    Assert.False(copyBtn.IsEnabled); // 错误提示不可作为译文复制
                    Assert.True(copySrcBtn.IsEnabled);

                    // 展开/收起只影响预览；复制原文始终使用完整全文
                    toggleBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Equal("收起", toggleBtn.Content);
                    Assert.Equal(fullText, srcText.Text);
                    copySrcBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Equal(fullText, clipboard.Text);

                    // 重试只调用翻译（不重新 OCR）：再次收到完整原文并成功
                    retryBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    PumpUntil(() => translateCalls >= 2 && dstText.Text == "完整译文" && !retryBtn.IsVisible);
                    Assert.Equal(2, translateCalls);
                    Assert.Equal(fullText, provider.Calls[1].Text);
                    Assert.Equal("完整译文", dstText.Text);
                    Assert.Equal(Visibility.Collapsed, retryBtn.Visibility);
                    Assert.True(copyBtn.IsEnabled);

                    copyBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Equal("完整译文", clipboard.Text);
                }
                finally
                {
                    if (w.IsVisible) w.Close();
                }

                // 短文本不显示展开/收起按钮
                var shortProvider = new FakeTranslateProvider
                {
                    Handler = (_, _, _, _) => Task.FromResult("short译文"),
                };
                var w2 = new TranslateWindow(controller, _ => shortProvider);
                try
                {
                    var task2 = w2.ShowWithAsync("短文本", null);
                    PumpUntil(() => task2.IsCompleted);
                    task2.GetAwaiter().GetResult();
                    Assert.Equal("原文 · 3 字", ((TextBlock)w2.FindName("SrcHeaderText")).Text);
                    Assert.Equal(Visibility.Collapsed, ((Button)w2.FindName("ToggleSrcBtn")).Visibility);
                    Assert.Equal("短文本", ((TextBlock)w2.FindName("SrcText")).Text);
                }
                finally
                {
                    if (w2.IsVisible) w2.Close();
                }
            }
            finally
            {
                ClipboardService.ResetBackendForTests();
                SynchronizationContext.SetSynchronizationContext(null);
            }
        });
    }
}
#pragma warning restore xUnit1031
