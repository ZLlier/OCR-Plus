using System.Net.Http;
using OCRPlus.Providers;
using OCRPlus.Services;

namespace OCRPlus.Tests;

/// <summary>S2：百度鉴权复用、并发单飞、令牌失效重试与请求合并。</summary>
public class BaiduOcrProviderTests : IDisposable
{
    public BaiduOcrProviderTests() => BaiduOcrProvider.ResetAuthCacheForTests();

    public void Dispose()
    {
        BaiduOcrProvider.ResetAuthCacheForTests();
        ProviderFactory.ResetCache();
    }

    private static BaiduKeys NewKeys() => new()
    {
        OcrApiKey = "ak-" + TestUtil.NewKey(),
        OcrSecretKey = "sk-" + TestUtil.NewKey(),
    };

    private static string? QueryParam(string url, string name)
    {
        int q = url.IndexOf('?');
        if (q < 0) return null;
        foreach (var part in url[(q + 1)..].Split('&'))
        {
            int eq = part.IndexOf('=');
            if (eq < 0) continue;
            if (Uri.UnescapeDataString(part[..eq]) == name)
                return Uri.UnescapeDataString(part[(eq + 1)..]);
        }
        return null;
    }

    private const string OkJson = "{\"words_result\":[{\"words\":\"hello\"},{\"words\":\"world\"}]}";

    [Fact]
    public async Task TenRecognitions_ShareSingleAuth_EvenAcrossProviderInstances()
    {
        var keys = NewKeys();
        int tokenCalls = 0, ocrCalls = 0;
        var handler = new FakeHttpHandler((req, url, ct) =>
        {
            if (url.Contains("/oauth/2.0/token"))
            {
                int n = Interlocked.Increment(ref tokenCalls);
                return Task.FromResult(TestUtil.Json($"{{\"access_token\":\"tok-{n}\",\"expires_in\":3600}}"));
            }
            if (url.Contains("/ocr/v1/general_basic"))
            {
                Interlocked.Increment(ref ocrCalls);
                return Task.FromResult(TestUtil.Json(OkJson));
            }
            throw new InvalidOperationException("unexpected url: " + url);
        });
        var http = new HttpClient(handler);

        var provider1 = new BaiduOcrProvider(keys, http);
        for (int i = 0; i < 5; i++)
            Assert.Equal("hello\nworld", await provider1.RecognizeAsync(new byte[] { 1 }, CancellationToken.None));

        // 同凭据的新实例共享鉴权状态
        var provider2 = new BaiduOcrProvider(keys, http);
        for (int i = 0; i < 5; i++)
            Assert.Equal("hello\nworld", await provider2.RecognizeAsync(new byte[] { 1 }, CancellationToken.None));

        Assert.Equal(1, tokenCalls);
        Assert.Equal(10, ocrCalls);
    }

    [Fact]
    public async Task ConcurrentColdStart_RefreshesAuthOnlyOnce()
    {
        var keys = NewKeys();
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int tokenCalls = 0, ocrCalls = 0;
        var handler = new FakeHttpHandler(async (req, url, ct) =>
        {
            if (url.Contains("/oauth/2.0/token"))
            {
                Interlocked.Increment(ref tokenCalls);
                await gate.Task;
                return TestUtil.Json("{\"access_token\":\"shared-token\",\"expires_in\":3600}");
            }
            if (url.Contains("/ocr/v1/general_basic"))
            {
                Interlocked.Increment(ref ocrCalls);
                return TestUtil.Json("{\"words_result\":[{\"words\":\"ok\"}]}");
            }
            throw new InvalidOperationException("unexpected url: " + url);
        });
        var provider = new BaiduOcrProvider(keys, new HttpClient(handler));

        var tasks = Enumerable.Range(0, 5)
            .Select(_ => provider.RecognizeAsync(new byte[] { 1 }, CancellationToken.None))
            .ToArray();
        await Task.Delay(80);
        gate.TrySetResult(true);
        var results = await Task.WhenAll(tasks);

        Assert.All(results, r => Assert.Equal("ok", r));
        Assert.Equal(1, tokenCalls);
        Assert.Equal(5, ocrCalls);
    }

    [Fact]
    public async Task ExpiredToken_TriggersRefresh()
    {
        var keys = NewKeys();
        int tokenCalls = 0, ocrCalls = 0;
        var handler = new FakeHttpHandler((req, url, ct) =>
        {
            if (url.Contains("/oauth/2.0/token"))
            {
                int n = Interlocked.Increment(ref tokenCalls);
                // expires_in=1 小于 60 秒安全边界 => 视为立即过期
                return Task.FromResult(TestUtil.Json($"{{\"access_token\":\"tok-{n}\",\"expires_in\":1}}"));
            }
            if (url.Contains("/ocr/v1/general_basic"))
            {
                Interlocked.Increment(ref ocrCalls);
                return Task.FromResult(TestUtil.Json(OkJson));
            }
            throw new InvalidOperationException("unexpected url: " + url);
        });
        var provider = new BaiduOcrProvider(keys, new HttpClient(handler));

        await provider.RecognizeAsync(new byte[] { 1 }, CancellationToken.None);
        await provider.RecognizeAsync(new byte[] { 1 }, CancellationToken.None);

        Assert.Equal(2, tokenCalls);
        Assert.Equal(2, ocrCalls);
    }

    [Fact]
    public async Task KeyChange_InvalidatesOldAuthState()
    {
        var keysA = NewKeys();
        var keysB = NewKeys();
        int tokenCalls = 0;
        var ocrTokens = new List<string>();
        var handler = new FakeHttpHandler((req, url, ct) =>
        {
            if (url.Contains("/oauth/2.0/token"))
            {
                int n = Interlocked.Increment(ref tokenCalls);
                return Task.FromResult(TestUtil.Json($"{{\"access_token\":\"tok-{n}\",\"expires_in\":3600}}"));
            }
            if (url.Contains("/ocr/v1/general_basic"))
            {
                lock (ocrTokens) ocrTokens.Add(QueryParam(url, "access_token") ?? "");
                return Task.FromResult(TestUtil.Json(OkJson));
            }
            throw new InvalidOperationException("unexpected url: " + url);
        });
        var http = new HttpClient(handler);

        await new BaiduOcrProvider(keysA, http).RecognizeAsync(new byte[] { 1 }, CancellationToken.None);
        await new BaiduOcrProvider(keysB, http).RecognizeAsync(new byte[] { 1 }, CancellationToken.None);
        // 切回 A：旧状态已失效，重新鉴权
        await new BaiduOcrProvider(keysA, http).RecognizeAsync(new byte[] { 1 }, CancellationToken.None);

        Assert.Equal(3, tokenCalls);
        Assert.Equal(new[] { "tok-1", "tok-2", "tok-3" }, ocrTokens);
    }

    [Fact]
    public async Task RefreshFailure_Throws_NextCallRetriesAuth()
    {
        var keys = NewKeys();
        int tokenCalls = 0, ocrCalls = 0;
        var handler = new FakeHttpHandler((req, url, ct) =>
        {
            if (url.Contains("/oauth/2.0/token"))
            {
                int n = Interlocked.Increment(ref tokenCalls);
                if (n == 1)
                    return Task.FromResult(TestUtil.Json("{\"error\":\"invalid_client\",\"error_description\":\"unknown client id\"}"));
                return Task.FromResult(TestUtil.Json("{\"access_token\":\"tok-2\",\"expires_in\":3600}"));
            }
            if (url.Contains("/ocr/v1/general_basic"))
            {
                Interlocked.Increment(ref ocrCalls);
                return Task.FromResult(TestUtil.Json(OkJson));
            }
            throw new InvalidOperationException("unexpected url: " + url);
        });
        var provider = new BaiduOcrProvider(keys, new HttpClient(handler));

        var ex = await Assert.ThrowsAsync<ProviderException>(() =>
            provider.RecognizeAsync(new byte[] { 1 }, CancellationToken.None));
        Assert.Equal("invalid_client", ex.ErrorCode);
        Assert.Equal(1, tokenCalls);
        Assert.Equal(0, ocrCalls);

        // 失败后不缓存失败状态，下次调用重新鉴权并成功
        Assert.Equal("hello\nworld", await provider.RecognizeAsync(new byte[] { 1 }, CancellationToken.None));
        Assert.Equal(2, tokenCalls);
        Assert.Equal(1, ocrCalls);
    }

    [Fact]
    public async Task TokenInvalid_RefreshesAndRetriesAtMostOnce()
    {
        var keys = NewKeys();
        int tokenCalls = 0, ocrCalls = 0;
        var handler = new FakeHttpHandler((req, url, ct) =>
        {
            if (url.Contains("/oauth/2.0/token"))
            {
                int n = Interlocked.Increment(ref tokenCalls);
                return Task.FromResult(TestUtil.Json($"{{\"access_token\":\"tok-{n}\",\"expires_in\":3600}}"));
            }
            if (url.Contains("/ocr/v1/general_basic"))
            {
                Interlocked.Increment(ref ocrCalls);
                return Task.FromResult(TestUtil.Json("{\"error_code\":110,\"error_msg\":\"Access token invalid or no longer valid\"}"));
            }
            throw new InvalidOperationException("unexpected url: " + url);
        });
        var provider = new BaiduOcrProvider(keys, new HttpClient(handler));

        var ex = await Assert.ThrowsAsync<ProviderException>(() =>
            provider.RecognizeAsync(new byte[] { 1 }, CancellationToken.None));
        Assert.Equal("110", ex.ErrorCode);
        Assert.Equal(2, tokenCalls); // 首次 + 刷新一次
        Assert.Equal(2, ocrCalls);   // 首次 + 重试一次（连续失效不再无限重试）
    }

    [Fact]
    public async Task TokenInvalidOnce_RetryUsesRefreshedTokenAndSucceeds()
    {
        var keys = NewKeys();
        int tokenCalls = 0, ocrCalls = 0;
        var ocrTokens = new List<string>();
        var handler = new FakeHttpHandler((req, url, ct) =>
        {
            if (url.Contains("/oauth/2.0/token"))
            {
                int n = Interlocked.Increment(ref tokenCalls);
                return Task.FromResult(TestUtil.Json($"{{\"access_token\":\"tok-{n}\",\"expires_in\":3600}}"));
            }
            if (url.Contains("/ocr/v1/general_basic"))
            {
                int n = Interlocked.Increment(ref ocrCalls);
                lock (ocrTokens) ocrTokens.Add(QueryParam(url, "access_token") ?? "");
                return Task.FromResult(n == 1
                    ? TestUtil.Json("{\"error_code\":111,\"error_msg\":\"Access token expired\"}")
                    : TestUtil.Json(OkJson));
            }
            throw new InvalidOperationException("unexpected url: " + url);
        });
        var provider = new BaiduOcrProvider(keys, new HttpClient(handler));

        var text = await provider.RecognizeAsync(new byte[] { 1 }, CancellationToken.None);
        Assert.Equal("hello\nworld", text);
        Assert.Equal(2, tokenCalls);
        Assert.Equal(2, ocrCalls);
        Assert.Equal(new[] { "tok-1", "tok-2" }, ocrTokens);
    }

    [Fact]
    public async Task OtherError_ReturnsDirectlyWithoutRefresh()
    {
        var keys = NewKeys();
        int tokenCalls = 0, ocrCalls = 0;
        var handler = new FakeHttpHandler((req, url, ct) =>
        {
            if (url.Contains("/oauth/2.0/token"))
            {
                int n = Interlocked.Increment(ref tokenCalls);
                return Task.FromResult(TestUtil.Json($"{{\"access_token\":\"tok-{n}\",\"expires_in\":3600}}"));
            }
            if (url.Contains("/ocr/v1/general_basic"))
            {
                Interlocked.Increment(ref ocrCalls);
                return Task.FromResult(TestUtil.Json("{\"error_code\":17,\"error_msg\":\"Open api daily request limit reached\"}"));
            }
            throw new InvalidOperationException("unexpected url: " + url);
        });
        var provider = new BaiduOcrProvider(keys, new HttpClient(handler));

        var ex = await Assert.ThrowsAsync<ProviderException>(() =>
            provider.RecognizeAsync(new byte[] { 1 }, CancellationToken.None));
        Assert.Equal("17", ex.ErrorCode);
        Assert.Contains("17", ex.Message);
        Assert.Equal(1, tokenCalls);
        Assert.Equal(1, ocrCalls);
    }

    [Fact]
    public void ProviderFactory_ReusesProviderPerCredentials_AndSwitchesOnChange()
    {
        ProviderFactory.ResetCache();
        var cfg = new AppConfig
        {
            OcrProvider = "Baidu",
            Baidu = new BaiduKeys { OcrApiKey = "ak1", OcrSecretKey = "sk1" },
        };

        var p1 = ProviderFactory.CreateOcrProvider(cfg);
        var p2 = ProviderFactory.CreateOcrProvider(cfg);
        Assert.Same(p1, p2);

        cfg.Baidu.OcrApiKey = "ak2";
        var p3 = ProviderFactory.CreateOcrProvider(cfg);
        Assert.NotSame(p1, p3);

        cfg.OcrProvider = "Tencent";
        cfg.Tencent.SecretId = "sid";
        cfg.Tencent.SecretKey = "skey";
        var p4 = ProviderFactory.CreateOcrProvider(cfg);
        Assert.IsType<TencentOcrProvider>(p4);

        // 翻译服务商同样复用与切换
        cfg.TranslateProvider = "Tencent";
        var t1 = ProviderFactory.CreateTranslateProvider(cfg);
        var t2 = ProviderFactory.CreateTranslateProvider(cfg);
        Assert.Same(t1, t2);
        cfg.TranslateProvider = "Baidu";
        var t3 = ProviderFactory.CreateTranslateProvider(cfg);
        Assert.NotSame(t1, t3);

        ProviderFactory.ResetCache();
        var p5 = ProviderFactory.CreateOcrProvider(cfg);
        Assert.NotSame(p4, p5);
    }
}