using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OCRPlus.Services;
using OCRPlus.Windows;

namespace OCRPlus.Tests;

/// <summary>v1.6.2 设置页整改回归：仅保留右上角帮助入口、底部按钮等高且右对齐、精简标签、细窄滚动条。</summary>
public class SettingsLayoutTests : IDisposable
{
    public void Dispose()
    {
        try { ThemeManager.Apply(ThemeManager.FollowSystem); } catch { }
    }

    [Fact]
    public void SettingsWindow_RevisedLayout_HelpEntryFooterLabelsAndScrollBar()
    {
        TestUtil.RunSta(() =>
        {
            TestUtil.EnsureApp();
            SynchronizationContext.SetSynchronizationContext(
                new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            ThemeManager.Apply(ThemeManager.Dark);
            var controller = new AppController();
            var w = new SettingsWindow(controller);
            try
            {
                w.Show();
                w.UpdateLayout();

                var buttons = Descendants<Button>(w).ToList();
                // 除右上角 HelpBtn 外，不应再有只含问号的帮助按钮
                Assert.DoesNotContain(buttons, b => ((b.Content as string)?.Trim() is "?" or "？"));
                var helpBtn = buttons.OfType<Button>().Single(b => ReferenceEquals(b, w.FindName("HelpBtn")));
                Assert.Equal("? 使用说明", helpBtn.Content);

                // 常规标签去掉括号说明
                Assert.Equal("识别后自动复制到剪贴板", ((CheckBox)w.FindName("AutoCopyCb")).Content);
                Assert.Equal("显示识别进度提示", ((CheckBox)w.FindName("ShowProgressHintCb")).Content);
                Assert.Equal("保存 OCR 历史记录", ((CheckBox)w.FindName("EnableHistoryCb")).Content);
                Assert.Equal("开机自启动", ((CheckBox)w.FindName("AutoStartCb")).Content);

                // 底部三个按钮：等高、紧凑、全部靠右并对齐
                var reset = buttons.Single(b => (b.Content as string) == "恢复默认");
                var cancel = buttons.Single(b => (b.Content as string) == "取消");
                var save = buttons.Single(b => (b.Content as string) == "保存并应用");
                Assert.Equal(32, reset.ActualHeight);
                Assert.Equal(32, cancel.ActualHeight);
                Assert.Equal(32, save.ActualHeight);
                Assert.True(reset.ActualWidth < 130, $"恢复默认过宽：{reset.ActualWidth}");
                Assert.True(cancel.ActualWidth < 110, $"取消过宽：{cancel.ActualWidth}");
                Assert.True(save.ActualWidth < 150, $"保存并应用过宽：{save.ActualWidth}");
                double resetRight = reset.TranslatePoint(new Point(reset.ActualWidth, 0), w).X;
                double cancelLeft = cancel.TranslatePoint(new Point(0, 0), w).X;
                double cancelRight = cancel.TranslatePoint(new Point(cancel.ActualWidth, 0), w).X;
                double saveLeft = save.TranslatePoint(new Point(0, 0), w).X;
                double saveRight = save.TranslatePoint(new Point(save.ActualWidth, 0), w).X;
                Assert.InRange(cancelLeft - resetRight, 7.5, 8.5);
                Assert.InRange(saveLeft - cancelRight, 7.5, 8.5);
                Assert.True(resetRight > w.ActualWidth - 260, $"底部按钮未靠右：resetRight={resetRight}, width={w.ActualWidth}");
                Assert.InRange(saveRight, w.ActualWidth - 48, w.ActualWidth - 28);
                double resetTop = reset.TranslatePoint(new Point(0, 0), w).Y;
                double cancelTop = cancel.TranslatePoint(new Point(0, 0), w).Y;
                double saveTop = save.TranslatePoint(new Point(0, 0), w).Y;
                Assert.InRange(Math.Abs(resetTop - cancelTop), 0, 0.5);
                Assert.InRange(Math.Abs(saveTop - cancelTop), 0, 0.5);

                // 滚动条：细窄（10px）自定义样式
                var bars = Descendants<ScrollBar>(w).Where(b => b.Orientation == Orientation.Vertical).ToList();
                Assert.NotEmpty(bars);
                var bar = bars.First(b => b.IsVisible) ?? bars[0];
                Assert.Equal(10, bar.Width);
                Assert.True(bar.ActualWidth <= 11, $"滚动条实际宽度：{bar.ActualWidth}");

                if (Environment.GetEnvironmentVariable("OCRPLUS_CAPTURE_SETTINGS_DIR") is { Length: > 0 } captureDir)
                {
                    Directory.CreateDirectory(captureDir);
                    var scroll = Descendants<ScrollViewer>(w).FirstOrDefault(s => s.VerticalScrollBarVisibility == ScrollBarVisibility.Auto);
                    scroll?.ScrollToVerticalOffset(double.MaxValue);
                    w.UpdateLayout();
                    Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    SaveVisual(w, Path.Combine(captureDir, "settings_dark.png"));
                    ThemeManager.Apply(ThemeManager.Light);
                    w.UpdateLayout();
                    Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    SaveVisual(w, Path.Combine(captureDir, "settings_light.png"));
                }
            }
            finally
            {
                if (w.IsVisible) w.Close();
                SynchronizationContext.SetSynchronizationContext(null);
            }
        });
    }

    private static void SaveVisual(Window w, string path)
    {
        if (w.Content is not FrameworkElement root) return;
        int width = Math.Max(1, (int)Math.Ceiling(w.ActualWidth));
        int height = Math.Max(1, (int)Math.Ceiling(w.ActualHeight));
        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var brush = new SolidColorBrush(((SolidColorBrush)Application.Current.Resources["AppBg"]).Color);
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));
            var vb = new VisualBrush(w);
            dc.DrawRectangle(vb, null, new Rect(0, 0, width, height));
        }
        rtb.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        encoder.Save(fs);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(root);
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            int count = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);
                if (child is T match) yield return match;
                queue.Enqueue(child);
            }
        }
    }
}