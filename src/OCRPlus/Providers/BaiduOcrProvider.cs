using System.Diagnostics;
using OCRPlus.Services;
using System.Text.Json;

namespace OCRPlus.Providers;

/// <summary>百度智能云 OCR（按内置接口目录选择产品；请求参数按产品白名单生成）。</summary>
public sealed class BaiduOcrProvider : IOcrProvider
{
    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly HttpClient _http;
    private readonly Services.BaiduKeys _keys;
    private readonly OcrEndpointDefinition _endpoint;

    // ---- 鉴权状态：同一份凭据复用；并发首次请求共享一次刷新 ----
    private static readonly object AuthGate = new();
    private static string? _authKey;
    private static string? _authToken;
    private static DateTime _authExpiry; // UTC
    private static Task<string>? _authRefresh;

    public BaiduOcrProvider(Services.BaiduKeys keys, HttpClient? http = null)
        : this(keys, OcrProfileCatalog.GetRequired(OcrProfileCatalog.BaiduGeneralBasic), http)
    {
    }

    public BaiduOcrProvider(Services.BaiduKeys keys, OcrEndpointDefinition endpoint, HttpClient? http = null)
    {
        _keys = keys;
        _endpoint = endpoint;
        _http = http ?? SharedHttp;
    }

    public string Name => "百度智能云";
    public string ProfileId => _endpoint.Id;

    public async Task<string> RecognizeAsync(byte[] imagePng, CancellationToken ct)
    {
        EnsureKeys();
        if (!_endpoint.AllowedParams.Contains("image", StringComparer.Ordinal))
            throw new ProviderException("invalid_endpoint", $"接口 {_endpoint.Id} 未允许 image 参数");
        string key = CredentialKey(_keys);
        string token = await GetTokenAsync(key, forceRefresh: false, failedToken: null, _endpoint.Id, ct);

        for (int attempt = 0; ; attempt++)
        {
            var (text, errorCode, errorMessage) = await RequestOcrAsync(imagePng, token, ct);
            if (errorCode == null) return text ?? "";

            // 服务端明确报告令牌失效时：最多刷新并重试一次；其它错误直接返回
            bool tokenInvalid = errorCode is "110" or "111";
            if (tokenInvalid && attempt == 0)
            {
                token = await GetTokenAsync(key, forceRefresh: true, failedToken: token, _endpoint.Id, ct);
                continue;
            }
            throw new ProviderException(errorCode, $"百度OCR错误 {errorCode}：{errorMessage}");
        }
    }

    /// <summary>验证凭据：仅获取 OAuth 令牌，不执行识别（不计费、不标记接口测试通过）。</summary>
    public async Task<string> ValidateCredentialsAsync(CancellationToken ct)
    {
        EnsureKeys();
        await GetTokenAsync(CredentialKey(_keys), forceRefresh: false, failedToken: null, _endpoint.Id, ct);
        return "凭据有效";
    }

    /// <summary>测试此接口：使用有效的内置文字样图实际调用所选产品，要求返回非空识别文本（可能计费）。</summary>
    public async Task<string> TestProfileAsync(byte[] sampleImagePng, CancellationToken ct)
    {
        EnsureKeys();
        EnsureValidSample(sampleImagePng);
        var sw = Stopwatch.StartNew();
        try
        {
            string text = await RecognizeAsync(sampleImagePng, ct);
            if (string.IsNullOrWhiteSpace(text) || !text.Any(char.IsLetterOrDigit))
                throw new ProviderException("empty_result", "接口返回空结果，未通过测试");
            sw.Stop();
            DiagLog.Log("ocr_test", sw.ElapsedMilliseconds, text.Length, Name, "ok", _endpoint.Id);
            return $"接口测试通过（识别返回 {text.Length} 字）";
        }
        catch (Exception ex)
        {
            sw.Stop();
            string code = ex is ProviderException pe ? pe.ErrorCode : ex.GetType().Name;
            DiagLog.Log("ocr_test", sw.ElapsedMilliseconds, null, Name, code, _endpoint.Id);
            throw;
        }
    }

    private static void EnsureValidSample(byte[]? sample)
    {
        // 必须是完整有效的 PNG 样图（防止用不完整/无效图片误判通过）
        if (!Services.OcrTestSample.IsValidPng(sample))
            throw new ProviderException("invalid_sample", "内置文字样图无效或不完整");
    }

    /// <summary>统一的 OCR 请求与解析逻辑；参数按接口目录白名单过滤，路径使用目录中定义的端点。</summary>
    private async Task<(string? Text, string? ErrorCode, string? ErrorMessage)> RequestOcrAsync(
        byte[] imagePng, string token, CancellationToken ct)
    {
        var candidates = new Dictionary<string, string>
        {
            ["image"] = Convert.ToBase64String(imagePng),
            ["language_type"] = "CHN_ENG",
            ["detect_direction"] = "true",
            ["paragraph"] = "false",
        };
        var form = FilterAllowed(candidates);
        if (!form.ContainsKey("image"))
            throw new ProviderException("invalid_endpoint", $"接口 {_endpoint.Id} 未允许 image 参数");

        using var content = new FormUrlEncodedContent(form);
        using var resp = await _http.PostAsync(
            $"https://aip.baidubce.com{_endpoint.Endpoint}?access_token={Uri.EscapeDataString(token)}",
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
            if (root.ValueKind != JsonValueKind.Object)
                throw new ProviderException("invalid_response", "百度OCR返回无效响应（不是 JSON 对象）");
            if (root.TryGetProperty("error_code", out var ec))
            {
                string code = ec.ValueKind == JsonValueKind.Number && ec.TryGetInt32(out int n)
                    ? n.ToString() : ec.GetRawText();
                string msg = root.TryGetProperty("error_msg", out var m) && m.ValueKind == JsonValueKind.String
                    ? m.GetString() ?? "" : "";
                return (null, code, msg);
            }
            if (!root.TryGetProperty("words_result", out var words) || words.ValueKind != JsonValueKind.Array)
                throw new ProviderException("invalid_response", "百度OCR返回缺少 words_result");

            // 含位置接口返回 location 等额外字段；首版只统一输出可编辑纯文本
            var lines = new List<string>();
            foreach (var item in words.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                    throw new ProviderException("invalid_response", "百度OCR返回 words_result 格式异常");
                if (!item.TryGetProperty("words", out var w) || w.ValueKind == JsonValueKind.Null) continue;
                if (w.ValueKind != JsonValueKind.String)
                    throw new ProviderException("invalid_response", "百度OCR返回 words 字段格式异常");
                string? s = w.GetString();
                if (!string.IsNullOrEmpty(s)) lines.Add(s);
            }
            return (string.Join("\n", lines), null, null);
        }
    }

    private Dictionary<string, string> FilterAllowed(Dictionary<string, string> candidates)
    {
        var allowed = new HashSet<string>(_endpoint.AllowedParams, StringComparer.Ordinal);
        var result = new Dictionary<string, string>();
        foreach (var kv in candidates)
        {
            if (allowed.Contains(kv.Key)) result[kv.Key] = kv.Value;
        }
        return result;
    }

    private async Task<string> GetTokenAsync(string key, bool forceRefresh, string? failedToken,
        string interfaceId, CancellationToken ct)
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
                var task = FetchTokenAsync(key, _keys.OcrApiKey, _keys.OcrSecretKey, interfaceId);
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

    private async Task<string> FetchTokenAsync(string key, string apiKey, string secretKey, string interfaceId)
    {
        var sw = Stopwatch.StartNew();
        try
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
                if (root.ValueKind != JsonValueKind.Object)
                    throw new ProviderException("invalid_response", "百度鉴权返回无效响应");
                if (root.TryGetProperty("error", out var err))
                {
                    var errCode = err.ValueKind == JsonValueKind.String ? err.GetString() ?? "auth_error" : err.GetRawText();
                    throw new ProviderException(errCode, $"百度鉴权失败：{errCode}");
                }
                var token = root.TryGetProperty("access_token", out var t) && t.ValueKind == JsonValueKind.String
                    ? t.GetString() : null;
                if (string.IsNullOrEmpty(token))
                    throw new ProviderException("auth_error", "百度鉴权失败：响应缺少 access_token");
                int expiresIn = root.TryGetProperty("expires_in", out var e) && e.ValueKind == JsonValueKind.Number
                    ? (e.TryGetInt32(out int seconds) ? seconds : 0) : 0;

                lock (AuthGate)
                {
                    // 只写入与当前凭据匹配的状态（防止旧凭据的刷新结果覆盖新凭据）
                    if (_authKey == key)
                    {
                        _authToken = token;
                        _authExpiry = DateTime.UtcNow.AddSeconds(expiresIn - 60);
                    }
                }
                sw.Stop();
                DiagLog.Log("ocr_auth", sw.ElapsedMilliseconds, null, Name, "ok", interfaceId);
                return token;
            }
        }
        catch (Exception ex)
        {
            sw.Stop();
            string code = ex is ProviderException pe ? pe.ErrorCode : ex.GetType().Name;
            DiagLog.Log("ocr_auth", sw.ElapsedMilliseconds, null, Name, code, interfaceId);
            throw;
        }
    }

    private static string CredentialKey(Services.BaiduKeys keys) =>
        keys.OcrApiKey + "\u0000" + keys.OcrSecretKey;

    private void EnsureKeys()
    {
        if (string.IsNullOrEmpty(_keys.OcrApiKey) || string.IsNullOrEmpty(_keys.OcrSecretKey))
            throw new ProviderException("missing_config", "尚未配置百度 OCR 的 API Key / Secret Key，请到设置中填写");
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