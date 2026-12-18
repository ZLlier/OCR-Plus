using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OCRPlus.Providers;
using OCRPlus.Services;
using OCRPlus.Windows;

namespace OCRPlus.Tests;

/// <summary>F1/v1.4.0 结果窗：合并/撤销顺序/原文预览/可见全文复制、快捷键解析、元数据与失败操作。</summary>
public class ResultWindowTests
{
    private static void Click(ResultWindow w, string name) =>
        ((Button)w.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [Fact]
    public void EditHistory_UndoesMergeAndEditsInOrder_WithoutLosingLaterChanges()
    {
        var h = new ResultEditHistory();
        Assert.False(h.CanUndo);
        Assert.False(h.CanUndoMerge);

        // A --edit--> B --merge--> C --edit--> D
        h.Push(new ResultEditSnapshot("A", 0, false));
        h.Push(new ResultEditSnapshot("B", 1, true));
        h.Push(new ResultEditSnapshot("C", 2, false));
        Assert.True(h.CanUndo);
        Assert.True(h.CanUndoMerge);

        Assert.True(h.Undo(new ResultEditSnapshot("D", 3, false), out var r1));
        Assert.Equal("C", r1.Text); // 先撤销合并后的用户编辑，不覆盖用户修改
        Assert.True(h.CanUndoMerge);

        Assert.True(h.Undo(new ResultEditSnapshot("C", 2, false), out var r2));
        Assert.Equal("B", r2.Text); // 再撤销合并
        Assert.True(r2.IsMerge);
        Assert.False(h.CanUndoMerge);

        Assert.True(h.Undo(new ResultEditSnapshot("B", 1, false), out var r3));
        Assert.Equal("A", r3.Text);
        Assert.False(h.CanUndo);

        Assert.True(h.Redo(new ResultEditSnapshot("A", 0, false), out var redo1));
        Assert.Equal("B", redo1.Text);
        Assert.False(h.CanUndoMerge); // 只重做之前的普通编辑，合并尚未重做
        Assert.True(h.Redo(new ResultEditSnapshot("B", 1, false), out var redo2));
        Assert.Equal("C", redo2.Text);
        Assert.True(h.CanUndoMerge); // 合并已重新应用
    }

    [Theory]
    [InlineData(Key.Escape, ModifierKeys.None, false, false, false, ResultShortcut.Close)]
    [InlineData(Key.Return, ModifierKeys.Control, false, false, false, ResultShortcut.CopyAndClose)]
    [InlineData(Key.T, ModifierKeys.Control, false, false, false, ResultShortcut.Translate)]
    [InlineData(Key.Z, ModifierKeys.Control, false, false, false, ResultShortcut.Undo)]
    [InlineData(Key.Y, ModifierKeys.Control, false, false, false, ResultShortcut.Redo)]
    [InlineData(Key.Enter, ModifierKeys.None, false, false, false, ResultShortcut.None)]
    [InlineData(Key.C, ModifierKeys.Control, false, false, false, ResultShortcut.None)]
    [InlineData(Key.T, ModifierKeys.Control | ModifierKeys.Shift, false, false, false, ResultShortcut.None)]
    [InlineData(Key.Return, ModifierKeys.Control, true, false, false, ResultShortcut.None)] // IME 优先
    [InlineData(Key.Z, ModifierKeys.Control, false, false, true, ResultShortcut.None)]      // 原文预览不可撤销
    [InlineData(Key.Return, ModifierKeys.Control, false, true, false, ResultShortcut.None)] // 消息模式不复制关闭
    public void ResolveShortcut_MatchesRequirement(Key key, ModifierKeys mods, bool ime,
        bool messageMode, bool previewing, ResultShortcut expected)
    {
        Assert.Equal(expected, ResultWindow.ResolveShortcut(key, mods, ime, messageMode, previewing));
    }

    [Fact]
    public void ResultWindow_MergeUndoPreviewCopyAndFailureModes()
    {
        TestUtil.RunSta(() =>
        {
            TestUtil.EnsureApp();
            var clipboard = new TestClipboardBackend();
            ClipboardService.Backend = clipboard;
            try
            {
                var controller = new AppController();
                string original = "人工智能正在改变工\n作方式。";
                var info = new OcrResult
                {
                    Outcome = OcrOutcome.Success,
                    Text = original,
                    ProfileId = OcrProfileCatalog.BaiduGeneralBasic,
                    ProviderDisplayName = "百度智能云 · 通用文字识别（标准版）",
                    DurationMs = 328,
                    UsedFallback = true,
                    FallbackNotice = "主接口「百度智能云 · 通用文字识别（标准版）」返回错误 17（额度/配额限制），已切换到备用接口「腾讯云 · 通用文字识别（高精度版，GeneralAccurateOCR）」",
                };

                var w = new ResultWindow(controller);
                try
                {
                    w.ShowText(original, null, info);
                    var box = (TextBox)w.FindName("ResultBox");
                    var meta = (TextBlock)w.FindName("MetaText");
                    var fallback = (TextBlock)w.FindName("FallbackText");
                    var undoBtn = (Button)w.FindName("UndoBtn");
                    var originalBtn = (Button)w.FindName("OriginalBtn");
                    var mergeBtn = (Button)w.FindName("MergeBtn");

                    // 默认显示原文；底部只显示耗时与字数（按用户要求不显示服务商/产品），备用切换说明仍保留
                    Assert.Equal(original, box.Text);
                    Assert.False(box.IsReadOnly);
                    Assert.DoesNotContain("百度智能云", meta.Text);
                    Assert.DoesNotContain("通用文字识别", meta.Text);
                    Assert.Contains("328 ms", meta.Text);
                    Assert.Contains($"{original.Length} 字", meta.Text);
                    Assert.Equal(Visibility.Visible, fallback.Visibility);
                    Assert.Contains("已切换到备用接口", fallback.Text);
                    Assert.False(undoBtn.IsEnabled);

                    // 合并换行：作为一次可撤销编辑，字数随可见文本更新
                    string merged = "人工智能正在改变工作方式。";
                    Click(w, "MergeBtn");
                    Assert.Equal(merged, box.Text);
                    Assert.True(undoBtn.IsEnabled);
                    Assert.Contains($"{merged.Length} 字", meta.Text);

                    // 合并后继续编辑，撤销按顺序先撤回用户编辑，再撤回合并，避免覆盖修改
                    box.Text = merged + "X";
                    Assert.Equal(merged + "X", box.Text);
                    Click(w, "UndoBtn");
                    Assert.Equal(merged, box.Text);
                    Assert.True(undoBtn.IsEnabled);
                    Click(w, "UndoBtn");
                    Assert.Equal(original, box.Text);
                    Assert.False(undoBtn.IsEnabled);

                    // 原文预览只读，复制使用当前可见文本；返回编辑保留草稿
                    box.Text = "草稿文本";
                    Click(w, "OriginalBtn");
                    Assert.Equal(original, box.Text);
                    Assert.True(box.IsReadOnly);
                    Assert.Equal("返回编辑", originalBtn.Content);
                    Assert.False(undoBtn.IsEnabled);
                    Click(w, "CopyBtn");
                    Assert.Equal(original, clipboard.Text);

                    Click(w, "OriginalBtn");
                    Assert.Equal("草稿文本", box.Text);
                    Assert.False(box.IsReadOnly);
                    Assert.Equal("原文", originalBtn.Content);
                    Click(w, "CopyBtn");
                    Assert.Equal("草稿文本", clipboard.Text);

                    // Ctrl+Enter 等价行为：写入失败保留窗口和编辑内容；成功后复制可见全文并关闭
                    clipboard.Busy = true;
                    w.HandleShortcut(ResultShortcut.CopyAndClose);
                    Assert.True(w.IsVisible);
                    Assert.Equal("草稿文本", box.Text);
                    clipboard.Busy = false;
                    w.HandleShortcut(ResultShortcut.CopyAndClose);
                    Assert.False(w.IsVisible);
                    Assert.Equal("草稿文本", clipboard.Text);
                }
                finally
                {
                    if (w.IsVisible) w.Close();
                }


                // 有有效屏幕区域的结果显示“重新识别”：点击先关闭当前窗并触发重新截屏回调
                int repeatCalls = 0;
                var repeatWin = new ResultWindow(controller);
                try
                {
                    repeatWin.ShowText("屏幕文本", new System.Drawing.Rectangle(100, 100, 300, 200),
                        new OcrResult
                        {
                            Outcome = OcrOutcome.Success,
                            Text = "屏幕文本",
                            ProviderDisplayName = "百度智能云 · 通用文字识别（标准版）",
                            DurationMs = 100,
                        },
                        () => repeatCalls++);
                    var repeatBtn = (Button)repeatWin.FindName("RepeatBtn");
                    Assert.Equal(Visibility.Visible, repeatBtn.Visibility);
                    repeatBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    repeatBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Equal(1, repeatCalls);
                    Assert.False(repeatWin.IsVisible);
                }
                finally
                {
                    if (repeatWin.IsVisible) repeatWin.Close();
                }

                // 缺少配置：只提供“打开设置”
                int settingsCalls = 0;
                var missing = new ResultWindow(controller);
                try
                {
                    missing.ShowFailure("识别失败：尚未配置", new OcrResult
                    {
                        Outcome = OcrOutcome.Error,
                        ErrorCode = "missing_config",
                        ProviderDisplayName = "百度智能云 · 通用文字识别（标准版）",
                        DurationMs = 12,
                    }, null, () => settingsCalls++);
                    Assert.Equal(Visibility.Collapsed, ((Border)missing.FindName("ToolbarBorder")).Visibility);
                    Assert.Equal(Visibility.Collapsed, ((Button)missing.FindName("CopyBtn")).Visibility);
                    Assert.Equal(Visibility.Collapsed, ((Button)missing.FindName("RetryBtn")).Visibility);
                    var settingsBtn = (Button)missing.FindName("OpenSettingsBtn");
                    Assert.Equal(Visibility.Visible, settingsBtn.Visibility);
                    Assert.True(((TextBox)missing.FindName("ResultBox")).IsReadOnly);
                    settingsBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Equal(1, settingsCalls);
                    Assert.False(missing.IsVisible);
                }
                finally
                {
                    if (missing.IsVisible) missing.Close();
                }

                // 超时：提供“重试”，点击只触发一次并关闭
                int retryCalls = 0;
                var timeout = new ResultWindow(controller);
                try
                {
                    timeout.ShowFailure("识别超时，请重试。", new OcrResult
                    {
                        Outcome = OcrOutcome.Timeout,
                        ProviderDisplayName = "百度智能云 · 通用文字识别（标准版）",
                        DurationMs = 30000,
                    }, () => retryCalls++, null);
                    var retryBtn = (Button)timeout.FindName("RetryBtn");
                    Assert.Equal(Visibility.Visible, retryBtn.Visibility);
                    Assert.Equal(Visibility.Collapsed, ((Button)timeout.FindName("OpenSettingsBtn")).Visibility);
                    retryBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    retryBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Equal(1, retryCalls);
                    Assert.False(timeout.IsVisible);
                }
                finally
                {
                    if (timeout.IsVisible) timeout.Close();
                }

                // 屏幕区域失败结果同时提供重试（复用图片）与重新识别（重新截屏）两个可区分动作
                int repeatFailCalls = 0;
                var failRepeat = new ResultWindow(controller);
                try
                {
                    failRepeat.ShowFailure("识别失败：服务暂时不可用", new OcrResult
                    {
                        Outcome = OcrOutcome.Error,
                        ErrorCode = "17",
                        ProviderDisplayName = "百度智能云 · 通用文字识别（标准版）",
                        DurationMs = 50,
                    }, () => { }, null, () => repeatFailCalls++);
                    Assert.Equal(Visibility.Visible, ((Button)failRepeat.FindName("RetryBtn")).Visibility);
                    var repeatBtn = (Button)failRepeat.FindName("RepeatBtn");
                    Assert.Equal(Visibility.Visible, repeatBtn.Visibility);
                    repeatBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    repeatBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Equal(1, repeatFailCalls);
                    Assert.False(failRepeat.IsVisible);
                }
                finally
                {
                    if (failRepeat.IsVisible) failRepeat.Close();
                }
            }
            finally
            {
                ClipboardService.ResetBackendForTests();
            }
        });
    }
}