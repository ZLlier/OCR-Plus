using System.Net.Http;
using System.Text.Json;
using OCRPlus.Providers;
using OCRPlus.Services;

namespace OCRPlus.Tests;

/// <summary>R1：配置正文 v1→v2 迁移、接口配置校验与迁移前后请求等价性。</summary>
public class ConfigMigrationTests
{
    [Fact]
    public void LegacyBaidu_MapsToBaiduGeneralBasic_PreservesFields()
    {
        var legacy = new AppConfig
        {
            ConfigVersion = 1,
            OcrProvider = "Baidu",
            TranslateProvider = "Tencent",
            Baidu = new BaiduKeys
            {
                OcrApiKey = "AK_X",
                OcrSecretKey = "SK_X",
                TranslateAppId = "APP_X",
                TranslateSecretKey = "TSK_X",
            },
            Tencent = new TencentKeys { SecretId = "SID_X", SecretKey = "SKEY_X" },
            Hotkeys = new HotkeySettings
            {
                ScreenshotOcr = "F8",
                ClipboardOcr = "Ctrl+Shift+F8",
                TranslateSelection = "Ctrl+Shift+T",
            },
            AutoCopyAfterOcr = true,
            AutoStart = true,
            FirstRunDone = true,
        };

        var norm = ConfigMigration.Normalize(legacy);

        Assert.True(norm.Ok, norm.Error);
        Assert.True(norm.Migrated);
        var c = norm.Config!;
        Assert.Equal(2, c.ConfigVersion);
        Assert.Equal(OcrProfileCatalog.BaiduGeneralBasic, c.Ocr.DefaultProfileId);
        Assert.Equal("Baidu", c.OcrProvider);
        Assert.Equal("", c.Ocr.ScreenshotProfileId);
        Assert.Equal("", c.Ocr.ClipboardProfileId);
        Assert.Equal("", c.Ocr.FallbackProfileId);
        Assert.False(c.Ocr.EnableFallback);
        Assert.Equal("AK_X", c.Baidu.OcrApiKey);
        Assert.Equal("SK_X", c.Baidu.OcrSecretKey);
        Assert.Equal("APP_X", c.Baidu.TranslateAppId);
        Assert.Equal("TSK_X", c.Baidu.TranslateSecretKey);
        Assert.Equal("Tencent", c.TranslateProvider);
        Assert.Equal("F8", c.Hotkeys.ScreenshotOcr);
        Assert.Equal("Ctrl+Shift+F8", c.Hotkeys.ClipboardOcr);
        Assert.Equal("Ctrl+Shift+T", c.Hotkeys.TranslateSelection);
        Assert.True(c.AutoCopyAfterOcr);
        Assert.True(c.AutoStart);
        Assert.True(c.FirstRunDone);
    }

    [Fact]
    public void LegacyTencent_MapsToTencentGeneralBasic_PreservesFields()
    {
        var legacy = new AppConfig
        {
            ConfigVersion = 0, // 缺失/0 同样视为旧版
            OcrProvider = "Tencent",
            Tencent = new TencentKeys { SecretId = "SID_T", SecretKey = "SKEY_T" },
        };

        var norm = ConfigMigration.Normalize(legacy);

        Assert.True(norm.Ok, norm.Error);
        Assert.True(norm.Migrated);
        Assert.Equal(2, norm.Config!.ConfigVersion);
        Assert.Equal(OcrProfileCatalog.TencentGeneralBasic, norm.Config.Ocr.DefaultProfileId);
        Assert.Equal("Tencent", norm.Config.OcrProvider);
        Assert.Equal("SID_T", norm.Config.Tencent.SecretId);
        Assert.Equal("SKEY_T", norm.Config.Tencent.SecretKey);
    }

    [Fact]
    public void Normalize_IsIdempotent()
    {
        var first = ConfigMigration.Normalize(new AppConfig { ConfigVersion = 1, OcrProvider = "Baidu" });
        Assert.True(first.Ok);
        Assert.True(first.Migrated);

        var second = ConfigMigration.Normalize(first.Config);
        Assert.True(second.Ok);
        Assert.False(second.Migrated);
        Assert.Equal(OcrProfileCatalog.BaiduGeneralBasic, second.Config!.Ocr.DefaultProfileId);
        Assert.Equal(2, second.Config.ConfigVersion);
    }

    [Fact]
    public void MissingConfigVersion_DeserializesAsLegacy_AndMigrates()
    {
        var cfg = JsonSerializer.Deserialize<AppConfig>("{\"OcrProvider\":\"Baidu\"}");
        Assert.NotNull(cfg);
        Assert.Equal(1, cfg!.ConfigVersion);

        var norm = ConfigMigration.Normalize(cfg);
        Assert.True(norm.Ok, norm.Error);
        Assert.True(norm.Migrated);
        Assert.Equal(2, norm.Config!.ConfigVersion);
        Assert.Equal(OcrProfileCatalog.BaiduGeneralBasic, norm.Config.Ocr.DefaultProfileId);
    }

    [Fact]
    public void UnknownConfigVersion_ReturnsClearError()
    {
        var r = ConfigMigration.Normalize(new AppConfig { ConfigVersion = 9, OcrProvider = "Baidu" });
        Assert.False(r.Ok);
        Assert.Contains("9", r.Error!);
        Assert.Contains("版本", r.Error!);
    }

    [Fact]
    public void LegacyUnknownProvider_ReturnsClearError()
    {
        var r = ConfigMigration.Normalize(new AppConfig { ConfigVersion = 1, OcrProvider = "Acme" });
        Assert.False(r.Ok);
        Assert.Contains("Acme", r.Error!);
    }

    [Theory]
    [InlineData("unknown.default")]
    public void V2_UnknownDefaultProfileId_ReturnsClearError(string badId)
    {
        var cfg = ValidV2();
        cfg.Ocr.DefaultProfileId = badId;
        var r = ConfigMigration.Normalize(cfg);
        Assert.False(r.Ok);
        Assert.Contains(badId, r.Error!);
    }

    [Theory]
    [InlineData("screenshot")]
    [InlineData("clipboard")]
    [InlineData("fallback")]
    public void V2_UnknownScenarioProfileId_ReturnsError(string field)
    {
        var cfg = ValidV2();
        switch (field)
        {
            case "screenshot": cfg.Ocr.ScreenshotProfileId = "baidu.unknown"; break;
            case "clipboard": cfg.Ocr.ClipboardProfileId = "baidu.unknown"; break;
            case "fallback": cfg.Ocr.FallbackProfileId = "baidu.unknown"; cfg.Ocr.EnableFallback = true; break;
        }
        var r = ConfigMigration.Normalize(cfg);
        Assert.False(r.Ok);
        Assert.Contains("baidu.unknown", r.Error!);
    }

    [Fact]
    public void V2_EmptyDefaultProfile_ReturnsError()
    {
        var cfg = ValidV2();
        cfg.Ocr.DefaultProfileId = "";
        var r = ConfigMigration.Normalize(cfg);
        Assert.False(r.Ok);
        Assert.Contains("DefaultProfileId", r.Error!);
    }

    [Fact]
    public void V2_FallbackEnabledWithoutId_ReturnsError()
    {
        var cfg = ValidV2();
        cfg.Ocr.FallbackProfileId = "";
        cfg.Ocr.EnableFallback = true;
        var r = ConfigMigration.Normalize(cfg);
        Assert.False(r.Ok);
        Assert.Contains("FallbackProfileId", r.Error!);
    }

    [Fact]
    public void V2_ValidScenarioOverrides_Accepted_AndOcrProviderSyncedFromProfile()
    {
        var cfg = ValidV2();
        cfg.OcrProvider = "Baidu"; // 与接口配置不一致时，以接口配置为准同步
        cfg.Ocr.DefaultProfileId = OcrProfileCatalog.TencentGeneralBasic;
        cfg.Ocr.ScreenshotProfileId = OcrProfileCatalog.BaiduGeneralBasic;
        cfg.Ocr.ClipboardProfileId = OcrProfileCatalog.TencentGeneralBasic;
        cfg.Ocr.FallbackProfileId = OcrProfileCatalog.TencentGeneralBasic;
        cfg.Ocr.EnableFallback = true;

        var r = ConfigMigration.Normalize(cfg);
        Assert.True(r.Ok, r.Error);
        Assert.Equal("Tencent", r.Config!.OcrProvider);
        Assert.Equal(OcrProfileCatalog.TencentGeneralBasic, r.Config.Ocr.DefaultProfileId);
        Assert.Equal(OcrProfileCatalog.BaiduGeneralBasic, r.Config.Ocr.ScreenshotProfileId);
        Assert.True(r.Config.Ocr.EnableFallback);
    }

    [Fact]
    public void Clone_CopiesConfigVersionAndOcrProfiles_Independently()
    {
        var cfg = ValidV2();
        cfg.Ocr.ScreenshotProfileId = OcrProfileCatalog.TencentGeneralBasic;
        cfg.Ocr.FallbackProfileId = OcrProfileCatalog.BaiduGeneralBasic;
        cfg.Ocr.EnableFallback = true;

        var clone = cfg.Clone();
        Assert.Equal(cfg.ConfigVersion, clone.ConfigVersion);
        Assert.Equal(cfg.Ocr.DefaultProfileId, clone.Ocr.DefaultProfileId);
        Assert.Equal(cfg.Ocr.ScreenshotProfileId, clone.Ocr.ScreenshotProfileId);
        Assert.Equal(cfg.Ocr.ClipboardProfileId, clone.Ocr.ClipboardProfileId);
        Assert.Equal(cfg.Ocr.FallbackProfileId, clone.Ocr.FallbackProfileId);
        Assert.Equal(cfg.Ocr.EnableFallback, clone.Ocr.EnableFallback);

        clone.Ocr.DefaultProfileId = OcrProfileCatalog.TencentGeneralBasic;
        Assert.Equal(OcrProfileCatalog.BaiduGeneralBasic, cfg.Ocr.DefaultProfileId);
    }

    [Fact]
    public void ProviderFactory_SelectsByProfile_AndRejectsUnknownProfile()
    {
        ProviderFactory.ResetCache();
        try
        {
            var cfg = ValidV2();
            cfg.Ocr.DefaultProfileId = OcrProfileCatalog.TencentGeneralBasic;
            cfg.Tencent = new TencentKeys { SecretId = "sid", SecretKey = "skey" };
            Assert.IsType<TencentOcrProvider>(ProviderFactory.CreateOcrProvider(cfg));

            cfg.Ocr.DefaultProfileId = OcrProfileCatalog.BaiduGeneralBasic;
            Assert.IsType<BaiduOcrProvider>(ProviderFactory.CreateOcrProvider(cfg));

            cfg.Ocr.DefaultProfileId = "baidu.unknown";
            var ex = Assert.Throws<InvalidOperationException>(() => ProviderFactory.CreateOcrProvider(cfg));
            Assert.Contains("baidu.unknown", ex.Message);
        }
        finally
        {
            ProviderFactory.ResetCache();
        }
    }

    [Fact]
    public async Task LegacyAndMigratedBaidu_SendIdenticalRequestPathAndParameters()
    {
        BaiduOcrProvider.ResetAuthCacheForTests();
        ProviderFactory.ResetCache();
        try
        {
            var forms = new List<(string Url, string Body)>();
            var handler = new FakeHttpHandler(async (req, url, ct) =>
            {
                if (url.Contains("/oauth/2.0/token"))
                    return TestUtil.Json("{\"access_token\":\"tok-same\",\"expires_in\":3600}");
                string body = req.Content != null ? await req.Content.ReadAsStringAsync(ct) : "";
                lock (forms) forms.Add((url, body));
                return TestUtil.Json("{\"words_result\":[{\"words\":\"ok\"}]}");
            });
            var http = new HttpClient(handler);

            var legacy = new AppConfig
            {
                ConfigVersion = 1,
                OcrProvider = "Baidu",
                Baidu = new BaiduKeys { OcrApiKey = "ak_same", OcrSecretKey = "sk_same" },
            };
            var migrated = ConfigMigration.Normalize(legacy.Clone()).Config!;
            Assert.Equal(OcrProfileCatalog.BaiduGeneralBasic, migrated.Ocr.DefaultProfileId);

            var p1 = new BaiduOcrProvider(legacy.Baidu, http);
            var p2 = new BaiduOcrProvider(migrated.Baidu, http);
            var image = new byte[] { 1, 2, 3, 4 };
            await p1.RecognizeAsync(image, CancellationToken.None);
            await p2.RecognizeAsync(image, CancellationToken.None);

            Assert.Equal(2, forms.Count);
            Assert.Equal(forms[0].Url, forms[1].Url);
            Assert.Equal(forms[0].Body, forms[1].Body);
            Assert.Contains("/rest/2.0/ocr/v1/general_basic", forms[0].Url);
            Assert.Contains("language_type=CHN_ENG", forms[0].Body);
            Assert.Contains("detect_direction=true", forms[0].Body);
            Assert.Contains("paragraph=false", forms[0].Body);

            // 工厂对旧版与迁移后的配置选择同一服务商
            Assert.IsType<BaiduOcrProvider>(ProviderFactory.CreateOcrProvider(legacy));
            Assert.IsType<BaiduOcrProvider>(ProviderFactory.CreateOcrProvider(migrated));
        }
        finally
        {
            BaiduOcrProvider.ResetAuthCacheForTests();
            ProviderFactory.ResetCache();
        }
    }

    [Fact]
    public async Task LegacyAndMigratedTencent_SendIdenticalActionAndParameters()
    {
        ProviderFactory.ResetCache();
        var originalHttp = TencentCloudClient.Http;
        try
        {
            var requests = new List<(string Url, string Action, string Version, string Body)>();
            var handler = new FakeHttpHandler(async (req, url, ct) =>
            {
                string body = req.Content != null ? await req.Content.ReadAsStringAsync(ct) : "";
                string action = req.Headers.TryGetValues("X-TC-Action", out var a) ? a.First() : "";
                string version = req.Headers.TryGetValues("X-TC-Version", out var v) ? v.First() : "";
                lock (requests) requests.Add((url, action, version, body));
                return TestUtil.Json("{\"Response\":{\"TextDetections\":[{\"DetectedText\":\"ok\"}],\"RequestId\":\"r1\"}}");
            });
            TencentCloudClient.Http = new HttpClient(handler);

            var legacy = new AppConfig
            {
                ConfigVersion = 1,
                OcrProvider = "Tencent",
                Tencent = new TencentKeys { SecretId = "sid_same", SecretKey = "skey_same" },
            };
            var migrated = ConfigMigration.Normalize(legacy.Clone()).Config!;
            Assert.Equal(OcrProfileCatalog.TencentGeneralBasic, migrated.Ocr.DefaultProfileId);

            var p1 = new TencentOcrProvider(legacy.Tencent);
            var p2 = new TencentOcrProvider(migrated.Tencent);
            var image = new byte[] { 1, 2, 3, 4 };
            Assert.Equal("ok", await p1.RecognizeAsync(image, CancellationToken.None));
            Assert.Equal("ok", await p2.RecognizeAsync(image, CancellationToken.None));

            Assert.Equal(2, requests.Count);
            Assert.Equal(requests[0].Url, requests[1].Url);
            Assert.Equal(requests[0].Action, requests[1].Action);
            Assert.Equal(requests[0].Version, requests[1].Version);
            Assert.Equal(requests[0].Body, requests[1].Body);
            Assert.Equal("https://ocr.tencentcloudapi.com/", requests[0].Url);
            Assert.Equal("GeneralBasicOCR", requests[0].Action);
            Assert.Equal("2018-11-19", requests[0].Version);
            Assert.Contains("ImageBase64", requests[0].Body);
            Assert.Contains("\"LanguageType\":\"auto\"", requests[0].Body);

            Assert.IsType<TencentOcrProvider>(ProviderFactory.CreateOcrProvider(legacy));
            Assert.IsType<TencentOcrProvider>(ProviderFactory.CreateOcrProvider(migrated));
        }
        finally
        {
            TencentCloudClient.Http = originalHttp;
            ProviderFactory.ResetCache();
        }
    }

    private static AppConfig ValidV2() => new()
    {
        ConfigVersion = 2,
        OcrProvider = "Baidu",
        Ocr = new OcrProfileSettings { DefaultProfileId = OcrProfileCatalog.BaiduGeneralBasic },
        Baidu = new BaiduKeys { OcrApiKey = "AK", OcrSecretKey = "SK" },
    };
}