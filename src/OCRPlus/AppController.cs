using System.Windows;
using System.Windows.Interop;
using OCRPlus.Providers;
using OCRPlus.Services;
using OCRPlus.Windows;
using Application = System.Windows.Application;
using MessageBox = System.Windows.MessageBox;

namespace OCRPlus;

/// <summary>
/// 应用编排中心：托盘、全局热键、各功能入口。
/// 主窗口隐藏，常驻托盘；所有功能由热键 / 托盘菜单触发。
/// OCR 请求调度由 OcrService 负责，翻译请求与划词等待由 TranslationService 负责。
/// 启动时先解析配置（C1/R1）：主配置不可用时通过恢复窗口由用户确认恢复/导入/重置。
/// </summary>
public sealed class AppController : IDisposable
{
    private const int WmHotkey = 0x0312;

    public AppConfig Config { get; private set; } = new();

    private HwndSource? _hotkeyHost;
    private HotkeyManager? _hotkeys;
    private HotkeySet? _hotkeySet;
    private TrayService? _tray;
    private readonly OcrService _ocrService = new();
    private readonly TranslationService _translationService = new();
    private SettingsWindow? _settingsWindow;
    private TranslateWindow? _translateWindow;
    private CancellationTokenSource? _selectionCts;
    private bool _overlayOpen;

    public AppController()
    {
    }

    public void Start()
    {
        var load = ConfigService.LoadMain(AppPaths.ConfigDir);
        AppConfig? resolved = ResolveStartupConfig(load);
        if (resolved == null)
        {
            Shutdown();
            return;
        }

        Config = resolved;
        InitializeRuntime();
        AutoStartService.Apply(Config.AutoStart);
        RegisterHotkeysAtStartup();

        if (!Config.FirstRunDone)
        {
            Config.FirstRunDone = true;
            try
            {
                ConfigService.Save(Config, AppPaths.ConfigDir);
            }
            catch (Exception ex)
            {
                DiagLog.Log("config_save", errorCode: ex.GetType().Name);
            }
            new FirstRunWindow(this).Show();
        }
    }

    /// <summary>
    /// 解析启动配置（C1.1）：
    /// - 主配置可读：直接使用（旧版配置已在 LoadMain 内迁移并按原子方式保存）；
    /// - 主配置缺失且没有任何配置（全新安装）：正常初始化默认配置；
    /// - 主配置缺失/损坏且发现旧备份或旧目录配置：显示恢复窗口，由用户确认来源后才恢复；
    /// - 版本/接口不受支持：显示明确错误，不静默回退旧备份，由用户导入或重置。
    /// </summary>
    private AppConfig? ResolveStartupConfig(ConfigLoadResult load)
    {
        if (load.Status == ConfigLoadStatus.Ok && load.Config != null)
        {
            if (!string.IsNullOrEmpty(load.Warning))
                MessageBox.Show(load.Warning, "OCR+", MessageBoxButton.OK, MessageBoxImage.Warning);
            return load.Config;
        }

        List<RecoveryCandidate> candidates = new();
        if (load.Status is ConfigLoadStatus.Missing or ConfigLoadStatus.Corrupt)
            candidates = ConfigService.FindRecoveryCandidates(AppPaths.ConfigDir, AppPaths.AppDataDir);

        if (load.Status == ConfigLoadStatus.Missing && candidates.Count == 0)
            return ConfigService.CreateDefault();

        var win = new ConfigRecoveryWindow(load, candidates);
        if (win.ShowDialog() == true && win.ResultConfig != null)
            return win.ResultConfig;
        return null;
    }

    private void InitializeRuntime()
    {
        // 隐藏的 hwnd，用于接收全局热键消息
        var parameters = new HwndSourceParameters("OCRPlusHotkeyHost")
        {
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP
            Width = 0,
            Height = 0,
        };
        _hotkeyHost = new HwndSource(parameters);
        _hotkeyHost.AddHook(WndProc);
        _hotkeys = new HotkeyManager(_hotkeyHost.Handle);
        _hotkeySet = new HotkeySet(_hotkeys);

        _tray = new TrayService(
            screenshotOcr: ScreenshotOcr,
            clipboardOcr: ClipboardOcr,
            translateSelection: TranslateSelection,
            openSettings: OpenSettings,
            exit: Shutdown);
    }

    /// <summary>
    /// 设置页保存与导入配置的统一入口：
    /// 先校验并切换热键（内部重复/系统冲突在 HotkeySet 内校验），再保存配置；
    /// 任一步失败都恢复旧热键注册并保持旧配置不变。
    /// </summary>
    public bool TryApplySettings(AppConfig draft, out string error)
    {
        error = string.Empty;
        var old = Config;
        if (_hotkeySet == null)
        {
            error = "应用尚未初始化";
            return false;
        }

        if (!_hotkeySet.TryReplace(BuildHotkeyBindings(draft), out error))
            return false; // 旧注册保持不变（TryReplace 内部已回滚）

        try
        {
            ConfigService.Save(draft, AppPaths.ConfigDir);
        }
        catch (Exception ex)
        {
            DiagLog.Log("config_save", errorCode: ex.GetType().Name);
            _hotkeySet.TryReplace(BuildHotkeyBindings(old), out _); // 恢复旧注册
            error = $"保存配置失败：{ex.Message}";
            return false;
        }

        bool credentialsChanged = CredentialsChanged(old, draft);
        Config = draft;
        AutoStartService.Apply(Config.AutoStart);
        if (credentialsChanged) ProviderFactory.ResetCache();
        return true;
    }

    /// <summary>导入配置后调用：替换当前配置并立即生效（同时让旧鉴权状态失效）。</summary>
    public bool ReplaceConfig(AppConfig cfg, out string error)
    {
        bool ok = TryApplySettings(cfg, out error);
        if (ok)
        {
            ProviderFactory.ResetCache();
            // 导入配置不继承本机之前的接口测试状态
            OcrTestStatusStore.Clear();
        }
        return ok;
    }

    public void Toast(string text) => _tray?.Toast("OCR+", text);

    // ---------- 功能入口 ----------

    /// <summary>F4 截图识别：全屏遮罩框选 → OCR → 悬浮窗 / 自动复制。</summary>
    public void ScreenshotOcr()
    {
        if (_overlayOpen) return;
        var overlay = new ScreenshotOverlayWindow();
        _overlayOpen = true;
        overlay.Closed += (_, _) => _overlayOpen = false;
        overlay.RegionSelected += async (_, e) => await StartOcrAsync(e.ImagePng, e.ScreenBounds);
        overlay.Show();
        overlay.Activate();
    }

    /// <summary>剪贴板图片识别：无需重新截图（未取得有效图片时不启动新任务）。</summary>
    public void ClipboardOcr()
    {
        var png = ClipboardService.GetImagePng();
        if (png == null)
        {
            Toast("剪贴板中没有图片");
            return;
        }
        _ = StartOcrAsync(png, null);
    }

    /// <summary>
    /// 划词翻译：模拟 Ctrl+C 取选中文本 → 翻译悬浮窗。
    /// 使用可取消的异步等待（不阻塞 UI 线程），剪贴板访问保持在 UI/STA 线程；
    /// 复制超时、文本为空或请求被新请求替代时不发送翻译请求。
    /// </summary>
    public async void TranslateSelection()
    {
        var cts = new CancellationTokenSource();
        var previous = Interlocked.Exchange(ref _selectionCts, cts);
        previous?.Cancel();

        try
        {
            var capture = await TranslationService.CaptureSelectionAsync(
                ClipboardService.GetSequenceNumber,
                SimulateCtrlC,
                ClipboardService.GetText,
                cts.Token);

            if (!ReferenceEquals(cts, _selectionCts)) return; // 已有更新的划词请求
            if (capture.Status == "cancelled") return;
            if (!capture.Succeeded || string.IsNullOrWhiteSpace(capture.Text))
            {
                Toast("未检测到选中的文本，请先在任意程序中选中文字");
                return;
            }
            TranslateText(capture.Text!, null);
        }
        catch (Exception ex)
        {
            DiagLog.Log("selection", errorCode: ex.GetType().Name);
            MessageBox.Show("划词失败，请重试", "OCR+",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>
    /// 用原生 keybd_event 模拟 Ctrl+C。
    /// 用户按热键（如 Ctrl+Shift+D）时 Shift 仍物理按下，若带着 Shift 发 Ctrl+C，
    /// 很多程序不识别为复制（收到 Ctrl+Shift+C）。因此先把按着的 Shift/Alt 抬起。
    /// 注意：发送后【不恢复】按下——恢复会导致 Shift 卡在按下状态（若用户已松手），
    /// 污染后续的文本选择（shift-click 延伸选区）。修饰键在用户下次按下时自然重新同步。
    /// </summary>
    private static void SimulateCtrlC()
    {
        const uint KeyEventFKeyUp = 0x0002;

        if (IsKeyDown(0x10)) KeybdEvent(0x10, 0, KeyEventFKeyUp, UIntPtr.Zero);   // Shift 抬起
        if (IsKeyDown(0x12)) KeybdEvent(0x12, 0, KeyEventFKeyUp, UIntPtr.Zero);   // Alt 抬起

        KeybdEvent(0x11, 0, 0, UIntPtr.Zero);                 // Ctrl 按下
        KeybdEvent(0x43, 0, 0, UIntPtr.Zero);                 // 'C' 按下
        KeybdEvent(0x43, 0, KeyEventFKeyUp, UIntPtr.Zero);    // 'C' 抬起
        KeybdEvent(0x11, 0, KeyEventFKeyUp, UIntPtr.Zero);    // Ctrl 抬起
    }

    private static bool IsKeyDown(int vk) =>
        (GetAsyncKeyState(vk) & 0x8000) != 0;

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "keybd_event")]
    private static extern void KeybdEvent(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    /// <summary>
    /// 翻译一段文本，显示在翻译悬浮窗（用于划词与识别结果翻译）。
    /// 翻译窗为单例复用：每次直接更新内容，从根上避免多窗口并存/旧内容残留。
    /// </summary>
    public void TranslateText(string text, System.Drawing.Rectangle? anchor)
    {
        try
        {
            if (_translateWindow == null)
            {
                _translateWindow = new TranslateWindow(this);
                _translateWindow.Closed += (_, _) => _translateWindow = null;
            }
            DiagLog.Log("translate_request", length: text.Length);
            _ = _translateWindow.ShowWithAsync(text, anchor);
        }
        catch (Exception ex)
        {
            DiagLog.Log("translate_request", errorCode: ex.GetType().Name);
            MessageBox.Show("翻译失败，请重试", "OCR+",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    public void OpenSettings()
    {
        if (_settingsWindow != null)
        {
            _settingsWindow.Activate();
            return;
        }
        _settingsWindow = new SettingsWindow(this);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    // ---------- 内部实现 ----------

    private async Task StartOcrAsync(byte[] png, System.Drawing.Rectangle? anchor)
    {
        // 请求开始时保存剪贴板序号，用于自动复制前判断期间是否有其它复制
        uint clipboardSequence = ClipboardService.GetSequenceNumber();
        var provider = ProviderFactory.CreateOcrProvider(Config);
        var request = _ocrService.Start(png, provider);
        var result = await request.Task;

        // 只有最新有效任务可以显示结果、报错、自动复制（迟到/被替代的结果直接丢弃）
        if (!_ocrService.IsCurrent(request.Id)) return;

        switch (result.Outcome)
        {
            case OcrOutcome.Success:
                if (Config.AutoCopyAfterOcr)
                {
                    var status = ClipboardService.TrySetTextIfUnchanged(result.Text, clipboardSequence);
                    if (status == ClipboardWriteStatus.Written)
                        return; // 自动复制静默完成
                    // 剪贴板已被其它操作更新或写入失败：保留当前剪贴板内容，用结果窗展示文本供手动复制
                    new ResultWindow(this).ShowText(result.Text, anchor);
                }
                else
                {
                    new ResultWindow(this).ShowText(result.Text, anchor);
                }
                break;
            case OcrOutcome.Empty:
                new ResultWindow(this).ShowMessage("未识别到文字，请换一个区域重试。");
                break;
            case OcrOutcome.Timeout:
                new ResultWindow(this).ShowMessage("识别超时，请重试。");
                break;
            case OcrOutcome.Error:
                new ResultWindow(this).ShowMessage($"识别失败：{result.ErrorMessage}");
                break;
            case OcrOutcome.Cancelled:
                break; // 取消/被替代：不弹窗、不报错、不写剪贴板
        }
    }

    private List<(string Name, string Combo, Action Action)> BuildHotkeyBindings(AppConfig cfg) => new()
    {
        ("截图识别", cfg.Hotkeys.ScreenshotOcr, ScreenshotOcr),
        ("剪贴板图片识别", cfg.Hotkeys.ClipboardOcr, ClipboardOcr),
        ("划词翻译", cfg.Hotkeys.TranslateSelection, TranslateSelection),
    };

    private void RegisterHotkeysAtStartup()
    {
        if (_hotkeySet == null) return;
        bool allOk = _hotkeySet.ApplyInitial(BuildHotkeyBindings(Config), out var errors);
        if (!allOk && errors.Count > 0)
        {
            MessageBox.Show(string.Join("\n", errors), "OCR+",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static bool CredentialsChanged(AppConfig a, AppConfig b)
    {
        return a.OcrProvider != b.OcrProvider
            || a.Ocr.DefaultProfileId != b.Ocr.DefaultProfileId
            || a.TranslateProvider != b.TranslateProvider
            || a.Baidu.OcrApiKey != b.Baidu.OcrApiKey
            || a.Baidu.OcrSecretKey != b.Baidu.OcrSecretKey
            || a.Baidu.TranslateAppId != b.Baidu.TranslateAppId
            || a.Baidu.TranslateSecretKey != b.Baidu.TranslateSecretKey
            || a.Tencent.SecretId != b.Tencent.SecretId
            || a.Tencent.SecretKey != b.Tencent.SecretKey;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey)
        {
            handled = _hotkeys?.OnHotKeyMessage(wParam.ToInt32()) ?? false;
        }
        return IntPtr.Zero;
    }

    public void Shutdown()
    {
        _selectionCts?.Cancel();
        _ocrService.Dispose();
        _translationService.Dispose();
        _hotkeySet?.Dispose();
        _hotkeys?.Dispose();
        _tray?.Dispose();
        Application.Current.Shutdown();
    }

    public void Dispose()
    {
        _hotkeySet?.Dispose();
        _hotkeys?.Dispose();
        _hotkeyHost?.Dispose();
        _ocrService.Dispose();
        _translationService.Dispose();
    }
}