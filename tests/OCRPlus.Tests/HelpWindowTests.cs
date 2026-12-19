using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using OCRPlus.Services;
using OCRPlus.Windows;

namespace OCRPlus.Tests;

public class HelpWindowTests
{
    [Fact]
    public void HelpContent_HasAllSections_AndHelpWindowSelectsSection()
    {
        Assert.True(HelpContent.Sections.Count >= 10);
        Assert.Contains(HelpContent.Sections, s => s.Key == "local" && s.Title.Contains("本地"));
        Assert.Contains("v1.6.3", HelpContent.Changelog);
        Assert.Contains("v1.6.2", HelpContent.Changelog);
        Assert.Equal("quickstart", HelpContent.Get("missing").Key);

        TestUtil.RunSta(() =>
        {
            TestUtil.EnsureApp();
            SynchronizationContext.SetSynchronizationContext(
                new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var w = new HelpWindow("local");
            try
            {
                w.Show();
                var list = (ListBox)w.FindName("SectionList");
                var title = (TextBlock)w.FindName("TitleText");
                var body = (TextBlock)w.FindName("ContentText");
                Assert.True(w.IsVisible);
                Assert.Equal(HelpContent.Sections.Count, list.Items.Count);
                Assert.Equal("本地离线 OCR", title.Text);
                Assert.Contains("offline-ocr", body.Text);

                w.SelectSection("changelog");
                Assert.Equal("更新日志", title.Text);
                Assert.Contains("v1.6.2", body.Text);
            }
            finally
            {
                if (w.IsVisible) w.Close();
                SynchronizationContext.SetSynchronizationContext(null);
            }
        });
    }
}