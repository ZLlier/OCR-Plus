using System.Net.Http;
using OCRPlus.Providers;
using OCRPlus.Services;

namespace OCRPlus.Tests;

/// <summary>S4：语言识别与两家翻译服务商语言代码映射（依据官方文档）。</summary>
public class LanguageAndProviderMappingTests
{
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

    [Theory]
    [InlineData("你好世界", LanguageHelper.Zh)]
    [InlineData("Hello world", LanguageHelper.En)]
    [InlineData("Hello 世界", LanguageHelper.Zh)]
    [InlineData("こんにちは世界", LanguageHelper.Jp)]
    [InlineData("こんにちは", LanguageHelper.Jp)]
    [InlineData("カタカナ", LanguageHelper.Jp)]
    [InlineData("안녕하세요", LanguageHelper.Kr)]
    public void DetectSource_RecognizesLanguages(string text, string expected)
    {
        Assert.Equal(expected, LanguageHelper.DetectSource(text));
    }

    [Theory]
    [InlineData("123456")]
    [InlineData("!!! --- ...")]
    [InlineData("   ")]
    [InlineData("")]
    [InlineData(null)]
    public void DetectSource_UnknownForDigitsPunctuationOrEmpty(string? text)
    {
        Assert.Null(LanguageHelper.DetectSource(text));
    }

    [Theory]
    [InlineData("你好世界", LanguageHelper.En)]
    [InlineData("Hello world", LanguageHelper.Zh)]
    [InlineData("こんにちは", LanguageHelper.Zh)]
    [InlineData("안녕하세요", LanguageHelper.Zh)]
    [InlineData("123456", LanguageHelper.Zh)]
    [InlineData("", LanguageHelper.Zh)]
    public void DetectTarget_MapsToSupportedTarget(string text, string expected)
    {
        Assert.Equal(expected, LanguageHelper.DetectTarget(text));
    }

    [Theory]
    [InlineData(LanguageHelper.Zh, "zh")]
    [InlineData(LanguageHelper.En, "en")]
    [InlineData(LanguageHelper.Jp, "jp")]
    [InlineData(LanguageHelper.Kr, "kor")]
    public void Baidu_MapsLanguageCodes(string internalCode, string expected)
    {
        Assert.Equal(expected, BaiduTranslateProvider.MapLanguage(internalCode, isSource: true));
        Assert.Equal(expected, BaiduTranslateProvider.MapLanguage(internalCode, isSource: false));
    }

    [Fact]
    public void Baidu_AutoOnlyAllowedAsSource()
    {
        Assert.Equal("auto", BaiduTranslateProvider.MapLanguage(LanguageHelper.Auto, isSource: true));
        Assert.Throws<NotSupportedException>(() =>
            BaiduTranslateProvider.MapLanguage(LanguageHelper.Auto, isSource: false));
        Assert.Throws<NotSupportedException>(() =>
            BaiduTranslateProvider.MapLanguage("fr", isSource: false));
    }

    [Theory]
    [InlineData(LanguageHelper.Zh, "zh")]
    [InlineData(LanguageHelper.En, "en")]
    [InlineData(LanguageHelper.Jp, "ja")]
    [InlineData(LanguageHelper.Kr, "ko")]
    public void Tencent_MapsLanguageCodes_IsoJaKo(string internalCode, string expected)
    {
        Assert.Equal(expected, TencentTranslateProvider.MapLanguage(internalCode, isSource: true));
        Assert.Equal(expected, TencentTranslateProvider.MapLanguage(internalCode, isSource: false));
    }

    [Fact]
    public void Tencent_AutoOnlyAllowedAsSource()
    {
        Assert.Equal("auto", TencentTranslateProvider.MapLanguage(LanguageHelper.Auto, isSource: true));
        Assert.Throws<NotSupportedException>(() =>
            TencentTranslateProvider.MapLanguage(LanguageHelper.Auto, isSource: false));
        Assert.Throws<NotSupportedException>(() =>
            TencentTranslateProvider.MapLanguage("fr", isSource: false));
    }

    [Fact]
    public async Task BaiduTranslateProvider_SendsMappedCodes_AndNoLongerRetriesOnSameText()
    {
        var urls = new List<string>();
        var handler = new FakeHttpHandler((req, url, ct) =>
        {
            lock (urls) urls.Add(url);
            // 即使返回与原文相同，也不得再做猜测语言的二次请求
            return Task.FromResult(TestUtil.Json("{\"trans_result\":[{\"dst\":\"same\"}]}"));
        });
        var provider = new BaiduTranslateProvider(
            new BaiduKeys { TranslateAppId = "app", TranslateSecretKey = "secret" },
            new HttpClient(handler));

        var result = await provider.TranslateAsync("same", LanguageHelper.Auto, LanguageHelper.Zh, CancellationToken.None);
        Assert.Equal("same", result);
        Assert.Single(urls);
        Assert.Equal("auto", QueryParam(urls[0], "from"));
        Assert.Equal("zh", QueryParam(urls[0], "to"));

        urls.Clear();
        await provider.TranslateAsync("안녕하세요", LanguageHelper.Kr, LanguageHelper.Zh, CancellationToken.None);
        Assert.Single(urls);
        Assert.Equal("kor", QueryParam(urls[0], "from"));
        Assert.Equal("zh", QueryParam(urls[0], "to"));
    }

    [Fact]
    public async Task BaiduTranslateProvider_ErrorCode_MapsToProviderException()
    {
        var handler = new FakeHttpHandler((req, url, ct) =>
            Task.FromResult(TestUtil.Json("{\"error_code\":\"54003\",\"error_msg\":\"Invalid Access Limit\"}")));
        var provider = new BaiduTranslateProvider(
            new BaiduKeys { TranslateAppId = "app", TranslateSecretKey = "secret" },
            new HttpClient(handler));

        var ex = await Assert.ThrowsAsync<ProviderException>(() =>
            provider.TranslateAsync("hello", LanguageHelper.Auto, LanguageHelper.Zh, CancellationToken.None));
        Assert.Equal("54003", ex.ErrorCode);
    }

    [Fact]
    public async Task BaiduTranslateProvider_TargetAutoRejectedBeforeRequest()
    {
        int calls = 0;
        var handler = new FakeHttpHandler((req, url, ct) =>
        {
            Interlocked.Increment(ref calls);
            return Task.FromResult(TestUtil.Json("{\"trans_result\":[{\"dst\":\"x\"}]}"));
        });
        var provider = new BaiduTranslateProvider(
            new BaiduKeys { TranslateAppId = "app", TranslateSecretKey = "secret" },
            new HttpClient(handler));

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            provider.TranslateAsync("hello", LanguageHelper.Auto, LanguageHelper.Auto, CancellationToken.None));
        Assert.Equal(0, calls);
    }
}