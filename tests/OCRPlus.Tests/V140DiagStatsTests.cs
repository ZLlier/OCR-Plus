using System.IO;
using System.Net.Http;
using OCRPlus.Providers;
using OCRPlus.Services;

namespace OCRPlus.Tests;

/// <summary>R3：诊断日志按接口 ID 分开统计鉴权（ocr_auth）、接口测试（ocr_test）与识别（ocr）元数据。</summary>
public class V140DiagStatsTests : IDisposable
{
    private readonly TempDirectory _dir = new();
    private readonly bool _oldEnabled;
    private readonly string _oldPath;
    private readonly HttpClient _oldTencentHttp = TencentCloudClient.Http;

    public V140DiagStatsTests()
    {
        _oldEnabled = DiagLog.Enabled;
        _oldPath = DiagLog.LogFilePath;
    }

    public void Dispose()
    {
        DiagLog.Enabled = _oldEnabled;
        DiagLog.LogFilePath = _oldPath;
        TencentCloudClient.Http = _oldTencentHttp;
        BaiduOcrProvider.ResetAuthCacheForTests();
        ProviderFactory.ResetCache();
        _dir.Dispose();
    }

    [Fact]
    public async Task Baidu_AuthTestAndRecognitionAreLoggedSeparatelyWithInterfaceId()
    {
        BaiduOcrProvider.ResetAuthCacheForTests();
        DiagLog.Enabled = true;
        DiagLog.LogFilePath = _dir.File("baidu-diag.log");

        const string apiKey = "AK_SECRET_STATS_77";
        const string secretKey = "SK_SECRET_STATS_88";
        const string recognized = "OCR_TEXT_SECRET_99";
        int tokenCalls = 0, ocrCalls = 0;
        var handler = new FakeHttpHandler((_, url, _) =>
        {
            if (url.Contains("/oauth/2.0/token"))
            {
                Interlocked.Increment(ref tokenCalls);
                return Task.FromResult(TestUtil.Json("{\"access_token\":\"tok-stats\",\"expires_in\":3600}"));
            }
            Interlocked.Increment(ref ocrCalls);
            return Task.FromResult(TestUtil.Json($"{{\"words_result\":[{{\"words\":\"{recognized}\"}}]}}"));
        });
        var provider = new BaiduOcrProvider(
            new BaiduKeys { OcrApiKey = apiKey, OcrSecretKey = secretKey },
            OcrProfileCatalog.GetRequired(OcrProfileCatalog.BaiduGeneralBasic),
            new HttpClient(handler));

        await provider.ValidateCredentialsAsync(CancellationToken.None);
        await provider.TestProfileAsync(OcrTestSample.Png, CancellationToken.None);
        using (var service = new OcrService())
        {
            var result = await service.Start(new byte[] { 1, 2 }, provider).Task;
            Assert.Equal(OcrOutcome.Success, result.Outcome);
        }

        Assert.Equal(1, tokenCalls);
        Assert.Equal(2, ocrCalls); // 接口测试 1 次 + 识别 1 次
        var lines = File.ReadAllLines(_dir.File("baidu-diag.log"));
        Assert.Equal(1, lines.Count(l => l.Contains("op=ocr_auth ")));
        Assert.Equal(1, lines.Count(l => l.Contains("op=ocr_test ")));
        Assert.Equal(1, lines.Count(l => l.Contains("op=ocr ")));
        Assert.All(lines, l => Assert.Contains("provider=百度智能云", l));
        Assert.Contains(lines, l => l.Contains("op=ocr_auth ") && l.Contains("iface=baidu.general-basic") && l.Contains("errorCode=ok"));
        Assert.Contains(lines, l => l.Contains("op=ocr_test ") && l.Contains("iface=baidu.general-basic") && l.Contains("errorCode=ok"));
        Assert.Contains(lines, l => l.Contains("op=ocr ") && l.Contains("iface=baidu.general-basic") && l.Contains("errorCode=ok"));

        string all = File.ReadAllText(_dir.File("baidu-diag.log"));
        Assert.DoesNotContain(apiKey, all);
        Assert.DoesNotContain(secretKey, all);
        Assert.DoesNotContain(recognized, all);
    }

    [Fact]
    public async Task Tencent_AuthTestAndRecognitionAreLoggedSeparatelyWithInterfaceId()
    {
        DiagLog.Enabled = true;
        DiagLog.LogFilePath = _dir.File("tencent-diag.log");

        const string secretId = "SID_SECRET_STATS_11";
        const string secretKey = "SKEY_SECRET_STATS_22";
        const string recognized = "TENCENT_OCR_SECRET_33";
        int calls = 0;
        TencentCloudClient.Http = new HttpClient(new FakeHttpHandler((_, _, _) =>
        {
            Interlocked.Increment(ref calls);
            return Task.FromResult(TestUtil.Json(
                $"{{\"Response\":{{\"TextDetections\":[{{\"DetectedText\":\"{recognized}\"}}],\"RequestId\":\"r\"}}}}"));
        }));
        var provider = new TencentOcrProvider(
            new TencentKeys { SecretId = secretId, SecretKey = secretKey },
            OcrProfileCatalog.GetRequired(OcrProfileCatalog.TencentGeneralFast));

        await provider.ValidateCredentialsAsync(CancellationToken.None);
        await provider.TestProfileAsync(OcrTestSample.Png, CancellationToken.None);
        using (var service = new OcrService())
        {
            var result = await service.Start(new byte[] { 1, 2 }, provider).Task;
            Assert.Equal(OcrOutcome.Success, result.Outcome);
        }

        Assert.Equal(3, calls);
        var lines = File.ReadAllLines(_dir.File("tencent-diag.log"));
        Assert.Equal(1, lines.Count(l => l.Contains("op=ocr_auth ")));
        Assert.Equal(1, lines.Count(l => l.Contains("op=ocr_test ")));
        Assert.Equal(1, lines.Count(l => l.Contains("op=ocr ")));
        Assert.All(lines, l => Assert.Contains("provider=腾讯云", l));
        Assert.All(lines, l => Assert.Contains("iface=tencent.general-fast", l));
        Assert.Contains(lines, l => l.Contains("op=ocr_auth ") && l.Contains("errorCode=ok"));
        Assert.Contains(lines, l => l.Contains("op=ocr_test ") && l.Contains("errorCode=ok"));
        Assert.Contains(lines, l => l.Contains("op=ocr ") && l.Contains("errorCode=ok"));

        string all = File.ReadAllText(_dir.File("tencent-diag.log"));
        Assert.DoesNotContain(secretId, all);
        Assert.DoesNotContain(secretKey, all);
        Assert.DoesNotContain(recognized, all);
    }
}