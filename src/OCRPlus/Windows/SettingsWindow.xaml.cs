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
    private bool _loadingUi;
    private bool _ocrTestBusy;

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
            "v1.3.1  内置多 OCR 产品：百度 4 个 / 腾讯云 3 个通用识别接口，可选产品、验证凭据、测试此接口（内置样图，可能计费），未测试通过不能切换默认接口\n" +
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
        _loadingUi = true;
        try
        {
            string provider = OcrProfileCatalog.TryGetProvider(cfg.Ocr?.DefaultProfileId, out string p)
                ? p
                : OcrProfileCatalog.NormalizeProvider(cfg.OcrProvider) ?? "Baidu";
            OcrProviderCb.SelectedIndex = provider == "Tencent" ? 1 : 0;
            UpdateOcrPanelVisibility();
            PopulateOcrProducts(provider, cfg.Ocr?.DefaultProfileId);

            TranslateProviderCb.SelectedIndex = cfg.TranslateProvider == "Tencent" ? 1 : 0;
            UpdateTranslatePanelVisibility();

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
        finally
        {
            _loadingUi = false;
        }

        OcrActionStatus.Text = "";
        UpdateOcrProductInfo();
    }

    /// <summary>按当前界面控件构建配置草稿（不修改运行中配置）。</summary>
    private AppConfig BuildDraft()
    {
        var draft = _cfg.Clone();
        string provider = OcrProviderCb.SelectedIndex == 1 ? "Tencent" : "Baidu";
        var selectedDef = OcrProductCb.SelectedItem as OcrEndpointDefinition;
        string profileId = selectedDef?.Id
            ?? OcrProfileCatalog.ForProvider(provider)
            ?? OcrProfileCatalog.BaiduGeneralBasic;
        draft.OcrProvider = provider;
        draft.Ocr.DefaultProfileId = profileId;
        draft.TranslateProvider = TranslateProviderCb.SelectedIndex == 1 ? "Tencent" : "Baidu";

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

    // ---------- 服务商 / OCR 产品切换 ----------

    private void UpdateOcrPanelVisibility()
    {
        bool isBaidu = OcrProviderCb.SelectedIndex != 1;
        BaiduOcrPanel.Visibility = isBaidu ? Visibility.Visible : Visibility.Collapsed;
        TencentOcrPanel.Visibility = isBaidu ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateTranslatePanelVisibility()
    {
        bool isBaidu = TranslateProviderCb.SelectedIndex != 1;
        BaiduTranslatePanel.Visibility = isBaidu ? Visibility.Visible : Visibility.Collapsed;
        TencentTranslatePanel.Visibility = isBaidu ? Visibility.Collapsed : Visibility.Visible;
    }

    private void PopulateOcrProducts(string provider, string? preferredProfileId)
    {
        bool old = _loadingUi;
        _loadingUi = true;
        try
        {
            OcrProductCb.Items.Clear();
            OcrEndpointDefinition? selected = null;
            foreach (var def in OcrProfileCatalog.ForProviderList(provider))
            {
                OcrProductCb.Items.Add(def);
                if (!string.IsNullOrEmpty(preferredProfileId) && def.Id == preferredProfileId)
                    selected = def;
            }
            if (selected == null && OcrProductCb.Items.Count > 0)
                selected = OcrProductCb.Items[0] as OcrEndpointDefinition;
            OcrProductCb.SelectedItem = selected;
        }
        finally
        {
            _loadingUi = old;
        }
    }

    private void OcrProviderCb_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateOcrPanelVisibility();
        if (_loadingUi || OcrProviderCb.SelectedIndex < 0) return;

        string provider = OcrProviderCb.SelectedIndex == 1 ? "Tencent" : "Baidu";
        PopulateOcrProducts(provider, null);
        OcrActionStatus.Text = "";
        UpdateOcrProductInfo();
    }

    private void OcrProductCb_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi) return;
        OcrActionStatus.Text = "";
        UpdateOcrProductInfo();
    }

    private void OcrKey_PasswordChanged(object sender, RoutedEventArgs e)
    {
        // 凭据变更后，按新凭据键计算的状态为“未测试”，此前验证结果也不再适用
        if (_loadingUi) return;
        OcrActionStatus.Text = "";
        UpdateOcrLastTestStatus();
    }

    private void TranslateProviderCb_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateTranslatePanelVisibility();
    }

    private void UpdateOcrProductInfo()
    {
        var def = OcrProductCb.SelectedItem as OcrEndpointDefinition;
        if (def == null)
        {
            OcrProductInfoText.Text = "";
            OcrLastTestText.Text = "最近测试状态：未测试";
            OcrLastTestText.Foreground = System.Windows.Media.Brushes.Gray;
            return;
        }

        string coord = def.SupportsCoordinates
            ? "支持返回文字坐标（本工具首版仍输出可编辑纯文本）"
            : "不返回坐标";
        string endpointLine = def.Provider == "Tencent"
            ? $"请求：{def.Endpoint}（Action，Version {def.ApiVersion}，默认 Region {def.DefaultRegion}，TC3-HMAC-SHA256）"
            : $"请求：{def.Endpoint}（百度 REST 2.0，OAuth access_token）";
        OcrProductInfoText.Text =
            $"接口：{def.Id}\n" +
            endpointLine + "\n" +
            $"用途：{def.Purpose}\n" +
            $"语言：{def.Languages}\n" +
            $"坐标：{coord}\n" +
            $"权限：{def.PermissionRequirement}\n" +
            $"计费：免费额度、共享规则与计费以服务商账号实际为准（不假定各产品独享额度），详细计费见「计费说明」\n" +
            $"文档核验日期：{def.VerifiedDate}（参数/配额/计费可能调整，请以官方文档和账号控制台为准）" +
            (string.IsNullOrEmpty(def.AvailabilityNote) ? "" : $"\n提示：{def.AvailabilityNote}");
        UpdateOcrLastTestStatus();
    }

    private void UpdateOcrLastTestStatus()
    {
        var def = OcrProductCb.SelectedItem as OcrEndpointDefinition;
        if (def == null)
        {
            OcrLastTestText.Text = "最近测试状态：未测试";
            OcrLastTestText.Foreground = System.Windows.Media.Brushes.Gray;
            return;
        }

        var draft = BuildDraft();
        string key = OcrTestStatusStore.BuildKey(def, draft);
        var status = OcrTestStatusStore.Get(key);
        if (status == null)
        {
            OcrLastTestText.Text = "最近测试状态：未测试（切换接口或修改凭据后需重新测试）";
            OcrLastTestText.Foreground = System.Windows.Media.Brushes.Gray;
            return;
        }

        string time = status.Timestamp.ToString("MM-dd HH:mm:ss");
        string result = status.Passed ? "通过" : "未通过";
        string msg = string.IsNullOrWhiteSpace(status.Message) ? "" : $"：{status.Message}";
        OcrLastTestText.Text = $"最近测试状态：{result}（{time}）{msg}";
        OcrLastTestText.Foreground = status.Passed
            ? System.Windows.Media.Brushes.SeaGreen
            : System.Windows.Media.Brushes.Crimson;
    }

    private void OcrBillingBtn_Click(object sender, RoutedEventArgs e)
    {
        if (OcrProductCb.SelectedItem is OcrEndpointDefinition def)
            OpenUrl(def.BillingUrl);
    }

    private void OcrDocBtn_Click(object sender, RoutedEventArgs e)
    {
        if (OcrProductCb.SelectedItem is OcrEndpointDefinition def)
            OpenUrl(def.DocumentationUrl);
    }

    private static void OpenUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url)
            {
                UseShellExecute = true,
            });
        }
        catch
        {
            // 无法打开浏览器时忽略，不影响设置页
        }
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

    // ---------- OCR 凭据验证 / 接口测试 ----------

    private IOcrProvider? CreateUiOcrProvider(OcrEndpointDefinition def)
    {
        if (def.Provider == "Baidu")
        {
            var keys = new BaiduKeys
            {
                OcrApiKey = BaiduOcrAk.Password.Trim(),
                OcrSecretKey = BaiduOcrSk.Password.Trim(),
            };
            return new BaiduOcrProvider(keys, def);
        }
        if (def.Provider == "Tencent")
        {
            var keys = new TencentKeys
            {
                SecretId = TencentSid.Password.Trim(),
                SecretKey = TencentSk.Password.Trim(),
            };
            return new TencentOcrProvider(keys, def);
        }
        return null;
    }

    private void SetOcrTestBusy(bool busy, string? statusText = null)
    {
        _ocrTestBusy = busy;
        ValidateOcrBtn.IsEnabled = !busy;
        TestOcrProfileBtn.IsEnabled = !busy;
        OcrProviderCb.IsEnabled = !busy;
        OcrProductCb.IsEnabled = !busy;
        BaiduOcrAk.IsEnabled = !busy;
        BaiduOcrSk.IsEnabled = !busy;
        TencentSid.IsEnabled = !busy;
        TencentSk.IsEnabled = !busy;
        if (statusText != null)
        {
            OcrActionStatus.Text = statusText;
            OcrActionStatus.Foreground = System.Windows.Media.Brushes.Gray;
        }
    }

    private async void ValidateOcr_Click(object sender, RoutedEventArgs e)
    {
        if (_ocrTestBusy) return;
        if (OcrProductCb.SelectedItem is not OcrEndpointDefinition def)
        {
            OcrActionStatus.Text = "请先选择 OCR 产品接口";
            OcrActionStatus.Foreground = System.Windows.Media.Brushes.Crimson;
            return;
        }
        var provider = CreateUiOcrProvider(def);
        if (provider == null) return;

        SetOcrTestBusy(true, "正在验证凭据…");
        try
        {
            // 只验证凭据有效性，不执行识别、不写入接口测试状态
            string msg = await provider.ValidateCredentialsAsync(CancellationToken.None);
            OcrActionStatus.Text = "✓ 凭据验证通过：" + msg;
            OcrActionStatus.Foreground = System.Windows.Media.Brushes.SeaGreen;
        }
        catch (Exception ex)
        {
            OcrActionStatus.Text = "✗ 凭据验证失败：" + ex.Message;
            OcrActionStatus.Foreground = System.Windows.Media.Brushes.Crimson;
        }
        finally
        {
            SetOcrTestBusy(false);
            UpdateOcrLastTestStatus();
        }
    }

    private async void TestOcrProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_ocrTestBusy) return;
        if (OcrProductCb.SelectedItem is not OcrEndpointDefinition def)
        {
            OcrActionStatus.Text = "请先选择 OCR 产品接口";
            OcrActionStatus.Foreground = System.Windows.Media.Brushes.Crimson;
            return;
        }

        var confirm = MessageBox.Show(
            $"「测试此接口」将使用内置文字样图向 {OcrProfileCatalog.ProviderDisplayName(def.Provider)} 的「{def.DisplayName}」发起一次真实识别调用，可能产生费用（免费额度与计费以服务商账号为准）。\n\n是否继续？",
            "测试此接口", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        var provider = CreateUiOcrProvider(def);
        if (provider == null) return;

        var draft = BuildDraft();
        string key = OcrTestStatusStore.BuildKey(def, draft);

        SetOcrTestBusy(true, "正在调用所选接口测试…");
        try
        {
            string msg = await provider.TestProfileAsync(OcrTestSample.Png, CancellationToken.None);
            OcrTestStatusStore.MarkPassed(key, msg);
            OcrActionStatus.Text = "✓ " + msg;
            OcrActionStatus.Foreground = System.Windows.Media.Brushes.SeaGreen;
        }
        catch (Exception ex)
        {
            OcrTestStatusStore.MarkFailed(key, ex.Message);
            OcrActionStatus.Text = "✗ 接口测试失败：" + ex.Message;
            OcrActionStatus.Foreground = System.Windows.Media.Brushes.Crimson;
        }
        finally
        {
            SetOcrTestBusy(false);
            UpdateOcrLastTestStatus();
        }
    }

    // ---------- 翻译测试连接 ----------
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

        // R2 保存门禁：新选接口/更改凭据后，必须先通过“测试此接口”才能设为默认
        string? gateReason = OcrTestStatusStore.GetSaveBlockReason(_cfg, draft);
        if (gateReason != null)
        {
            MessageBox.Show(gateReason, "OCR+", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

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