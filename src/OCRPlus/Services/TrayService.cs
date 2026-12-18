using System.Windows.Forms;

namespace OCRPlus.Services;

/// <summary>系统托盘：右键菜单 + 气泡提示。</summary>
public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _notify;

    public TrayService(
        Action screenshotOcr,
        Action screenshotTranslate,
        Action repeatLastRegion,
        Action clipboardOcr,
        Action translateSelection,
        Action openHistory,
        Action openSettings,
        Action exit)
    {
        _notify = new NotifyIcon
        {
            Icon = IconFactory.CreateTrayIcon(),
            Text = $"OCR+ v{AppInfo.Version} 屏幕文字识别",
            Visible = true,
        };
        _notify.DoubleClick += (_, _) => screenshotOcr();

        var menu = new ContextMenuStrip();
        menu.Items.Add("截图识别（F4）", null, (_, _) => screenshotOcr());
        menu.Items.Add("截图翻译（Shift+F4）", null, (_, _) => screenshotTranslate());
        menu.Items.Add("重新识别上次区域（Ctrl+Alt+R）", null, (_, _) => repeatLastRegion());
        menu.Items.Add("剪贴板图片识别", null, (_, _) => clipboardOcr());
        menu.Items.Add("划词翻译", null, (_, _) => translateSelection());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("OCR 历史记录…", null, (_, _) => openHistory());
        menu.Items.Add("设置…", null, (_, _) => openSettings());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) => exit());
        _notify.ContextMenuStrip = menu;
    }

    public void Toast(string title, string text, int durationMs = 2500)
    {
        try
        {
            _notify.ShowBalloonTip(durationMs, title, text, ToolTipIcon.Info);
        }
        catch
        {
            // 托盘提示失败不致命
        }
    }

    public void Dispose()
    {
        _notify.Visible = false;
        _notify.Dispose();
    }
}
