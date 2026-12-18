using System.Net.Http;
using OCRPlus.Providers;
using OCRPlus.Services;

namespace OCRPlus.Tests;

/// <summary>R2：百度 4 个内置产品的实际请求、响应解析、凭据验证与接口测试行为。</summary>
public class BaiduOcrProviderR2Tests : IDisposable
{
    public BaiduOcrProviderR2Tests() => BaiduOcrProvider.ResetAuthCacheForTests();

    public void Dispose()
    {
        BaiduOcrProvider.ResetAuthCacheForTests();
        ProviderFactory.ResetCache();
    }

    private static BaiduKeys Keys() => new()
    {
        OcrApiKey = "ak-" + TestUtil.NewKey(),
        OcrSecretKey = "sk-" + TestUtil.NewKey(),
    };

    private static Dictionary<string, string> ParseForm(string body)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in body.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            string key = Uri.UnescapeDataString((eq < 0 ? part : part[..eq]).Replace('+', ' '));
            string value = eq < 0 ? "" : Uri.UnescapeDataString(part[(eq + 1)..].Replace('+', ' '));
            result[key] = value;
        }
        return result;
    }

    [Fact]
    public void DefaultConstructor_UsesBaiduGeneralBasic()
    {
        var provider = new BaiduOcrProvider(new BaiduKeys());
        Assert.Equal(OcrProfileCatalog.BaiduGeneralBasic, provider.ProfileId);
        Assert.Equal("百度智能云", provider.Name);
    }

    [Theory]
    [InlineData(OcrProfileCatalog.BaiduGeneralBasic, "/rest/2.0/ocr/v1/general_basic", false)]
    [InlineData(OcrProfileCatalog.BaiduGeneral, "/rest/2.0/ocr/v1/general", true)]
    [InlineData(OcrProfileCatalog.BaiduAccurateBasic, "/rest/2.0/ocr/v1/accurate_basic", false)]
    [InlineData(OcrProfileCatalog.BaiduAccurate, "/rest/2.0/ocr/v1/accurate", true)]
    public async Task Recognize_CallsSelectedEndpoint_WithWhitelistedForm_AndReturnsPlainTextOnly(
        string id, string endpoint, bool coords)
    {
        BaiduOcrProvider.ResetAuthCacheForTests();
        var def = OcrProfileCatalog.GetRequired(id);
        Assert.Equal(endpoint, def.Endpoint);
        var keys = Keys();
        var image = new byte[] { 1, 2, 3, 4, 5 };
        int tokenCalls = 0, ocrCalls = 0;
        string? ocrUrl = null;
        Dictionary<string, string>? form = null;

        var handler = new FakeHttpHandler(async (req, url, ct) =>
        {
            if (url.Contains("/oauth/2.0/token"))
            {
                Interlocked.Increment(ref tokenCalls);
                return TestUtil.Json("{\"access_token\":\"tok-1\",\"expires_in\":3600}");
            }
            Interlocked.Increment(ref ocrCalls);
            Assert.Equal(HttpMethod.Post, req.Method);
            ocrUrl = url;
            form = ParseForm(req.Content == null ? "" : await req.Content.ReadAsStringAsync(ct));
            string json = coords
                ? "{\"words_result\":[" +
                  "{\"words\":\"line1\",\"location\":{\"left\":10,\"top\":20,\"width\":30,\"height\":40}}," +
                  "{\"words\":\"line2\",\"location\":{\"left\":1,\"top\":2,\"width\":3,\"height\":4}}]}"
                : "{\"words_result\":[{\"words\":\"line1\"},{\"words\":\"line2\"}]}";
            return TestUtil.Json(json);
        });

        var provider = new BaiduOcrProvider(keys, def, new HttpClient(handler));
        Assert.Equal(id, provider.ProfileId);
        string text = await provider.RecognizeAsync(image, CancellationToken.None);

        // 含位置版接口也只输出可编辑纯文本，不把坐标混入文本
        Assert.Equal("line1\nline2", text);
        Assert.DoesNotContain("location", text);

        Assert.Equal(1, tokenCalls);
        Assert.Equal(1, ocrCalls);
        Assert.NotNull(ocrUrl);
        Assert.StartsWith($"https://aip.baidubce.com{endpoint}?access_token=tok-1", ocrUrl);
        Assert.NotNull(form);
        Assert.Equal(Convert.ToBase64String(image), form!["image"]);
        Assert.Equal("CHN_ENG", form["language_type"]);
        Assert.Equal("true", form["detect_direction"]);
        Assert.Equal("false", form["paragraph"]);
        Assert.All(form.Keys, k => Assert.Contains(k, def.AllowedParams));
        Assert.DoesNotContain("url", form.Keys);
        Assert.DoesNotContain("pdf_file", form.Keys);
    }

    [Fact]
    public async Task Recognize_FiltersRequestBody_ByEndpointAllowedParams()
    {
        BaiduOcrProvider.ResetAuthCacheForTests();
        var keys = Keys();
        var image = new byte[] { 9, 8, 7 };
        Dictionary<string, string>? form = null;
        string? ocrUrl = null;
        var handler = new FakeHttpHandler(async (req, url, ct) =>
        {
            if (url.Contains("/oauth/2.0/token"))
                return TestUtil.Json("{\"access_token\":\"tok\",\"expires_in\":3600}");
            ocrUrl = url;
            form = ParseForm(req.Content == null ? "" : await req.Content.ReadAsStringAsync(ct));
            return TestUtil.Json("{\"words_result\":[{\"words\":\"ok\"}]}");
        });
        var def = new OcrEndpointDefinition
        {
            Id = "baidu.custom-test",
            Provider = "Baidu",
            Endpoint = "/rest/2.0/ocr/v1/accurate",
            AllowedParams = new[] { "image" },
        };

        var provider = new BaiduOcrProvider(keys, def, new HttpClient(handler));
        Assert.Equal("ok", await provider.RecognizeAsync(image, CancellationToken.None));

        Assert.Contains(def.Endpoint, ocrUrl);
        Assert.NotNull(form);
        Assert.Single(form!);
        Assert.Equal(Convert.ToBase64String(image), form["image"]);
    }

    [Fact]
    public async Task Recognize_EndpointWithoutImageParam_FailsBeforeAnyHttpRequest()
    {
        var def = new OcrEndpointDefinition
        {
            Id = "baidu.invalid-endpoint",
            Provider = "Baidu",
            Endpoint = "/rest/2.0/ocr/v1/general_basic",
            AllowedParams = new[] { "language_type" },
        };
        var handler = new FakeHttpHandler((_, _, _) => throw new InvalidOperationException("不应发送请求"));
        var provider = new BaiduOcrProvider(Keys(), def, new HttpClient(handler));

        var ex = await Assert.ThrowsAsync<ProviderException>(() =>
            provider.RecognizeAsync(new byte[] { 1 }, CancellationToken.None));
        Assert.Equal("invalid_endpoint", ex.ErrorCode);
        Assert.Empty(handler.Urls);
    }

    [Theory]
    [InlineData(OcrProfileCatalog.BaiduGeneralBasic)]
    [InlineData(OcrProfileCatalog.BaiduGeneral)]
    [InlineData(OcrProfileCatalog.BaiduAccurateBasic)]
    [InlineData(OcrProfileCatalog.BaiduAccurate)]
    public async Task Recognize_EmptyWordsResult_ReturnsEmptyString_ForEveryProduct(string id)
    {
        BaiduOcrProvider.ResetAuthCacheForTests();
        var def = OcrProfileCatalog.GetRequired(id);
        string? ocrUrl = null;
        var handler = new FakeHttpHandler((_, url, _) =>
        {
            if (url.Contains("/oauth/2.0/token"))
                return Task.FromResult(TestUtil.Json("{\"access_token\":\"tok\",\"expires_in\":3600}"));
            ocrUrl = url;
            return Task.FromResult(TestUtil.Json("{\"words_result\":[]}"));
        });
        var provider = new BaiduOcrProvider(Keys(), def, new HttpClient(handler));
        Assert.Equal("", await provider.RecognizeAsync(new byte[] { 1 }, CancellationToken.None));
        Assert.Contains(def.Endpoint, ocrUrl);
    }

    [Fact]
    public async Task Recognize_AbnormalResponse_ThrowsInvalidResponse_ForEveryProduct()
    {
        string[] badBodies =
        {
            "{\"words_result\":{}}",
            "{\"words_result\":[\"not-an-object\"]}",
            "{\"words_result\":[{\"words\":123}]}",
            "[]",
            "\"text\"",
            "not-json",
        };
        foreach (var def in OcrProfileCatalog.ForProviderList("Baidu"))
        {
            foreach (var badBody in badBodies)
            {
                BaiduOcrProvider.ResetAuthCacheForTests();
                string body = badBody;
                var handler = new FakeHttpHandler((_, url, _) => Task.FromResult(url.Contains("/oauth/2.0/token")
                    ? TestUtil.Json("{\"access_token\":\"tok\",\"expires_in\":3600}")
                    : TestUtil.Json(body)));
                var provider = new BaiduOcrProvider(Keys(), def, new HttpClient(handler));

                var ex = await Assert.ThrowsAsync<ProviderException>(() =>
                    provider.RecognizeAsync(new byte[] { 1 }, CancellationToken.None));
                Assert.Equal("invalid_response", ex.ErrorCode);
            }
        }
    }

    [Theory]
    [InlineData(OcrProfileCatalog.BaiduGeneralBasic, "6", "No permission to access data")]
    [InlineData(OcrProfileCatalog.BaiduGeneralBasic, "17", "Open api daily request limit reached")]
    [InlineData(OcrProfileCatalog.BaiduGeneral, "6", "No permission to access data")]
    [InlineData(OcrProfileCatalog.BaiduGeneral, "17", "Open api daily request limit reached")]
    [InlineData(OcrProfileCatalog.BaiduAccurateBasic, "6", "No permission to access data")]
    [InlineData(OcrProfileCatalog.BaiduAccurateBasic, "17", "Open api daily request limit reached")]
    [InlineData(OcrProfileCatalog.BaiduAccurate, "6", "No permission to access data")]
    [InlineData(OcrProfileCatalog.BaiduAccurate, "17", "Open api daily request limit reached")]
    public async Task Recognize_PermissionOrQuotaError_ThrowsWithoutRetryOrFallback(
        string id, string code, string message)
    {
        BaiduOcrProvider.ResetAuthCacheForTests();
        var def = OcrProfileCatalog.GetRequired(id);
        int tokenCalls = 0, ocrCalls = 0;
        string? ocrUrl = null;
        var handler = new FakeHttpHandler((_, url, _) =>
        {
            if (url.Contains("/oauth/2.0/token"))
            {
                Interlocked.Increment(ref tokenCalls);
                return Task.FromResult(TestUtil.Json("{\"access_token\":\"tok\",\"expires_in\":3600}"));
            }
            Interlocked.Increment(ref ocrCalls);
            ocrUrl = url;
            return Task.FromResult(TestUtil.Json(
                $"{{\"error_code\":{code},\"error_msg\":\"{message}\"}}"));
        });
        var provider = new BaiduOcrProvider(Keys(), def, new HttpClient(handler));

        var ex = await Assert.ThrowsAsync<ProviderException>(() =>
            provider.RecognizeAsync(new byte[] { 1 }, CancellationToken.None));
        Assert.Equal(code, ex.ErrorCode);
        Assert.Contains(code, ex.Message);
        Assert.Contains(def.Endpoint, ocrUrl);
        Assert.Equal(1, tokenCalls);
        Assert.Equal(1, ocrCalls);
    }

    [Theory]
    [InlineData(OcrProfileCatalog.BaiduGeneralBasic)]
    [InlineData(OcrProfileCatalog.BaiduGeneral)]
    [InlineData(OcrProfileCatalog.BaiduAccurateBasic)]
    [InlineData(OcrProfileCatalog.BaiduAccurate)]
    public async Task TestProfile_UsesBuiltInSample_OnSelectedProduct_AndRequiresRecognizedText(string id)
    {
        BaiduOcrProvider.ResetAuthCacheForTests();
        var def = OcrProfileCatalog.GetRequired(id);
        int ocrCalls = 0;
        string? ocrUrl = null;
        Dictionary<string, string>? form = null;
        var handler = new FakeHttpHandler(async (req, url, ct) =>
        {
            if (url.Contains("/oauth/2.0/token"))
                return TestUtil.Json("{\"access_token\":\"tok-p\",\"expires_in\":3600}");
            Interlocked.Increment(ref ocrCalls);
            ocrUrl = url;
            form = ParseForm(req.Content == null ? "" : await req.Content.ReadAsStringAsync(ct));
            return TestUtil.Json("{\"words_result\":[{\"words\":\"OCR TEST 12345\"}]}");
        });
        var provider = new BaiduOcrProvider(Keys(), def, new HttpClient(handler));

        string result = await provider.TestProfileAsync(OcrTestSample.Png, CancellationToken.None);

        Assert.Contains("接口测试通过", result);
        Assert.Contains("14", result);
        Assert.Equal(1, ocrCalls);
        Assert.Contains(def.Endpoint, ocrUrl);
        Assert.NotNull(form);
        Assert.Equal(Convert.ToBase64String(OcrTestSample.Png), form!["image"]);
    }

    [Theory]
    [InlineData(OcrProfileCatalog.BaiduGeneralBasic, "{\"words_result\":[]}")]
    [InlineData(OcrProfileCatalog.BaiduGeneral, "{\"words_result\":[{\"words\":\"\"}]}")]
    [InlineData(OcrProfileCatalog.BaiduAccurateBasic, "{\"words_result\":[{\"words\":\"   ---\"}]}")]
    [InlineData(OcrProfileCatalog.BaiduAccurate, "{\"words_result\":[]}")]
    public async Task TestProfile_EmptyOrMeaninglessResult_Fails(string id, string responseJson)
    {
        var def = OcrProfileCatalog.GetRequired(id);
        var handler = new FakeHttpHandler((_, url, _) => Task.FromResult(url.Contains("/oauth/2.0/token")
            ? TestUtil.Json("{\"access_token\":\"tok\",\"expires_in\":3600}")
            : TestUtil.Json(responseJson)));
        var provider = new BaiduOcrProvider(Keys(), def, new HttpClient(handler));

        var ex = await Assert.ThrowsAsync<ProviderException>(() =>
            provider.TestProfileAsync(OcrTestSample.Png, CancellationToken.None));
        Assert.Equal("empty_result", ex.ErrorCode);
    }

    [Fact]
    public async Task TestProfile_RejectsIncompleteOrInvalidSample_WithoutAnyRequest()
    {
        var def = OcrProfileCatalog.GetRequired(OcrProfileCatalog.BaiduGeneralBasic);
        var handler = new FakeHttpHandler((_, _, _) => throw new InvalidOperationException("不应发送请求"));
        var provider = new BaiduOcrProvider(Keys(), def, new HttpClient(handler));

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
        Assert.Empty(handler.Urls);
    }

    [Theory]
    [InlineData(OcrProfileCatalog.BaiduGeneralBasic)]
    [InlineData(OcrProfileCatalog.BaiduGeneral)]
    [InlineData(OcrProfileCatalog.BaiduAccurateBasic)]
    [InlineData(OcrProfileCatalog.BaiduAccurate)]
    public async Task TestProfile_ErrorResponse_FailsWithoutFallbackOrRetry(string id)
    {
        BaiduOcrProvider.ResetAuthCacheForTests();
        var def = OcrProfileCatalog.GetRequired(id);
        int tokenCalls = 0, ocrCalls = 0;
        string? ocrUrl = null;
        var handler = new FakeHttpHandler((_, url, _) =>
        {
            if (url.Contains("/oauth/2.0/token"))
            {
                Interlocked.Increment(ref tokenCalls);
                return Task.FromResult(TestUtil.Json("{\"access_token\":\"tok\",\"expires_in\":3600}"));
            }
            Interlocked.Increment(ref ocrCalls);
            ocrUrl = url;
            return Task.FromResult(TestUtil.Json("{\"error_code\":6,\"error_msg\":\"No permission\"}"));
        });
        var provider = new BaiduOcrProvider(Keys(), def, new HttpClient(handler));

        var ex = await Assert.ThrowsAsync<ProviderException>(() =>
            provider.TestProfileAsync(OcrTestSample.Png, CancellationToken.None));
        Assert.Equal("6", ex.ErrorCode);
        Assert.Contains(def.Endpoint, ocrUrl);
        Assert.Equal(1, tokenCalls);
        Assert.Equal(1, ocrCalls);
    }

    [Fact]
    public async Task ValidateCredentials_OnlyGetsToken_DoesNotCallSelectedOcrEndpoint()
    {
        BaiduOcrProvider.ResetAuthCacheForTests();
        var def = OcrProfileCatalog.GetRequired(OcrProfileCatalog.BaiduAccurate);
        int tokenCalls = 0, otherCalls = 0;
        var handler = new FakeHttpHandler((_, url, _) =>
        {
            if (url.Contains("/oauth/2.0/token"))
            {
                Interlocked.Increment(ref tokenCalls);
                Assert.Contains("grant_type=client_credentials", url);
                return Task.FromResult(TestUtil.Json("{\"access_token\":\"tok-validate\",\"expires_in\":3600}"));
            }
            Interlocked.Increment(ref otherCalls);
            return Task.FromResult(TestUtil.Json("{\"words_result\":[{\"words\":\"x\"}]}"));
        });
        var provider = new BaiduOcrProvider(Keys(), def, new HttpClient(handler));

        string result = await provider.ValidateCredentialsAsync(CancellationToken.None);

        Assert.Contains("凭据有效", result);
        Assert.Equal(1, tokenCalls);
        Assert.Equal(0, otherCalls);
    }

    [Theory]
    [InlineData("{\"error\":\"invalid_client\"}", "invalid_client")]
    [InlineData("{}", "auth_error")]
    [InlineData("{\"access_token\":\"\"}", "auth_error")]
    [InlineData("{\"access_token\":123}", "auth_error")]
    [InlineData("not-json", "invalid_response")]
    [InlineData("[]", "invalid_response")]
    public async Task ValidateCredentials_InvalidTokenResponse_Throws(string body, string expectedCode)
    {
        var def = OcrProfileCatalog.GetRequired(OcrProfileCatalog.BaiduGeneralBasic);
        var handler = new FakeHttpHandler((_, _, _) => Task.FromResult(TestUtil.Json(body)));
        var provider = new BaiduOcrProvider(Keys(), def, new HttpClient(handler));

        var ex = await Assert.ThrowsAsync<ProviderException>(() =>
            provider.ValidateCredentialsAsync(CancellationToken.None));
        Assert.Equal(expectedCode, ex.ErrorCode);
        Assert.Single(handler.Urls);
    }

    [Fact]
    public async Task MissingKeys_FailBeforeAnyHttpRequest()
    {
        var handler = new FakeHttpHandler((_, _, _) => throw new InvalidOperationException("不应发送请求"));
        var provider = new BaiduOcrProvider(new BaiduKeys(),
            OcrProfileCatalog.GetRequired(OcrProfileCatalog.BaiduGeneralBasic), new HttpClient(handler));

        await Assert.ThrowsAsync<ProviderException>(() => provider.RecognizeAsync(new byte[] { 1 }, CancellationToken.None));
        var exValidate = await Assert.ThrowsAsync<ProviderException>(() => provider.ValidateCredentialsAsync(CancellationToken.None));
        Assert.Equal("missing_config", exValidate.ErrorCode);
        var exTest = await Assert.ThrowsAsync<ProviderException>(() => provider.TestProfileAsync(OcrTestSample.Png, CancellationToken.None));
        Assert.Equal("missing_config", exTest.ErrorCode);
        Assert.Empty(handler.Urls);
    }
}