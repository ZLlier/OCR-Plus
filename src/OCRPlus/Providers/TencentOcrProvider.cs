using System.Diagnostics;
using OCRPlus.Services;
using System.Text.Json;

namespace OCRPlus.Providers;

/// <summary>腾讯云 OCR（按内置接口目录选择产品；请求参数按产品白名单生成）。</summary>
public sealed class TencentOcrProvider : IOcrProvider
{
    private readonly Services.TencentKeys _keys;
    private readonly OcrEndpointDefinition _endpoint;

    public TencentOcrProvider(Services.TencentKeys keys)
        : this(keys, OcrProfileCatalog.GetRequired(OcrProfileCatalog.TencentGeneralBasic))
    {
    }

    public TencentOcrProvider(Services.TencentKeys keys, OcrEndpointDefinition endpoint)
    {
        _keys = keys;
        _endpoint = endpoint;
    }

    public string Name => "腾讯云";
    public string ProfileId => _endpoint.Id;

    public async Task<string> RecognizeAsync(byte[] imagePng, CancellationToken ct)
    {
        EnsureKeys();
        var candidates = new Dictionary<string, object>
        {
            ["ImageBase64"] = Convert.ToBase64String(imagePng),
            ["LanguageType"] = "auto",
        };
        var allowed = new HashSet<string>(_endpoint.AllowedParams, StringComparer.Ordinal);
        var body = new Dictionary<string, object>();
        foreach (var kv in candidates)
        {
            if (allowed.Contains(kv.Key)) body[kv.Key] = kv.Value;
        }
        if (!body.ContainsKey("ImageBase64"))
            throw new ProviderException("invalid_endpoint", $"接口 {_endpoint.Id} 未允许 ImageBase64 参数");

        var response = await TencentCloudClient.CallAsync(
            "ocr", "ocr.tencentcloudapi.com", _endpoint.Endpoint, _endpoint.ApiVersion,
            _endpoint.DefaultRegion, body, _keys, ct);

        if (!response.TryGetProperty("TextDetections", out var detections) ||
            detections.ValueKind != JsonValueKind.Array)
            throw new ProviderException("invalid_response", "腾讯云OCR返回缺少 TextDetections");

        // 坐标/多边形等额外字段首版忽略，只输出可编辑纯文本
        var lines = new List<string>();
        foreach (var item in detections.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                throw new ProviderException("invalid_response", "腾讯云OCR返回 TextDetections 格式异常");
            if (!item.TryGetProperty("DetectedText", out var t) || t.ValueKind == JsonValueKind.Null) continue;
            if (t.ValueKind != JsonValueKind.String)
                throw new ProviderException("invalid_response", "腾讯云OCR返回 DetectedText 字段格式异常");
            string? s = t.GetString();
            if (!string.IsNullOrEmpty(s)) lines.Add(s);
        }
        return string.Join("\n", lines);
    }

    /// <summary>
    /// 验证凭据：腾讯云 OCR 无独立令牌接口，发送不含有效图片的最小请求，
    /// 仅根据返回码判断鉴权是否通过（鉴权类错误视为凭据/权限失败；其它业务错误说明鉴权已通过）。
    /// 该操作不执行识别、不代表接口测试通过，也不写入接口测试状态。
    /// </summary>
    public async Task<string> ValidateCredentialsAsync(CancellationToken ct)
    {
        EnsureKeys();
        var sw = Stopwatch.StartNew();
        try
        {
            var body = new Dictionary<string, object> { ["ImageBase64"] = "" };
            await TencentCloudClient.CallAsync(
                "ocr", "ocr.tencentcloudapi.com", _endpoint.Endpoint, _endpoint.ApiVersion,
                _endpoint.DefaultRegion, body, _keys, ct);
            sw.Stop();
            DiagLog.Log("ocr_auth", sw.ElapsedMilliseconds, null, Name, "ok", _endpoint.Id);
            return "凭据有效";
        }
        catch (ProviderException ex) when (!IsAuthFailure(ex.ErrorCode) &&
                                           !string.Equals(ex.ErrorCode, "invalid_response", StringComparison.OrdinalIgnoreCase))
        {
            sw.Stop();
            DiagLog.Log("ocr_auth", sw.ElapsedMilliseconds, null, Name, "ok", _endpoint.Id);
            return "凭据有效（鉴权通过，未执行识别）";
        }
        catch (Exception ex)
        {
            sw.Stop();
            string code = ex is ProviderException pe ? pe.ErrorCode : ex.GetType().Name;
            DiagLog.Log("ocr_auth", sw.ElapsedMilliseconds, null, Name, code, _endpoint.Id);
            throw;
        }
    }

    /// <summary>测试此接口：使用有效内置文字样图实际调用所选产品，要求返回非空识别文本（可能计费）。</summary>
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

    private static bool IsAuthFailure(string code) =>
        code.StartsWith("AuthFailure", StringComparison.OrdinalIgnoreCase) ||
        code.StartsWith("UnauthorizedOperation", StringComparison.OrdinalIgnoreCase);

    private static void EnsureValidSample(byte[]? sample)
    {
        if (!Services.OcrTestSample.IsValidPng(sample))
            throw new ProviderException("invalid_sample", "内置文字样图无效或不完整");
    }

    private void EnsureKeys()
    {
        if (string.IsNullOrEmpty(_keys.SecretId) || string.IsNullOrEmpty(_keys.SecretKey))
            throw new ProviderException("missing_config", "尚未配置腾讯云 SecretId / SecretKey，请到设置中填写");
    }
}