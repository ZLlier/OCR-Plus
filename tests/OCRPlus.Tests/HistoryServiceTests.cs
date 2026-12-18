using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using OCRPlus.Services;
using OCRPlus.Windows;

namespace OCRPlus.Tests;

/// <summary>F4：OCR 历史记录服务（默认关闭/上限50/DPAPI/搜索/删除/清空/损坏与不可写）与历史窗口交互。</summary>
public class HistoryServiceTests : IDisposable
{
    private readonly TempDirectory _dir = new();

    public void Dispose() => _dir.Dispose();

    private string HistoryPath => _dir.File("ocr_history.dat");

    [Fact]
    public void DefaultDisabled_AddIgnored_NoFileCreated()
    {
        var service = new HistoryService(HistoryPath);
        Assert.False(service.Enabled);
        var r = service.Add("hello", "截图识别");
        Assert.Equal(HistorySaveOutcome.Disabled, r.Outcome);
        Assert.Equal(0, service.Count);
        Assert.False(service.HasExistingData);
        Assert.False(File.Exists(HistoryPath));
    }

    [Fact]
    public void Enabled_51Entries_KeepsNewest50_Encrypted_SearchInMemory()
    {
        var service = new HistoryService(HistoryPath) { Enabled = true };
        var baseTime = new DateTime(2026, 12, 19, 10, 0, 0);
        for (int i = 1; i <= 51; i++)
        {
            string source = i % 3 == 0 ? "截图翻译" : "截图识别";
            var r = service.Add($"记录 {i:D2} hello-{i}", source, baseTime.AddSeconds(i));
            Assert.Equal(HistorySaveOutcome.Saved, r.Outcome);
        }

        Assert.Equal(50, service.Count);
        var all = service.GetAll();
        Assert.Equal(50, all.Count);
        Assert.Contains("记录 51", all[0].Text); // 最新在前
        Assert.DoesNotContain(all, e => e.Text.Contains("记录 01 ")); // 最旧被裁剪
        Assert.Contains(all, e => e.Text.Contains("记录 02 "));

        // 文件为独立 DPAPI 密文，不落明文
        byte[] encrypted = File.ReadAllBytes(HistoryPath);
        string raw = Encoding.UTF8.GetString(encrypted);
        Assert.DoesNotContain("记录 51", raw);
        Assert.DoesNotContain("hello-51", raw);
        string plain = Dpapi.Unprotect(encrypted);
        Assert.Contains("记录 51", plain);

        // 内存中搜索：不区分大小写匹配原文/来源动作
        Assert.Equal(50, service.Search("").Count);
        Assert.Equal(50, service.Search("  ").Count);
        Assert.Single(service.Search("HELLO-51"));
        Assert.Contains(service.Search("截图翻译"), e => e.Source == "截图翻译");
        Assert.Empty(service.Search("不存在的关键词"));
    }

    [Fact]
    public void Restart_ReloadSearchDeleteAndClear_RemovesFiles()
    {
        var first = new HistoryService(HistoryPath) { Enabled = true };
        first.Add("alpha 第一条", "截图识别", new DateTime(2026, 12, 19, 9, 0, 1));
        first.Add("beta 第二条", "剪贴板识别", new DateTime(2026, 12, 19, 9, 0, 2));
        first.Add("gamma 第三条", "重新识别上次区域", new DateTime(2026, 12, 19, 9, 0, 3));
        Assert.Equal(3, first.Count);

        // 重启后重新加载：搜索/单条删除依然有效
        var restarted = new HistoryService(HistoryPath) { Enabled = true };
        Assert.Equal(3, restarted.Count);
        Assert.Single(restarted.Search("beta"));
        for (int i = 0; i < 10; i++) restarted.Add($"extra-{i}", "截图翻译");
        Assert.Equal(13, restarted.Count);

        string betaId = restarted.Search("beta")[0].Id;
        Assert.True(restarted.Delete(betaId, out var err), err);
        Assert.Empty(restarted.Search("beta"));

        var again = new HistoryService(HistoryPath) { Enabled = true };
        Assert.Equal(12, again.Count);
        Assert.Empty(again.Search("beta"));

        // 清空：确认由 UI 负责；服务层清理主文件、临时/备份文件与内存
        File.WriteAllText(HistoryPath + ".tmp", "tmp");
        File.WriteAllText(HistoryPath + ".bak", "bak");
        Assert.True(again.Clear(out var clearErr), clearErr);
        Assert.Equal(0, again.Count);
        Assert.False(File.Exists(HistoryPath));
        Assert.False(File.Exists(HistoryPath + ".tmp"));
        Assert.False(File.Exists(HistoryPath + ".bak"));
        Assert.False(again.HasExistingData);

        var afterClear = new HistoryService(HistoryPath);
        Assert.Equal(0, afterClear.Count);
    }

    [Fact]
    public void Disable_StopsWritesImmediately_KeepsExistingUntilClear()
    {
        var service = new HistoryService(HistoryPath) { Enabled = true };
        Assert.Equal(HistorySaveOutcome.Saved, service.Add("保留记录", "截图识别").Outcome);
        Assert.True(service.HasExistingData);
        byte[] before = File.ReadAllBytes(HistoryPath);

        service.Enabled = false;
        var disabled = service.Add("关闭后不应写入", "截图识别");
        Assert.Equal(HistorySaveOutcome.Disabled, disabled.Outcome);
        Assert.Equal(1, service.Count);
        Assert.Equal(before, File.ReadAllBytes(HistoryPath));
        Assert.True(service.HasExistingData);

        service.Enabled = true;
        Assert.Equal(HistorySaveOutcome.Saved, service.Add("重新开启", "截图识别").Outcome);
        Assert.Equal(2, service.Count);
    }

    [Fact]
    public void CorruptFile_ReportsFailureOnAdd_DoesNotOverwrite_AllowsClearAndRecovery()
    {
        File.WriteAllBytes(HistoryPath, new byte[] { 1, 2, 3, 4, 5 });
        var service = new HistoryService(HistoryPath) { Enabled = true };
        Assert.True(service.IsCorrupt);
        Assert.NotNull(service.LoadError);
        Assert.Equal(0, service.Count);
        Assert.True(service.HasExistingData);

        var add = service.Add("损坏时不能保存", "截图识别");
        Assert.Equal(HistorySaveOutcome.Failed, add.Outcome);
        Assert.Contains("损坏", add.Error);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5 }, File.ReadAllBytes(HistoryPath)); // 不静默覆盖

        Assert.True(service.Clear(out var err), err);
        Assert.False(service.IsCorrupt);
        Assert.Null(service.LoadError);
        var addAfter = service.Add("清空后恢复", "截图识别");
        Assert.Equal(HistorySaveOutcome.Saved, addAfter.Outcome);
        Assert.Equal(1, service.Count);
    }

    [Fact]
    public void UnwritablePath_AddReturnsFailed_WithoutThrowing()
    {
        string blocker = _dir.File("not_a_directory");
        File.WriteAllText(blocker, "x");
        string badPath = Path.Combine(blocker, "history.dat");
        var service = new HistoryService(badPath) { Enabled = true };

        var add = service.Add("无法写入", "截图识别");
        Assert.Equal(HistorySaveOutcome.Failed, add.Outcome);
        Assert.False(string.IsNullOrWhiteSpace(add.Error));
        Assert.Equal(0, service.Count);
        Assert.False(File.Exists(badPath));
    }

    [Fact]
    public void HistoryData_NotIncludedInConfigExport_AndProtectedPath()
    {
        var service = new HistoryService(HistoryPath) { Enabled = true };
        service.Add("HISTORY_SECRET_MARKER_F4", "截图识别");

        var cfg = ConfigService.CreateDefault();
        cfg.EnableHistory = true;
        string plainPath = _dir.File("export-plain.json");
        string encPath = _dir.File("export-enc.json");
        Assert.True(ConfigTransfer.Export(plainPath, cfg, false, null).Ok);
        Assert.True(ConfigTransfer.Export(encPath, cfg, true, "pw-history").Ok);
        Assert.DoesNotContain("HISTORY_SECRET_MARKER_F4", File.ReadAllText(plainPath));
        Assert.DoesNotContain("HISTORY_SECRET_MARKER_F4", File.ReadAllText(encPath));

        var imported = ConfigTransfer.Import(plainPath);
        Assert.True(imported.Ok, imported.Message);
        Assert.True(imported.Config!.EnableHistory);

        Assert.True(ConfigService.IsProtectedPath(AppPaths.HistoryFile));
        Assert.True(ConfigService.IsProtectedPath(AppPaths.HistoryFile + ".tmp"));
        Assert.True(ConfigService.IsProtectedPath(AppPaths.HistoryFile + ".bak"));
    }

    [Fact]
    public void HistorySourceLabels_CoverAllOcrActions()
    {
        Assert.Equal("截图识别", AppController.HistorySourceLabel(OcrActionKind.ScreenshotOcr));
        Assert.Equal("剪贴板识别", AppController.HistorySourceLabel(OcrActionKind.ClipboardOcr));
        Assert.Equal("截图翻译", AppController.HistorySourceLabel(OcrActionKind.ScreenshotTranslate));
        Assert.Equal("重新识别上次区域", AppController.HistorySourceLabel(OcrActionKind.RepeatLastRegion));
    }

    private static void PumpUntil(Func<bool> condition, int timeoutMs = 3000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.ElapsedMilliseconds > timeoutMs) throw new TimeoutException();
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,
                new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(5);
        }
    }

    [Fact]
    public void HistoryWindow_SearchCopyDelete_UsesService()
    {
        TestUtil.RunSta(() =>
        {
            TestUtil.EnsureApp();
            SynchronizationContext.SetSynchronizationContext(
                new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var clipboard = new TestClipboardBackend();
            ClipboardService.Backend = clipboard;
            var service = new HistoryService(HistoryPath) { Enabled = true };
            service.Add("第一条 apple", "截图识别", new DateTime(2026, 12, 19, 9, 0, 1));
            service.Add("第二条 banana", "截图翻译", new DateTime(2026, 12, 19, 9, 0, 2));
            service.Add("第三条 apple pie", "剪贴板识别", new DateTime(2026, 12, 19, 9, 0, 3));

            var w = new HistoryWindow(service);
            try
            {
                w.Show();
                var list = (ListBox)w.FindName("HistoryList");
                var search = (TextBox)w.FindName("SearchBox");
                PumpUntil(() => list.Items.Count == 3);
                Assert.Contains("共 3 条", ((TextBlock)w.FindName("StatusText")).Text);

                // 搜索过滤（内存中）
                search.Text = "APPLE";
                PumpUntil(() => list.Items.Count == 2);
                Assert.Equal(2, list.Items.Count);

                // 选中并复制 -> 写入剪贴板，不删除记录
                list.SelectedIndex = 0;
                var copyBtn = (Button)w.FindName("CopyBtn");
                Assert.True(copyBtn.IsEnabled);
                copyBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Contains("apple", clipboard.Text);
                Assert.Equal(3, service.Count);

                // 单条删除 -> 服务与列表同步更新
                var deleteBtn = (Button)w.FindName("DeleteBtn");
                Assert.True(deleteBtn.IsEnabled);
                deleteBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PumpUntil(() => service.Count == 2 && list.Items.Count == 1);
                Assert.Equal(2, service.Search("").Count);
            }
            finally
            {
                if (w.IsVisible) w.Close();
                ClipboardService.ResetBackendForTests();
                SynchronizationContext.SetSynchronizationContext(null);
            }
        });
    }
}