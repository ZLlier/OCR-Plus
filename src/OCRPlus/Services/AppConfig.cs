namespace OCRPlus.Services;

/// <summary>应用配置模型。整个配置 JSON 经 DPAPI 加密后落盘。</summary>
public class AppConfig
{
    /// <summary>当前 OCR 服务商："Baidu" | "Tencent"</summary>
    public string OcrProvider { get; set; } = "Baidu";

    /// <summary>当前翻译服务商："Baidu" | "Tencent"</summary>
    public string TranslateProvider { get; set; } = "Baidu";

    public BaiduKeys Baidu { get; set; } = new();
    public TencentKeys Tencent { get; set; } = new();
    public HotkeySettings Hotkeys { get; set; } = new();

    public bool AutoCopyAfterOcr { get; set; }
    public bool AutoStart { get; set; }
    public bool FirstRunDone { get; set; }

    /// <summary>深拷贝一份配置（供设置页编辑草稿，避免修改未保存就影响运行中配置）。</summary>
    public AppConfig Clone() => new()
    {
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
        Hotkeys = new HotkeySettings
        {
            ScreenshotOcr = Hotkeys.ScreenshotOcr,
            ClipboardOcr = Hotkeys.ClipboardOcr,
            TranslateSelection = Hotkeys.TranslateSelection,
        },
        AutoCopyAfterOcr = AutoCopyAfterOcr,
        AutoStart = AutoStart,
        FirstRunDone = FirstRunDone,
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

    /// <summary>剪贴板图片识别</summary>
    public string ClipboardOcr { get; set; } = "Ctrl+Shift+F4";

    /// <summary>划词翻译</summary>
    public string TranslateSelection { get; set; } = "Ctrl+Shift+D";
}
