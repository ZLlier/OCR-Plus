namespace OCRPlus.Providers;

/// <summary>根据配置创建当前生效的 OCR / 翻译服务商（可插拔入口）。</summary>
public static class ProviderFactory
{
    private static readonly object Gate = new();
    private static (string Key, IOcrProvider Provider)? _ocrCache;
    private static (string Key, ITranslateProvider Provider)? _translateCache;

    /// <summary>同一份凭据复用同一个服务商实例（鉴权状态随之复用）；凭据、接口配置或服务商变化时自动切换。</summary>
    public static IOcrProvider CreateOcrProvider(Services.AppConfig cfg)
        => CreateOcrProvider(cfg, ResolveOcrProfileId(cfg));

    /// <summary>按指定内置产品 ID 创建 OCR 服务商（R3 场景/备用接口使用；配置快照需在请求开始时捕获）。</summary>
    public static IOcrProvider CreateOcrProvider(Services.AppConfig cfg, string profileId)
    {
        if (!OcrProfileCatalog.TryGet(profileId, out var endpoint))
            throw new InvalidOperationException($"不支持的 OCR 接口配置：{profileId}");

        bool local = endpoint.Provider == "Local";
        bool tencent = endpoint.Provider == "Tencent";
        string key = local
            ? profileId + "\u0000Local"
            : profileId + "\u0000" + (tencent
                ? "Tencent\u0000" + cfg.Tencent.SecretId + "\u0000" + cfg.Tencent.SecretKey
                : "Baidu\u0000" + cfg.Baidu.OcrApiKey + "\u0000" + cfg.Baidu.OcrSecretKey);

        lock (Gate)
        {
            if (_ocrCache is { } cached && cached.Key == key) return cached.Provider;
            IOcrProvider? old = _ocrCache?.Provider;
            IOcrProvider ocrProvider = local
                ? new LocalOcrProvider(endpoint)
                : tencent
                    ? new TencentOcrProvider(cfg.Tencent, endpoint)
                    : new BaiduOcrProvider(cfg.Baidu, endpoint);
            _ocrCache = (key, ocrProvider);
            if (old is IDisposable disposable) { try { disposable.Dispose(); } catch { } }
            return ocrProvider;
        }
    }

    /// <summary>解析生效的 OCR 接口 ID：优先 Ocr.DefaultProfileId，兼容未迁移的旧版配置 OcrProvider。</summary>
    private static string ResolveOcrProfileId(Services.AppConfig cfg)
    {
        string? id = cfg.Ocr?.DefaultProfileId;
        if (!string.IsNullOrWhiteSpace(id)) return id;

        string? legacy = OcrProfileCatalog.ForProvider(cfg.OcrProvider);
        if (legacy != null) return legacy;
        throw new InvalidOperationException($"不支持的 OCR 服务商配置：{cfg.OcrProvider}");
    }

    public static ITranslateProvider CreateTranslateProvider(Services.AppConfig cfg)
    {
        bool tencent = cfg.TranslateProvider == "Tencent";
        string key = tencent
            ? "Tencent\u0000" + cfg.Tencent.SecretId + "\u0000" + cfg.Tencent.SecretKey
            : "Baidu\u0000" + cfg.Baidu.TranslateAppId + "\u0000" + cfg.Baidu.TranslateSecretKey;

        lock (Gate)
        {
            if (_translateCache is { } cached && cached.Key == key) return cached.Provider;
            ITranslateProvider provider = tencent
                ? new TencentTranslateProvider(cfg.Tencent)
                : new BaiduTranslateProvider(cfg.Baidu);
            _translateCache = (key, provider);
            return provider;
        }
    }

    /// <summary>清空服务商实例缓存与百度鉴权缓存（配置导入/凭据变更后调用）。</summary>
    internal static void ResetCache()
    {
        IOcrProvider? oldOcr;
        ITranslateProvider? oldTranslate;
        lock (Gate)
        {
            oldOcr = _ocrCache?.Provider;
            oldTranslate = _translateCache?.Provider;
            _ocrCache = null;
            _translateCache = null;
        }
        if (oldOcr is IDisposable d1) { try { d1.Dispose(); } catch { } }
        if (oldTranslate is IDisposable d2) { try { d2.Dispose(); } catch { } }
        BaiduOcrProvider.ResetAuthCacheForTests();
    }
}

public static class LanguageHelper
{
    public const string Auto = "auto";
    public const string Zh = "zh";
    public const string En = "en";
    public const string Jp = "jp";
    public const string Kr = "kr";

    /// <summary>
    /// 判断原文语言（内部代码 zh/en/jp/kr）；纯数字、符号或其它文字等无法确认时返回 null。
    /// 优先级：假名→日语，谚文→韩语，汉字→中文，拉丁字母→英语。
    /// </summary>
    public static string? DetectSource(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        bool kana = false, hangul = false, han = false, latin = false;
        foreach (char c in text)
        {
            if (c >= 0x3040 && c <= 0x30FF) kana = true;              // 平假名 / 片假名
            else if (c >= 0xAC00 && c <= 0xD7AF) hangul = true;       // 韩文音节
            else if (c >= 0x4E00 && c <= 0x9FFF) han = true;          // 汉字
            else if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z')) latin = true;
        }
        if (kana) return Jp;
        if (hangul) return Kr;
        if (han) return Zh;
        if (latin) return En;
        return null;
    }

    /// <summary>
    /// 按文本内容自动判断翻译目标语言：原文为中文则译为英文，其它（英/日/韩/无法确认）译为中文。
    /// </summary>
    public static string DetectTarget(string text) => DetectSource(text) == Zh ? En : Zh;

    /// <summary>语言显示名（下拉/徽章用）。</summary>
    public static string DisplayName(string code) => code switch
    {
        Zh => "中文",
        En => "English",
        Jp => "日本語",
        Kr => "한국어",
        _ => code,
    };
}