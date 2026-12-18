using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OCRPlus.Providers;
using OCRPlus.Services;
using Button = System.Windows.Controls.Button;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Size = System.Windows.Size;

namespace OCRPlus.Windows;

/// <summary>
/// 翻译悬浮窗：划词翻译 / 识别结果翻译 / 截图翻译共用，方向自动判断，可手动换向。
/// v1.4.0：显示原文总字数；超过 100 字可展开/收起预览（不影响全文复制与翻译）；
/// 翻译失败保留完整原文（可复制）并提供“重试翻译”（只重试翻译，不重新 OCR）。
/// </summary>
public partial class TranslateWindow : Window
{
    private readonly AppController _controller;
    private readonly TranslationService _translationService = new();
    private readonly Func<AppConfig, ITranslateProvider> _providerFactory;
    private string _sourceText = "";
    private string _lastResult = "";
    private string _target = LanguageHelper.Zh;
    private string? _srcLang;             // 检测出的原文语言；null 表示无法确认（此时禁用换向）
    private bool _autoDetect = true;      // 手动选过语言后置 false，下次划词恢复
    private bool _busy;
    private bool _srcExpanded;
    private string? _originLabel;
    private string? _originNotice;
    private string _lastFrom = LanguageHelper.Auto;
    private string _lastTo = LanguageHelper.Zh;

    public TranslateWindow(AppController controller)
        : this(controller, ProviderFactory.CreateTranslateProvider)
    {
    }

    internal TranslateWindow(AppController controller, Func<AppConfig, ITranslateProvider> providerFactory)
    {
        InitializeComponent();
        _controller = controller;
        _providerFactory = providerFactory;
        Closed += (_, _) =>
        {
            _translationService.CancelCurrent();
            _translationService.Dispose();
        };
        Loaded += (_, _) => Native.ClampToScreen(this);
        UpdateButtons();
    }

    /// <summary>anchor 为物理像素矩形（虚拟桌面坐标），null 时跟随光标。</summary>
    public async Task ShowWithAsync(string text, Rectangle? anchor, string? originLabel = null, string? originNotice = null)
    {
        _sourceText = text ?? "";
        _autoDetect = true;   // 每次新翻译恢复自动方向（手动选择只对当前窗口生效）
        _srcLang = LanguageHelper.DetectSource(_sourceText);
        _target = LanguageHelper.DetectTarget(_sourceText);
        _srcExpanded = false;
        _originLabel = originLabel;
        _originNotice = originNotice;
        UpdateSourceView();

        // 每次翻译开始：清空旧译文与换向缓存，禁用复制与换向
        ClearResult();

        try
        {
            FitHeight();
            Native.PlaceNear(this, anchor);
        }
        catch (Exception ex)
        {
            // 布局/定位失败不阻塞窗口显示
            DiagLog.Log("translate_layout", errorCode: ex.GetType().Name);
        }
        Show();
        Activate();

        UpdateDirectionChip();
        await StartTranslationAsync(_srcLang ?? LanguageHelper.Auto, _target);
    }

    /// <summary>
    /// 按根内容在固定宽度下测量窗口高度，减少 XAML 与代码重复维护的固定尺寸。
    /// 必须先 InvalidateMeasure：文本/内容异步更新后直接 Measure 可能复用旧的 DesiredSize，
    /// 导致窗口高度偏小而裁掉底部按钮（旧版历史问题）。
    /// </summary>
    private void FitHeight()
    {
        // 已显示时先让 WPF 处理文本变更产生的测量失效，再以无限高重新测量根内容；
        // 仅在 InvalidateMeasure 后直接 Measure 可能仍读到文本更新前的旧 DesiredSize，
        // 导致窗口高度偏小、底部按钮被裁切（历史问题）。
        if (IsVisible) UpdateLayout();
        RootBorder.InvalidateMeasure();
        RootBorder.Measure(new Size(Width, double.PositiveInfinity));
        double desired = RootBorder.DesiredSize.Height;
        if (double.IsNaN(desired) || double.IsInfinity(desired) || desired < 100)
            desired = 180;
        Height = Math.Clamp(Math.Ceiling(desired) + 2, 160, 600);
        if (IsVisible) UpdateLayout(); // 让 ActualHeight 立即更新，后续 ClampToScreen 才能按新高度定位
    }

    private void UpdateSourceView()
    {
        SrcHeaderText.Text = $"原文 · {_sourceText.Length} 字";
        bool canToggle = _sourceText.Length > 100;
        ToggleSrcBtn.Visibility = canToggle ? Visibility.Visible : Visibility.Collapsed;
        ToggleSrcBtn.Content = _srcExpanded ? "收起" : "展开";
        // 折叠只影响界面预览；复制原文和发送翻译始终使用完整 _sourceText
        SrcText.Text = canToggle && !_srcExpanded ? _sourceText[..100] + "…" : _sourceText;
        SrcScroll.MaxHeight = _srcExpanded ? 160 : 100;

        string origin = "";
        if (!string.IsNullOrWhiteSpace(_originLabel)) origin = _originLabel!;
        if (!string.IsNullOrWhiteSpace(_originNotice))
            origin += (origin.Length > 0 ? "\n" : "") + _originNotice;
        SrcOriginText.Text = origin;
        SrcOriginText.Visibility = string.IsNullOrWhiteSpace(origin) ? Visibility.Collapsed : Visibility.Visible;
        CopySrcBtn.IsEnabled = !string.IsNullOrEmpty(_sourceText);
    }

    private void ToggleSrc_Click(object sender, RoutedEventArgs e)
    {
        _srcExpanded = !_srcExpanded;
        UpdateSourceView();
        FitHeight();
        Native.ClampToScreen(this);
    }

    private void ClearResult()
    {
        _lastResult = "";
        DstText.Text = "";
        StatusText.Text = "";
        RetryBtn.Visibility = Visibility.Collapsed;
        UpdateButtons();
    }

    private async Task StartTranslationAsync(string fromCode, string toCode)
    {
        _busy = true;
        _lastFrom = fromCode;
        _lastTo = toCode;
        RetryBtn.Visibility = Visibility.Collapsed;
        UpdateButtons();
        StatusText.Text = "翻译中…";

        try
        {
            var provider = _providerFactory(_controller.Config);
            var request = _translationService.Start(_sourceText, fromCode, toCode, provider);
            var result = await request.Task;
            if (!_translationService.IsCurrent(request.Id)) return; // 已有更新的请求，丢弃过期结果

            _busy = false;
            if (result.Outcome == TranslationOutcome.Success)
            {
                _lastResult = result.Text;
                DstText.Text = result.Text;
                // 无法确认原文语言时说明换向被禁用的原因
                StatusText.Text = _srcLang == null ? "无法确定原文语言，已禁用换向" : "";
                RetryBtn.Visibility = Visibility.Collapsed;
            }
            else if (result.Outcome == TranslationOutcome.Error)
            {
                // 错误提示不是译文：清空缓存，不允许复制；保留完整原文可复制并可重试翻译
                _lastResult = "";
                DstText.Text = result.ErrorMessage ?? "翻译失败";
                StatusText.Text = "失败";
                RetryBtn.Visibility = Visibility.Visible;
            }
            try
            {
                FitHeight();
                Native.ClampToScreen(this);
            }
            catch (Exception ex)
            {
                DiagLog.Log("translate_layout", errorCode: ex.GetType().Name);
            }
            UpdateButtons();
        }
        catch (Exception ex)
        {
            _busy = false;
            DiagLog.Log("translate", errorCode: ex.GetType().Name);
            _lastResult = "";
            DstText.Text = "翻译失败，请重试";
            StatusText.Text = "失败";
            RetryBtn.Visibility = Visibility.Visible;
            try
            {
                FitHeight();
                Native.ClampToScreen(this);
            }
            catch
            {
                // 布局失败不阻塞错误展示
            }
            UpdateButtons();
        }
    }

    private void UpdateButtons()
    {
        bool hasResult = !_busy && !string.IsNullOrEmpty(_lastResult);
        CopyBtn.IsEnabled = hasResult;
        CopySrcBtn.IsEnabled = !string.IsNullOrEmpty(_sourceText);
        RetryBtn.IsEnabled = !_busy;

        if (_srcLang == null)
        {
            SwapBtn.IsEnabled = false;
            SwapBtn.ToolTip = "无法确定原文语言，已禁用反向翻译";
        }
        else
        {
            SwapBtn.IsEnabled = hasResult;
            SwapBtn.ToolTip = "反向翻译当前译文";
        }
    }

    private void UpdateDirectionChip()
    {
        DirectionText.Text = _autoDetect
            ? $"自动 → {LanguageHelper.DisplayName(_target)}"
            : $"→ {LanguageHelper.DisplayName(_target)}";
    }

    /// <summary>点击方向徽章：弹出语言选择菜单。</summary>
    private void DirectionChip_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // 阻止冒泡到头部拖拽
        var menu = new ContextMenu();
        AddLangItem(menu, "自动（中英）", LanguageHelper.Auto);
        AddLangItem(menu, "中文", LanguageHelper.Zh);
        AddLangItem(menu, "English", LanguageHelper.En);
        AddLangItem(menu, "日本語", LanguageHelper.Jp);
        AddLangItem(menu, "한국어", LanguageHelper.Kr);
        menu.PlacementTarget = DirectionChip;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void AddLangItem(ContextMenu menu, string label, string code)
    {
        var item = new MenuItem { Header = label };
        item.Click += (_, _) => SetTarget(code);
        menu.Items.Add(item);
    }

    /// <summary>手动选择目标语言；"自动"恢复按内容检测（中英）。</summary>
    private async void SetTarget(string code)
    {
        _autoDetect = code == LanguageHelper.Auto;
        _target = _autoDetect ? LanguageHelper.DetectTarget(_sourceText) : code;
        ClearResult();
        UpdateDirectionChip();
        await StartTranslationAsync(_srcLang ?? LanguageHelper.Auto, _target);
    }

    /// <summary>
    /// 换向：把当前译文作为新原文反向翻译（翻回原文语言）。
    /// 原文语言无法确认（纯数字/符号等）时按钮禁用并提示原因，不会猜测语言。
    /// </summary>
    private async void Swap_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _srcLang == null || string.IsNullOrEmpty(_lastResult)) return;

        var newSource = _lastResult;
        var newFrom = _target;   // 当前译文语言（即新原文的语言）
        var newTo = _srcLang;    // 翻回原原文语言

        _sourceText = newSource;
        _srcLang = newFrom;
        _target = newTo;
        _autoDetect = false;
        _srcExpanded = false;
        _originLabel = null;
        _originNotice = null;
        UpdateSourceView();

        ClearResult(); // 清空旧译文与换向缓存
        UpdateDirectionChip();
        await StartTranslationAsync(newFrom, newTo);
    }

    private void CopySrc_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_sourceText)) return;
        if (!ClipboardService.TrySetText(_sourceText))
            _controller.Toast("复制失败：剪贴板被占用");
    }

    private async void Retry_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        // 只重试翻译：复用已有完整原文与当前方向，不重新调用 OCR
        await StartTranslationAsync(_lastFrom, _lastTo);
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || string.IsNullOrEmpty(_lastResult)) return;
        if (!ClipboardService.TrySetText(_lastResult))
            _controller.Toast("复制失败：剪贴板被占用");
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>Esc 关闭。</summary>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.ImeProcessed) return;
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private void Header_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        if (e.OriginalSource is Button) return;
        DragMove();
    }
}