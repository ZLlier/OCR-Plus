using System.Windows.Forms;

namespace OCRPlus.Services;

/// <summary>系统托盘：右键菜单 + 气泡提示。</summary>
public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _notify;
    private readonly Func<string, string?> _activeHotkey;
    private readonly List<(ToolStripMenuItem Item, string Title, string ActionName)> _hotkeyItems = new();

    public TrayService(
        Action screenshotOcr,
        Action screenshotTranslate,
        Action repeatLastRegion,
        Action clipboardOcr,
        Action translateSelection,
        Action openHistory,
        Action openSettings,
        Action exit,
        Func<string, string?>? activeHotkey = null)
    {
        _activeHotkey = activeHotkey ?? (_ => null);
        _notify = new NotifyIcon
        {
            Icon = IconFactory.CreateTrayIcon(),
            Text = $"OCR+ v{AppInfo.Version} 屏幕文字识别",
            Visible = true,
        };
        _notify.DoubleClick += (_, _) => screenshotOcr();

        var menu = new ContextMenuStrip();
        AddHotkeyItem(menu, "截图识别", "截图识别", screenshotOcr);
        AddHotkeyItem(menu, "截图翻译", "截图翻译", screenshotTranslate);
        AddHotkeyItem(menu, "重新识别上次区域", "重新识别上次区域", repeatLastRegion);
        AddHotkeyItem(menu, "剪贴板图片识别", "剪贴板图片识别", clipboardOcr);
        AddHotkeyItem(menu, "划词翻译", "划词翻译", translateSelection);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("OCR 历史记录…", null, (_, _) => openHistory());
        menu.Items.Add("设置…", null, (_, _) => openSettings());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) => exit());
        menu.Opening += (_, _) => RefreshHotkeyHints();
        RefreshHotkeyHints();
        _notify.ContextMenuStrip = menu;
    }

    private void AddHotkeyItem(ContextMenuStrip menu, string title, string actionName, Action action)
    {
        var item = new ToolStripMenuItem(title, null, (_, _) => action());
        menu.Items.Add(item);
        _hotkeyItems.Add((item, title, actionName));
    }

    private void RefreshHotkeyHints()
    {
        foreach (var (item, title, actionName) in _hotkeyItems)
        {
            string? combo = _activeHotkey(actionName);
            item.Text = FormatMenuText(title, combo);
        }
    }

    /// <summary>菜单项文字：有生效热键时显示（热键），留空/未生效/冲突被跳过时不显示括号。</summary>
    internal static string FormatMenuText(string title, string? combo)
    {
        string formatted = HotkeyManager.FormatCombo(combo);
        return formatted.Length == 0 ? title : $"{title}（{formatted}）";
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