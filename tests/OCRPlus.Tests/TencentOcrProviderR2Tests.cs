using System.Net.Http;
using System.Text.Json;
using OCRPlus.Providers;
using OCRPlus.Services;

namespace OCRPlus.Tests;

/// <summary>R2：腾讯云 3 个内置产品的实际请求、响应解析、凭据验证与接口测试行为。</summary>
public class TencentOcrProviderR2Tests : IDisposable
{
    private readonly HttpClient _originalHttp;

    public TencentOcrProviderR2Tests()
    {
        _originalHttp = TencentCloudClient.Http;
    }

    public void Dispose()
    {
        TencentCloudClient.Http = _originalHttp;
        ProviderFactory.ResetCache();
    }

    private static TencentKeys Keys() => new()
    {
        SecretId = "sid-" + TestUtil.NewKey(),
        SecretKey = "skey-" + TestUtil.NewKey(),
    };

    private static string Header(HttpRequestMessage req, string name) =>
        req.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() ?? "" : "";

    private static Dictionary<string, string?> JsonBody(string body)
    {
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.EnumerateObject().ToDictionary(
            p => p.Name,
            p => p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : p.Value.GetRawText());
    }

    [Fact]
    public void DefaultConstructor_UsesTencentGeneralBasic()
    {
        var provider = new TencentOcrProvider(new TencentKeys());
        Assert.Equal(OcrProfileCatalog.TencentGeneralBasic, provider.ProfileId);
        Assert.Equal("腾讯云", provider.Name);
    }

    [Theory]
    [InlineData(OcrProfileCatalog.TencentGeneralBasic, "GeneralBasicOCR", true)]
    [InlineData(OcrProfileCatalog.TencentGeneralAccurate, "GeneralAccurateOCR", false)]
    [InlineData(OcrProfileCatalog.TencentGeneralFast, "GeneralFastOCR", false)]
    public async Task Recognize_UsesSelectedActionVersionRegion_WithWhitelistedBody(
        string id, string action, bool expectsLanguageType)
    {
        var def = OcrProfileCatalog.GetRequired(id);
        var keys = Keys();
        var image = new byte[] { 1, 2, 3, 4, 5 };
        string? url = null, reqAction = null, reqVersion = null, reqRegion = null, auth = null, body = null;

        var handler = new FakeHttpHandler(async (req, u, ct) =>
        {
            url = u;
            reqAction = Header(req, "X-TC-Action");
            reqVersion = Header(req, "X-TC-Version");
            reqRegion = Header(req, "X-TC-Region");
            auth = Header(req, "Authorization");
            body = req.Content == null ? "" : await req.Content.ReadAsStringAsync(ct);
            return TestUtil.Json(
                "{\"Response\":{\"TextDetections\":[" +
                "{\"DetectedText\":\"第一行\",\"Polygon\":[{\"X\":1,\"Y\":2}]}," +
                "{\"DetectedText\":\"second\",\"Confidence\":99}]," +
                "\"RequestId\":\"r1\"}}");
        });
        TencentCloudClient.Http = new HttpClient(handler);

        var provider = new TencentOcrProvider(keys, def);
        Assert.Equal(id, provider.ProfileId);
        Assert.Equal("腾讯云", provider.Name);

        string text = await provider.RecognizeAsync(image, CancellationToken.None);

        // 坐标/多边形等额外字段首版忽略，只输出可编辑纯文本
        Assert.Equal("第一行\nsecond", text);
        Assert.DoesNotContain("Polygon", text);

        Assert.Equal("https://ocr.tencentcloudapi.com/", url);
        Assert.Equal(action, reqAction);
        Assert.Equal("2018-11-19", reqVersion);
        Assert.Equal("ap-guangzhou", reqRegion);
        Assert.NotNull(auth);
        Assert.StartsWith("TC3-HMAC-SHA256 Credential=", auth);

        Assert.NotNull(body);
        var props = JsonBody(body!);
        Assert.Equal(Convert.ToBase64String(image), props["ImageBase64"]);
        Assert.All(props.Keys, k => Assert.Contains(k, def.AllowedParams));
        Assert.Equal(expectsLanguageType, props.ContainsKey("LanguageType"));
        if (expectsLanguageType) Assert.Equal("auto", props["LanguageType"]);
        Assert.DoesNotContain("ImageUrl", props.Keys);
        Assert.Single(handler.Urls);
    }

    [Fact]
    public async Task Recognize_CustomWhitelist_FiltersBody_AndMissingImageFailsBeforeHttp()
    {
        var keys = Keys();
        string? body = null;
        var handler = new FakeHttpHandler(async (req, _, ct) =>
        {
            body = req.Content == null ? "" : await req.Content.ReadAsStringAsync(ct);
            return TestUtil.Json("{\"Response\":{\"TextDetections\":[{\"DetectedText\":\"ok\"}]}}");
        });
        TencentCloudClient.Http = new HttpClient(handler);

        var def = new OcrEndpointDefinition
        {
            Id = "tencent.custom-test",
            Provider = "Tencent",
            Endpoint = "GeneralBasicOCR",
            ApiVersion = "2018-11-19",
            DefaultRegion = "ap-guangzhou",
            AllowedParams = new[] { "ImageBase64" },
        };
        var provider = new TencentOcrProvider(keys, def);
        Assert.Equal("ok", await provider.RecognizeAsync(new byte[] { 7, 8 }, CancellationToken.None));
        Assert.NotNull(body);
        var props = JsonBody(body!);
        Assert.Single(props);
        Assert.Equal(Convert.ToBase64String(new byte[] { 7, 8 }), props["ImageBase64"]);

        // 端点白名单不含 ImageBase64：不发送请求，直接报错
        var badHandler = new FakeHttpHandler((_, _, _) => throw new InvalidOperationException("不应发送请求"));
        TencentCloudClient.Http = new HttpClient(badHandler);
        var badDef = new OcrEndpointDefinition
        {
            Id = "tencent.bad",
            Provider = "Tencent",
            Endpoint = "GeneralBasicOCR",
            ApiVersion = "2018-11-19",
            DefaultRegion = "ap-guangzhou",
            AllowedParams = new[] { "LanguageType" },
        };
        var badProvider = new TencentOcrProvider(keys, badDef);
        var ex = await Assert.ThrowsAsync<ProviderException>(() =>
            badProvider.RecognizeAsync(new byte[] { 1 }, CancellationToken.None));
        Assert.Equal("invalid_endpoint", ex.ErrorCode);
        Assert.Empty(badHandler.Urls);
    }

    [Theory]
    [InlineData(OcrProfileCatalog.TencentGeneralBasic)]
    [InlineData(OcrProfileCatalog.TencentGeneralAccurate)]
    [InlineData(OcrProfileCatalog.TencentGeneralFast)]
    public async Task Recognize_EmptyDetections_ReturnsEmptyString_ForEveryProduct(string id)
    {
        var def = OcrProfileCatalog.GetRequired(id);
        string? action = null;
        TencentCloudClient.Http = new HttpClient(new FakeHttpHandler((req, _, _) =>
        {
            action = Header(req, "X-TC-Action");
            return Task.FromResult(TestUtil.Json("{\"Response\":{\"TextDetections\":[],\"RequestId\":\"r\"}}"));
        }));
        var provider = new TencentOcrProvider(Keys(), def);
        Assert.Equal("", await provider.RecognizeAsync(new byte[] { 1 }, CancellationToken.None));
        Assert.Equal(def.Endpoint, action);
    }

    [Fact]
    public async Task Recognize_AbnormalResponse_ThrowsInvalidResponse_ForEveryProduct()
    {
        string[] badBodies =
        {
            "{\"Response\":{}}",
            "{\"Response\":{\"TextDetections\":{}}}",
            "{\"Response\":{\"TextDetections\":[\"bad\"]}}",
            "{\"Response\":{\"TextDetections\":[{\"DetectedText\":123}]}}",
            "{\"Response\":\"bad\"}",
            "{\"Response\":{\"Error\":\"bad\"}}",
            "{}",
            "[]",
            "not-json",
        };
        foreach (var def in OcrProfileCatalog.ForProviderList("Tencent"))
        {
            foreach (var badBody in badBodies)
            {
                string body = badBody;
                TencentCloudClient.Http = new HttpClient(new FakeHttpHandler((_, _, _) =>
                    Task.FromResult(TestUtil.Json(body))));
                var provider = new TencentOcrProvider(Keys(), def);

                var ex = await Assert.ThrowsAsync<ProviderException>(() =>
                    provider.RecognizeAsync(new byte[] { 1 }, CancellationToken.None));
                Assert.Equal("invalid_response", ex.ErrorCode);
            }
        }
    }

    [Theory]
    [InlineData(OcrProfileCatalog.TencentGeneralBasic, "AuthFailure.UnauthorizedOperation", "not authorized")]
    [InlineData(OcrProfileCatalog.TencentGeneralBasic, "RequestLimitExceeded", "quota exceeded")]
    [InlineData(OcrProfileCatalog.TencentGeneralBasic, "LimitExceeded", "limit exceeded")]
    [InlineData(OcrProfileCatalog.TencentGeneralBasic, "UnauthorizedOperation", "no permission")]
    [InlineData(OcrProfileCatalog.TencentGeneralAccurate, "AuthFailure.UnauthorizedOperation", "not authorized")]
    [InlineData(OcrProfileCatalog.TencentGeneralAccurate, "RequestLimitExceeded", "quota exceeded")]
    [InlineData(OcrProfileCatalog.TencentGeneralAccurate, "LimitExceeded", "limit exceeded")]
    [InlineData(OcrProfileCatalog.TencentGeneralAccurate, "UnauthorizedOperation", "no permission")]
    [InlineData(OcrProfileCatalog.TencentGeneralFast, "AuthFailure.UnauthorizedOperation", "not authorized")]
    [InlineData(OcrProfileCatalog.TencentGeneralFast, "RequestLimitExceeded", "quota exceeded")]
    [InlineData(OcrProfileCatalog.TencentGeneralFast, "LimitExceeded", "limit exceeded")]
    [InlineData(OcrProfileCatalog.TencentGeneralFast, "UnauthorizedOperation", "no permission")]
    public async Task Recognize_PermissionOrQuotaError_ThrowsWithoutFallback(
        string id, string code, string message)
    {
        var def = OcrProfileCatalog.GetRequired(id);
        int calls = 0;
        string? action = null;
        TencentCloudClient.Http = new HttpClient(new FakeHttpHandler((req, _, _) =>
        {
            Interlocked.Increment(ref calls);
            action = Header(req, "X-TC-Action");
            return Task.FromResult(TestUtil.Json(
                $"{{\"Response\":{{\"Error\":{{\"Code\":\"{code}\",\"Message\":\"{message}\"}},\"RequestId\":\"r\"}}}}"));
        }));
        var provider = new TencentOcrProvider(Keys(), def);

        var ex = await Assert.ThrowsAsync<ProviderException>(() =>
            provider.RecognizeAsync(new byte[] { 1 }, CancellationToken.None));
        Assert.Equal(code, ex.ErrorCode);
        Assert.Contains(code, ex.Message);
        Assert.Equal(def.Endpoint, action);
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(OcrProfileCatalog.TencentGeneralBasic)]
    [InlineData(OcrProfileCatalog.TencentGeneralAccurate)]
    [InlineData(OcrProfileCatalog.TencentGeneralFast)]
    public async Task TestProfile_UsesBuiltInSample_OnSelectedProduct_AndRequiresRecognizedText(string id)
    {
        var def = OcrProfileCatalog.GetRequired(id);
        int calls = 0;
        string? action = null, body = null;
        TencentCloudClient.Http = new HttpClient(new FakeHttpHandler(async (req, _, ct) =>
        {
            Interlocked.Increment(ref calls);
            action = Header(req, "X-TC-Action");
            body = req.Content == null ? "" : await req.Content.ReadAsStringAsync(ct);
            return TestUtil.Json("{\"Response\":{\"TextDetections\":[{\"DetectedText\":\"OCR TEST 12345\"}]}}");
        }));
        var provider = new TencentOcrProvider(Keys(), def);

        string result = await provider.TestProfileAsync(OcrTestSample.Png, CancellationToken.None);

        Assert.Contains("接口测试通过", result);
        Assert.Contains("14", result);
        Assert.Equal(1, calls);
        Assert.Equal(def.Endpoint, action);
        Assert.NotNull(body);
        var props = JsonBody(body!);
        Assert.Equal(Convert.ToBase64String(OcrTestSample.Png), props["ImageBase64"]);
        Assert.All(props.Keys, k => Assert.Contains(k, def.AllowedParams));
        Assert.DoesNotContain("ImageUrl", props.Keys);
    }

    [Theory]
    [InlineData(OcrProfileCatalog.TencentGeneralBasic, "{\"Response\":{\"TextDetections\":[]}}")]
    [InlineData(OcrProfileCatalog.TencentGeneralBasic, "{\"Response\":{\"TextDetections\":[{\"DetectedText\":\"\"}]}}")]
    [InlineData(OcrProfileCatalog.TencentGeneralBasic, "{\"Response\":{\"TextDetections\":[{\"DetectedText\":\"  --- \"}]}}")]
    [InlineData(OcrProfileCatalog.TencentGeneralAccurate, "{\"Response\":{\"TextDetections\":[]}}")]
    [InlineData(OcrProfileCatalog.TencentGeneralAccurate, "{\"Response\":{\"TextDetections\":[{\"DetectedText\":\"\"}]}}")]
    [InlineData(OcrProfileCatalog.TencentGeneralAccurate, "{\"Response\":{\"TextDetections\":[{\"DetectedText\":\"  --- \"}]}}")]
    [InlineData(OcrProfileCatalog.TencentGeneralFast, "{\"Response\":{\"TextDetections\":[]}}")]
    [InlineData(OcrProfileCatalog.TencentGeneralFast, "{\"Response\":{\"TextDetections\":[{\"DetectedText\":\"\"}]}}")]
    [InlineData(OcrProfileCatalog.TencentGeneralFast, "{\"Response\":{\"TextDetections\":[{\"DetectedText\":\"  --- \"}]}}")]
    public async Task TestProfile_EmptyOrMeaninglessResult_Fails(string id, string responseJson)
    {
        var def = OcrProfileCatalog.GetRequired(id);
        int calls = 0;
        TencentCloudClient.Http = new HttpClient(new FakeHttpHandler((_, _, _) =>
        {
            Interlocked.Increment(ref calls);
            return Task.FromResult(TestUtil.Json(responseJson));
        }));
        var provider = new TencentOcrProvider(Keys(), def);

        var ex = await Assert.ThrowsAsync<ProviderException>(() =>
            provider.TestProfileAsync(OcrTestSample.Png, CancellationToken.None));
        Assert.Equal("empty_result", ex.ErrorCode);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task TestProfile_RejectsIncompleteOrInvalidSample_WithoutAnyRequest()
    {
        int calls = 0;
        TencentCloudClient.Http = new HttpClient(new FakeHttpHandler((_, _, _) =>
        {
            Interlocked.Increment(ref calls);
            throw new InvalidOperationException("不应发送请求");
        }));
        var provider = new TencentOcrProvider(Keys(),
            OcrProfileCatalog.GetRequired(OcrProfileCatalog.TencentGeneralBasic));

        byte[][] badSamples =
        {
            null!,
            Array.Empty<byte>(),
            new byte[] { 0x89, 0x50, 0x4E, 0x47 },
            OcrTestSample.Png[..40],
            OcrTestSample.Png[..^1],
        };
        foreach (var sample in badSamples)
        {
            var ex = await Assert.ThrowsAsync<ProviderException>(() =>
                provider.TestProfileAsync(sample, CancellationToken.None));
            Assert.Equal("invalid_sample", ex.ErrorCode);
        }
        Assert.Equal(0, calls);
    }

    [Theory]
    [InlineData(OcrProfileCatalog.TencentGeneralBasic, "AuthFailure.UnauthorizedOperation")]
    [InlineData(OcrProfileCatalog.TencentGeneralBasic, "RequestLimitExceeded")]
    [InlineData(OcrProfileCatalog.TencentGeneralAccurate, "AuthFailure.UnauthorizedOperation")]
    [InlineData(OcrProfileCatalog.TencentGeneralAccurate, "RequestLimitExceeded")]
    [InlineData(OcrProfileCatalog.TencentGeneralFast, "AuthFailure.UnauthorizedOperation")]
    [InlineData(OcrProfileCatalog.TencentGeneralFast, "RequestLimitExceeded")]
    public async Task TestProfile_ServiceError_FailsWithoutFallback(string id, string code)
    {
        var def = OcrProfileCatalog.GetRequired(id);
        int calls = 0;
        string? action = null;
        TencentCloudClient.Http = new HttpClient(new FakeHttpHandler((req, _, _) =>
        {
            Interlocked.Increment(ref calls);
            action = Header(req, "X-TC-Action");
            return Task.FromResult(TestUtil.Json(
                $"{{\"Response\":{{\"Error\":{{\"Code\":\"{code}\",\"Message\":\"err\"}}}}}}"));
        }));
        var provider = new TencentOcrProvider(Keys(), def);

        var ex = await Assert.ThrowsAsync<ProviderException>(() =>
            provider.TestProfileAsync(OcrTestSample.Png, CancellationToken.None));
        Assert.Equal(code, ex.ErrorCode);
        Assert.Equal(def.Endpoint, action);
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(OcrProfileCatalog.TencentGeneralBasic)]
    [InlineData(OcrProfileCatalog.TencentGeneralAccurate)]
    [InlineData(OcrProfileCatalog.TencentGeneralFast)]
    public async Task ValidateCredentials_UsesSelectedActionAndEmptyImage_DistinguishesAuthFromBusinessErrors(string id)
    {
        // 业务参数错误（非鉴权失败）说明签名/凭据已通过；只做一次请求，不执行识别
        var def = OcrProfileCatalog.GetRequired(id);
        string? action = null, body = null;
        int calls = 0;
        TencentCloudClient.Http = new HttpClient(new FakeHttpHandler(async (req, _, ct) =>
        {
            Interlocked.Increment(ref calls);
            action = Header(req, "X-TC-Action");
            body = req.Content == null ? "" : await req.Content.ReadAsStringAsync(ct);
            return TestUtil.Json(
                "{\"Response\":{\"Error\":{\"Code\":\"FailedOperation.ImageDecodeFailed\",\"Message\":\"decode failed\"}}}");
        }));
        var provider = new TencentOcrProvider(Keys(), def);

        string result = await provider.ValidateCredentialsAsync(CancellationToken.None);

        Assert.Contains("凭据有效", result);
        Assert.Contains("未执行识别", result);
        Assert.Equal(def.Endpoint, action);
        Assert.Equal(1, calls);
        Assert.NotNull(body);
        var props = JsonBody(body!);
        Assert.Single(props);
        Assert.Equal("", props["ImageBase64"]);
    }

    [Fact]
    public async Task ValidateCredentials_SuccessResponse_ReturnsValid()
    {
        TencentCloudClient.Http = new HttpClient(new FakeHttpHandler((_, _, _) =>
            Task.FromResult(TestUtil.Json("{\"Response\":{\"TextDetections\":[],\"RequestId\":\"r\"}}"))));
        var provider = new TencentOcrProvider(Keys(),
            OcrProfileCatalog.GetRequired(OcrProfileCatalog.TencentGeneralAccurate));
        string result = await provider.ValidateCredentialsAsync(CancellationToken.None);
        Assert.Contains("凭据有效", result);
    }

    [Theory]
    [InlineData("AuthFailure.SecretIdNotFound", "AuthFailure.SecretIdNotFound")]
    [InlineData("AuthFailure.SignatureFailure", "AuthFailure.SignatureFailure")]
    [InlineData("UnauthorizedOperation", "UnauthorizedOperation")]
    public async Task ValidateCredentials_AuthFailure_IsNotReportedAsValid(string code, string expected)
    {
        TencentCloudClient.Http = new HttpClient(new FakeHttpHandler((_, _, _) =>
            Task.FromResult(TestUtil.Json(
                $"{{\"Response\":{{\"Error\":{{\"Code\":\"{code}\",\"Message\":\"err\"}}}}}}"))));
        var provider = new TencentOcrProvider(Keys(),
            OcrProfileCatalog.GetRequired(OcrProfileCatalog.TencentGeneralBasic));

        var ex = await Assert.ThrowsAsync<ProviderException>(() =>
            provider.ValidateCredentialsAsync(CancellationToken.None));
        Assert.Equal(expected, ex.ErrorCode);
    }

    [Fact]
    public async Task ValidateCredentials_QuotaError_ReportsAuthPassedWithoutExecution()
    {
        // 额度错误发生在鉴权之后：可说明凭据通过，但不执行识别、也不代表接口测试通过
        TencentCloudClient.Http = new HttpClient(new FakeHttpHandler((_, _, _) =>
            Task.FromResult(TestUtil.Json(
                "{\"Response\":{\"Error\":{\"Code\":\"RequestLimitExceeded\",\"Message\":\"quota exceeded\"}}}"))));
        var provider = new TencentOcrProvider(Keys(),
            OcrProfileCatalog.GetRequired(OcrProfileCatalog.TencentGeneralBasic));

        string result = await provider.ValidateCredentialsAsync(CancellationToken.None);
        Assert.Contains("凭据有效", result);
        Assert.Contains("未执行识别", result);
    }

    [Theory]
    [InlineData("not-json")]
    [InlineData("{}")]
    [InlineData("{\"Response\":\"bad\"}")]
    public async Task ValidateCredentials_AbnormalResponse_IsNotReportedAsValid(string responseJson)
    {
        TencentCloudClient.Http = new HttpClient(new FakeHttpHandler((_, _, _) =>
            Task.FromResult(TestUtil.Json(responseJson))));
        var provider = new TencentOcrProvider(Keys(),
            OcrProfileCatalog.GetRequired(OcrProfileCatalog.TencentGeneralBasic));

        var ex = await Assert.ThrowsAsync<ProviderException>(() =>
            provider.ValidateCredentialsAsync(CancellationToken.None));
        Assert.Equal("invalid_response", ex.ErrorCode);
    }

    [Fact]
    public async Task MissingKeys_FailBeforeAnyHttpRequest()
    {
        int calls = 0;
        TencentCloudClient.Http = new HttpClient(new FakeHttpHandler((_, _, _) =>
        {
            Interlocked.Increment(ref calls);
            throw new InvalidOperationException("不应发送请求");
        }));
        var provider = new TencentOcrProvider(new TencentKeys(),
            OcrProfileCatalog.GetRequired(OcrProfileCatalog.TencentGeneralBasic));

        await Assert.ThrowsAsync<ProviderException>(() => provider.RecognizeAsync(new byte[] { 1 }, CancellationToken.None));
        var exValidate = await Assert.ThrowsAsync<ProviderException>(() => provider.ValidateCredentialsAsync(CancellationToken.None));
        Assert.Equal("missing_config", exValidate.ErrorCode);
        var exTest = await Assert.ThrowsAsync<ProviderException>(() => provider.TestProfileAsync(OcrTestSample.Png, CancellationToken.None));
        Assert.Equal("missing_config", exTest.ErrorCode);
        Assert.Equal(0, calls);
    }
}