using System.IO;
using System.Text;
using OCRPlus.Providers;
using OCRPlus.Services;

namespace OCRPlus.Tests;

/// <summary>v1.4.0 配置往返/兼容/F2 策略与进度设置。</summary>
public class V140ConfigAndPolicyTests : IDisposable
{
    private readonly TempDirectory _dir = new();

    public void Dispose() => _dir.Dispose();

    private static AppConfig ValidConfig(string defaultId = OcrProfileCatalog.BaiduGeneralBasic) => new()
    {
        ConfigVersion = 2,
        OcrProvider = OcrProfileCatalog.TryGetProvider(defaultId, out var p) ? p : "Baidu",
        TranslateProvider = "Tencent",
        Baidu = new BaiduKeys
        {
            OcrApiKey = "AK_V140",
            OcrSecretKey = "SK_V140",
            TranslateAppId = "APP_V140",
            TranslateSecretKey = "TSK_V140",
        },
        Tencent = new TencentKeys { SecretId = "SID_V140", SecretKey = "SKEY_V140" },
        Ocr = new OcrProfileSettings { DefaultProfileId = defaultId },
        Hotkeys = new HotkeySettings
        {
            ScreenshotOcr = "F4",
            ScreenshotTranslate = "Shift+F4",
            ClipboardOcr = "Ctrl+Shift+F4",
            TranslateSelection = "Ctrl+Shift+D",
        },
        AutoCopyAfterOcr = true,
        ShowProgressHint = true,
        AutoStart = true,
    };

    [Fact]
    public void Clone_CopiesNewHotkeyAndProgressSettingIndependently()
    {
        var cfg = ValidConfig();
        cfg.Hotkeys.ScreenshotTranslate = "Shift+F2";
        cfg.ShowProgressHint = true;
        cfg.Ocr.ScreenshotProfileId = OcrProfileCatalog.TencentGeneralAccurate;

        var clone = cfg.Clone();
        Assert.Equal("Shift+F2", clone.Hotkeys.ScreenshotTranslate);
        Assert.True(clone.ShowProgressHint);
        Assert.Equal(OcrProfileCatalog.TencentGeneralAccurate, clone.Ocr.ScreenshotProfileId);

        clone.Hotkeys.ScreenshotTranslate = "";
        clone.ShowProgressHint = false;
        Assert.Equal("Shift+F2", cfg.Hotkeys.ScreenshotTranslate);
        Assert.True(cfg.ShowProgressHint);
    }

    [Fact]
    public void ConfigMigration_LegacyGetsScreenshotTranslateDefault_AndV2KeepsValues()
    {
        var legacy = new AppConfig { ConfigVersion = 1, OcrProvider = "Baidu" };
        Assert.Equal("Shift+F4", legacy.Hotkeys.ScreenshotTranslate);
        Assert.False(legacy.ShowProgressHint);
        var migrated = ConfigMigration.Normalize(legacy);
        Assert.True(migrated.Ok, migrated.Error);
        Assert.Equal("Shift+F4", migrated.Config!.Hotkeys.ScreenshotTranslate);

        var v2 = ValidConfig();
        v2.Hotkeys.ScreenshotTranslate = ""; // 留空禁用
        v2.ShowProgressHint = true;
        v2.Ocr.ScreenshotProfileId = OcrProfileCatalog.TencentGeneralBasic;
        var norm = ConfigMigration.Normalize(v2);
        Assert.True(norm.Ok, norm.Error);
        Assert.Equal("", norm.Config!.Hotkeys.ScreenshotTranslate);
        Assert.True(norm.Config.ShowProgressHint);
        Assert.Equal(OcrProfileCatalog.TencentGeneralBasic, norm.Config.Ocr.ScreenshotProfileId);
    }

    [Fact]
    public void ConfigService_SaveLoad_RoundTripsNewFieldsAndProfiles()
    {
        var cfg = ValidConfig();
        cfg.Hotkeys.ScreenshotTranslate = "Shift+F2";
        cfg.ShowProgressHint = true;
        cfg.Ocr.ScreenshotProfileId = OcrProfileCatalog.TencentGeneralAccurate;
        cfg.Ocr.ClipboardProfileId = OcrProfileCatalog.BaiduAccurateBasic;

        ConfigService.Save(cfg, _dir.Path);
        var load = ConfigService.LoadMain(_dir.Path);
        Assert.True(load.Ok, load.Error);
        Assert.Equal("Shift+F2", load.Config!.Hotkeys.ScreenshotTranslate);
        Assert.True(load.Config.ShowProgressHint);
        Assert.Equal(OcrProfileCatalog.TencentGeneralAccurate, load.Config.Ocr.ScreenshotProfileId);
        Assert.Equal(OcrProfileCatalog.BaiduAccurateBasic, load.Config.Ocr.ClipboardProfileId);
    }

    [Fact]
    public void LegacyPlainExportJson_MissingNewFields_UsesDefaults()
    {
        string json = """
        {
          "Format": "OCRPlusSettings",
          "Version": 1,
          "Settings": {
            "ConfigVersion": 2,
            "OcrProvider": "Baidu",
            "TranslateProvider": "Baidu",
            "Ocr": {
              "DefaultProfileId": "baidu.general-basic",
              "ScreenshotProfileId": "",
              "ClipboardProfileId": "",
              "FallbackProfileId": "",
              "EnableFallback": false
            },
            "Hotkeys": {
              "ScreenshotOcr": "F4",
              "ClipboardOcr": "Ctrl+Shift+F4",
              "TranslateSelection": "Ctrl+Shift+D"
            },
            "AutoCopyAfterOcr": false,
            "AutoStart": false
          }
        }
        """;
        var result = ConfigTransfer.ImportBytes(Encoding.UTF8.GetBytes(json));
        Assert.True(result.Ok, result.Message);
        Assert.Equal("Shift+F4", result.Config!.Hotkeys.ScreenshotTranslate);
        Assert.Equal("Ctrl+Alt+R", result.Config.Hotkeys.RepeatLastRegion);
        Assert.False(result.Config.ShowProgressHint);
        Assert.False(result.Config.EnableHistory);
        Assert.Equal("F4", result.Config.Hotkeys.ScreenshotOcr);
    }

    [Fact]
    public void ConfigTransfer_PlainAndEncrypted_RoundTripNewFieldsAndSceneProfiles()
    {
        var cfg = ValidConfig();
        cfg.Hotkeys.ScreenshotTranslate = "Shift+F2";
        cfg.Hotkeys.RepeatLastRegion = "Ctrl+Alt+F9";
        cfg.ShowProgressHint = true;
        cfg.EnableHistory = true;
        cfg.Ocr.ScreenshotProfileId = OcrProfileCatalog.TencentGeneralAccurate;
        cfg.Ocr.ClipboardProfileId = OcrProfileCatalog.BaiduAccurateBasic;
        cfg.Ocr.FallbackProfileId = OcrProfileCatalog.BaiduGeneral;
        cfg.Ocr.EnableFallback = true;

        string plainPath = _dir.File("plain.json");
        Assert.True(ConfigTransfer.Export(plainPath, cfg, false, null).Ok);
        var plain = ConfigTransfer.Import(plainPath);
        Assert.True(plain.Ok, plain.Message);
        Assert.False(plain.IncludesCredentials);
        Assert.Equal("Shift+F2", plain.Config!.Hotkeys.ScreenshotTranslate);
        Assert.Equal("Ctrl+Alt+F9", plain.Config.Hotkeys.RepeatLastRegion);
        Assert.True(plain.Config.ShowProgressHint);
        Assert.True(plain.Config.EnableHistory);
        Assert.Equal(OcrProfileCatalog.TencentGeneralAccurate, plain.Config.Ocr.ScreenshotProfileId);
        Assert.Equal(OcrProfileCatalog.BaiduAccurateBasic, plain.Config.Ocr.ClipboardProfileId);
        Assert.Equal(OcrProfileCatalog.BaiduGeneral, plain.Config.Ocr.FallbackProfileId);
        Assert.True(plain.Config.Ocr.EnableFallback);

        string encPath = _dir.File("enc.json");
        Assert.True(ConfigTransfer.Export(encPath, cfg, true, "pw-v140").Ok);
        var enc = ConfigTransfer.Import(encPath, "pw-v140");
        Assert.True(enc.Ok, enc.Message);
        Assert.True(enc.IncludesCredentials);
        Assert.Equal("Shift+F2", enc.Config!.Hotkeys.ScreenshotTranslate);
        Assert.Equal("Ctrl+Alt+F9", enc.Config.Hotkeys.RepeatLastRegion);
        Assert.True(enc.Config.ShowProgressHint);
        Assert.True(enc.Config.EnableHistory);
        Assert.Equal(OcrProfileCatalog.TencentGeneralAccurate, enc.Config.Ocr.ScreenshotProfileId);
        Assert.Equal("AK_V140", enc.Config.Baidu.OcrApiKey);
        Assert.Equal("SID_V140", enc.Config.Tencent.SecretId);
    }

    [Fact]
    public void PrepareApply_CopiesNewFields_AndDetectsCrossProviderThroughSceneOverride()
    {
        var local = ValidConfig();
        local.ShowProgressHint = false;
        local.Hotkeys.ScreenshotTranslate = "Shift+F4";

        var imported = ValidConfig();
        imported.ShowProgressHint = true;
        imported.Hotkeys.ScreenshotTranslate = "Shift+F2";
        imported.Hotkeys.RepeatLastRegion = "Ctrl+Alt+F9";
        imported.EnableHistory = true;
        imported.Ocr.DefaultProfileId = OcrProfileCatalog.BaiduGeneralBasic;
        imported.Ocr.ScreenshotProfileId = OcrProfileCatalog.TencentGeneralBasic;
        imported.Ocr.FallbackProfileId = OcrProfileCatalog.BaiduGeneral;
        imported.Ocr.EnableFallback = true;

        var merged = ConfigTransfer.PrepareApply(local, imported, false, out var notices);
        Assert.True(merged.ShowProgressHint);
        Assert.Equal("Shift+F2", merged.Hotkeys.ScreenshotTranslate);
        Assert.Equal("Ctrl+Alt+F9", merged.Hotkeys.RepeatLastRegion);
        Assert.True(merged.EnableHistory);
        Assert.Equal(OcrProfileCatalog.TencentGeneralBasic, merged.Ocr.ScreenshotProfileId);
        // 截图场景是腾讯接口，百度备用属于跨服务商，导入未经本机确认保持关闭
        Assert.False(merged.Ocr.EnableFallback);
        Assert.Contains(notices, n => n.Contains("跨服务商"));

        var summary = ConfigTransfer.BuildImportSummary(local, merged, false, notices);
        Assert.Contains("截图翻译=Shift+F2", summary);
        Assert.Contains("重新识别上次区域=Ctrl+Alt+F9", summary);
        Assert.Contains("显示识别进度提示：开", summary);
        Assert.Contains("保存 OCR 历史记录：开", summary);

        // 同服务商备用导入保持启用，但摘要必须展示接收方与可能额外费用提示
        var sameImported = ValidConfig();
        sameImported.Ocr.FallbackProfileId = OcrProfileCatalog.BaiduGeneral;
        sameImported.Ocr.EnableFallback = true;
        var mergedSame = ConfigTransfer.PrepareApply(local, sameImported, false, out var notices2);
        Assert.True(mergedSame.Ocr.EnableFallback);
        var summarySame = ConfigTransfer.BuildImportSummary(local, mergedSame, false, notices2);
        Assert.Contains("可能产生额外费用", summarySame);
        Assert.Contains(OcrProfileCatalog.FullDisplayName(OcrProfileCatalog.BaiduGeneral), summarySame);
    }

    [Fact]
    public void GetMissingCredentials_ConsidersSceneAndFallbackProviders()
    {
        var cfg = ValidConfig();
        cfg.Tencent = new TencentKeys();
        cfg.TranslateProvider = "Baidu";
        cfg.Ocr.ScreenshotProfileId = OcrProfileCatalog.TencentGeneralBasic;
        var missing = ConfigTransfer.GetMissingCredentials(cfg);
        Assert.Contains(missing, m => m.Contains("腾讯云"));

        cfg.Ocr.ScreenshotProfileId = "";
        cfg.Ocr.EnableFallback = true;
        cfg.Ocr.FallbackProfileId = OcrProfileCatalog.TencentGeneralFast;
        missing = ConfigTransfer.GetMissingCredentials(cfg);
        Assert.Contains(missing, m => m.Contains("腾讯云"));

        cfg.Ocr.EnableFallback = false;
        missing = ConfigTransfer.GetMissingCredentials(cfg);
        Assert.DoesNotContain(missing, m => m.Contains("腾讯云"));
        Assert.DoesNotContain(missing, m => m.Contains("百度"));
    }

    [Fact]
    public void AppControllerF2Policies_DistinguishScreenshotTranslateAndFailureActions()
    {
        Assert.Equal(OcrScene.Screenshot, AppController.SceneFor(OcrActionKind.ScreenshotOcr));
        Assert.Equal(OcrScene.Screenshot, AppController.SceneFor(OcrActionKind.ScreenshotTranslate));
        Assert.Equal(OcrScene.Clipboard, AppController.SceneFor(OcrActionKind.ClipboardOcr));

        Assert.True(AppController.ShouldTranslateAfterOcr(OcrActionKind.ScreenshotTranslate, OcrOutcome.Success));
        Assert.False(AppController.ShouldTranslateAfterOcr(OcrActionKind.ScreenshotTranslate, OcrOutcome.Empty));
        Assert.False(AppController.ShouldTranslateAfterOcr(OcrActionKind.ScreenshotTranslate, OcrOutcome.Error));
        Assert.False(AppController.ShouldTranslateAfterOcr(OcrActionKind.ScreenshotOcr, OcrOutcome.Success));

        // 截图翻译不自动写剪贴板；普通截图/剪贴板保持原自动复制策略
        Assert.False(AppController.ShouldAutoCopy(OcrActionKind.ScreenshotTranslate, true, OcrOutcome.Success));
        Assert.True(AppController.ShouldAutoCopy(OcrActionKind.ScreenshotOcr, true, OcrOutcome.Success));
        Assert.True(AppController.ShouldAutoCopy(OcrActionKind.ClipboardOcr, true, OcrOutcome.Success));
        Assert.False(AppController.ShouldAutoCopy(OcrActionKind.ScreenshotOcr, false, OcrOutcome.Success));
        Assert.False(AppController.ShouldAutoCopy(OcrActionKind.ScreenshotOcr, true, OcrOutcome.Error));

        var missing = new OcrResult { Outcome = OcrOutcome.Error, ErrorCode = "missing_config" };
        Assert.True(AppController.NeedsSettings(missing));
        Assert.False(AppController.IsRetryable(missing));
        Assert.False(AppController.IsRetryable(new OcrResult { Outcome = OcrOutcome.Empty }));
        Assert.True(AppController.IsRetryable(new OcrResult { Outcome = OcrOutcome.Timeout }));
        Assert.True(AppController.IsRetryable(new OcrResult { Outcome = OcrOutcome.Error, ErrorCode = "17" }));
        Assert.False(AppController.IsRetryable(new OcrResult { Outcome = OcrOutcome.Cancelled }));
        Assert.False(AppController.NeedsSettings(new OcrResult { Outcome = OcrOutcome.Timeout }));
    }
}