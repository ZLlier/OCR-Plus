using OCRPlus.Providers;
using OCRPlus.Services;

namespace OCRPlus.Tests;

/// <summary>R2：内置 OCR 产品目录、接口元数据、样图完整性、工厂按产品路由。</summary>
public class OcrProfileCatalogTests : IDisposable
{
    public void Dispose()
    {
        ProviderFactory.ResetCache();
        BaiduOcrProvider.ResetAuthCacheForTests();
    }

    private static AppConfig ConfigFor(string profileId)
        => new()
        {
            ConfigVersion = 2,
            OcrProvider = OcrProfileCatalog.TryGetProvider(profileId, out var provider) ? provider : "Baidu",
            Ocr = new OcrProfileSettings { DefaultProfileId = profileId },
            Baidu = new BaiduKeys { OcrApiKey = "ak", OcrSecretKey = "sk" },
            Tencent = new TencentKeys { SecretId = "sid", SecretKey = "skey" },
        };

    [Fact]
    public void Catalog_HasRequiredProducts_WithCompleteMetadata()
    {
        var all = OcrProfileCatalog.All;
        var baidu = OcrProfileCatalog.ForProviderList("Baidu");
        var tencent = OcrProfileCatalog.ForProviderList("Tencent");

        Assert.Equal(8, all.Count);
        Assert.Equal(4, baidu.Count);
        Assert.Equal(3, tencent.Count);
        var local = OcrProfileCatalog.ForProviderList("Local");
        Assert.Single(local);
        Assert.Equal(OcrProfileCatalog.LocalPpOcrV6, local[0].Id);
        Assert.True(baidu.Count >= 3);
        Assert.True(tencent.Count >= 2);
        Assert.Equal(all.Count, all.Select(d => d.Id).Distinct().Count());
        Assert.Equal(all.Count, all.Select(d => d.DisplayName).Distinct().Count());
        Assert.Equal(all.Count, all.Select(d => d.DocumentationUrl).Distinct().Count());

        foreach (var d in all)
        {
            Assert.False(string.IsNullOrWhiteSpace(d.Id));
            Assert.True(d.Provider is "Baidu" or "Tencent" or "Local");
            Assert.False(string.IsNullOrWhiteSpace(d.DisplayName));
            Assert.False(string.IsNullOrWhiteSpace(d.Purpose));
            Assert.False(string.IsNullOrWhiteSpace(d.Languages));
            Assert.False(string.IsNullOrWhiteSpace(d.PermissionRequirement));
            Assert.False(string.IsNullOrWhiteSpace(d.AvailabilityNote));
            if (d.Provider == "Local")
            {
                Assert.Equal("2026-12-19", d.VerifiedDate);
                Assert.Equal("", d.BillingUrl);
                Assert.Equal("", d.DocumentationUrl);
                Assert.Empty(d.AllowedParams);
                Assert.Equal("", d.Endpoint);
                Assert.Contains("不上传", d.Purpose + d.AvailabilityNote);
                continue;
            }
            Assert.Equal("2026-12-18", d.VerifiedDate);
            Assert.StartsWith("https://", d.BillingUrl);
            Assert.StartsWith("https://", d.DocumentationUrl);
            Assert.NotEmpty(d.AllowedParams);
            Assert.Equal(d.AllowedParams.Count, d.AllowedParams.Distinct().Count());
            if (d.Provider == "Baidu")
            {
                Assert.StartsWith("/rest/2.0/ocr/v1/", d.Endpoint);
                Assert.Equal("", d.ApiVersion);
                Assert.Equal("", d.DefaultRegion);
                Assert.Contains("以百度智能云账号实际为准", d.AvailabilityNote);
            }
            else
            {
                Assert.StartsWith("General", d.Endpoint);
                Assert.Equal("2018-11-19", d.ApiVersion);
                Assert.Equal("ap-guangzhou", d.DefaultRegion);
                Assert.Contains("控制台", d.AvailabilityNote);
            }
        }

        // 计费/额度不得硬编码固定数值
        string joined = string.Join("\n", all.SelectMany(d => new[]
        {
            d.DisplayName, d.Purpose, d.Languages, d.PermissionRequirement, d.AvailabilityNote,
            string.Join(",", d.AllowedParams),
        }));
        Assert.DoesNotContain("1000", joined);
        Assert.DoesNotContain("免费额度 1000", joined);
    }

    [Fact]
    public void Catalog_DefaultsAndOrder_MatchProviderSelection()
    {
        Assert.Equal(OcrProfileCatalog.BaiduGeneralBasic, OcrProfileCatalog.ForProvider("Baidu"));
        Assert.Equal(OcrProfileCatalog.BaiduGeneralBasic, OcrProfileCatalog.ForProvider("baidu"));
        Assert.Equal(OcrProfileCatalog.TencentGeneralBasic, OcrProfileCatalog.ForProvider("Tencent"));
        Assert.Equal(OcrProfileCatalog.LocalPpOcrV6, OcrProfileCatalog.ForProvider("Local"));
        Assert.Null(OcrProfileCatalog.ForProvider("Other"));

        Assert.Equal(new[]
        {
            OcrProfileCatalog.BaiduGeneralBasic,
            OcrProfileCatalog.BaiduGeneral,
            OcrProfileCatalog.BaiduAccurateBasic,
            OcrProfileCatalog.BaiduAccurate,
        }, OcrProfileCatalog.ForProviderList("Baidu").Select(d => d.Id).ToArray());

        Assert.Equal(new[]
        {
            OcrProfileCatalog.TencentGeneralBasic,
            OcrProfileCatalog.TencentGeneralAccurate,
            OcrProfileCatalog.TencentGeneralFast,
        }, OcrProfileCatalog.ForProviderList("Tencent").Select(d => d.Id).ToArray());

        Assert.Equal(new[] { OcrProfileCatalog.LocalPpOcrV6 },
            OcrProfileCatalog.ForProviderList("Local").Select(d => d.Id).ToArray());
        Assert.Empty(OcrProfileCatalog.ForProviderList("Unknown"));
        Assert.Equal("Baidu", OcrProfileCatalog.NormalizeProvider("BAIDU"));
        Assert.Equal("Tencent", OcrProfileCatalog.NormalizeProvider("tencent"));
        Assert.Equal("Local", OcrProfileCatalog.NormalizeProvider("local"));
        Assert.Null(OcrProfileCatalog.NormalizeProvider("Aliyun"));
        Assert.Equal("百度智能云", OcrProfileCatalog.ProviderDisplayName("Baidu"));
        Assert.Equal("腾讯云", OcrProfileCatalog.ProviderDisplayName("Tencent"));
        Assert.Equal("本地 OCR", OcrProfileCatalog.ProviderDisplayName("Local"));
        Assert.Equal("本地 OCR · PP-OCRv6 small（离线）", OcrProfileCatalog.FullDisplayName(OcrProfileCatalog.LocalPpOcrV6));
        Assert.True(OcrProfileCatalog.IsLocalProfile(OcrProfileCatalog.LocalPpOcrV6));
        Assert.False(OcrProfileCatalog.IsLocalProfile(OcrProfileCatalog.BaiduGeneralBasic));
        Assert.True(OcrProfileCatalog.IsLocalProvider("Local"));
    }

    [Theory]
    [InlineData(OcrProfileCatalog.BaiduGeneralBasic, "/rest/2.0/ocr/v1/general_basic", false)]
    [InlineData(OcrProfileCatalog.BaiduGeneral, "/rest/2.0/ocr/v1/general", true)]
    [InlineData(OcrProfileCatalog.BaiduAccurateBasic, "/rest/2.0/ocr/v1/accurate_basic", false)]
    [InlineData(OcrProfileCatalog.BaiduAccurate, "/rest/2.0/ocr/v1/accurate", true)]
    public void Catalog_BaiduProduct_EndpointAndCapabilities(string id, string endpoint, bool coords)
    {
        Assert.True(OcrProfileCatalog.TryGet(id, out var def));
        Assert.Equal("Baidu", def.Provider);
        Assert.Equal(endpoint, def.Endpoint);
        Assert.Equal(coords, def.SupportsCoordinates);
        Assert.Contains("image", def.AllowedParams);
        Assert.Contains("language_type", def.AllowedParams);
        Assert.Contains("CHN_ENG", def.Languages);
        if (coords)
        {
            Assert.Contains("recognize_granularity", def.AllowedParams);
            Assert.Contains("vertexes_location", def.AllowedParams);
            Assert.Contains("位置", def.Purpose);
        }
        else
        {
            Assert.DoesNotContain("recognize_granularity", def.AllowedParams);
        }
    }

    [Theory]
    [InlineData(OcrProfileCatalog.TencentGeneralBasic, "GeneralBasicOCR", true)]
    [InlineData(OcrProfileCatalog.TencentGeneralAccurate, "GeneralAccurateOCR", false)]
    [InlineData(OcrProfileCatalog.TencentGeneralFast, "GeneralFastOCR", false)]
    public void Catalog_TencentProduct_ActionAndParameters(string id, string action, bool allowsLanguageType)
    {
        Assert.True(OcrProfileCatalog.TryGet(id, out var def));
        Assert.Equal("Tencent", def.Provider);
        Assert.Equal(action, def.Endpoint);
        Assert.Equal("2018-11-19", def.ApiVersion);
        Assert.Equal("ap-guangzhou", def.DefaultRegion);
        Assert.True(def.SupportsCoordinates);
        Assert.Contains("ImageBase64", def.AllowedParams);
        Assert.Equal(allowsLanguageType, def.AllowedParams.Contains("LanguageType"));
    }

    [Fact]
    public void Catalog_TencentAvailability_AndParameterCaveatsAreRecorded()
    {
        var basic = OcrProfileCatalog.GetRequired(OcrProfileCatalog.TencentGeneralBasic);
        var accurate = OcrProfileCatalog.GetRequired(OcrProfileCatalog.TencentGeneralAccurate);
        var fast = OcrProfileCatalog.GetRequired(OcrProfileCatalog.TencentGeneralFast);

        Assert.Contains("老客户", basic.AvailabilityNote);
        Assert.Contains("待账号实测", basic.AvailabilityNote);
        Assert.Contains("老客户", fast.AvailabilityNote);
        Assert.Contains("待账号实测", fast.AvailabilityNote);
        Assert.Contains("通用文字识别相关接口", accurate.AvailabilityNote);

        // 腾讯高精度/高速版官方参数表没有 LanguageType；目录需如实标注
        Assert.DoesNotContain("LanguageType", accurate.AllowedParams);
        Assert.DoesNotContain("LanguageType", fast.AllowedParams);
        Assert.Contains("ConfigID", accurate.AllowedParams);
        Assert.Contains("EnableDetectText", accurate.AllowedParams);
        Assert.Equal(new[] { "ImageBase64", "ImageUrl", "IsPdf", "PdfPageNumber" }, fast.AllowedParams);
        Assert.Contains("ConfigID=MulOCR", accurate.Languages);
        Assert.Contains("未列出 LanguageType", fast.Languages);
    }

    [Fact]
    public void Catalog_DisplayHelpers_AndUnknownLookups()
    {
        var def = OcrProfileCatalog.GetRequired(OcrProfileCatalog.BaiduGeneral);
        Assert.Equal(def.DisplayName, def.ToString());
        Assert.Equal(def.DisplayName, OcrProfileCatalog.DisplayName(def.Id));
        Assert.Equal($"百度智能云 · {def.DisplayName}", OcrProfileCatalog.FullDisplayName(def.Id));
        Assert.Equal("缺失ID", OcrProfileCatalog.DisplayName("缺失ID"));
        Assert.Equal("缺失ID", OcrProfileCatalog.FullDisplayName("缺失ID"));
        Assert.False(OcrProfileCatalog.TryGet("missing", out _));
        Assert.False(OcrProfileCatalog.TryGetProvider("missing", out _));
        Assert.Throws<InvalidOperationException>(() => OcrProfileCatalog.GetRequired("missing"));
    }

    [Fact]
    public void BuiltInSample_IsCompletePng_AndRejectsIncompleteImages()
    {
        var png = OcrTestSample.Png;
        Assert.True(OcrTestSample.IsValidPng(png));
        Assert.Same(png, OcrTestSample.Png);
        Assert.True(png.Length > 200);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png.Take(8).ToArray());
        int width = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
        int height = (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23];
        Assert.Equal(640, width);
        Assert.Equal(180, height);

        Assert.False(OcrTestSample.IsValidPng(null));
        Assert.False(OcrTestSample.IsValidPng(Array.Empty<byte>()));
        Assert.False(OcrTestSample.IsValidPng(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }));
        Assert.False(OcrTestSample.IsValidPng(png[..^1]));           // 截断末尾
        Assert.False(OcrTestSample.IsValidPng(png[..(png.Length / 2)])); // 截断主体
        Assert.False(OcrTestSample.IsValidPng(png[..8]));            // 仅有签名
        Assert.False(OcrTestSample.IsValidPng(png.Concat(new byte[] { 0 }).ToArray())); // 尾部多余数据

        var badIhdr = (byte[])png.Clone();
        badIhdr[12] = (byte)'X';
        Assert.False(OcrTestSample.IsValidPng(badIhdr));

        var badSig = (byte[])png.Clone();
        badSig[0] = 0;
        Assert.False(OcrTestSample.IsValidPng(badSig));
    }

    [Fact]
    public void ProviderFactory_RoutesEveryBuiltInProfile_AndCachesByProfile()
    {
        ProviderFactory.ResetCache();
        foreach (var def in OcrProfileCatalog.All)
        {
            var cfg = ConfigFor(def.Id);
            var provider = ProviderFactory.CreateOcrProvider(cfg);
            Assert.Equal(def.Id, provider.ProfileId);
            if (def.Provider == "Local") Assert.IsType<LocalOcrProvider>(provider);
            else if (def.Provider == "Tencent") Assert.IsType<TencentOcrProvider>(provider);
            else Assert.IsType<BaiduOcrProvider>(provider);
            Assert.Same(provider, ProviderFactory.CreateOcrProvider(cfg));
        }
    }

    [Fact]
    public void ProviderFactory_SwitchingProductOnSameProviderKeepsKeys_AndRejectsUnknown()
    {
        ProviderFactory.ResetCache();
        var cfg = ConfigFor(OcrProfileCatalog.BaiduGeneral);
        var p1 = ProviderFactory.CreateOcrProvider(cfg);
        Assert.IsType<BaiduOcrProvider>(p1);
        Assert.Equal(OcrProfileCatalog.BaiduGeneral, p1.ProfileId);

        // 同一服务商切换到另一产品：不需要重新填写/清空密钥，实例随产品切换
        cfg.Ocr.DefaultProfileId = OcrProfileCatalog.BaiduAccurate;
        Assert.Equal("ak", cfg.Baidu.OcrApiKey);
        Assert.Equal("sk", cfg.Baidu.OcrSecretKey);
        var p2 = ProviderFactory.CreateOcrProvider(cfg);
        Assert.IsType<BaiduOcrProvider>(p2);
        Assert.Equal(OcrProfileCatalog.BaiduAccurate, p2.ProfileId);
        Assert.NotSame(p1, p2);

        cfg.Ocr.DefaultProfileId = OcrProfileCatalog.TencentGeneralAccurate;
        cfg.OcrProvider = "Tencent";
        var p3 = ProviderFactory.CreateOcrProvider(cfg);
        Assert.IsType<TencentOcrProvider>(p3);
        Assert.Equal(OcrProfileCatalog.TencentGeneralAccurate, p3.ProfileId);

        cfg.Ocr.DefaultProfileId = "missing.profile";
        var ex = Assert.Throws<InvalidOperationException>(() => ProviderFactory.CreateOcrProvider(cfg));
        Assert.Contains("missing.profile", ex.Message);
    }
}