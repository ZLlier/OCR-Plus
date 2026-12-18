using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OCRPlus.Providers;

/// <summary>
/// 腾讯云 TC3-HMAC-SHA256 签名客户端，OCR 与机器翻译共用。
/// </summary>
internal static class TencentCloudClient
{
    // 允许测试注入模拟 HTTP；生产使用默认客户端
    internal static HttpClient Http { get; set; } = new() { Timeout = TimeSpan.FromSeconds(20) };

    /// <summary>发起带签名的腾讯云 API 调用，返回 Response 节点。</summary>
    public static async Task<JsonElement> CallAsync(
        string service,
        string host,
        string action,
        string version,
        string region,
        Dictionary<string, object> body,
        Services.TencentKeys keys,
        CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(body);
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        var date = DateTime.UtcNow.ToString("yyyy-MM-dd");

        // 1. CanonicalRequest
        var signedHeaders = "content-type;host;x-tc-action";
        var canonicalRequest = string.Join("\n",
            "POST", "/", "",
            $"content-type:application/json; charset=utf-8\nhost:{host}\nx-tc-action:{action.ToLowerInvariant()}",
            signedHeaders,
            Sha256Hex(payload));

        // 2. StringToSign
        var credentialScope = $"{date}/{service}/tc3_request";
        var stringToSign = string.Join("\n",
            "TC3-HMAC-SHA256", timestamp, credentialScope, Sha256Hex(canonicalRequest));

        // 3. 派生签名密钥
        var secretDate = HmacSha256(Encoding.UTF8.GetBytes("TC3" + keys.SecretKey), date);
        var secretService = HmacSha256(secretDate, service);
        var secretSigning = HmacSha256(secretService, "tc3_request");
        var signature = Hex(HmacSha256(secretSigning, stringToSign));

        var authorization = $"TC3-HMAC-SHA256 Credential={keys.SecretId}/{credentialScope}, " +
                            $"SignedHeaders={signedHeaders}, Signature={signature}";

        using var request = new HttpRequestMessage(HttpMethod.Post, $"https://{host}/");
        request.Headers.TryAddWithoutValidation("Authorization", authorization);
        request.Headers.TryAddWithoutValidation("X-TC-Action", action);
        request.Headers.TryAddWithoutValidation("X-TC-Timestamp", timestamp);
        request.Headers.TryAddWithoutValidation("X-TC-Version", version);
        if (!string.IsNullOrEmpty(region))
            request.Headers.TryAddWithoutValidation("X-TC-Region", region);
        // StringContent 会自动追加 charset=utf-8，与签名使用的 content-type:application/json; charset=utf-8 一致
        request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

        var resp = await Http.SendAsync(request, ct);
        var json = await resp.Content.ReadAsStringAsync(ct);
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            throw new ProviderException("invalid_response", $"腾讯云{service}返回无效响应（HTTP {(int)resp.StatusCode}）");
        }
        using var parsed = doc;
        var root = parsed.RootElement;
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("Response", out var response))
        {
            if (response.ValueKind != JsonValueKind.Object)
                throw new ProviderException("invalid_response", "腾讯云返回 Response 格式异常");
            if (response.TryGetProperty("Error", out var error))
            {
                if (error.ValueKind != JsonValueKind.Object)
                    throw new ProviderException("invalid_response", "腾讯云返回 Error 格式异常");
                var code = error.TryGetProperty("Code", out var c) && c.ValueKind == JsonValueKind.String
                    ? c.GetString() ?? "?" : "?";
                var message = error.TryGetProperty("Message", out var m) && m.ValueKind == JsonValueKind.String
                    ? m.GetString() ?? "?" : "?";
                throw new ProviderException(code, $"腾讯云{service}错误 [{code}]：{message}");
            }
            return response.Clone();
        }
        throw new ProviderException("invalid_response", "腾讯云返回未知格式");
    }

    private static string Sha256Hex(string s)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(s));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static byte[] HmacSha256(byte[] key, string data)
    {
        using var hmac = new HMACSHA256(key);
        return hmac.ComputeHash(Encoding.UTF8.GetBytes(data));
    }

    private static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();
}
