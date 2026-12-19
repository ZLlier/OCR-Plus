using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using OCRPlus.Providers;
using OCRPlus.Services;
using Button = System.Windows.Controls.Button;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Size = System.Windows.Size;

namespace OCRPlus.Windows;

internal sealed record ResultEditSnapshot(string Text, int CaretIndex, bool IsMerge);

/// <summary>F1 结果窗编辑/合并撤销栈：按编辑顺序撤销，避免合并撤销覆盖用户之后的修改。</summary>
internal sealed class ResultEditHistory
{
    private readonly List<ResultEditSnapshot> _undo = new();
    private readonly Stack<ResultEditSnapshot> _redo = new();

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public bool CanUndoMerge => _undo.Any(e => e.IsMerge);

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }

    /// <summary>记录一步编辑前的状态；合并操作标记 IsMerge=true（作为一次可撤销编辑）。</summary>
    public void Push(ResultEditSnapshot before)
    {
        _undo.Add(before);
        _redo.Clear();
    }

    public bool Undo(ResultEditSnapshot current, out ResultEditSnapshot restored)
    {
        if (_undo.Count == 0)
        {
            restored = default!;
            return false;
        }
        int index = _undo.Count - 1;
        restored = _undo[index];
        _undo.RemoveAt(index);
        _redo.Push(new ResultEditSnapshot(current.Text, current.CaretIndex, restored.IsMerge));
        return true;
    }

    public bool Redo(ResultEditSnapshot current, out ResultEditSnapshot restored)
    {
        if (_redo.Count == 0)
        {
            restored = default!;
            return false;
        }
        var entry = _redo.Pop();
        restored = entry;
        _undo.Add(new ResultEditSnapshot(current.Text, current.CaretIndex, entry.IsMerge));
        return true;
    }
}

public enum ResultShortcut
{
    None,
    Close,
    CopyAndClose,
    Translate,
    Undo,
    Redo,
}

/// <summary>
/// OCR 结果悬浮窗：标题 + 原文/合并换行/撤销合并 + 可编辑正文 + 服务商/耗时/字数与操作栏。
/// 预留扩展动作槽位（表格/公式/二维码等）。
/// </summary>
public partial class ResultWindow : Window
{
    /// <summary>结果窗快捷键解析（仅窗口获得焦点时生效；IME 选词时返回 None 交给输入法）。</summary>
    internal static ResultShortcut ResolveShortcut(Key key, ModifierKeys mods, bool imeProcessed,
        bool messageMode, bool previewing)
    {
        if (imeProcessed) return ResultShortcut.None;
        if (key == Key.Escape) return ResultShortcut.Close;
        if ((mods & ModifierKeys.Control) == 0 ||
            (mods & (ModifierKeys.Alt | ModifierKeys.Shift)) != 0)
            return ResultShortcut.None;
        if (key == Key.Return) return messageMode ? ResultShortcut.None : ResultShortcut.CopyAndClose;
        if (key == Key.T) return !messageMode ? ResultShortcut.Translate : ResultShortcut.None;
        if (key == Key.Z) return !messageMode && !previewing ? ResultShortcut.Undo : ResultShortcut.None;
        if (key == Key.Y) return !messageMode && !previewing ? ResultShortcut.Redo : ResultShortcut.None;
        return ResultShortcut.None; // Ctrl+C / Enter 等交给 TextBox 原生行为
    }

    private readonly AppController _controller;
    private readonly ResultEditHistory _history = new();

    private string _originalText = "";
    private string _draftText = "";
    private int _draftCaret;
    private long _durationMs;
    private string? _fallbackNotice;
    private string _lastObservedText = "";
    private int _lastObservedCaret;
    private bool _settingText;
    private bool _previewing;
    private bool _messageMode;
    private Action? _retryAction;
    private Action? _openSettingsAction;
    private Action? _repeatAction;
    private bool _localOcrSource;

    public ResultWindow(AppController controller)
    {
        InitializeComponent();
        _controller = controller;
        ResultBox.TextChanged += ResultBox_TextChanged;
        Loaded += (_, _) => Native.ClampToScreen(this);
        Closed += (_, _) => ReleaseReferences();
    }

    private void ReleaseReferences()
    {
        _settingText = true;
        try { ResultBox.Text = ""; } catch { }
        _settingText = false;
        _retryAction = null;
        _openSettingsAction = null;
        _repeatAction = null;
        _localOcrSource = false;
        _originalText = "";
        _draftText = "";
        _history.Clear();
    }

    /// <summary>anchor 为物理像素的选区矩形（虚拟桌面坐标），null 时跟随光标。</summary>
    public void ShowText(string text, Rectangle? anchor, OcrResult? info = null, Action? repeatAction = null)
    {
        _messageMode = false;
        _previewing = false;
        _originalText = text ?? "";
        _draftText = _originalText;
        _draftCaret = 0;
        _durationMs = info?.DurationMs ?? 0;
        _fallbackNotice = info is { UsedFallback: true } ? info.FallbackNotice : null;
        _localOcrSource = OcrProfileCatalog.IsLocalProfile(info?.ProfileId);
        _retryAction = null;
        _openSettingsAction = null;
        _repeatAction = repeatAction;
        _history.Clear();

        ToolbarBorder.Visibility = Visibility.Visible;
        TranslateBtn.Visibility = Visibility.Visible;
        SearchBtn.Visibility = Visibility.Visible;
        CopyBtn.Visibility = Visibility.Visible;
        RetryBtn.Visibility = Visibility.Collapsed;
        OpenSettingsBtn.Visibility = Visibility.Collapsed;
        ExtraActionsHost.Visibility = Visibility.Visible;
        RepeatBtn.Visibility = repeatAction != null ? Visibility.Visible : Visibility.Collapsed;
        OriginalBtn.Content = "原文";
        ResultBox.AcceptsReturn = true;
        ResultBox.IsReadOnly = false;

        SetBoxTextInternal(_originalText, 0);
        UpdateMeta();
        UpdateButtonState();
        ShowAndPosition(anchor);
    }

    /// <summary>消息模式（识别失败/未识别等）：只显示提示文字，隐藏常规操作按钮。</summary>
    public void ShowMessage(string message) => ShowMessageCore(message, null, null, null, null);

    /// <summary>失败/超时/缺少配置反馈：可附带重试（复用原图片）、重新识别（重新截屏）或打开设置动作。</summary>
    public void ShowFailure(string message, OcrResult? info, Action? retryAction, Action? openSettingsAction,
        Action? repeatAction = null)
        => ShowMessageCore(message, info, retryAction, openSettingsAction, repeatAction);

    private void ShowMessageCore(string message, OcrResult? info, Action? retryAction, Action? openSettingsAction,
        Action? repeatAction)
    {
        _messageMode = true;
        _previewing = false;
        _originalText = message ?? "";
        _draftText = _originalText;
        _durationMs = info?.DurationMs ?? 0;
        _fallbackNotice = info is { UsedFallback: true } ? info.FallbackNotice : null;
        _localOcrSource = OcrProfileCatalog.IsLocalProfile(info?.ProfileId);
        _retryAction = retryAction;
        _openSettingsAction = openSettingsAction;
        _repeatAction = repeatAction;
        _history.Clear();

        ToolbarBorder.Visibility = Visibility.Collapsed;
        TranslateBtn.Visibility = Visibility.Collapsed;
        SearchBtn.Visibility = Visibility.Collapsed;
        CopyBtn.Visibility = Visibility.Collapsed;
        ExtraActionsHost.Visibility = Visibility.Collapsed;
        RepeatBtn.Visibility = repeatAction != null ? Visibility.Visible : Visibility.Collapsed;
        RetryBtn.Visibility = retryAction != null ? Visibility.Visible : Visibility.Collapsed;
        OpenSettingsBtn.Visibility = openSettingsAction != null ? Visibility.Visible : Visibility.Collapsed;
        ResultBox.AcceptsReturn = false;
        ResultBox.IsReadOnly = true;

        SetBoxTextInternal(_originalText, 0);
        UpdateMeta();
        UpdateButtonState();
        ShowAndPosition(null);
    }

    private void ShowAndPosition(Rectangle? anchor)
    {
        FitHeight();
        Native.PlaceNear(this, anchor);
        Show();
        Activate();
    }

    /// <summary>当前可见文本（预览原文时返回原文，否则返回编辑草稿）。</summary>
    private string CurrentText => _previewing ? _originalText : ResultBox.Text;

    private void SetBoxTextInternal(string text, int caret)
    {
        _settingText = true;
        try
        {
            ResultBox.Text = text;
            ResultBox.CaretIndex = Math.Clamp(caret, 0, text.Length);
        }
        finally
        {
            _settingText = false;
        }
        _lastObservedText = text;
        _lastObservedCaret = ResultBox.CaretIndex;
    }

    private void ResultBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_settingText && !_messageMode && !_previewing && ResultBox.Text != _lastObservedText)
        {
            // 用户编辑：记录编辑前状态，保持与合并操作统一的撤销顺序
            _history.Push(new ResultEditSnapshot(_lastObservedText, _lastObservedCaret, false));
            _lastObservedText = ResultBox.Text;
            _lastObservedCaret = ResultBox.CaretIndex;
        }
        UpdateMeta();
        UpdateButtonState();
    }

    /// <summary>
    /// 显式计算窗口高度：分层窗口（AllowsTransparency）下 SizeToContent+MaxHeight
    /// 的测量用无限高度，会把底部按钮排到可视区外，故按根内容在固定宽度下测量。
    /// 先 InvalidateMeasure 防止内容变化后复用过期的 DesiredSize 裁掉底部按钮。
    /// </summary>
    private void FitHeight()
    {
        // 已显示时先让 WPF 处理文本/可见性变更产生的测量失效，再以无限高重新测量根内容；
        // 避免复用过期的 DesiredSize 导致底部按钮被裁切。
        if (IsVisible) UpdateLayout();
        RootBorder.InvalidateMeasure();
        RootBorder.Measure(new Size(Width, double.PositiveInfinity));
        double desired = RootBorder.DesiredSize.Height;
        if (double.IsNaN(desired) || double.IsInfinity(desired) || desired < 80)
            desired = 180;
        Height = Math.Clamp(Math.Ceiling(desired) + 2, 120, 620);
        if (IsVisible) UpdateLayout(); // 立即更新 ActualHeight，后续 ClampToScreen 使用新高度
    }

    private void UpdateMeta()
    {
        // 按用户要求：结果窗不显示服务商/产品名称，仅显示耗时与字数；消息模式不显示元数据
        string meta = _messageMode ? "" : $"{_durationMs} ms · {CurrentText.Length} 字";
        MetaText.Text = meta;
        MetaText.Visibility = string.IsNullOrEmpty(meta) ? Visibility.Collapsed : Visibility.Visible;
        FallbackText.Text = _fallbackNotice ?? "";
        FallbackText.Visibility = string.IsNullOrWhiteSpace(_fallbackNotice)
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void UpdateButtonState()
    {
        OriginalBtn.Content = _previewing ? "返回编辑" : "原文";
        bool editing = !_messageMode && !_previewing;
        MergeBtn.IsEnabled = editing;
        UndoBtn.IsEnabled = editing && _history.CanUndoMerge;
        bool hasText = !string.IsNullOrWhiteSpace(CurrentText);
        TranslateBtn.IsEnabled = !_messageMode && hasText;
        SearchBtn.IsEnabled = !_messageMode && hasText;
        ResultBox.IsReadOnly = _messageMode || _previewing;
    }

    /// <summary>扩展槽位：表格识别/公式识别/二维码等后续功能在此注册按钮。</summary>
    public void AddAction(string name, Action<string> handler)
    {
        var btn = new Button
        {
            Content = name,
            Style = (Style)FindResource("FlatButton"),
            Margin = new Thickness(8, 0, 0, 0),
        };
        btn.Click += (_, _) => handler(CurrentText);
        ExtraActionsHost.Items.Add(btn);
    }

    private void Original_Click(object sender, RoutedEventArgs e)
    {
        if (_messageMode) return;
        if (!_previewing)
        {
            _draftText = ResultBox.Text;
            _draftCaret = ResultBox.CaretIndex;
            _previewing = true;
            SetBoxTextInternal(_originalText, 0);
        }
        else
        {
            _previewing = false;
            SetBoxTextInternal(_draftText, _draftCaret);
        }
        UpdateMeta();
        UpdateButtonState();
        FitHeight();
    }

    private void Merge_Click(object sender, RoutedEventArgs e)
    {
        if (_messageMode || _previewing) return;
        string before = ResultBox.Text;
        string merged = TextProcessingService.MergeLines(before);
        if (merged == before) return;
        // 合并作为一次可撤销编辑，记录在用户后续编辑之前
        _history.Push(new ResultEditSnapshot(before, ResultBox.CaretIndex, true));
        SetBoxTextInternal(merged, Math.Min(ResultBox.CaretIndex, merged.Length));
        UpdateMeta();
        UpdateButtonState();
        FitHeight();
        Native.ClampToScreen(this);
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => Undo();

    private void Undo()
    {
        if (_messageMode || _previewing || !_history.CanUndo) return;
        var current = new ResultEditSnapshot(ResultBox.Text, ResultBox.CaretIndex, false);
        if (!_history.Undo(current, out var restored)) return;
        SetBoxTextInternal(restored.Text, restored.CaretIndex);
        UpdateMeta();
        UpdateButtonState();
        FitHeight();
        Native.ClampToScreen(this);
    }

    private void Redo()
    {
        if (_messageMode || _previewing || !_history.CanRedo) return;
        var current = new ResultEditSnapshot(ResultBox.Text, ResultBox.CaretIndex, false);
        if (!_history.Redo(current, out var restored)) return;
        SetBoxTextInternal(restored.Text, restored.CaretIndex);
        UpdateMeta();
        UpdateButtonState();
        FitHeight();
        Native.ClampToScreen(this);
    }

    private bool TryCopyCurrent()
    {
        if (_messageMode) return false;
        if (ClipboardService.TrySetText(CurrentText)) return true;
        _controller.Toast("复制失败：剪贴板被占用");
        return false;
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        // 复制静默完成，不弹确认提示；写入失败时给出提示
        TryCopyCurrent();
    }

    private void TranslateCurrent()
    {
        if (_messageMode || string.IsNullOrWhiteSpace(CurrentText)) return;
        // 本地 OCR 来源在发送原文前由控制器确认联网翻译；拒绝时保留本窗口与原文，不发送请求
        _controller.TranslateText(CurrentText, Native.WindowRect(this), localOcrSource: _localOcrSource);
    }

    private void Translate_Click(object sender, RoutedEventArgs e) => TranslateCurrent();

    private void Search_Click(object sender, RoutedEventArgs e)
    {
        if (_messageMode) return;
        var text = CurrentText.Trim();
        if (string.IsNullOrEmpty(text)) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                "https://www.baidu.com/s?wd=" + Uri.EscapeDataString(text))
            { UseShellExecute = true });
        }
        catch
        {
            // 打不开浏览器不致命
        }
    }

    private void Retry_Click(object sender, RoutedEventArgs e)
    {
        var action = _retryAction;
        _retryAction = null;
        action?.Invoke();
        Close();
    }

    private void OpenSettings_Click(object sender, RoutedEventArgs e)
    {
        var action = _openSettingsAction;
        _openSettingsAction = null;
        action?.Invoke();
        Close();
    }

    private void Repeat_Click(object sender, RoutedEventArgs e)
    {
        var action = _repeatAction;
        _repeatAction = null;
        Close(); // 先关闭当前结果窗，重新识别会重新截取当前屏幕（不复用本次图片）
        action?.Invoke();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Pin_Changed(object sender, RoutedEventArgs e) => Topmost = PinBtn.IsChecked == true;

    /// <summary>
    /// 结果窗快捷键（仅窗口有焦点时生效，不注册全局热键）：
    /// Ctrl+Enter 复制可见全文并关闭（失败保留窗口）；Ctrl+T 翻译可见全文；Esc 关闭；
    /// 保留 Enter 换行、Ctrl+C 复制选区、Ctrl+Z 撤销编辑（合并与编辑按顺序撤销）。
    /// 输入法选词时优先交给输入法处理。
    /// </summary>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        bool ime = e.Key == Key.ImeProcessed; // 输入法正在选词/组合时优先让输入法处理
        var action = ResolveShortcut(e.Key, Keyboard.Modifiers, ime,
            _messageMode, _previewing);
        if (action != ResultShortcut.None && HandleShortcut(action))
            e.Handled = true;
    }

    internal bool HandleShortcut(ResultShortcut action)
    {
        switch (action)
        {
            case ResultShortcut.Close:
                Close();
                return true;
            case ResultShortcut.CopyAndClose:
                if (TryCopyCurrent()) Close();
                return true;
            case ResultShortcut.Translate:
                if (!_messageMode && !string.IsNullOrWhiteSpace(CurrentText))
                    TranslateCurrent();
                return true;
            case ResultShortcut.Undo:
                Undo();
                return true;
            case ResultShortcut.Redo:
                Redo();
                return true;
            default:
                return false;
        }
    }

    private void Header_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        if (e.OriginalSource is Button or ToggleButton) return;
        DragMove();
    }
}