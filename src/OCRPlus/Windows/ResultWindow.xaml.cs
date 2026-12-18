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

/// <summary>
/// OCR 结果悬浮窗（天若风格）：标题栏 + 服务商徽章 + 置顶、白卡片文本区、底部操作栏。
/// 预留扩展动作槽位（表格/公式/二维码等）。
/// </summary>
public partial class ResultWindow : Window
{
    private readonly AppController _controller;

    public ResultWindow(AppController controller)
    {
        InitializeComponent();
        _controller = controller;
        ResultBox.TextChanged += (_, _) => CountText.Text = $"{ResultBox.Text.Length} 字";
    }

    /// <summary>anchor 为物理像素的选区矩形（虚拟桌面坐标），null 时跟随光标。</summary>
    public void ShowText(string text, Rectangle? anchor)
    {
        ResultBox.Text = text;
        ProviderText.Text = ProviderFactory.CreateOcrProvider(_controller.Config).Name;
        FitHeight();
        Native.PlaceNear(this, anchor);
        Show();
        Activate();
        Loaded += (_, _) => Native.ClampToScreen(this);
    }

    /// <summary>消息模式（识别失败/未识别等）：只显示提示文字，隐藏操作按钮。</summary>
    public void ShowMessage(string message)
    {
        ResultBox.Text = message;
        CopyBtn.Visibility = Visibility.Collapsed;
        TranslateBtn.Visibility = Visibility.Collapsed;
        SearchBtn.Visibility = Visibility.Collapsed;
        CountText.Visibility = Visibility.Collapsed;
        ProviderChip.Visibility = Visibility.Collapsed;
        FitHeight();
        Native.PlaceNear(this, null);
        Show();
        Activate();
        Loaded += (_, _) => Native.ClampToScreen(this);
    }

    /// <summary>当前（可能被用户修正过的）文本。</summary>
    private string CurrentText => ResultBox.Text;

    /// <summary>
    /// 显式计算窗口高度：分层窗口（AllowsTransparency）下 SizeToContent+MaxHeight
    /// 的测量用无限高度，会把底部按钮排到可视区外，故不用。
    /// 文本区宽 = 460 - 14*2(边距) - 10*2(内边距) = 412。
    /// </summary>
    private void FitHeight()
    {
        ResultBox.Measure(new Size(412, double.PositiveInfinity));
        double textH = Math.Clamp(ResultBox.DesiredSize.Height, 56, 360);
        Height = Math.Clamp(40 + 12 + (textH + 20) + 46, 120, 560);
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

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        // 复制静默完成，不弹确认提示；写入失败时给出提示
        if (!ClipboardService.TrySetText(CurrentText))
            _controller.Toast("复制失败：剪贴板被占用");
    }

    private void Translate_Click(object sender, RoutedEventArgs e)
    {
        _controller.TranslateText(CurrentText, Native.WindowRect(this));
    }

    private void Search_Click(object sender, RoutedEventArgs e)
    {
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

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Pin_Changed(object sender, RoutedEventArgs e) => Topmost = PinBtn.IsChecked == true;

    /// <summary>Esc 关闭（与截图遮罩语义一致：取消）。</summary>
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
        if (e.OriginalSource is Button or ToggleButton) return;
        DragMove();
    }
}
