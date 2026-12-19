using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OCRPlus.Providers;
using OCRPlus.Services;
using ComboBox = System.Windows.Controls.ComboBox;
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
    private bool _localInstallBusy;
    private bool _themeSaved;
    private HelpWindow? _helpWindow;
    private CancellationTokenSource? _localInstallCts;
    private string _localInstallMessage = "";
    private long _lastInstallProgressTick;
    private bool _pendingClearHistory;

    private sealed class ProfileOption
    {
        public string Id { get; init; } = "";
        public string Label { get; init; } = "";
        public override string ToString() => Label;
    }

    public SettingsWindow(AppController controller)
    {
        InitializeComponent();
        _controller = controller;
        Title = $"OCR+ 设置 v{AppInfo.Version}";
        HeaderTitleText.Text = Title;

        OcrProviderCb.Items.Add("百度智能云");
        OcrProviderCb.Items.Add("腾讯云");
        OcrProviderCb.Items.Add("本地 OCR（离线）");
        TranslateProviderCb.Items.Add("百度翻译");
        TranslateProviderCb.Items.Add("腾讯云机器翻译");
        ThemeCb.Items.Add("跟随系统");
        ThemeCb.Items.Add("浅色");
        ThemeCb.Items.Add("深色");
        var workArea = SystemParameters.WorkArea;
        if (Height > workArea.Height - 24) Height = Math.Max(560, workArea.Height - 24);
        if (Width > workArea.Width - 24) Width = Math.Max(520, workArea.Width - 24);
        InitializeProfileOptions();

        LoadConfig();
        VersionText.Text = $"OCR+ v{AppInfo.Version} · 轻量屏幕 OCR / 划词翻译";
        Loaded += (_, _) => ThemeManager.ApplyWindowChrome(this);
        Closed += (_, _) =>
        {
            // 取消/关闭时撤销未保存的主题预览
            if (!_themeSaved) ThemeManager.Apply(_controller.Config.Theme);
        };
    }

    private void InitializeProfileOptions()
    {
        foreach (var combo in new[] { ScreenshotProductCb, ClipboardProductCb })
        {
            combo.Items.Clear();
            combo.Items.Add(new ProfileOption { Id = "", Label = "继承默认" });
            foreach (var def in OcrProfileCatalog.All)
                combo.Items.Add(new ProfileOption
                {
                    Id = def.Id,
                    Label = OcrProfileCatalog.FullDisplayName(def.Id),
                });
        }
        FallbackProductCb.Items.Clear();
        foreach (var def in OcrProfileCatalog.All)
            FallbackProductCb.Items.Add(new ProfileOption
            {
                Id = def.Id,
                Label = OcrProfileCatalog.FullDisplayName(def.Id),
            });
    }

    private static void SelectProfileOption(ComboBox combo, string? id, bool selectFirstWhenMissing = true)
    {
        string target = id ?? "";
        foreach (var item in combo.Items)
        {
            if (item is ProfileOption opt && string.Equals(opt.Id, target, StringComparison.Ordinal))
            {
                combo.SelectedItem = item;
                return;
            }
        }
        combo.SelectedIndex = selectFirstWhenMissing && combo.Items.Count > 0 ? 0 : -1;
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

        bool historyWasEnabled = _cfg.EnableHistory;
        if (!_controller.ReplaceConfig(merged, out var applyError))
        {
            MessageBox.Show($"导入失败：{applyError}", "OCR+",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            _controller.SuspendHotkeysForSettings();
            return;
        }
        LoadConfig();
        // 导入配置会立即注册新热键；设置页仍打开，重新暂停以免拦截后续按键录制
        _controller.SuspendHotkeysForSettings();
        if (historyWasEnabled && !_controller.Config.EnableHistory && _controller.History.HasExistingData)
        {
            var clear = MessageBox.Show(
                "导入配置已关闭 OCR 历史记录写入。是否同时清除已有历史记录？\n选择「否」将保留在本机（仅停止写入）。",
                "OCR 历史记录", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (clear == MessageBoxResult.Yes)
            {
                if (!_controller.History.Clear(out var historyError))
                    MessageBox.Show($"清空历史记录失败：{historyError}", "OCR+", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            else
            {
                MessageBox.Show("历史记录已保留在本机（仅停止后续写入）。", "OCR+",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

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
            _localInstallMessage = "";
            string provider = OcrProfileCatalog.TryGetProvider(cfg.Ocr?.DefaultProfileId, out string p)
                ? p
                : OcrProfileCatalog.NormalizeProvider(cfg.OcrProvider) ?? "Baidu";
            OcrProviderCb.SelectedIndex = provider == "Local" ? 2 : provider == "Tencent" ? 1 : 0;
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
            ScreenshotTranslateHotkeyBox.Text = cfg.Hotkeys.ScreenshotTranslate;
            RepeatLastRegionHotkeyBox.Text = cfg.Hotkeys.RepeatLastRegion;
            ClipboardHotkeyBox.Text = cfg.Hotkeys.ClipboardOcr;
            TranslateHotkeyBox.Text = cfg.Hotkeys.TranslateSelection;

            AutoCopyCb.IsChecked = cfg.AutoCopyAfterOcr;
            ShowProgressHintCb.IsChecked = cfg.ShowProgressHint;
            EnableHistoryCb.IsChecked = cfg.EnableHistory;
            ConfirmLocalTranslationCb.IsChecked = cfg.ConfirmLocalOcrTranslation;
            ThemeCb.SelectedIndex = cfg.Theme == ThemeManager.Dark ? 2 : cfg.Theme == ThemeManager.Light ? 1 : 0;
            AutoStartCb.IsChecked = cfg.AutoStart;
            _pendingClearHistory = false;

            // R3 场景与备用接口
            SelectProfileOption(ScreenshotProductCb, cfg.Ocr?.ScreenshotProfileId ?? "");
            SelectProfileOption(ClipboardProductCb, cfg.Ocr?.ClipboardProfileId ?? "");
            SelectProfileOption(FallbackProductCb, cfg.Ocr?.FallbackProfileId ?? "", selectFirstWhenMissing: false);
            FallbackEnableCb.IsChecked = cfg.Ocr?.EnableFallback == true;
            FallbackProductCb.IsEnabled = cfg.Ocr?.EnableFallback == true && !_ocrTestBusy;
        }
        finally
        {
            _loadingUi = false;
        }

        OcrActionStatus.Text = "";
        UpdateOcrProductInfo();
        UpdateFallbackHint();
        UpdateHotkeyValidation();
    }

    /// <summary>按当前界面控件构建配置草稿（不修改运行中配置）。</summary>
    private AppConfig BuildDraft()
    {
        var draft = _cfg.Clone();
        string provider = OcrProviderCb.SelectedIndex == 2 ? "Local" : OcrProviderCb.SelectedIndex == 1 ? "Tencent" : "Baidu";
        var selectedDef = OcrProductCb.SelectedItem as OcrEndpointDefinition;
        string profileId = selectedDef?.Id
            ?? OcrProfileCatalog.ForProvider(provider)
            ?? OcrProfileCatalog.BaiduGeneralBasic;
draft.OcrProvider = provider;
        draft.Ocr.DefaultProfileId = profileId;
        draft.Ocr.ScreenshotProfileId = (ScreenshotProductCb.SelectedItem as ProfileOption)?.Id ?? "";
        draft.Ocr.ClipboardProfileId = (ClipboardProductCb.SelectedItem as ProfileOption)?.Id ?? "";
        draft.Ocr.FallbackProfileId = (FallbackProductCb.SelectedItem as ProfileOption)?.Id ?? "";
        draft.Ocr.EnableFallback = FallbackEnableCb.IsChecked == true;
        draft.TranslateProvider = TranslateProviderCb.SelectedIndex == 0 ? "Baidu" : "Tencent";

        draft.Baidu.OcrApiKey = BaiduOcrAk.Password.Trim();
        draft.Baidu.OcrSecretKey = BaiduOcrSk.Password.Trim();
        draft.Baidu.TranslateAppId = BaiduTranslateAppId.Text.Trim();
        draft.Baidu.TranslateSecretKey = BaiduTranslateSecret.Password.Trim();
        draft.Tencent.SecretId = TencentSid.Password.Trim();
        draft.Tencent.SecretKey = TencentSk.Password.Trim();

        draft.Hotkeys.ScreenshotOcr = ScreenshotHotkeyBox.Text.Trim();
        draft.Hotkeys.ScreenshotTranslate = ScreenshotTranslateHotkeyBox.Text.Trim();
        draft.Hotkeys.RepeatLastRegion = RepeatLastRegionHotkeyBox.Text.Trim();
        draft.Hotkeys.ClipboardOcr = ClipboardHotkeyBox.Text.Trim();
        draft.Hotkeys.TranslateSelection = TranslateHotkeyBox.Text.Trim();

        draft.AutoCopyAfterOcr = AutoCopyCb.IsChecked == true;
        draft.ShowProgressHint = ShowProgressHintCb.IsChecked == true;
        draft.EnableHistory = EnableHistoryCb.IsChecked == true;
        draft.ConfirmLocalOcrTranslation = ConfirmLocalTranslationCb.IsChecked == true;
        draft.Theme = SelectedTheme();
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
        Hotkeys = new { c.Hotkeys.ScreenshotOcr, c.Hotkeys.ScreenshotTranslate, c.Hotkeys.RepeatLastRegion, c.Hotkeys.ClipboardOcr, c.Hotkeys.TranslateSelection },
        c.AutoCopyAfterOcr,
        c.ShowProgressHint,
        c.EnableHistory,
        c.ConfirmLocalOcrTranslation,
        c.Theme,
        c.AutoStart,
    });

    private string SelectedTheme() => ThemeCb.SelectedIndex == 2 ? ThemeManager.Dark
        : ThemeCb.SelectedIndex == 1 ? ThemeManager.Light : ThemeManager.FollowSystem;

    private void ThemeCb_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi) return;
        ThemeManager.Apply(SelectedTheme());
    }

    private void Header_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        if (e.OriginalSource is System.Windows.Controls.Button) return;
        try { DragMove(); } catch { }
    }

    private void CloseWindow_Click(object sender, RoutedEventArgs e) => Close();

    private void OpenHelp_Click(object sender, RoutedEventArgs e)
    {
        string key = (sender as FrameworkElement)?.Tag as string ?? "quickstart";
        ShowHelp(key);
    }

    private void OcrProductDetail_Click(object sender, RoutedEventArgs e) => ShowHelp("ocr");

    private void ShowHelp(string sectionKey)
    {
        if (_helpWindow != null)
        {
            _helpWindow.SelectSection(sectionKey);
            _helpWindow.Activate();
            return;
        }
        _helpWindow = new HelpWindow(sectionKey) { Owner = this };
        _helpWindow.Closed += (_, _) => _helpWindow = null;
        _helpWindow.Show();
    }

    // ---------- 服务商 / OCR 产品切换 ----------

    private void UpdateOcrPanelVisibility()
    {
        bool isBaidu = OcrProviderCb.SelectedIndex == 0;
        bool isTencent = OcrProviderCb.SelectedIndex == 1;
        bool isLocal = OcrProviderCb.SelectedIndex == 2;
        BaiduOcrPanel.Visibility = isBaidu ? Visibility.Visible : Visibility.Collapsed;
        TencentOcrPanel.Visibility = isTencent ? Visibility.Visible : Visibility.Collapsed;
        LocalOcrPanel.Visibility = isLocal ? Visibility.Visible : Visibility.Collapsed;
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

        string provider = OcrProviderCb.SelectedIndex == 2 ? "Local" : OcrProviderCb.SelectedIndex == 1 ? "Tencent" : "Baidu";
        _localInstallMessage = "";
        PopulateOcrProducts(provider, null);
        OcrActionStatus.Text = "";
        UpdateOcrProductInfo();
        UpdateFallbackHint();
    }

    private void OcrProductCb_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi) return;
        OcrActionStatus.Text = "";
        UpdateOcrProductInfo();
        UpdateFallbackHint();
    }

    private void OcrKey_PasswordChanged(object sender, RoutedEventArgs e)
    {
        // 凭据变更后，按新凭据键计算的状态为“未测试”，此前验证结果也不再适用
        if (_loadingUi) return;
        OcrActionStatus.Text = "";
        UpdateOcrLastTestStatus();
        UpdateFallbackHint();
    }

    private void SceneProfile_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi) return;
        OcrActionStatus.Text = "";
        UpdateFallbackHint();
    }

    private void FallbackProduct_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi) return;
        OcrActionStatus.Text = "";
        UpdateFallbackHint();
    }

    private void FallbackEnable_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        bool enable = FallbackEnableCb.IsChecked == true;
        FallbackProductCb.IsEnabled = enable && !_ocrTestBusy;
        if (enable && FallbackProductCb.SelectedItem == null)
        {
            var def = OcrProductCb.SelectedItem as OcrEndpointDefinition;
            SelectProfileOption(FallbackProductCb, def?.Id ?? OcrProfileCatalog.BaiduGeneralBasic);
        }
        UpdateFallbackHint();
    }

    private void UpdateFallbackHint()
    {
        if (FallbackHintText == null || FallbackEnableCb == null) return;
        var draft = BuildDraft();
        if (!draft.Ocr.EnableFallback)
        {
            FallbackHintText.Text = "";
            FallbackHintText.Visibility = Visibility.Collapsed;
            return;
        }
        FallbackHintText.Visibility = Visibility.Visible;
        if (string.IsNullOrWhiteSpace(draft.Ocr.FallbackProfileId))
        {
            FallbackHintText.Text = "已启用备用接口但尚未选择备用产品，请选择后再保存。";
            return;
        }

        string fbDisplay = OcrProfileCatalog.FullDisplayName(draft.Ocr.FallbackProfileId);
        bool cross = OcrProfileResolver.IsCrossProviderFallback(draft);
        string text;
        if (OcrProfileCatalog.IsLocalProfile(draft.Ocr.FallbackProfileId))
        {
            text = $"备用：{fbDisplay}（本机离线，不上传、无费用；本地错误不会切云端；仅主接口额度/配额错误时最多切换一次）";
        }
        else
        {
            text = $"备用：{fbDisplay}（仅额度/配额错误时最多切换一次，可能产生额外费用）";
            if (cross) text += "\n跨服务商：切换时会再次上传图片，保存前需确认。";
        }

        var providers = new HashSet<string>(StringComparer.Ordinal);
        foreach (string id in OcrProfileResolver.ResolveEffectivePrimaryIds(draft))
            if (OcrProfileCatalog.TryGetProvider(id, out string p)) providers.Add(p);
        if (OcrProfileCatalog.TryGetProvider(draft.Ocr.FallbackProfileId, out string fbProvider))
            providers.Add(fbProvider);
        if (providers.Contains("Baidu") &&
            (string.IsNullOrWhiteSpace(draft.Baidu.OcrApiKey) || string.IsNullOrWhiteSpace(draft.Baidu.OcrSecretKey)))
            text += "\n注意：百度 OCR 凭据尚未填写完整。";
        if (providers.Contains("Tencent") &&
            (string.IsNullOrWhiteSpace(draft.Tencent.SecretId) || string.IsNullOrWhiteSpace(draft.Tencent.SecretKey)))
            text += "\n注意：腾讯云 SecretId / SecretKey 尚未填写完整。";
        FallbackHintText.Text = text;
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
            ThemeManager.SetForeground(OcrLastTestText, "TextMuted");
            return;
        }

        ValidateOcrBtn.Content = "验证凭据";
        TestOcrProfileBtn.Content = "测试此接口";
        ValidateOcrBtn.ToolTip = "仅验证凭据有效性，不执行识别";
        TestOcrProfileBtn.ToolTip = "使用内置文字样图实际调用所选产品，可能计费";
        OcrBillingBtn.Visibility = Visibility.Visible;
        OcrDocBtn.Visibility = Visibility.Visible;

        if (def.Provider == "Local")
        {
            var info = LocalOcrComponent.Inspect();
            bool dirExists = Directory.Exists(info.Directory);
            string state = info.Valid
                ? $"已安装 v{info.ComponentVersion}（完整校验在验证/测试/识别时执行）"
                : $"未安装：{info.Error}";
            string installMsg = string.IsNullOrWhiteSpace(_localInstallMessage) ? "" : "\n" + _localInstallMessage;
            LocalOcrInfoText.Text = $"组件目录：{info.Directory}\n状态：{state}{installMsg}";
            InstallOfflineComponentBtn.Content = _localInstallBusy
                ? "取消下载"
                : (dirExists ? "重新下载安装组件" : "下载并安装组件");
            InstallOfflineComponentBtn.IsEnabled = !_ocrTestBusy;
            UninstallOfflineComponentBtn.IsEnabled = !_ocrTestBusy && !_localInstallBusy && dirExists;
            ValidateOcrBtn.IsEnabled = !_ocrTestBusy && !_localInstallBusy;
            TestOcrProfileBtn.IsEnabled = !_ocrTestBusy && !_localInstallBusy;
            OcrProductInfoText.Text = "本地 OCR（离线） · PP-OCRv6 small\nPaddleOCR + ONNX Runtime CPU，本机识别不上传图片";
            ValidateOcrBtn.Content = "验证组件";
            TestOcrProfileBtn.Content = "测试本地组件";
            ValidateOcrBtn.ToolTip = "校验离线 OCR 组件版本与模型 SHA-256（不加载模型、不联网）";
            TestOcrProfileBtn.ToolTip = "校验组件并用内置样图执行一次本地识别（无网络、无费用）";
            OcrBillingBtn.Visibility = Visibility.Collapsed;
            OcrDocBtn.Visibility = Visibility.Collapsed;
            UpdateOcrLastTestStatus();
            return;
        }

        string lang = (def.Languages ?? "").Split('；')[0].Split(';')[0];
        if (lang.Length > 34) lang = lang[..34] + "…";
        string coord = def.SupportsCoordinates ? "含位置坐标（仅输出纯文本）" : "仅输出纯文本";
        OcrProductInfoText.Text = $"{OcrProfileCatalog.ProviderDisplayName(def.Provider)} · {def.DisplayName}\n{lang}｜{coord}";
        UpdateOcrLastTestStatus();
    }

    private void UpdateOcrLastTestStatus()
    {
        var def = OcrProductCb.SelectedItem as OcrEndpointDefinition;
        if (def == null)
        {
            OcrLastTestText.Text = "最近测试状态：未测试";
            ThemeManager.SetForeground(OcrLastTestText, "TextMuted");
            return;
        }

        var draft = BuildDraft();
        string key = OcrTestStatusStore.BuildKey(def, draft);
        var status = OcrTestStatusStore.Get(key);
        if (status == null)
        {
            OcrLastTestText.Text = def.Provider == "Local"
                ? "最近测试状态：未测试（验证/测试仅在需要时加载组件，不影响保存）"
                : "最近测试状态：未测试（切换接口或修改凭据后需重新测试）";
            ThemeManager.SetForeground(OcrLastTestText, "TextMuted");
            return;
        }

        string time = status.Timestamp.ToString("MM-dd HH:mm:ss");
        string result = status.Passed ? "通过" : "未通过";
        string msg = string.IsNullOrWhiteSpace(status.Message) ? "" : $"：{status.Message}";
        OcrLastTestText.Text = $"最近测试状态：{result}（{time}）{msg}";
        ThemeManager.SetForeground(OcrLastTestText, status.Passed ? "Success" : "Danger");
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
        var rawKey = e.Key;
        var key = rawKey switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            Key.DeadCharProcessed => e.DeadCharProcessedKey,
            _ => rawKey,
        };

        if (key is Key.Escape or Key.Back or Key.Delete)
        {
            box.Text = "";
            UpdateHotkeyValidation();
            return;
        }
        if (key is Key.None or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
            return; // 单独的修饰键不作为结果
        if (e.IsRepeat) return;

        var mods = Keyboard.Modifiers;
        if (rawKey == Key.System) mods |= ModifierKeys.Alt; // Alt 组合在 WPF 中上报为 Key.System
        string combo = HotkeyManager.FormatCombo(mods, key);
        if (combo.Length == 0) return;
        box.Text = combo;
        UpdateHotkeyValidation();
    }

    private string? ValidateHotkeyDraft() => HotkeyManager.Validate(new[]
    {
        ("截图识别", ScreenshotHotkeyBox.Text.Trim()),
        ("截图翻译", ScreenshotTranslateHotkeyBox.Text.Trim()),
        ("重新识别上次区域", RepeatLastRegionHotkeyBox.Text.Trim()),
        ("剪贴板图片识别", ClipboardHotkeyBox.Text.Trim()),
        ("划词翻译", TranslateHotkeyBox.Text.Trim()),
    });

    private void UpdateHotkeyValidation()
    {
        if (HotkeyStatusText == null) return;
        string? error = ValidateHotkeyDraft();
        if (error == null)
        {
            HotkeyStatusText.Text = "";
            HotkeyStatusText.Visibility = Visibility.Collapsed;
        }
        else
        {
            HotkeyStatusText.Text = error;
            HotkeyStatusText.Visibility = Visibility.Visible;
        }
    }

    // ---------- OCR 凭据验证 / 接口测试 ----------

    private IOcrProvider? CreateUiOcrProvider(OcrEndpointDefinition def)
    {
        if (def.Provider == "Local")
            return new LocalOcrProvider(def);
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
        ScreenshotProductCb.IsEnabled = !busy;
        ClipboardProductCb.IsEnabled = !busy;
        FallbackEnableCb.IsEnabled = !busy;
        FallbackProductCb.IsEnabled = !busy && FallbackEnableCb.IsChecked == true;
        if (InstallOfflineComponentBtn != null)
            InstallOfflineComponentBtn.IsEnabled = !busy && !_localInstallBusy;
        if (UninstallOfflineComponentBtn != null)
            UninstallOfflineComponentBtn.IsEnabled = !busy && !_localInstallBusy &&
                Directory.Exists(LocalOcrComponent.ResolveDirectory());
        if (statusText != null)
        {
            OcrActionStatus.Text = statusText;
            ThemeManager.SetForeground(OcrActionStatus, "TextMuted");
        }
    }

    private async void ValidateOcr_Click(object sender, RoutedEventArgs e)
    {
        if (_ocrTestBusy || _localInstallBusy) return;
        if (OcrProductCb.SelectedItem is not OcrEndpointDefinition def)
        {
            OcrActionStatus.Text = "请先选择 OCR 产品接口";
            ThemeManager.SetForeground(OcrActionStatus, "Danger");
            return;
        }
        var provider = CreateUiOcrProvider(def);
        if (provider == null) return;

        bool local = def.Provider == "Local";
        SetOcrTestBusy(true, local ? "正在校验离线 OCR 组件…" : "正在验证凭据…");
        try
        {
            // 只验证凭据/组件有效性，不执行识别、不写入接口测试状态
            string msg = await provider.ValidateCredentialsAsync(CancellationToken.None);
            OcrActionStatus.Text = (local ? "✓ 组件校验通过：" : "✓ 凭据验证通过：") + msg;
            ThemeManager.SetForeground(OcrActionStatus, "Success");
        }
        catch (Exception ex)
        {
            OcrActionStatus.Text = (local ? "✗ 组件校验失败：" : "✗ 凭据验证失败：") + ex.Message;
            ThemeManager.SetForeground(OcrActionStatus, "Danger");
        }
        finally
        {
            SetOcrTestBusy(false);
            UpdateOcrLastTestStatus();
        }
    }

    private async void TestOcrProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_ocrTestBusy || _localInstallBusy) return;
        if (OcrProductCb.SelectedItem is not OcrEndpointDefinition def)
        {
            OcrActionStatus.Text = "请先选择 OCR 产品接口";
            ThemeManager.SetForeground(OcrActionStatus, "Danger");
            return;
        }

        bool local = def.Provider == "Local";
        if (!local)
        {
            var confirm = MessageBox.Show(
                $"「测试此接口」将使用内置文字样图向 {OcrProfileCatalog.ProviderDisplayName(def.Provider)} 的「{def.DisplayName}」发起一次真实识别调用，可能产生费用（免费额度与计费以服务商账号为准）。\n\n是否继续？",
                "测试此接口", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes) return;
        }

        var provider = CreateUiOcrProvider(def);
        if (provider == null) return;

        var draft = BuildDraft();
        string key = OcrTestStatusStore.BuildKey(def, draft);

        SetOcrTestBusy(true, local ? "正在测试本地离线 OCR 组件…" : "正在调用所选接口测试…");
        try
        {
            string msg = await provider.TestProfileAsync(OcrTestSample.Png, CancellationToken.None);
            OcrTestStatusStore.MarkPassed(key, msg);
            OcrActionStatus.Text = "✓ " + msg;
            ThemeManager.SetForeground(OcrActionStatus, "Success");
        }
        catch (Exception ex)
        {
            OcrTestStatusStore.MarkFailed(key, ex.Message);
            OcrActionStatus.Text = (local ? "✗ 本地组件测试失败：" : "✗ 接口测试失败：") + ex.Message;
            ThemeManager.SetForeground(OcrActionStatus, "Danger");
        }
        finally
        {
            SetOcrTestBusy(false);
            UpdateOcrLastTestStatus();
        }
    }

    // ---------- 离线 OCR 组件下载安装 / 卸载 ----------

    private async void InstallOfflineComponent_Click(object sender, RoutedEventArgs e)
    {
        if (_localInstallBusy)
        {
            try { _localInstallCts?.Cancel(); } catch { }
            return;
        }
        if (_ocrTestBusy) return;

        _localInstallBusy = true;
        _localInstallCts = new CancellationTokenSource();
        _lastInstallProgressTick = 0;
        _localInstallMessage = "准备下载离线 OCR 组件…";
        UpdateOcrProductInfo();
        try
        {
            // 释放可能已加载的本地 OCR 模型会话，避免文件占用
            ProviderFactory.ResetCache();
            _localInstallMessage = "正在连接 GitHub Release 下载离线 OCR 组件…";
            UpdateOcrProductInfo();
            var progress = new Progress<OfflineOcrInstallProgress>(p =>
            {
                if (!_localInstallBusy || _localInstallCts?.IsCancellationRequested == true) return;
                long now = Environment.TickCount64;
                bool done = p.TotalBytes > 0 && p.BytesReceived >= p.TotalBytes;
                if (!done && now - _lastInstallProgressTick < 150) return;
                _lastInstallProgressTick = now;
                _localInstallMessage = p.TotalBytes > 0
                    ? $"正在下载离线 OCR 组件：{p.BytesReceived / 1048576.0:F1} / {p.TotalBytes / 1048576.0:F1} MB（{p.BytesReceived * 100.0 / p.TotalBytes:F0}%）"
                    : $"正在下载离线 OCR 组件：{p.BytesReceived / 1048576.0:F1} MB";
                UpdateOcrProductInfo();
            });
            var result = await OfflineOcrInstaller.InstallAsync(progress, _localInstallCts.Token);
            _localInstallMessage = result.Ok
                ? "下载并安装成功：" + result.Message + " 请点击「验证组件」或「测试本地组件」确认。"
                : (result.Cancelled ? "已取消下载安装。" : "安装失败：" + result.Message);
        }
        catch (Exception ex)
        {
            _localInstallMessage = "安装失败：" + ex.Message;
        }
        finally
        {
            _localInstallBusy = false;
            try { _localInstallCts?.Dispose(); } catch { }
            _localInstallCts = null;
            UpdateOcrProductInfo();
        }
    }

    private void UninstallOfflineComponent_Click(object sender, RoutedEventArgs e)
    {
        if (_localInstallBusy || _ocrTestBusy) return;
        string dir = LocalOcrComponent.ResolveDirectory();
        if (!Directory.Exists(dir))
        {
            _localInstallMessage = "未安装离线 OCR 组件。";
            UpdateOcrProductInfo();
            return;
        }
        var confirm = MessageBox.Show(
            $"确定卸载离线 OCR 组件？\n\n将删除文件夹：\n{dir}\n\n（包含模型、运行库与许可文件；不会删除程序配置）\n基础版 OCRPlus.exe 仍可正常启动，已保存的本地 OCR 设置保持不变。",
            "卸载离线 OCR 组件", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        ProviderFactory.ResetCache();
        var result = OfflineOcrInstaller.Uninstall();
        _localInstallMessage = result.Ok ? "离线 OCR 组件已卸载。" : "卸载失败：" + result.Message;
        UpdateOcrProductInfo();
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
        ThemeManager.SetForeground(status, "TextMuted");
        try
        {
            var result = await test();
            status.Text = "✓ " + result;
            ThemeManager.SetForeground(status, "Success");
        }
        catch (Exception ex)
        {
            status.Text = "✗ " + ex.Message;
            ThemeManager.SetForeground(status, "Danger");
        }
    }

    // ---------- 保存 / 取消 / 恢复默认 ----------
    private void Save_Click(object sender, RoutedEventArgs e)
    {
        // 在草稿上编辑，提交成功前不修改运行中的配置
        var draft = BuildDraft();

        string? hotkeyError = ValidateHotkeyDraft();
        UpdateHotkeyValidation();
        if (hotkeyError != null)
        {
            MessageBox.Show(hotkeyError, "OCR+", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (draft.Ocr.EnableFallback && string.IsNullOrWhiteSpace(draft.Ocr.FallbackProfileId))
        {
            MessageBox.Show("已启用备用接口，请先选择备用产品。", "OCR+",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // R2/R3 保存门禁：默认/场景/备用接口及对应凭据变更后，必须先通过“测试此接口”
        string? gateReason = OcrTestStatusStore.GetSaveBlockReason(_cfg, draft);
        if (gateReason != null)
        {
            MessageBox.Show(gateReason, "OCR+", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // R3：启用/变更备用接口前展示图片接收方与可能的额外费用；跨服务商需明确同意再次上传
        bool fallbackChanged = !_cfg.Ocr.EnableFallback
            || _cfg.Ocr.FallbackProfileId != draft.Ocr.FallbackProfileId
            || _cfg.Ocr.DefaultProfileId != draft.Ocr.DefaultProfileId
            || _cfg.Ocr.ScreenshotProfileId != draft.Ocr.ScreenshotProfileId
            || _cfg.Ocr.ClipboardProfileId != draft.Ocr.ClipboardProfileId;
        if (draft.Ocr.EnableFallback && fallbackChanged)
        {
            string fbDisplay = OcrProfileCatalog.FullDisplayName(draft.Ocr.FallbackProfileId);
            bool cross = OcrProfileResolver.IsCrossProviderFallback(draft);
            string msg;
            if (OcrProfileCatalog.IsLocalProfile(draft.Ocr.FallbackProfileId))
            {
                msg = $"启用备用接口后，当主接口明确返回已核实的额度/配额错误码时，程序会改用：\n{fbDisplay}\n\n" +
                      "本地离线 OCR 在本机识别，不上传图片、不产生云端费用。\n\n是否启用？";
            }
            else
            {
                msg = $"启用备用接口后，当主接口明确返回已核实的额度/配额错误码时，程序会把当前图片再次发送给：\n{fbDisplay}\n\n" +
                      "这可能产生额外费用；免费额度用完后服务商也可能直接计费，不保证“用尽即切换”。" +
                      (cross
                          ? "\n\n备用接口与当前主接口/场景接口属于不同服务商，图片将再次上传给该服务商。是否明确同意并启用？"
                          : "\n\n是否启用？");
            }
            var confirm = MessageBox.Show(msg, "启用备用接口", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes) return;
        }

        // 热键校验（内部重复/系统冲突）与配置保存在这里统一处理；失败自动恢复旧注册与旧配置
        if (!_controller.TryApplySettings(draft, out var error))
        {
            // 保存失败时 TryApplySettings 会恢复旧热键；设置页仍打开，重新暂停以免旧热键拦截录制
            MessageBox.Show(error, "OCR+", MessageBoxButton.OK, MessageBoxImage.Warning);
            _controller.SuspendHotkeysForSettings();
            return;
        }
        _themeSaved = true;
        if (_pendingClearHistory)
        {
            _pendingClearHistory = false;
            if (!_controller.History.Clear(out var historyError))
                MessageBox.Show($"清空历史记录失败：{historyError}", "OCR+",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        Close();
    }

    private void HistoryCb_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        if (EnableHistoryCb.IsChecked == true)
        {
            _pendingClearHistory = false;
            return;
        }
        if (!_controller.History.HasExistingData)
        {
            _pendingClearHistory = false;
            return;
        }
        var choice = MessageBox.Show(
            $"已关闭 OCR 历史记录写入。是否同时清除已有的 {_controller.History.Count} 条历史记录？\n\n" +
            "选择「是」：清空已有记录；选择「否」：保留在本机（仅停止写入）；选择「取消」：保持开启。",
            "OCR 历史记录", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
        if (choice == MessageBoxResult.Yes)
        {
            _pendingClearHistory = true;
        }
        else if (choice == MessageBoxResult.No)
        {
            _pendingClearHistory = false;
            MessageBox.Show(
                "历史记录已保留在本机，仅停止后续写入（点击「保存并应用」后生效）。可随时在设置或托盘历史窗口中清空。",
                "OCR+", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        else
        {
            _loadingUi = true;
            try { EnableHistoryCb.IsChecked = true; }
            finally { _loadingUi = false; }
        }
    }

    private void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        var history = _controller.History;
        if (!history.HasExistingData)
        {
            MessageBox.Show("暂无历史记录。", "OCR+", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var confirm = MessageBox.Show(
            "确定清空全部 OCR 历史记录？此操作不可撤销。",
            "清空历史记录", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;
        if (!history.Clear(out var error))
        {
            MessageBox.Show($"清空历史记录失败：{error}", "OCR+", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        _pendingClearHistory = false;
        MessageBox.Show("历史记录已清空。", "OCR+", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        // 只重置界面草稿，不直接修改运行中的配置；点击保存后才生效
        ApplyConfigToUi(ConfigService.CreateDefault());
        IncludeKeysCb.IsChecked = false;
        ThemeManager.Apply(ThemeManager.FollowSystem);
    }
}