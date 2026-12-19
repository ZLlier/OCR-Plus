using System.Drawing;
using System.Windows;
using System.Windows.Interop;
using OCRPlus.Providers;
using OCRPlus.Services;
using OCRPlus.Windows;
using Application = System.Windows.Application;
using MessageBox = System.Windows.MessageBox;

namespace OCRPlus;

internal enum OcrActionKind
{
    ScreenshotOcr,
    ClipboardOcr,
    ScreenshotTranslate,
    RepeatLastRegion,
}

internal sealed record OcrTaskContext(byte[] ImagePng, Rectangle? Anchor, OcrActionKind Action);

/// <summary>
/// 应用编排中心：托盘、全局热键、各功能入口。
/// 主窗口隐藏，常驻托盘；所有功能由热键 / 托盘菜单触发。
/// OCR 请求调度由 OcrService 负责（含 R3 场景路由/备用切换），翻译请求与划词等待由 TranslationService 负责。
/// F2 截图翻译复用框选、OCR 与翻译窗；v1.4.0 进度提示由 OcrProgressSession 控制。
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
    private readonly ScreenshotRegionService _screenshotRegion;
    private readonly Func<string, bool> _confirmTranslationUpload;
    private readonly Func<AppConfig, ITranslateProvider> _translateProviderFactory;
    private SettingsWindow? _settingsWindow;
    private bool _settingsHotkeysSuspended;
    private HistoryWindow? _historyWindow;
    private TranslateWindow? _translateWindow;
    private CancellationTokenSource? _selectionCts;
    private bool _overlayOpen;

    private sealed class ProgressSlot
    {
        public OcrTaskContext Context = null!;
        public OcrProgressWindow? Window;
        public OcrProgressSession? Session;
    }

    private ProgressSlot? _activeProgress;

    public HistoryService History { get; }

    public AppController()
        : this(new ScreenshotRegionService(), new HistoryService(), null, null)
    {
    }

    internal AppController(ScreenshotRegionService screenshotRegion, HistoryService? history = null,
        Func<string, bool>? confirmTranslationUpload = null,
        Func<AppConfig, ITranslateProvider>? translateProviderFactory = null)
    {
        _screenshotRegion = screenshotRegion ?? throw new ArgumentNullException(nameof(screenshotRegion));
        History = history ?? new HistoryService();
        _confirmTranslationUpload = confirmTranslationUpload ?? DefaultConfirmTranslationUpload;
        _translateProviderFactory = translateProviderFactory ?? ProviderFactory.CreateTranslateProvider;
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
        ThemeManager.Apply(Config.Theme);
        History.Enabled = Config.EnableHistory;
        History.Reload();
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
            screenshotTranslate: ScreenshotTranslate,
            repeatLastRegion: RepeatLastRegion,
            clipboardOcr: ClipboardOcr,
            translateSelection: TranslateSelection,
            openHistory: OpenHistory,
            openSettings: OpenSettings,
            exit: Shutdown,
            activeHotkey: name => _hotkeySet?.GetActiveCombo(name));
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
        ThemeManager.Apply(Config.Theme);
        History.Enabled = Config.EnableHistory; // 关闭后立即停止后续写入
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
    public void ScreenshotOcr() => BeginScreenshot(OcrActionKind.ScreenshotOcr);

    /// <summary>F2 截图翻译：全屏框选 → OCR（成功且非空）→ 翻译窗；不自动写剪贴板。</summary>
    public void ScreenshotTranslate() => BeginScreenshot(OcrActionKind.ScreenshotTranslate);

    private void BeginScreenshot(OcrActionKind action)
    {
        if (_overlayOpen) return;
        // 截图前临时隐藏本程序浮窗，避免结果/翻译/进度窗遮挡选区画面；取消或关闭遮罩后恢复
        var hidden = HideFloatingWindowsForCapture();
        var overlay = new ScreenshotOverlayWindow();
        _overlayOpen = true;
        overlay.Closed += (_, _) =>
        {
            _overlayOpen = false;
            RestoreOwnWindows(hidden);
        };
        overlay.RegionSelected += async (_, e) =>
        {
            // 普通截图与截图翻译均可更新最近一次有效框选区域
            _screenshotRegion.Remember(e.ScreenBounds);
            await StartOcrAsync(e.ImagePng, e.ScreenBounds, action);
        };
        try
        {
            overlay.Show();
            overlay.Activate();
        }
        catch (Exception ex)
        {
            _overlayOpen = false;
            RestoreOwnWindows(hidden);
            DiagLog.Log("screenshot_overlay", errorCode: ex.GetType().Name);
        }
    }

    /// <summary>
    /// F3 重新识别上次区域：按内存中最近一次有效框选重新抓取当前屏幕并执行普通 OCR。
    /// 首次使用/重启后、显示器布局或缩放变化、区域越界时要求重新框选，禁止静默截取其他位置。
    /// </summary>
    public void RepeatLastRegion()
    {
        if (_overlayOpen) return;
        var recall = _screenshotRegion.PrepareRecall();
        if (recall.Status != RegionRecallStatus.Ok)
        {
            Toast(recall.Message);
            BeginScreenshot(OcrActionKind.ScreenshotOcr); // 要求重新框选；成功框选后执行普通 OCR
            return;
        }

        byte[]? png = null;
        Exception? captureError = null;
        var hidden = HideFloatingWindowsForCapture();
        try
        {
            png = _screenshotRegion.CapturePng(recall.Region); // 每次重新抓取当前屏幕，不复用旧图片
        }
        catch (Exception ex)
        {
            captureError = ex;
        }
        finally
        {
            RestoreOwnWindows(hidden);
        }

        if (captureError != null || png == null)
        {
            DiagLog.Log("screenshot_repeat", errorCode: captureError?.GetType().Name ?? "empty");
            Toast("重新截取上次区域失败，请重新框选");
            BeginScreenshot(OcrActionKind.ScreenshotOcr);
            return;
        }
        _ = StartOcrAsync(png, recall.Region, OcrActionKind.RepeatLastRegion);
    }

    private static bool IsFloatingWindow(Window window) =>
        window is ResultWindow or TranslateWindow or OcrProgressWindow;

    /// <summary>隐藏本程序浮窗并等待一次 DWM 合成刷新，返回被隐藏的窗口以便恢复。</summary>
    private static List<Window> HideFloatingWindowsForCapture()
    {
        var hidden = new List<Window>();
        var app = Application.Current;
        if (app == null) return hidden;
        foreach (Window window in app.Windows)
        {
            if (!window.IsVisible || !IsFloatingWindow(window)) continue;
            try
            {
                hidden.Add(window);
                window.Hide();
            }
            catch
            {
                hidden.Remove(window);
            }
        }
        if (hidden.Count > 0)
        {
            Native.FlushComposition();
            Thread.Sleep(50);
            Native.FlushComposition();
        }
        return hidden;
    }

    private static void RestoreOwnWindows(List<Window> hidden)
    {
        foreach (var window in hidden)
        {
            try
            {
                if (window.IsVisible) continue;
                bool oldShowActivated = window.ShowActivated;
                window.ShowActivated = false;
                try { window.Show(); }
                finally { window.ShowActivated = oldShowActivated; }
            }
            catch
            {
                // 窗口可能在截图期间已被关闭/替换（如旧进度窗），忽略
            }
        }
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
        _ = StartOcrAsync(png, null, OcrActionKind.ClipboardOcr);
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
    /// 翻译一段文本，显示在翻译悬浮窗（用于划词、识别结果翻译与截图翻译）。
    /// 翻译窗为单例复用：每次直接更新内容，从根上避免多窗口并存/旧内容残留。
    /// originLabel/originNotice 仅用于截图翻译显示 OCR 来源与备用切换说明。
    /// </summary>
    private static bool DefaultConfirmTranslationUpload(string providerName)
    {
        return MessageBox.Show(
            "本地 OCR 只在本机识别，不会上传图片。" + Environment.NewLine + Environment.NewLine +
            $"继续翻译会把识别出的原文发送给「{providerName}」在线翻译服务。" + Environment.NewLine +
            "选择「否」将保留原文，不发送任何翻译请求。" + Environment.NewLine + Environment.NewLine +
            "是否同意发送原文并继续翻译？",
            "本地 OCR 翻译确认", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    }

    internal static bool NeedsLocalOcrTranslationConfirmation(bool localOcrSource, AppConfig cfg)
        => localOcrSource && cfg.ConfirmLocalOcrTranslation;

    internal static string TranslationProviderDisplayName(string? translateProvider) =>
        string.Equals(translateProvider, "Tencent", StringComparison.OrdinalIgnoreCase)
            ? "腾讯云机器翻译"
            : "百度翻译";

    /// <summary>
    /// 翻译一段文本并显示在翻译窗。返回 false 表示未启动翻译（本地 OCR 来源被用户拒绝联网上传，或出现异常）；
    /// 本地 OCR 来源在发送原文前会明确告知目标翻译服务商并取得用户确认，拒绝时不发送任何请求、保留原文。
    /// </summary>
    public bool TranslateText(string text, Rectangle? anchor, string? originLabel = null, string? originNotice = null,
        bool localOcrSource = false)
    {
        if (NeedsLocalOcrTranslationConfirmation(localOcrSource, Config))
        {
            string targetName = TranslationProviderDisplayName(Config.TranslateProvider);
            bool confirmed;
            try { confirmed = _confirmTranslationUpload(targetName); }
            catch { confirmed = false; }
            DiagLog.Log("translate_consent", errorCode: confirmed ? "accepted" : "declined");
            if (!confirmed) return false; // 不创建翻译窗、不发送原文
        }
        else if (localOcrSource)
        {
            // 用户在设置中明确关闭了本地 OCR 翻译确认：视为已同意发送到当前所选翻译服务商
            DiagLog.Log("translate_consent", errorCode: "skipped_setting");
        }
        try
        {
            if (_translateWindow == null)
            {
                _translateWindow = new TranslateWindow(this, _translateProviderFactory);
                _translateWindow.Closed += (_, _) => _translateWindow = null;
            }
            DiagLog.Log("translate_request", length: text.Length);
            _ = _translateWindow.ShowWithAsync(text, anchor, originLabel, originNotice);
            return true;
        }
        catch (Exception ex)
        {
            DiagLog.Log("translate_request", errorCode: ex.GetType().Name);
            MessageBox.Show("翻译失败，请重试", "OCR+",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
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
        _settingsWindow.Closed += (_, _) =>
        {
            _settingsWindow = null;
            ResumeHotkeysAfterSettings();
        };
        SuspendHotkeysForSettings();
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    /// <summary>设置页打开期间临时注销全局热键，避免录制热键时被本程序已注册的组合键拦截。</summary>
    public void SuspendHotkeysForSettings()
    {
        if (_hotkeySet == null) return;
        _hotkeySet.Suspend();
        _settingsHotkeysSuspended = true;
    }

    /// <summary>设置页关闭/取消后按当前已生效配置恢复全局热键注册。</summary>
    public void ResumeHotkeysAfterSettings()
    {
        if (!_settingsHotkeysSuspended) return;
        _settingsHotkeysSuspended = false;
        if (_hotkeySet == null) return;
        _hotkeySet.TryReplace(BuildHotkeyBindings(Config), out _);
    }

    public void OpenHistory()
    {
        if (_historyWindow != null)
        {
            _historyWindow.Activate();
            return;
        }
        _historyWindow = new HistoryWindow(History);
        _historyWindow.Closed += (_, _) => _historyWindow = null;
        _historyWindow.Show();
        _historyWindow.Activate();
    }

    // ---------- OCR 任务执行（R3 场景/备用 + F2 + v1.4.0 进度/失败反馈） ----------

    internal static OcrScene SceneFor(OcrActionKind action) => action switch
    {
        OcrActionKind.ScreenshotOcr or OcrActionKind.ScreenshotTranslate or OcrActionKind.RepeatLastRegion => OcrScene.Screenshot,
        OcrActionKind.ClipboardOcr => OcrScene.Clipboard,
        _ => OcrScene.Default,
    };

    /// <summary>F2：截图翻译成功只进入翻译窗，不自动写剪贴板；普通截图/剪贴板保持原自动复制行为。</summary>
    internal static bool ShouldTranslateAfterOcr(OcrActionKind action, OcrOutcome outcome)
        => action == OcrActionKind.ScreenshotTranslate && outcome == OcrOutcome.Success;

    internal static bool ShouldAutoCopy(OcrActionKind action, bool autoCopySetting, OcrOutcome outcome)
        => action != OcrActionKind.ScreenshotTranslate && autoCopySetting && outcome == OcrOutcome.Success;

    internal static bool NeedsSettings(OcrResult result)
        => result.Outcome == OcrOutcome.Error &&
           string.Equals(result.ErrorCode, "missing_config", StringComparison.Ordinal);

    internal static bool IsRetryable(OcrResult result)
        => result.Outcome == OcrOutcome.Timeout ||
           (result.Outcome == OcrOutcome.Error &&
            !string.Equals(result.ErrorCode, "missing_config", StringComparison.Ordinal));

    private async Task StartOcrAsync(byte[] png, Rectangle? anchor, OcrActionKind action)
    {
        await RunOcrTaskAsync(new OcrTaskContext(png, anchor, action));
    }

    private async Task RunOcrTaskAsync(OcrTaskContext context)
    {
        // 新任务/重试一开始即取消旧请求并收起旧进度提示，后文再按最新请求统一处理
        CloseProgress();
        _ocrService.CancelCurrent();

        // 请求开始时固定场景/主备接口与配置快照：在途请求不受随后修改设置影响
        var snapshot = Config.Clone();
        OcrScene scene = SceneFor(context.Action);
        OcrRoute route = OcrProfileResolver.Resolve(snapshot, scene);

        var progressSlot = new ProgressSlot { Context = context };
        OcrInvocation invocation;
        try
        {
            IOcrProvider primary = ProviderFactory.CreateOcrProvider(snapshot, route.PrimaryProfileId);
            IOcrProvider? fallback = null;
            if (route.HasFallback)
            {
                try
                {
                    fallback = ProviderFactory.CreateOcrProvider(snapshot, route.FallbackProfileId!);
                }
                catch (Exception ex)
                {
                    DiagLog.Log("ocr_fallback_setup", errorCode: ex.GetType().Name);
                    fallback = null;
                }
            }
            invocation = new OcrInvocation
            {
                Scene = scene,
                PrimaryProfileId = route.PrimaryProfileId,
                Primary = primary,
                FallbackProfileId = route.HasFallback ? route.FallbackProfileId : null,
                Fallback = fallback,
                OnFallback = info => OnOcrFallback(progressSlot, info),
            };
        }
        catch (Exception ex)
        {
            CloseProgress();
            DiagLog.Log("ocr_setup", errorCode: ex.GetType().Name);
            new ResultWindow(this).ShowFailure($"识别失败：{ex.Message}", null, null, OpenSettings);
            return;
        }

        uint clipboardSequence = ClipboardService.GetSequenceNumber();
        OcrRequest request;
        try
        {
            request = _ocrService.Start(context.ImagePng, invocation);
        }
        catch (Exception ex)
        {
            DiagLog.Log("ocr_start", errorCode: ex.GetType().Name);
            new ResultWindow(this).ShowFailure($"识别失败：{ex.Message}", null, null, OpenSettings);
            return;
        }

        if (snapshot.ShowProgressHint)
            StartProgress(progressSlot, request.Id, route.PrimaryProfileId, invocation.Primary, context);

        OcrResult result = await request.Task;

        // 只有最新有效任务可以隐藏进度、显示结果、自动复制或触发翻译；旧任务不得影响新任务的提示
        if (!_ocrService.IsCurrent(request.Id)) return;

        CloseProgress();
        HandleOcrResult(result, context, clipboardSequence, snapshot.AutoCopyAfterOcr);
    }

    private void HandleOcrResult(OcrResult result, OcrTaskContext context, uint clipboardSequence,
        bool autoCopyAfterOcr)
    {
        if (result.Outcome == OcrOutcome.Cancelled) return;

        // F4：仅当前有效的成功 OCR 结果记录一次原始文本（含截图翻译的 OCR 阶段）；
        // 失败/空结果/取消/被替代结果不记录，后续编辑/合并/复制/翻译/重试翻译不重复记录。
        if (result.Outcome == OcrOutcome.Success)
            RecordHistory(result.Text, context.Action);

        if (ShouldTranslateAfterOcr(context.Action, result.Outcome))
        {
            // 截图翻译：成功后只打开翻译窗，传递完整原文，不自动写剪贴板；
            // 若 OCR 来自本地离线引擎，发送前先确认联网翻译；拒绝时保留原文（结果窗）且不发送请求
            bool localSource = OcrProfileCatalog.IsLocalProfile(result.ProfileId);
            bool started = TranslateText(result.Text, context.Anchor,
                $"OCR：{result.ProviderDisplayName}", result.FallbackNotice, localOcrSource: localSource);
            if (!started && localSource)
            {
                Action? repeatAction = context.Action != OcrActionKind.ClipboardOcr && context.Anchor is not null
                    ? RepeatLastRegion
                    : null;
                new ResultWindow(this).ShowText(result.Text, context.Anchor, result, repeatAction);
            }
            return;
        }

        switch (result.Outcome)
        {
            case OcrOutcome.Success:
                Action? repeatAction = context.Action != OcrActionKind.ClipboardOcr && context.Anchor is not null
                    ? RepeatLastRegion
                    : null;
                if (ShouldAutoCopy(context.Action, autoCopyAfterOcr, result.Outcome))
                {
                    var status = ClipboardService.TrySetTextIfUnchanged(result.Text, clipboardSequence);
                    if (status == ClipboardWriteStatus.Written)
                        return; // 自动复制静默完成
                    // 剪贴板已被其它操作更新或写入失败：保留当前剪贴板内容，用结果窗展示文本供手动复制
                    new ResultWindow(this).ShowText(result.Text, context.Anchor, result, repeatAction);
                }
                else
                {
                    new ResultWindow(this).ShowText(result.Text, context.Anchor, result, repeatAction);
                }
                break;
            case OcrOutcome.Empty:
                ShowOcrFailure("未识别到文字，请换一个区域重试。", result, context, retryable: false, needsSettings: false);
                break;
            case OcrOutcome.Timeout:
                ShowOcrFailure("识别超时，请重试。", result, context, retryable: IsRetryable(result), needsSettings: false);
                break;
            case OcrOutcome.Error:
                bool needsSettings = NeedsSettings(result);
                bool retryable = IsRetryable(result);
                ShowOcrFailure($"识别失败：{result.ErrorMessage}", result, context, retryable, needsSettings);
                break;
        }
    }

    internal static string HistorySourceLabel(OcrActionKind action) => action switch
    {
        OcrActionKind.ScreenshotOcr => "截图识别",
        OcrActionKind.ClipboardOcr => "剪贴板识别",
        OcrActionKind.ScreenshotTranslate => "截图翻译",
        OcrActionKind.RepeatLastRegion => "重新识别上次区域",
        _ => "OCR 识别",
    };

    private void RecordHistory(string text, OcrActionKind action)
    {
        var add = History.Add(text, HistorySourceLabel(action));
        if (add.Outcome == HistorySaveOutcome.Failed)
            Toast($"OCR 识别成功，但历史记录保存失败：{add.Error}");
    }

    private void ShowOcrFailure(string message, OcrResult result, OcrTaskContext context,
        bool retryable, bool needsSettings)
    {
        Action? retry = retryable ? () => _ = RunOcrTaskAsync(context) : null;
        Action? settings = needsSettings ? OpenSettings : null;
        Action? repeat = context.Action != OcrActionKind.ClipboardOcr && context.Anchor is not null
            ? RepeatLastRegion
            : null;
        new ResultWindow(this).ShowFailure(message, result, retry, settings, repeat);
    }

    private static string DisplayNameFor(string profileId, IOcrProvider provider) =>
        OcrProfileCatalog.TryGet(profileId, out _)
            ? OcrProfileCatalog.FullDisplayName(profileId)
            : provider.Name;

    private void StartProgress(ProgressSlot slot, long requestId, string profileId,
        IOcrProvider primary, OcrTaskContext context)
    {
        var window = new OcrProgressWindow(
            context.Anchor,
            onCancel: () => _ocrService.CancelCurrent(),
            onRetry: () => RetryOcrFromProgress(slot));
        var sync = Application.Current?.Dispatcher != null
            ? new System.Windows.Threading.DispatcherSynchronizationContext(Application.Current.Dispatcher)
            : SynchronizationContext.Current;
        var session = new OcrProgressSession(window, DisplayNameFor(profileId, primary), syncContext: sync);
        slot.Window = window;
        slot.Session = session;
        _activeProgress = slot;
        session.Start();
    }

    private void RetryOcrFromProgress(ProgressSlot slot)
    {
        if (!ReferenceEquals(_activeProgress, slot)) return;
        // 重试前取消旧请求（OcrService.Start 也会取消），复用内存中的图片，由用户主动触发且不自动重复计费
        _ocrService.CancelCurrent();
        _ = RunOcrTaskAsync(slot.Context);
    }

    private void OnOcrFallback(ProgressSlot slot, OcrFallbackInfo info)
    {
        try
        {
            var app = Application.Current;
            if (app?.Dispatcher == null) return;
            app.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!ReferenceEquals(_activeProgress, slot)) return;
                slot.Session?.UpdateProvider(info.ToDisplayName, info.Notice);
            }));
        }
        catch
        {
            // 进度提示更新失败不影响切换/结果展示
        }
    }

    private void CloseProgress()
    {
        var slot = _activeProgress;
        _activeProgress = null;
        if (slot == null) return;
        try { slot.Session?.Dispose(); } catch { }
        slot.Session = null;
        try { slot.Window?.HideProgress(); } catch { }
        slot.Window = null;
    }

    private List<(string Name, string Combo, Action Action)> BuildHotkeyBindings(AppConfig cfg) => new()
    {
        ("截图识别", cfg.Hotkeys.ScreenshotOcr, ScreenshotOcr),
        ("截图翻译", cfg.Hotkeys.ScreenshotTranslate, ScreenshotTranslate),
        ("重新识别上次区域", cfg.Hotkeys.RepeatLastRegion, RepeatLastRegion),
        ("剪贴板图片识别", cfg.Hotkeys.ClipboardOcr, ClipboardOcr),
        ("划词翻译", cfg.Hotkeys.TranslateSelection, TranslateSelection),
    };

    private void RegisterHotkeysAtStartup()
    {
        if (_hotkeySet == null) return;
        bool allOk = _hotkeySet.ApplyInitial(BuildHotkeyBindings(Config), out var errors);
        if (!allOk && errors.Count > 0)
        {
            // 宽松注册：冲突/非法项仅禁用该动作，其余动作与托盘入口继续可用
            MessageBox.Show(string.Join("\n", errors), "OCR+",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static bool CredentialsChanged(AppConfig a, AppConfig b)
    {
        return a.OcrProvider != b.OcrProvider
            || a.Ocr.DefaultProfileId != b.Ocr.DefaultProfileId
            || a.Ocr.ScreenshotProfileId != b.Ocr.ScreenshotProfileId
            || a.Ocr.ClipboardProfileId != b.Ocr.ClipboardProfileId
            || a.Ocr.FallbackProfileId != b.Ocr.FallbackProfileId
            || a.Ocr.EnableFallback != b.Ocr.EnableFallback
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
        CloseProgress();
        _selectionCts?.Cancel();
        _ocrService.Dispose();
        _translationService.Dispose();
        // 释放本地 OCR 模型会话等缓存
        ProviderFactory.ResetCache();
        _hotkeySet?.Dispose();
        _hotkeys?.Dispose();
        _tray?.Dispose();
        Application.Current.Shutdown();
    }

    public void Dispose()
    {
        CloseProgress();
        _hotkeySet?.Dispose();
        _hotkeys?.Dispose();
        _hotkeyHost?.Dispose();
        _ocrService.Dispose();
        _translationService.Dispose();
        ProviderFactory.ResetCache();
    }
}