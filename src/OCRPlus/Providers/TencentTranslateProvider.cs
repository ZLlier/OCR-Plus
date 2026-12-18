using System.Text.Json;

namespace OCRPlus.Providers;

/// <summary>腾讯云机器翻译（TMT TextTranslate）。</summary>
public sealed class TencentTranslateProvider : ITranslateProvider
{
    private readonly Services.TencentKeys _keys;

    public TencentTranslateProvider(Services.TencentKeys keys) => _keys = keys;

    public string Name => "腾讯云翻译";

    /// <summary>
    /// 内部语言代码 → 腾讯云 TMT 语言代码（官方文档：cloud.tencent.com/document/product/551/15619 / 15620）。
    /// 腾讯云使用 ISO 639-1：日语 ja、韩语 ko（与百度的 jp / kor 不同）；
    /// auto 仅可用于来源语言，不可作为目标语言。
    /// </summary>
    internal static string MapLanguage(string code, bool isSource)
    {
        switch (code)
        {
            case LanguageHelper.Auto:
                if (!isSource) throw new NotSupportedException("目标语言不支持自动识别");
                return "auto";
            case LanguageHelper.Zh: return "zh";
            case LanguageHelper.En: return "en";
            case LanguageHelper.Jp: return "ja";
            case LanguageHelper.Kr: return "ko";
            default:
                throw new NotSupportedException($"腾讯云翻译不支持的语言代码：{code}");
        }
    }

    public async Task<string> TranslateAsync(string text, string from, string to, CancellationToken ct)
    {
        EnsureKeys();
        string fromCode = MapLanguage(from, isSource: true);
        string toCode = MapLanguage(to, isSource: false);
        return await CallAsync(text, fromCode, toCode, ct);
    }

    private async Task<string> CallAsync(string text, string from, string to, CancellationToken ct)
    {
        var body = new Dictionary<string, object>
        {
            ["SourceText"] = text,
            ["Source"] = from,
            ["Target"] = to,
            ["ProjectId"] = 0,
        };
        var response = await TencentCloudClient.CallAsync(
            "tmt", "tmt.tencentcloudapi.com", "TextTranslate", "2018-03-21",
            "ap-guangzhou", body, _keys, ct);
        return response.TryGetProperty("TargetText", out var t) ? t.GetString() ?? "" : "";
    }

    public async Task<string> TestAsync(CancellationToken ct)
    {
        EnsureKeys();
        await TranslateAsync("hello", LanguageHelper.Auto, LanguageHelper.Zh, ct);
        return "鉴权成功";
    }

    private void EnsureKeys()
    {
        if (string.IsNullOrEmpty(_keys.SecretId) || string.IsNullOrEmpty(_keys.SecretKey))
            throw new InvalidOperationException("尚未配置腾讯云 SecretId / SecretKey，请到设置中填写");
    }
}