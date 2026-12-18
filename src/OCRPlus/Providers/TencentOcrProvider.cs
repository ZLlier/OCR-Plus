using System.Text.Json;

namespace OCRPlus.Providers;

/// <summary>腾讯云 OCR（通用印刷体识别 GeneralBasicOCR）。</summary>
public sealed class TencentOcrProvider : IOcrProvider
{
    private readonly Services.TencentKeys _keys;

    public TencentOcrProvider(Services.TencentKeys keys) => _keys = keys;

    public string Name => "腾讯云";

    public async Task<string> RecognizeAsync(byte[] imagePng, CancellationToken ct)
    {
        EnsureKeys();
        var body = new Dictionary<string, object>
        {
            ["ImageBase64"] = Convert.ToBase64String(imagePng),
            ["LanguageType"] = "auto",
        };
        var response = await TencentCloudClient.CallAsync(
            "ocr", "ocr.tencentcloudapi.com", "GeneralBasicOCR", "2018-11-19",
            "ap-guangzhou", body, _keys, ct);

        var lines = response.GetProperty("TextDetections")
            .EnumerateArray()
            .Select(x => x.GetProperty("DetectedText").GetString())
            .Where(s => !string.IsNullOrEmpty(s));
        return string.Join("\n", lines);
    }

    public async Task<string> TestAsync(CancellationToken ct)
    {
        EnsureKeys();
        // 1x1 白图：能正常走完鉴权与签名即视为连接成功
        var body = new Dictionary<string, object>
        {
            ["ImageBase64"] = Convert.ToBase64String(new byte[] { 0x89, 0x50, 0x4E, 0x47 }),
            ["LanguageType"] = "auto",
        };
        await TencentCloudClient.CallAsync(
            "ocr", "ocr.tencentcloudapi.com", "GeneralBasicOCR", "2018-11-19",
            "ap-guangzhou", body, _keys, ct);
        return "鉴权成功";
    }

    private void EnsureKeys()
    {
        if (string.IsNullOrEmpty(_keys.SecretId) || string.IsNullOrEmpty(_keys.SecretKey))
            throw new InvalidOperationException("尚未配置腾讯云 SecretId / SecretKey，请到设置中填写");
    }
}
