namespace OCRPlus.Providers;

/// <summary>内置 OCR 接口（产品）定义：配置仅引用稳定 ID，不存任意 URL/动作。</summary>
public sealed record OcrProfileDefinition(string Id, string Provider, string DisplayName);

/// <summary>
/// 内置 OCR 接口配置目录（R1 提供基础产品；R2 在后续版本扩展完整产品目录）。
/// 凭据仍按服务商存放在 Baidu / Tencent 密钥块中，接口配置只引用这里的 ID。
/// </summary>
public static class OcrProfileCatalog
{
    public const string BaiduGeneralBasic = "baidu.general-basic";
    public const string TencentGeneralBasic = "tencent.general-basic";

    private static readonly OcrProfileDefinition[] Definitions =
    {
        new(BaiduGeneralBasic, "Baidu", "百度智能云 · 通用文字识别（标准版）"),
        new(TencentGeneralBasic, "Tencent", "腾讯云 · 通用印刷体识别"),
    };

    public static IReadOnlyList<OcrProfileDefinition> All => Definitions;

    public static bool TryGet(string? id, out OcrProfileDefinition definition)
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

    /// <summary>旧版 OcrProvider 值（Baidu / Tencent，忽略大小写）映射到内置接口 ID。</summary>
    public static string? ForProvider(string? provider)
    {
        return NormalizeProvider(provider) switch
        {
            "Baidu" => BaiduGeneralBasic,
            "Tencent" => TencentGeneralBasic,
            _ => null,
        };
    }

    /// <summary>把服务商名规范化为 Baidu / Tencent；无法识别返回 null。</summary>
    public static string? NormalizeProvider(string? provider)
    {
        if (string.Equals(provider, "Baidu", StringComparison.OrdinalIgnoreCase)) return "Baidu";
        if (string.Equals(provider, "Tencent", StringComparison.OrdinalIgnoreCase)) return "Tencent";
        return null;
    }

    public static string DisplayName(string? id) =>
        TryGet(id, out var def) ? def.DisplayName : (id ?? "");
}