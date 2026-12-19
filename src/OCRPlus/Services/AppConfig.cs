namespace OCRPlus.Services;

/// <summary>
/// 应用配置模型。整个配置 JSON 经 DPAPI 加密后落盘。
/// ConfigVersion：0/1 视为旧版（缺少该字段时按旧版处理），当前版本为 2（含接口配置模型）。
/// </summary>
public class AppConfig
{
    /// <summary>配置正文版本：旧版配置缺少该字段，默认按 1 处理；当前为 2。</summary>
    public int ConfigVersion { get; set; } = 1;

    /// <summary>旧版 OCR 服务商选择："Baidu" | "Tencent"。v2 起以 Ocr.DefaultProfileId 为准并保持同步。</summary>
    public string OcrProvider { get; set; } = "Baidu";

    /// <summary>当前翻译服务商："Baidu" | "Tencent"</summary>
    public string TranslateProvider { get; set; } = "Baidu";

    public BaiduKeys Baidu { get; set; } = new();
    public TencentKeys Tencent { get; set; } = new();

    /// <summary>OCR 接口配置（R1）：引用内置产品 ID，场景留空继承默认。</summary>
    public OcrProfileSettings Ocr { get; set; } = new();

    public HotkeySettings Hotkeys { get; set; } = new();

    public bool AutoCopyAfterOcr { get; set; }

    /// <summary>是否显示识别进度提示（延迟出现，可取消）。默认关闭以保留既有静默使用习惯。</summary>
    public bool ShowProgressHint { get; set; }

    public bool AutoStart { get; set; }

    /// <summary>F4 OCR 历史记录开关（默认关闭；历史数据独立 DPAPI 文件保存，不进入导出包）。</summary>
    public bool EnableHistory { get; set; }

    /// <summary>本地 OCR 结果翻译前是否弹窗确认目标服务商（默认开启；关闭后直接发送原文到所选翻译服务商）。</summary>
    public bool ConfirmLocalOcrTranslation { get; set; } = true;

    /// <summary>界面外观主题（v1.6.2）：System=跟随系统（默认）、Light=浅色、Dark=深色。</summary>
    public string Theme { get; set; } = "System";

    /// <summary>首次运行标记：仅保存在本地内部配置中，不进入导出配置文件。</summary>
    public bool FirstRunDone { get; set; }

    /// <summary>深拷贝一份配置（供设置页编辑草稿，避免修改未保存就影响运行中配置）。</summary>
    public AppConfig Clone() => new()
    {
        ConfigVersion = ConfigVersion,
        OcrProvider = OcrProvider,
        TranslateProvider = TranslateProvider,
        Baidu = new BaiduKeys
        {
            OcrApiKey = Baidu.OcrApiKey,
            OcrSecretKey = Baidu.OcrSecretKey,
            TranslateAppId = Baidu.TranslateAppId,
            TranslateSecretKey = Baidu.TranslateSecretKey,
        },
        Tencent = new TencentKeys
        {
            SecretId = Tencent.SecretId,
            SecretKey = Tencent.SecretKey,
        },
        Ocr = new OcrProfileSettings
        {
            DefaultProfileId = Ocr?.DefaultProfileId ?? "",
            ScreenshotProfileId = Ocr?.ScreenshotProfileId ?? "",
            ClipboardProfileId = Ocr?.ClipboardProfileId ?? "",
            FallbackProfileId = Ocr?.FallbackProfileId ?? "",
            EnableFallback = Ocr?.EnableFallback ?? false,
        },
        Hotkeys = new HotkeySettings
        {
            ScreenshotOcr = Hotkeys.ScreenshotOcr,
            ScreenshotTranslate = Hotkeys.ScreenshotTranslate,
            RepeatLastRegion = Hotkeys.RepeatLastRegion,
            ClipboardOcr = Hotkeys.ClipboardOcr,
            TranslateSelection = Hotkeys.TranslateSelection,
        },
        AutoCopyAfterOcr = AutoCopyAfterOcr,
        ShowProgressHint = ShowProgressHint,
        AutoStart = AutoStart,
        EnableHistory = EnableHistory,
        ConfirmLocalOcrTranslation = ConfirmLocalOcrTranslation,
        Theme = Theme,
        FirstRunDone = FirstRunDone,
    };
}

/// <summary>OCR 接口配置（R1）：均为内置产品 ID；场景为空表示继承默认，备用为空且关闭。</summary>
public class OcrProfileSettings
{
    public string DefaultProfileId { get; set; } = "";
    public string ScreenshotProfileId { get; set; } = "";
    public string ClipboardProfileId { get; set; } = "";
    public string FallbackProfileId { get; set; } = "";
    public bool EnableFallback { get; set; }

    public OcrProfileSettings Clone() => new()
    {
        DefaultProfileId = DefaultProfileId,
        ScreenshotProfileId = ScreenshotProfileId,
        ClipboardProfileId = ClipboardProfileId,
        FallbackProfileId = FallbackProfileId,
        EnableFallback = EnableFallback,
    };
}

public class BaiduKeys
{
    /// <summary>百度智能云 OCR：API Key</summary>
    public string OcrApiKey { get; set; } = "";

    /// <summary>百度智能云 OCR：Secret Key</summary>
    public string OcrSecretKey { get; set; } = "";

    /// <summary>百度翻译开放平台：APP ID</summary>
    public string TranslateAppId { get; set; } = "";

    /// <summary>百度翻译开放平台：密钥</summary>
    public string TranslateSecretKey { get; set; } = "";
}

public class TencentKeys
{
    /// <summary>腾讯云 SecretId（OCR 与机器翻译共用同一套腾讯云密钥）</summary>
    public string SecretId { get; set; } = "";

    /// <summary>腾讯云 SecretKey</summary>
    public string SecretKey { get; set; } = "";
}

public class HotkeySettings
{
    /// <summary>截图识别，默认 F4（与天若一致）</summary>
    public string ScreenshotOcr { get; set; } = "F4";

    /// <summary>截图翻译（识别后直接翻译），默认 Shift+F4</summary>
    public string ScreenshotTranslate { get; set; } = "Shift+F4";

    /// <summary>重新识别上次区域（F3 固定区域重复识别），默认 Ctrl+Alt+R；可改键或留空禁用</summary>
    public string RepeatLastRegion { get; set; } = "Ctrl+Alt+R";

    /// <summary>剪贴板图片识别</summary>
    public string ClipboardOcr { get; set; } = "Ctrl+Shift+F4";

    /// <summary>划词翻译</summary>
    public string TranslateSelection { get; set; } = "Ctrl+Shift+D";
}