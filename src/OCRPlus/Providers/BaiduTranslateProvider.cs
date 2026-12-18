using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OCRPlus.Providers;

/// <summary>百度翻译开放平台（标准版）。</summary>
public sealed class BaiduTranslateProvider : ITranslateProvider
{
    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly HttpClient _http;
    private readonly Services.BaiduKeys _keys;

    public BaiduTranslateProvider(Services.BaiduKeys keys, HttpClient? http = null)
    {
        _keys = keys;
        _http = http ?? SharedHttp;
    }

    public string Name => "百度翻译";

    /// <summary>
    /// 内部语言代码 → 百度翻译 API 语言代码（官方文档：fanyi-api.baidu.com/doc/21）。
    /// 百度使用 jp / kor（非 ISO 的 ja / ko）；auto 仅可用于来源语言，不可作为目标语言。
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
            case LanguageHelper.Jp: return "jp";
            case LanguageHelper.Kr: return "kor";
            default:
                throw new NotSupportedException($"百度翻译不支持的语言代码：{code}");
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
        var salt = Random.Shared.Next(100000, 999999).ToString();
        var sign = Md5Hex($"{_keys.TranslateAppId}{text}{salt}{_keys.TranslateSecretKey}");
        var url = "https://fanyi-api.baidu.com/api/trans/vip/translate" +
                  $"?q={Uri.EscapeDataString(text)}&from={from}&to={to}" +
                  $"&appid={Uri.EscapeDataString(_keys.TranslateAppId)}&salt={salt}&sign={sign}";
        var json = await _http.GetStringAsync(url, ct);

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            throw new ProviderException("invalid_response", "百度翻译返回无效响应");
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.TryGetProperty("error_code", out var ec))
            {
                var code = ec.ValueKind == JsonValueKind.Number ? ec.GetInt32().ToString() : ec.GetString() ?? "";
                var msg = root.TryGetProperty("error_msg", out var m) ? m.GetString() ?? "" : "";
                throw new ProviderException(code, $"百度翻译错误 {code}：{msg}");
            }
            if (!root.TryGetProperty("trans_result", out var trans))
                throw new ProviderException("invalid_response", "百度翻译返回缺少 trans_result");
            var dsts = trans.EnumerateArray()
                .Select(x => x.TryGetProperty("dst", out var d) ? d.GetString() : null)
                .Where(s => !string.IsNullOrEmpty(s));
            return string.Join("\n", dsts);
        }
    }

    public async Task<string> TestAsync(CancellationToken ct)
    {
        EnsureKeys();
        await TranslateAsync("hello", LanguageHelper.Auto, LanguageHelper.Zh, ct);
        return "鉴权成功";
    }

    private void EnsureKeys()
    {
        if (string.IsNullOrEmpty(_keys.TranslateAppId) || string.IsNullOrEmpty(_keys.TranslateSecretKey))
            throw new InvalidOperationException("尚未配置百度翻译 APP ID / 密钥，请到设置中填写");
    }

    private static string Md5Hex(string s)
    {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes(s));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}