using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OCRPlus.Providers;
using OCRPlus.Services;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MessageBox = System.Windows.MessageBox;
using TextBox = System.Windows.Controls.TextBox;

namespace OCRPlus.Windows;

/// <summary>设置窗口：服务商切换、Key 填写与测试、热键自定义、常规选项、配置导入导出。</summary>
public partial class SettingsWindow : Window
{
    private readonly AppController _controller;
    private AppConfig _cfg => _controller.Config;

    public SettingsWindow(AppController controller)
    {
        InitializeComponent();
        _controller = controller;
        Title = $"OCR+ 设置 v{AppInfo.Version}";

        OcrProviderCb.Items.Add("百度智能云");
        OcrProviderCb.Items.Add("腾讯云");
        TranslateProviderCb.Items.Add("百度翻译");
        TranslateProviderCb.Items.Add("腾讯云机器翻译");

        LoadConfig();

        // 关于区
        VersionText.Text = $"OCR+ v{AppInfo.Version}";
        ChangelogText.Text =
            "v1.3.0  稳定性与配置修复：单份本地配置与原子保存、JSON 配置导入导出（默认不含密钥）、旧配置迁移到接口配置模型、日志脱敏、百度鉴权复用、识别请求顺序与剪贴板保护、划词异步与热键校验\n" +
            "v1.2.x  多语言方向、配置导出导入、结果窗可编辑/搜索/Esc、修复截图选区与窗口布局\n" +
            "v1.0.0  首个版本（参考天若OCR）";
    }

    // ---------- 配置导出/导入 ----------

    private void ExportConfig_Click(object sender, RoutedEventArgs e)
    {
        // 只导出已生效配置；有未保存编辑时提示先保存，不隐式应用草稿
        if (HasUnsavedChanges())
        {
            MessageBox.Show("当前有未保存的修改，请先点击「保存并应用」后再导出配置。", "OCR+",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        bool includeKeys = IncludeKeysCb.IsChecked == true;
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "导出配置",
            Filter = "OCR+ 设置 (*.json)|*.json",
            FileName = "OCRPlus-settings.json",
            DefaultExt = ".json",
            AddExtension = true,
            OverwritePrompt = true,
        };
        if (dlg.ShowDialog(this) != true) return;

        string? password = null;
        if (includeKeys)
        {
            var pwd = new PasswordDialog(
                "设置导出密码（包含 API 密钥）",
                "将用密码加密整份可迁移配置（包含 API 密钥）。忘记密码将无法恢复。",
                allowEmpty: false,
                requireConfirm: true) { Owner = this };
            if (pwd.ShowDialog() != true) return;
            password = pwd.Password;
        }

        var result = ConfigTransfer.Export(dlg.FileName, _cfg, includeKeys, password);
        if (!result.Ok)
        {
            MessageBox.Show($"导出失败：{result.Message ?? result.Status.ToString()}", "OCR+",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        MessageBox.Show(
            $"配置已导出到：\n{dlg.FileName}\n" +
            (includeKeys ? "（已加密，包含 API 密钥）" : "（不含 API 密钥，跨机导入时保留目标机凭据）"),
            "OCR+", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ImportConfig_Click(object sender, RoutedEventArgs e)
    {
        // 失败/取消不修改 UI 与运行配置；成功时由 TryApplySettings 原子应用并回滚失败
        var merged = ConfigImportFlow.PromptAndPrepare(this, _cfg, out _);
        if (merged == null) return;

        if (!_controller.ReplaceConfig(merged, out var applyError))
        {
            MessageBox.Show($"导入失败：{applyError}", "OCR+",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        LoadConfig();

        var missing = ConfigTransfer.GetMissingCredentials(_controller.Config);
        if (missing.Count > 0)
        {
            MessageBox.Show(
                "配置已导入并生效。\n当前缺少以下 API 凭据，请在设置中填写后点击「保存并应用」：\n" +
                string.Join("\n", missing),
                "OCR+", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        else
        {
            MessageBox.Show("配置已导入并生效。", "OCR+",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    // ---------- 配置 <-> 界面 ----------

    private void LoadConfig() => ApplyConfigToUi(_cfg);

    private void ApplyConfigToUi(AppConfig cfg)
    {
        string provider = OcrProfileCatalog.TryGetProvider(cfg.Ocr?.DefaultProfileId, out string p)
            ? p
            : OcrProfileCatalog.NormalizeProvider(cfg.OcrProvider) ?? "Baidu";
        OcrProviderCb.SelectedIndex = provider == "Tencent" ? 1 : 0;
        TranslateProviderCb.SelectedIndex = cfg.TranslateProvider == "Tencent" ? 1 : 0;

        BaiduOcrAk.Password = cfg.Baidu.OcrApiKey;
        BaiduOcrSk.Password = cfg.Baidu.OcrSecretKey;
        TencentSid.Password = cfg.Tencent.SecretId;
        TencentSk.Password = cfg.Tencent.SecretKey;
        BaiduTranslateAppId.Text = cfg.Baidu.TranslateAppId;
        BaiduTranslateSecret.Password = cfg.Baidu.TranslateSecretKey;

        ScreenshotHotkeyBox.Text = cfg.Hotkeys.ScreenshotOcr;
        ClipboardHotkeyBox.Text = cfg.Hotkeys.ClipboardOcr;
        TranslateHotkeyBox.Text = cfg.Hotkeys.TranslateSelection;

        AutoCopyCb.IsChecked = cfg.AutoCopyAfterOcr;
        AutoStartCb.IsChecked = cfg.AutoStart;
    }

    /// <summary>按当前界面控件构建配置草稿（不修改运行中配置）。</summary>
    private AppConfig BuildDraft()
    {
        var draft = _cfg.Clone();
        string provider = OcrProviderCb.SelectedIndex == 0 ? "Baidu" : "Tencent";
        draft.OcrProvider = provider;
        draft.Ocr.DefaultProfileId = OcrProfileCatalog.ForProvider(provider) ?? OcrProfileCatalog.BaiduGeneralBasic;
        draft.TranslateProvider = TranslateProviderCb.SelectedIndex == 0 ? "Baidu" : "Tencent";

        draft.Baidu.OcrApiKey = BaiduOcrAk.Password.Trim();
        draft.Baidu.OcrSecretKey = BaiduOcrSk.Password.Trim();
        draft.Baidu.TranslateAppId = BaiduTranslateAppId.Text.Trim();
        draft.Baidu.TranslateSecretKey = BaiduTranslateSecret.Password.Trim();
        draft.Tencent.SecretId = TencentSid.Password.Trim();
        draft.Tencent.SecretKey = TencentSk.Password.Trim();

        draft.Hotkeys.ScreenshotOcr = ScreenshotHotkeyBox.Text.Trim();
        draft.Hotkeys.ClipboardOcr = ClipboardHotkeyBox.Text.Trim();
        draft.Hotkeys.TranslateSelection = TranslateHotkeyBox.Text.Trim();

        draft.AutoCopyAfterOcr = AutoCopyCb.IsChecked == true;
        draft.AutoStart = AutoStartCb.IsChecked == true;
        draft.FirstRunDone = true;
        return draft;
    }

    private bool HasUnsavedChanges()
    {
        var draft = ConfigMigration.Normalize(BuildDraft()).Config;
        var current = ConfigMigration.Normalize(_cfg.Clone()).Config;
        if (draft == null || current == null) return true;
        return CanonicalJson(draft) != CanonicalJson(current);
    }

    private static string CanonicalJson(AppConfig c) => System.Text.Json.JsonSerializer.Serialize(new
    {
        c.ConfigVersion,
        c.OcrProvider,
        c.TranslateProvider,
        Baidu = new { c.Baidu.OcrApiKey, c.Baidu.OcrSecretKey, c.Baidu.TranslateAppId, c.Baidu.TranslateSecretKey },
        Tencent = new { c.Tencent.SecretId, c.Tencent.SecretKey },
        Ocr = new
        {
            c.Ocr.DefaultProfileId,
            c.Ocr.ScreenshotProfileId,
            c.Ocr.ClipboardProfileId,
            c.Ocr.FallbackProfileId,
            c.Ocr.EnableFallback,
        },
        Hotkeys = new { c.Hotkeys.ScreenshotOcr, c.Hotkeys.ClipboardOcr, c.Hotkeys.TranslateSelection },
        c.AutoCopyAfterOcr,
        c.AutoStart,
    });

    // ---------- 服务商面板切换 ----------
    private void OcrProviderCb_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        bool isBaidu = OcrProviderCb.SelectedIndex == 0;
        BaiduOcrPanel.Visibility = isBaidu ? Visibility.Visible : Visibility.Collapsed;
        TencentOcrPanel.Visibility = isBaidu ? Visibility.Collapsed : Visibility.Visible;
    }

    private void TranslateProviderCb_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        bool isBaidu = TranslateProviderCb.SelectedIndex == 0;
        BaiduTranslatePanel.Visibility = isBaidu ? Visibility.Visible : Visibility.Collapsed;
        TencentTranslatePanel.Visibility = isBaidu ? Visibility.Collapsed : Visibility.Visible;
    }

    // ---------- 热键捕获 ----------
    private void HotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        var box = (TextBox)sender;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Escape)
        {
            box.Text = "";
            return;
        }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
            return; // 单独的修饰键不作为结果

        var mods = new List<string>();
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) mods.Add("Ctrl");
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) mods.Add("Shift");
        if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0) mods.Add("Alt");
        if ((Keyboard.Modifiers & ModifierKeys.Windows) != 0) mods.Add("Win");
        box.Text = mods.Count == 0 ? key.ToString() : string.Join("+", mods) + "+" + key;
    }

    // ---------- 测试连接 ----------
    private async void TestBaiduOcr_Click(object sender, RoutedEventArgs e)
    {
        await RunTestAsync(BaiduOcrStatus, () =>
        {
            var keys = new BaiduKeys { OcrApiKey = BaiduOcrAk.Password, OcrSecretKey = BaiduOcrSk.Password };
            return new BaiduOcrProvider(keys).TestAsync(CancellationToken.None);
        });
    }

    private async void TestTencentOcr_Click(object sender, RoutedEventArgs e)
    {
        await RunTestAsync(TencentOcrStatus, () =>
        {
            var keys = new TencentKeys { SecretId = TencentSid.Password, SecretKey = TencentSk.Password };
            return new TencentOcrProvider(keys).TestAsync(CancellationToken.None);
        });
    }

    private async void TestBaiduTranslate_Click(object sender, RoutedEventArgs e)
    {
        await RunTestAsync(BaiduTranslateStatus, () =>
        {
            var keys = new BaiduKeys { TranslateAppId = BaiduTranslateAppId.Text, TranslateSecretKey = BaiduTranslateSecret.Password };
            return new BaiduTranslateProvider(keys).TestAsync(CancellationToken.None);
        });
    }

    private async void TestTencentTranslate_Click(object sender, RoutedEventArgs e)
    {
        await RunTestAsync(TencentTranslateStatus, () =>
        {
            var keys = new TencentKeys { SecretId = TencentSid.Password, SecretKey = TencentSk.Password };
            return new TencentTranslateProvider(keys).TestAsync(CancellationToken.None);
        });
    }

    private async Task RunTestAsync(TextBlock status, Func<Task<string>> test)
    {
        status.Text = "测试中…";
        status.Foreground = System.Windows.Media.Brushes.Gray;
        try
        {
            var result = await test();
            status.Text = "✓ " + result;
            status.Foreground = System.Windows.Media.Brushes.SeaGreen;
        }
        catch (Exception ex)
        {
            status.Text = "✗ " + ex.Message;
            status.Foreground = System.Windows.Media.Brushes.Crimson;
        }
    }

    // ---------- 保存 / 取消 / 恢复默认 ----------
    private void Save_Click(object sender, RoutedEventArgs e)
    {
        // 在草稿上编辑，提交成功前不修改运行中的配置
        var draft = BuildDraft();

        // 热键校验（内部重复/系统冲突）与配置保存在这里统一处理；失败自动恢复旧注册与旧配置
        if (!_controller.TryApplySettings(draft, out var error))
        {
            MessageBox.Show(error, "OCR+", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        // 只重置界面草稿，不直接修改运行中的配置；点击保存后才生效
        ApplyConfigToUi(ConfigService.CreateDefault());
        IncludeKeysCb.IsChecked = false;
    }
}