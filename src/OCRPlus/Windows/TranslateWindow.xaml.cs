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

/// <summary>翻译悬浮窗：划词翻译 / 识别结果翻译共用，方向自动判断，可手动换向。</summary>
public partial class TranslateWindow : Window
{
    private readonly AppController _controller;
    private readonly TranslationService _translationService = new();
    private string _sourceText = "";
    private string _lastResult = "";
    private string _target = LanguageHelper.Zh;
    private string? _srcLang;             // 检测出的原文语言；null 表示无法确认（此时禁用换向）
    private bool _autoDetect = true;      // 手动选过语言后置 false，下次划词恢复
    private bool _busy;

    public TranslateWindow(AppController controller)
    {
        InitializeComponent();
        _controller = controller;
        Closed += (_, _) => _translationService.CancelCurrent();
        UpdateButtons();
    }

    /// <summary>anchor 为物理像素矩形（虚拟桌面坐标），null 时跟随光标。</summary>
    public async Task ShowWithAsync(string text, Rectangle? anchor)
    {
        _sourceText = text;
        _autoDetect = true;   // 每次划词恢复自动方向（手动选择只对当前窗口生效）
        _srcLang = LanguageHelper.DetectSource(text);
        _target = LanguageHelper.DetectTarget(text);
        SrcText.Text = text.Length > 100 ? text[..100] + "…" : text;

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
        Loaded += (_, _) => Native.ClampToScreen(this);

        UpdateDirectionChip();
        await StartTranslationAsync(_srcLang ?? LanguageHelper.Auto, _target);
    }

    /// <summary>
    /// 显式计算窗口高度（分层窗口下 SizeToContent 不可靠）。
    /// 原文区宽 = 400-28-20 = 352，译文区宽 = 400-28-20 = 352。
    /// 用独立探针 TextBlock 测量真实文本高度（直接 Measure 树内元素会被
    /// ScrollViewer 等父级约束干扰，量不准）。
    /// </summary>
    private void FitHeight()
    {
        double srcH = MeasureTextHeight(SrcText, 352, 60);
        double dstH = MeasureTextHeight(DstText, 352, 320);
        // 头部40 + 原文上边距12 + (原文文本+边框padding 20) + 译文上边距12 + (译文文本+边框padding 20) + 底部46
        Height = Math.Clamp(40 + 12 + (srcH + 20) + 12 + (dstH + 20) + 46, 160, 560);
    }

    private static double MeasureTextHeight(TextBlock sample, double width, double max)
    {
        var probe = new TextBlock
        {
            Text = sample.Text,
            TextWrapping = TextWrapping.Wrap,
            FontSize = sample.FontSize,
            FontFamily = sample.FontFamily,
        };
        probe.Measure(new Size(width, double.PositiveInfinity));
        return Math.Clamp(probe.DesiredSize.Height, 20, max);
    }

    private void ClearResult()
    {
        _lastResult = "";
        DstText.Text = "";
        StatusText.Text = "";
        UpdateButtons();
    }

    private async Task StartTranslationAsync(string fromCode, string toCode)
    {
        _busy = true;
        UpdateButtons();
        StatusText.Text = "翻译中…";

        try
        {
            var provider = ProviderFactory.CreateTranslateProvider(_controller.Config);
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
            }
            else if (result.Outcome == TranslationOutcome.Error)
            {
                // 错误提示不是译文：清空缓存，不允许复制
                _lastResult = "";
                DstText.Text = result.ErrorMessage ?? "翻译失败";
                StatusText.Text = "失败";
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
            UpdateButtons();
        }
    }

    private void UpdateButtons()
    {
        bool hasResult = !_busy && !string.IsNullOrEmpty(_lastResult);
        CopyBtn.IsEnabled = hasResult;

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
        SrcText.Text = newSource.Length > 100 ? newSource[..100] + "…" : newSource;

        ClearResult(); // 清空旧译文与换向缓存
        UpdateDirectionChip();
        await StartTranslationAsync(newFrom, newTo);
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