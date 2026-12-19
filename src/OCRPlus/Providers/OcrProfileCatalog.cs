namespace OCRPlus.Providers;

/// <summary>
/// 内置 OCR 接口（产品）定义（R2）：
/// 集中维护稳定 ID、产品能力、路径或 Action、版本、地域及允许参数；
/// 设置页与 Provider 均读取本目录，不能自定义 URL/签名脚本/请求 JSON。
/// 官方文档核验日期：2026-12-18（详见 docs/ocr-provider-catalog.md）。
/// </summary>
public sealed class OcrEndpointDefinition
{
    public string Id { get; init; } = "";
    public string Provider { get; init; } = "";           // "Baidu" | "Tencent"
    public string DisplayName { get; init; } = "";        // 产品名（设置页展示）
    public string Purpose { get; init; } = "";            // 用途
    public string Languages { get; init; } = "";          // 语言能力
    public bool SupportsCoordinates { get; init; }        // 坐标能力
    public string PermissionRequirement { get; init; } = ""; // 权限要求
    public string BillingUrl { get; init; } = "";         // 计费说明链接
    public string DocumentationUrl { get; init; } = "";   // 官方产品文档
    public string VerifiedDate { get; init; } = "";       // 文档核验日期
    public string Endpoint { get; init; } = "";           // 百度：REST 路径；腾讯：Action
    public string ApiVersion { get; init; } = "";         // 腾讯：Version；百度：空
    public string DefaultRegion { get; init; } = "";      // 腾讯：Region；百度：空
    public IReadOnlyList<string> AllowedParams { get; init; } = Array.Empty<string>();
    public string AvailabilityNote { get; init; } = "";   // 可用性/账号开通提示

    public override string ToString() => DisplayName;
}

/// <summary>内置 OCR 接口配置目录（R2 提供 4 个百度 + 3 个腾讯云产品）。</summary>
public static class OcrProfileCatalog
{
    public const string BaiduGeneralBasic = "baidu.general-basic";
    public const string BaiduGeneral = "baidu.general";
    public const string BaiduAccurateBasic = "baidu.accurate-basic";
    public const string BaiduAccurate = "baidu.accurate";

    public const string TencentGeneralBasic = "tencent.general-basic";
    public const string TencentGeneralAccurate = "tencent.general-accurate";
    public const string TencentGeneralFast = "tencent.general-fast";

    /// <summary>F5b：可选离线 OCR 组件（本地 ONNX Runtime，不依赖云端凭据）。</summary>
    public const string LocalPpOcrV6 = "local.ppocrv6";

    private const string VerifiedDate = "2026-12-18";
    private const string BaiduBillingUrl = "https://ai.baidu.com/ai-doc/OCR/9k3h7xuv6";
    private const string TencentBillingUrl = "https://cloud.tencent.com/document/product/866/17619";

    private static readonly OcrEndpointDefinition[] Definitions =
    {
        new()
        {
            Id = BaiduGeneralBasic,
            Provider = "Baidu",
            DisplayName = "通用文字识别（标准版）",
            Purpose = "日常屏幕/截图文字识别，速度与精度均衡",
            Languages = "默认中英文混合 CHN_ENG；支持 ENG、JAP、KOR、FRE、SPA、POR、GER、ITA、RUS",
            SupportsCoordinates = false,
            PermissionRequirement = "需在百度智能云控制台创建应用并开通文字识别；使用 API Key / Secret Key",
            BillingUrl = BaiduBillingUrl,
            DocumentationUrl = "https://ai.baidu.com/ai-doc/OCR/zk3h7xz52",
            VerifiedDate = VerifiedDate,
            Endpoint = "/rest/2.0/ocr/v1/general_basic",
            ApiVersion = "",
            DefaultRegion = "",
            AllowedParams = new[]
            {
                "image", "url", "pdf_file", "pdf_file_num", "ofd_file", "ofd_file_num",
                "language_type", "detect_direction", "detect_language", "paragraph", "probability",
            },
            AvailabilityNote = "免费额度与计费以百度智能云账号实际为准",
        },
        new()
        {
            Id = BaiduGeneral,
            Provider = "Baidu",
            DisplayName = "通用文字识别（标准含位置版）",
            Purpose = "标准精度并返回文字位置坐标；本工具首版仍只输出可编辑纯文本",
            Languages = "默认中英文混合 CHN_ENG；支持 ENG、JAP、KOR、FRE、SPA、POR、GER、ITA、RUS",
            SupportsCoordinates = true,
            PermissionRequirement = "需在百度智能云控制台创建应用并开通文字识别；使用 API Key / Secret Key",
            BillingUrl = BaiduBillingUrl,
            DocumentationUrl = "https://ai.baidu.com/ai-doc/OCR/vk3h7y58v",
            VerifiedDate = VerifiedDate,
            Endpoint = "/rest/2.0/ocr/v1/general",
            ApiVersion = "",
            DefaultRegion = "",
            AllowedParams = new[]
            {
                "image", "url", "pdf_file", "pdf_file_num", "ofd_file", "ofd_file_num",
                "language_type", "detect_direction", "detect_language", "recognize_granularity",
                "vertexes_location", "paragraph", "probability",
            },
            AvailabilityNote = "免费额度与计费以百度智能云账号实际为准",
        },
        new()
        {
            Id = BaiduAccurateBasic,
            Provider = "Baidu",
            DisplayName = "通用文字识别（高精度版）",
            Purpose = "对识别准确率要求较高的文字截图",
            Languages = "默认中英文混合 CHN_ENG；支持 auto_detect 及多语种",
            SupportsCoordinates = false,
            PermissionRequirement = "需在百度智能云控制台创建应用并开通文字识别；使用 API Key / Secret Key",
            BillingUrl = BaiduBillingUrl,
            DocumentationUrl = "https://ai.baidu.com/ai-doc/OCR/1k3h7y3db",
            VerifiedDate = VerifiedDate,
            Endpoint = "/rest/2.0/ocr/v1/accurate_basic",
            ApiVersion = "",
            DefaultRegion = "",
            AllowedParams = new[]
            {
                "image", "url", "pdf_file", "pdf_file_num", "ofd_file", "ofd_file_num",
                "language_type", "detect_direction", "paragraph", "probability",
                "multidirectional_recognize",
            },
            AvailabilityNote = "免费额度与计费以百度智能云账号实际为准",
        },
        new()
        {
            Id = BaiduAccurate,
            Provider = "Baidu",
            DisplayName = "通用文字识别（高精度含位置版）",
            Purpose = "高精度并返回文字位置坐标；本工具首版仍只输出可编辑纯文本",
            Languages = "默认中英文混合 CHN_ENG；支持 auto_detect 及多语种",
            SupportsCoordinates = true,
            PermissionRequirement = "需在百度智能云控制台创建应用并开通文字识别；使用 API Key / Secret Key",
            BillingUrl = BaiduBillingUrl,
            DocumentationUrl = "https://ai.baidu.com/ai-doc/OCR/tk3h7y2aq",
            VerifiedDate = VerifiedDate,
            Endpoint = "/rest/2.0/ocr/v1/accurate",
            ApiVersion = "",
            DefaultRegion = "",
            AllowedParams = new[]
            {
                "image", "url", "pdf_file", "pdf_file_num", "ofd_file", "ofd_file_num",
                "language_type", "detect_direction", "paragraph", "probability",
                "recognize_granularity", "eng_granularity", "vertexes_location",
                "char_probability", "multidirectional_recognize",
            },
            AvailabilityNote = "免费额度与计费以百度智能云账号实际为准",
        },
        new()
        {
            Id = TencentGeneralBasic,
            Provider = "Tencent",
            DisplayName = "通用印刷体识别（GeneralBasicOCR）",
            Purpose = "腾讯云通用印刷体识别基础接口",
            Languages = "LanguageType 默认 zh（中英混合）；支持 auto（自动）、mix 及多种语言，本工具请求 auto",
            SupportsCoordinates = true,
            PermissionRequirement = "需在腾讯云控制台开通文字识别并授权；使用 SecretId / SecretKey（与机器翻译共用）",
            BillingUrl = TencentBillingUrl,
            DocumentationUrl = "https://cloud.tencent.com/document/api/866/33526",
            VerifiedDate = VerifiedDate,
            Endpoint = "GeneralBasicOCR",
            ApiVersion = "2018-11-19",
            DefaultRegion = "ap-guangzhou",
            AllowedParams = new[]
            {
                "ImageBase64", "ImageUrl", "LanguageType", "IsPdf", "PdfPageNumber", "IsWords", "Scene",
            },
            AvailabilityNote = "腾讯云 API 概览将 GeneralBasicOCR 列在“仅老客户续费相关接口”下，新账号开通可用性以控制台为准（待账号实测）",
        },
        new()
        {
            Id = TencentGeneralAccurate,
            Provider = "Tencent",
            DisplayName = "通用文字识别（高精度版，GeneralAccurateOCR）",
            Purpose = "腾讯云通用文字识别高精度版",
            Languages = "默认通用识别；官方支持 ConfigID=MulOCR 多语种（本工具首版使用默认 OCR，未发送 LanguageType）",
            SupportsCoordinates = true,
            PermissionRequirement = "需在腾讯云控制台开通文字识别并授权；使用 SecretId / SecretKey（与机器翻译共用）",
            BillingUrl = TencentBillingUrl,
            DocumentationUrl = "https://cloud.tencent.com/document/api/866/34937",
            VerifiedDate = VerifiedDate,
            Endpoint = "GeneralAccurateOCR",
            ApiVersion = "2018-11-19",
            DefaultRegion = "ap-guangzhou",
            AllowedParams = new[]
            {
                "ImageBase64", "ImageUrl", "IsWords", "EnableDetectSplit", "IsPdf", "PdfPageNumber",
                "EnableDetectText", "ConfigID", "WordsType",
            },
            AvailabilityNote = "列于腾讯云“通用文字识别相关接口”；权限、额度与计费以账号控制台为准",
        },
        new()
        {
            Id = TencentGeneralFast,
            Provider = "Tencent",
            DisplayName = "通用印刷体识别（高速版，GeneralFastOCR）",
            Purpose = "腾讯云速度更快的通用印刷体识别",
            Languages = "返回 Language 字段；官方请求参数表未列出 LanguageType",
            SupportsCoordinates = true,
            PermissionRequirement = "需在腾讯云控制台开通文字识别并授权；使用 SecretId / SecretKey（与机器翻译共用）",
            BillingUrl = TencentBillingUrl,
            DocumentationUrl = "https://cloud.tencent.com/document/api/866/33525",
            VerifiedDate = VerifiedDate,
            Endpoint = "GeneralFastOCR",
            ApiVersion = "2018-11-19",
            DefaultRegion = "ap-guangzhou",
            AllowedParams = new[]
            {
                "ImageBase64", "ImageUrl", "IsPdf", "PdfPageNumber",
            },
            AvailabilityNote = "腾讯云 API 概览将 GeneralFastOCR 列在“仅老客户续费相关接口”下，新账号开通可用性以控制台为准（待账号实测）",
        },
        new()
        {
            Id = LocalPpOcrV6,
            Provider = "Local",
            DisplayName = "PP-OCRv6 small（离线）",
            Purpose = "断网/无需云端凭据的本机文字识别；不上传图片，不产生云端费用",
            Languages = "中英文与常见标点（PP-OCRv6 small 内置字符表，支持简体中文/英文混排）",
            SupportsCoordinates = false,
            PermissionRequirement = "无需云端凭据；需安装独立的 offline-ocr 组件（含模型、许可与运行库），程序会校验组件版本与完整性",
            BillingUrl = "",
            DocumentationUrl = "",
            VerifiedDate = "2026-12-19",
            Endpoint = "",
            ApiVersion = "",
            DefaultRegion = "",
            AllowedParams = Array.Empty<string>(),
            AvailabilityNote = "F5b 本地 OCR：模型随可选组件提供（Apache-2.0），按需加载；缺少组件/内存不足/识别失败只返回本地错误，不会自动上传图片或切换到云端接口",
        },
    };

    public static IReadOnlyList<OcrEndpointDefinition> All => Definitions;

    /// <summary>某服务商的内置产品列表（顺序与设置页下拉一致）。</summary>
    public static IReadOnlyList<OcrEndpointDefinition> ForProviderList(string? provider)
    {
        string? normalized = NormalizeProvider(provider);
        if (normalized == null) return Array.Empty<OcrEndpointDefinition>();
        return Definitions.Where(d => d.Provider == normalized).ToList();
    }

    public static bool TryGet(string? id, out OcrEndpointDefinition definition)
    {
        foreach (var d in Definitions)
        {
            if (string.Equals(d.Id, id, StringComparison.Ordinal))
            {
                definition = d;
                return true;
            }
        }
        definition = null!;
        return false;
    }

    public static OcrEndpointDefinition GetRequired(string? id)
    {
        if (TryGet(id, out var def)) return def;
        throw new InvalidOperationException($"未知的 OCR 接口 ID：{id}");
    }

    public static bool TryGetProvider(string? id, out string provider)
    {
        if (TryGet(id, out var def))
        {
            provider = def.Provider;
            return true;
        }
        provider = "";
        return false;
    }

    /// <summary>旧版 OcrProvider 值（Baidu / Tencent）或内置服务商名映射到默认内置接口 ID。</summary>
    public static string? ForProvider(string? provider)
    {
        return NormalizeProvider(provider) switch
        {
            "Baidu" => BaiduGeneralBasic,
            "Tencent" => TencentGeneralBasic,
            "Local" => LocalPpOcrV6,
            _ => null,
        };
    }

    /// <summary>把服务商名规范化为 Baidu / Tencent / Local；无法识别返回 null。</summary>
    public static string? NormalizeProvider(string? provider)
    {
        if (string.Equals(provider, "Baidu", StringComparison.OrdinalIgnoreCase)) return "Baidu";
        if (string.Equals(provider, "Tencent", StringComparison.OrdinalIgnoreCase)) return "Tencent";
        if (string.Equals(provider, "Local", StringComparison.OrdinalIgnoreCase)) return "Local";
        return null;
    }

    public static bool IsLocalProvider(string? provider) =>
        string.Equals(NormalizeProvider(provider), "Local", StringComparison.Ordinal);

    public static bool IsLocalProfile(string? profileId) =>
        TryGet(profileId, out var def) && def.Provider == "Local";

    public static string ProviderDisplayName(string? provider) =>
        NormalizeProvider(provider) switch
        {
            "Baidu" => "百度智能云",
            "Tencent" => "腾讯云",
            "Local" => "本地 OCR",
            _ => provider ?? "",
        };

    public static string DisplayName(string? id) =>
        TryGet(id, out var def) ? def.DisplayName : (id ?? "");

    /// <summary>含服务商前缀的完整展示名，例如“百度智能云 · 通用文字识别（标准版）”。</summary>
    public static string FullDisplayName(string? id) =>
        TryGet(id, out var def)
            ? $"{ProviderDisplayName(def.Provider)} · {def.DisplayName}"
            : (id ?? "");
}