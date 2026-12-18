using System.Text.Json;

namespace OCRPlus.Providers;

/// <summary>百度智能云 OCR（通用文字识别标准版）。</summary>
public sealed class BaiduOcrProvider : IOcrProvider
{
    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly HttpClient _http;
    private readonly Services.BaiduKeys _keys;

    // ---- 鉴权状态：同一份凭据复用；并发首次请求共享一次刷新 ----
    private static readonly object AuthGate = new();
    private static string? _authKey;
    private static string? _authToken;
    private static DateTime _authExpiry; // UTC
    private static Task<string>? _authRefresh;

    public BaiduOcrProvider(Services.BaiduKeys keys, HttpClient? http = null)
    {
        _keys = keys;
        _http = http ?? SharedHttp;
    }

    public string Name => "百度智能云";

    public async Task<string> RecognizeAsync(byte[] imagePng, CancellationToken ct)
    {
        EnsureKeys();
        string key = CredentialKey(_keys);
        string token = await GetTokenAsync(key, forceRefresh: false, failedToken: null, ct);

        for (int attempt = 0; ; attempt++)
        {
            var (text, errorCode, errorMessage) = await RequestOcrAsync(imagePng, token, ct);
            if (errorCode == null) return text ?? "";

            // 服务端明确报告令牌失效时：最多刷新并重试一次；其它错误直接返回
            bool tokenInvalid = errorCode is "110" or "111";
            if (tokenInvalid && attempt == 0)
            {
                token = await GetTokenAsync(key, forceRefresh: true, failedToken: token, ct);
                continue;
            }
            throw new ProviderException(errorCode, $"百度OCR错误 {errorCode}：{errorMessage}");
        }
    }

    public async Task<string> TestAsync(CancellationToken ct)
    {
        EnsureKeys();
        await GetTokenAsync(CredentialKey(_keys), forceRefresh: false, failedToken: null, ct);
        return "鉴权成功";
    }

    /// <summary>统一的 OCR 请求与解析逻辑。</summary>
    private async Task<(string? Text, string? ErrorCode, string? ErrorMessage)> RequestOcrAsync(
        byte[] imagePng, string token, CancellationToken ct)
    {
        var form = new Dictionary<string, string>
        {
            ["image"] = Convert.ToBase64String(imagePng),
            ["language_type"] = "CHN_ENG",
            ["detect_direction"] = "true",
            ["paragraph"] = "false",
        };
        using var content = new FormUrlEncodedContent(form);
        using var resp = await _http.PostAsync(
            $"https://aip.baidubce.com/rest/2.0/ocr/v1/general_basic?access_token={Uri.EscapeDataString(token)}",
            content, ct);
        var json = await resp.Content.ReadAsStringAsync(ct);

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            throw new ProviderException("invalid_response", $"百度OCR返回无效响应（HTTP {(int)resp.StatusCode}）");
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.TryGetProperty("error_code", out var ec))
            {
                string code = ec.ValueKind == JsonValueKind.Number ? ec.GetInt32().ToString() : ec.ToString();
                string msg = root.TryGetProperty("error_msg", out var m) ? m.GetString() ?? "" : "";
                return (null, code, msg);
            }
            if (!root.TryGetProperty("words_result", out var words))
                throw new ProviderException("invalid_response", "百度OCR返回缺少 words_result");

            var lines = words.EnumerateArray()
                .Select(x => x.TryGetProperty("words", out var w) ? w.GetString() : null)
                .Where(s => !string.IsNullOrEmpty(s));
            return (string.Join("\n", lines), null, null);
        }
    }

    private async Task<string> GetTokenAsync(string key, bool forceRefresh, string? failedToken, CancellationToken ct)
    {
        Task<string> refresh;
        lock (AuthGate)
        {
            if (_authKey != key)
            {
                // 凭据已更换：旧鉴权状态全部失效
                _authKey = key;
                _authToken = null;
                _authExpiry = DateTime.MinValue;
                _authRefresh = null;
            }
            if (forceRefresh && _authToken != null && _authToken == failedToken)
            {
                _authToken = null;
                _authExpiry = DateTime.MinValue;
            }
            if (_authToken != null && DateTime.UtcNow < _authExpiry)
                return _authToken;

            // 并发首次请求共享同一个刷新任务
            if (_authRefresh == null)
            {
                var task = FetchTokenAsync(key, _keys.OcrApiKey, _keys.OcrSecretKey);
                _authRefresh = task;
                refresh = task;
                // 任务完成后清理（在赋值之后注册，避免同步完成时先于赋值执行）
                _ = task.ContinueWith(t =>
                {
                    lock (AuthGate)
                    {
                        if (ReferenceEquals(_authRefresh, t) && _authKey == key)
                            _authRefresh = null;
                    }
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
            else
            {
                refresh = _authRefresh;
            }
        }
        // 单个调用者取消只影响自己的等待，不影响共享刷新任务
        return await refresh.WaitAsync(ct);
    }

    private async Task<string> FetchTokenAsync(string key, string apiKey, string secretKey)
    {
        var url = "https://aip.baidubce.com/oauth/2.0/token" +
                  $"?grant_type=client_credentials&client_id={Uri.EscapeDataString(apiKey)}" +
                  $"&client_secret={Uri.EscapeDataString(secretKey)}";
        var json = await _http.GetStringAsync(url, CancellationToken.None);

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            throw new ProviderException("invalid_response", "百度鉴权返回无效响应");
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.TryGetProperty("error", out var err))
            {
                var errCode = err.GetString() ?? "auth_error";
                throw new ProviderException(errCode, $"百度鉴权失败：{errCode}");
            }
            var token = root.TryGetProperty("access_token", out var t) ? t.GetString() : null;
            if (string.IsNullOrEmpty(token))
                throw new ProviderException("auth_error", "百度鉴权失败：响应缺少 access_token");
            int expiresIn = root.TryGetProperty("expires_in", out var e) ? e.GetInt32() : 0;

            lock (AuthGate)
            {
                // 只写入与当前凭据匹配的状态（防止旧凭据的刷新结果覆盖新凭据）
                if (_authKey == key)
                {
                    _authToken = token;
                    _authExpiry = DateTime.UtcNow.AddSeconds(expiresIn - 60);
                }
            }
            return token;
        }
    }

    private static string CredentialKey(Services.BaiduKeys keys) =>
        keys.OcrApiKey + "\u0000" + keys.OcrSecretKey;

    private void EnsureKeys()
    {
        if (string.IsNullOrEmpty(_keys.OcrApiKey) || string.IsNullOrEmpty(_keys.OcrSecretKey))
            throw new InvalidOperationException("尚未配置百度 OCR 的 API Key / Secret Key，请到设置中填写");
    }

    /// <summary>清除共享鉴权缓存（测试与配置失效时使用）。</summary>
    internal static void ResetAuthCacheForTests()
    {
        lock (AuthGate)
        {
            _authKey = null;
            _authToken = null;
            _authExpiry = DateTime.MinValue;
            _authRefresh = null;
        }
    }
}