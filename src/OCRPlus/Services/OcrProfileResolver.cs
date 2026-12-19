using OCRPlus.Providers;

namespace OCRPlus.Services;

/// <summary>OCR 触发场景（R3）：决定使用默认/截图/剪贴板接口及备用接口。</summary>
public enum OcrScene
{
    Default,
    Screenshot,
    Clipboard,
}

/// <summary>一次 OCR 请求开始时解析出的主/备接口（接口 ID）。</summary>
public sealed record OcrRoute(OcrScene Scene, string PrimaryProfileId, string? FallbackProfileId)
{
    public bool HasFallback =>
        !string.IsNullOrEmpty(FallbackProfileId) &&
        !string.Equals(FallbackProfileId, PrimaryProfileId, StringComparison.Ordinal);
}

/// <summary>
/// R3：根据场景解析主接口与备用接口。
/// 场景接口为空时继承默认；备用关闭/为空/与主接口相同时不启用备用。
/// 请求开始时调用一次并保存结果，在途请求不受之后修改设置影响。
/// </summary>
public static class OcrProfileResolver
{
    public static OcrRoute Resolve(AppConfig cfg, OcrScene scene)
    {
        string defaultId = cfg.Ocr?.DefaultProfileId ?? "";
        string primary = scene switch
        {
            OcrScene.Screenshot when !string.IsNullOrWhiteSpace(cfg.Ocr?.ScreenshotProfileId)
                => cfg.Ocr!.ScreenshotProfileId,
            OcrScene.Clipboard when !string.IsNullOrWhiteSpace(cfg.Ocr?.ClipboardProfileId)
                => cfg.Ocr!.ClipboardProfileId,
            _ => defaultId,
        };

        string? fallback = null;
        if (cfg.Ocr?.EnableFallback == true &&
            !string.IsNullOrWhiteSpace(cfg.Ocr.FallbackProfileId) &&
            !string.Equals(cfg.Ocr.FallbackProfileId, primary, StringComparison.Ordinal))
        {
            fallback = cfg.Ocr.FallbackProfileId;
        }
        return new OcrRoute(scene, primary, fallback);
    }

    /// <summary>所有场景实际会使用的有效主接口 ID（去重）。</summary>
    public static IReadOnlyList<string> ResolveEffectivePrimaryIds(AppConfig cfg)
    {
        var ids = new List<string>();
        foreach (var scene in new[] { OcrScene.Default, OcrScene.Screenshot, OcrScene.Clipboard })
        {
            string id = Resolve(cfg, scene).PrimaryProfileId;
            if (!string.IsNullOrWhiteSpace(id) && !ids.Contains(id, StringComparer.Ordinal))
                ids.Add(id);
        }
        return ids;
    }

    /// <summary>备用接口服务商是否与任一场景主接口服务商不同（跨服务商需用户明确同意再次上传）。</summary>
    public static bool IsCrossProviderFallback(AppConfig cfg)
    {
        if (cfg.Ocr?.EnableFallback != true || string.IsNullOrWhiteSpace(cfg.Ocr.FallbackProfileId))
            return false;
        if (!OcrProfileCatalog.TryGetProvider(cfg.Ocr.FallbackProfileId, out string fallbackProvider))
            return false;
        if (OcrProfileCatalog.IsLocalProvider(fallbackProvider))
            return false; // 备用为本机离线 OCR：不会再次上传图片，无需跨服务商同意
        foreach (string id in ResolveEffectivePrimaryIds(cfg))
        {
            if (OcrProfileCatalog.TryGetProvider(id, out string primaryProvider) &&
                !string.Equals(primaryProvider, fallbackProvider, StringComparison.Ordinal))
                return true;
        }
        return false;
    }
}

/// <summary>
/// R3 备用接口切换许可清单：
/// 仅允许已核实、会明确拒绝本次识别且换接口可能成功的厂商硬额度/配额错误码；
/// 鉴权、权限、参数、QPS/限频、网络/超时、空结果、取消、响应异常等一律不切换。
/// 免费额度用完后厂商可能直接按量计费而不会返回这些错误码，因此程序不承诺“用尽即切换”。
/// 核验日期 2026-12-18：
/// - 百度 OCR 错误码：17 每日请求量超限、19 总请求量超限、216604 可用配额不足
///   （https://ai.baidu.com/ai-doc/OCR/dk3h7y5vr）
/// - 腾讯云 OCR 错误码：FailedOperation.ResourcePackExhausted、FailedOperation.CountLimitError、
///   LimitExceeded、ResourceUnavailable.ResourcePackageRunOut
///   （https://cloud.tencent.com/document/api/866/34937 与 https://cloud.tencent.com/document/product/866/33528）
/// </summary>
public static class OcrFallbackPolicy
{
    private static readonly HashSet<string> BaiduSwitchableCodes = new(StringComparer.Ordinal)
    {
        "17",
        "19",
        "216604",
    };

    private static readonly HashSet<string> TencentSwitchableCodes = new(StringComparer.Ordinal)
    {
        "FailedOperation.ResourcePackExhausted",
        "FailedOperation.CountLimitError",
        "LimitExceeded",
        "ResourceUnavailable.ResourcePackageRunOut",
    };

    public static bool IsSwitchable(string? profileId, string? errorCode)
    {
        if (string.IsNullOrWhiteSpace(profileId) || string.IsNullOrWhiteSpace(errorCode))
            return false;
        if (!OcrProfileCatalog.TryGet(profileId, out var def))
            return false;
        return IsSwitchableProvider(def.Provider, errorCode);
    }

    public static bool IsSwitchableProvider(string? provider, string? errorCode)
    {
        if (string.IsNullOrWhiteSpace(errorCode)) return false;
        string? normalized = OcrProfileCatalog.NormalizeProvider(provider);
        return normalized switch
        {
            "Baidu" => BaiduSwitchableCodes.Contains(errorCode),
            "Tencent" => TencentSwitchableCodes.Contains(errorCode),
            _ => false,
        };
    }

    public static IReadOnlyCollection<string> SwitchableCodesFor(string? provider)
    {
        string? normalized = OcrProfileCatalog.NormalizeProvider(provider);
        return normalized == "Tencent" ? TencentSwitchableCodes : normalized == "Baidu" ? BaiduSwitchableCodes : Array.Empty<string>();
    }
}