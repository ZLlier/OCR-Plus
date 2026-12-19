using System.Diagnostics;
using System.Windows;
using OCRPlus.Services;

namespace OCRPlus.Windows;

/// <summary>首次启动引导：直达服务商申请页 + 引导去设置填 Key。</summary>
public partial class FirstRunWindow : Window
{
    private readonly AppController _controller;

    public FirstRunWindow(AppController controller)
    {
        InitializeComponent();
        _controller = controller;
        Loaded += (_, _) => ThemeManager.ApplyWindowChrome(this);
    }

    private void OpenBaiduOcr_Click(object sender, RoutedEventArgs e) =>
        OpenUrl("https://console.bce.baidu.com/ai/#/ai/ocr/overview/index");

    private void OpenTencentOcr_Click(object sender, RoutedEventArgs e) =>
        OpenUrl("https://console.cloud.tencent.com/ocr");

    private void OpenBaiduTranslate_Click(object sender, RoutedEventArgs e) =>
        OpenUrl("https://api.fanyi.baidu.com/manage/developer");

    private void OpenTencentTranslate_Click(object sender, RoutedEventArgs e) =>
        OpenUrl("https://console.cloud.tencent.com/tmt");

    private void GoSettings_Click(object sender, RoutedEventArgs e)
    {
        Close();
        _controller.OpenSettings();
    }

    private void Later_Click(object sender, RoutedEventArgs e) => Close();

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // 打不开浏览器不致命
        }
    }
}
