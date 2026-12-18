using System.Drawing;
using System.Windows;
using System.Windows.Threading;
using OCRPlus.Services;
using Size = System.Windows.Size;

namespace OCRPlus.Windows;

/// <summary>
/// v1.4.0 延迟识别进度提示：小型无焦点浮窗，不抢焦点、不遮挡选区。
/// 实际显示阶段由 OcrProgressSession 控制；本窗口只根据报告渲染并回调取消/重试。
/// </summary>
public partial class OcrProgressWindow : Window, IOcrProgressView
{
    private readonly Rectangle? _anchor;
    private readonly Action _onCancel;
    private readonly Action _onRetry;
    private bool _clicked;
    private bool _closed;

    public OcrProgressWindow(Rectangle? anchor, Action onCancel, Action onRetry)
    {
        InitializeComponent();
        _anchor = anchor;
        _onCancel = onCancel;
        _onRetry = onRetry;
        Closed += (_, _) => _closed = true;
    }

    public void ShowProgress(OcrProgressReport report)
    {
        if (_closed) return;

        MessageText.Text = report.Stage == OcrProgressStage.LongRunning
            ? "识别耗时较长，可继续等待，或取消/重试"
            : "识别中…";

        bool showDetail = report.Stage is OcrProgressStage.Detailed or OcrProgressStage.LongRunning;
        DetailText.Visibility = showDetail ? Visibility.Visible : Visibility.Collapsed;
        if (showDetail)
        {
            double seconds = report.ElapsedMs / 1000.0;
            string detail = $"{report.DisplayName} · 已用 {seconds:0.0} 秒";
            if (!string.IsNullOrWhiteSpace(report.Notice)) detail += "\n" + report.Notice;
            DetailText.Text = detail;
        }
        else
        {
            DetailText.Text = "";
        }

        ButtonPanel.Visibility = report.ShowCancel || report.ShowRetry ? Visibility.Visible : Visibility.Collapsed;
        CancelBtn.Visibility = report.ShowCancel ? Visibility.Visible : Visibility.Collapsed;
        RetryBtn.Visibility = report.ShowRetry ? Visibility.Visible : Visibility.Collapsed;
        if (_clicked)
        {
            CancelBtn.IsEnabled = false;
            RetryBtn.IsEnabled = false;
        }

        // 分层小窗使用显式高度，避免 SizeToContent 在透明窗口下的测量异常；先失效测量防止复用旧 DesiredSize
        ContentPanel.InvalidateMeasure();
        ContentPanel.Measure(new Size(314, double.PositiveInfinity));
        Height = Math.Clamp(Math.Ceiling(ContentPanel.DesiredSize.Height + 22), 40, 180);

        Native.PlaceNear(this, _anchor);
        if (!IsVisible) Show(); // XAML ShowActivated=False，不抢活动窗口焦点
        else UpdateLayout();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (!_closed && IsVisible) Native.ClampToScreen(this);
        }));
    }

    public void HideProgress()
    {
        if (_closed) return;
        try { Close(); } catch { /* 已关闭 */ }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (_clicked) return;
        _clicked = true;
        CancelBtn.IsEnabled = false;
        RetryBtn.IsEnabled = false;
        _onCancel();
    }

    private void Retry_Click(object sender, RoutedEventArgs e)
    {
        if (_clicked) return;
        _clicked = true;
        CancelBtn.IsEnabled = false;
        RetryBtn.IsEnabled = false;
        _onRetry();
    }
}