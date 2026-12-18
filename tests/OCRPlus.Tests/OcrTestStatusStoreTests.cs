using System.IO;
using OCRPlus.Providers;
using OCRPlus.Services;

namespace OCRPlus.Tests;

/// <summary>R2：接口测试状态（仅内存）、保存门禁、产品选择持久化与配置包行为。</summary>
public class OcrTestStatusStoreTests : IDisposable
{
    public OcrTestStatusStoreTests() => OcrTestStatusStore.Clear();

    public void Dispose()
    {
        OcrTestStatusStore.Clear();
        ProviderFactory.ResetCache();
    }

    private static AppConfig Cfg(string profileId, string baiduAk = "ak", string baiduSk = "sk",
        string tencentSid = "sid", string tencentSkey = "skey")
        => new()
        {
            ConfigVersion = 2,
            OcrProvider = OcrProfileCatalog.TryGetProvider(profileId, out var provider) ? provider : "Baidu",
            TranslateProvider = "Baidu",
            Ocr = new OcrProfileSettings { DefaultProfileId = profileId },
            Baidu = new BaiduKeys
            {
                OcrApiKey = baiduAk,
                OcrSecretKey = baiduSk,
                TranslateAppId = "app",
                TranslateSecretKey = "tsk",
            },
            Tencent = new TencentKeys { SecretId = tencentSid, SecretKey = tencentSkey },
        };

    private static OcrEndpointDefinition CloneDef(OcrEndpointDefinition d, string? endpoint = null,
        string? apiVersion = null, string? region = null, string[]? allowedParams = null)
        => new()
        {
            Id = d.Id,
            Provider = d.Provider,
            DisplayName = d.DisplayName,
            Purpose = d.Purpose,
            Languages = d.Languages,
            SupportsCoordinates = d.SupportsCoordinates,
            PermissionRequirement = d.PermissionRequirement,
            BillingUrl = d.BillingUrl,
            DocumentationUrl = d.DocumentationUrl,
            VerifiedDate = d.VerifiedDate,
            Endpoint = endpoint ?? d.Endpoint,
            ApiVersion = apiVersion ?? d.ApiVersion,
            DefaultRegion = region ?? d.DefaultRegion,
            AllowedParams = allowedParams ?? d.AllowedParams,
            AvailabilityNote = d.AvailabilityNote,
        };

    [Fact]
    public void StatusStore_MarkPassedAndFailed_AndClear()
    {
        var cfg = Cfg(OcrProfileCatalog.BaiduGeneralBasic);
        string key = OcrTestStatusStore.BuildKey(
            OcrProfileCatalog.GetRequired(OcrProfileCatalog.BaiduGeneralBasic), cfg);
        Assert.Null(OcrTestStatusStore.Get(key));

        var before = DateTime.Now;
        OcrTestStatusStore.MarkPassed(key, "接口测试通过（识别返回 14 字）");
        var passed = OcrTestStatusStore.Get(key);
        Assert.NotNull(passed);
        Assert.True(passed!.Passed);
        Assert.Equal("接口测试通过（识别返回 14 字）", passed.Message);
        Assert.True(passed.Timestamp >= before);

        OcrTestStatusStore.MarkFailed(key, "接口返回空结果");
        var failed = OcrTestStatusStore.Get(key);
        Assert.NotNull(failed);
        Assert.False(failed!.Passed);
        Assert.Equal("接口返回空结果", failed.Message);

        OcrTestStatusStore.Clear();
        Assert.Null(OcrTestStatusStore.Get(key));
    }

    [Fact]
    public void BuildKey_IsFingerprintOfDefinitionAndProviderCredentials()
    {
        var def = OcrProfileCatalog.GetRequired(OcrProfileCatalog.BaiduGeneralBasic);
        var cfg = Cfg(def.Id, baiduAk: "ak-secret-1", baiduSk: "sk-secret-1");
        string k0 = OcrTestStatusStore.BuildKey(def, cfg);

        Assert.Equal(64, k0.Length);
        Assert.DoesNotContain("ak-secret-1", k0);
        Assert.DoesNotContain("sk-secret-1", k0);
        Assert.Equal(k0, OcrTestStatusStore.BuildKey(CloneDef(def), cfg.Clone()));

        // 凭据变化：旧键失效
        var cfgAk = cfg.Clone(); cfgAk.Baidu.OcrApiKey = "ak-secret-2";
        Assert.NotEqual(k0, OcrTestStatusStore.BuildKey(def, cfgAk));
        var cfgSk = cfg.Clone(); cfgSk.Baidu.OcrSecretKey = "sk-secret-2";
        Assert.NotEqual(k0, OcrTestStatusStore.BuildKey(def, cfgSk));
        // 其它服务商的凭据不影响百度接口指纹
        var cfgTencent = cfg.Clone();
        cfgTencent.Tencent.SecretId = "other-sid";
        cfgTencent.Tencent.SecretKey = "other-skey";
        Assert.Equal(k0, OcrTestStatusStore.BuildKey(def, cfgTencent));

        // 产品参数变化：接口路径/版本/地域/允许参数任一变化都会使旧测试状态失效
        Assert.NotEqual(k0, OcrTestStatusStore.BuildKey(
            CloneDef(def, endpoint: "/rest/2.0/ocr/v1/other"), cfg));
        Assert.NotEqual(k0, OcrTestStatusStore.BuildKey(
            CloneDef(def, apiVersion: "v2"), cfg));
        Assert.NotEqual(k0, OcrTestStatusStore.BuildKey(
            CloneDef(def, region: "ap-shanghai"), cfg));
        Assert.NotEqual(k0, OcrTestStatusStore.BuildKey(
            CloneDef(def, allowedParams: def.AllowedParams.Append("extra").ToArray()), cfg));

        // 腾讯接口使用腾讯凭据，控制台 SecretId/SecretKey 任一变化都失效
        var tdef = OcrProfileCatalog.GetRequired(OcrProfileCatalog.TencentGeneralAccurate);
        var tcfg = Cfg(tdef.Id);
        string tkey = OcrTestStatusStore.BuildKey(tdef, tcfg);
        Assert.Equal(tkey, OcrTestStatusStore.BuildKey(CloneDef(tdef), tcfg.Clone()));
        Assert.NotEqual(tkey, OcrTestStatusStore.BuildKey(CloneDef(tdef, endpoint: "OtherAction"), tcfg));
        var tcfgBaidu = tcfg.Clone(); tcfgBaidu.Baidu.OcrApiKey = "other-ak";
        Assert.Equal(tkey, OcrTestStatusStore.BuildKey(tdef, tcfgBaidu));
        var tcfgSid = tcfg.Clone(); tcfgSid.Tencent.SecretId = "sid2";
        Assert.NotEqual(tkey, OcrTestStatusStore.BuildKey(tdef, tcfgSid));
        var tcfgSkey = tcfg.Clone(); tcfgSkey.Tencent.SecretKey = "skey2";
        Assert.NotEqual(tkey, OcrTestStatusStore.BuildKey(tdef, tcfgSkey));
    }

    [Fact]
    public void SaveGate_UnrelatedSettingsAllowed_EvenWithoutAnyTestStatus()
    {
        OcrTestStatusStore.Clear();
        var applied = Cfg(OcrProfileCatalog.BaiduGeneralBasic);
        var draft = applied.Clone();
        draft.Hotkeys.ScreenshotOcr = "F8";
        draft.Hotkeys.ClipboardOcr = "Ctrl+F8";
        draft.Hotkeys.TranslateSelection = "Ctrl+Shift+T";
        draft.AutoCopyAfterOcr = !draft.AutoCopyAfterOcr;
        draft.AutoStart = !draft.AutoStart;
        draft.TranslateProvider = "Tencent";
        draft.Baidu.TranslateAppId = "changed-app";
        draft.Baidu.TranslateSecretKey = "changed-tsk";

        Assert.Null(OcrTestStatusStore.GetSaveBlockReason(applied, draft));

        // 当前 OCR 是腾讯产品时，修改百度 OCR 凭据不影响腾讯 OCR 接口
        var appliedTencent = Cfg(OcrProfileCatalog.TencentGeneralAccurate);
        var draftBaiduEdit = appliedTencent.Clone();
        draftBaiduEdit.Baidu.OcrApiKey = "other-ak";
        draftBaiduEdit.Baidu.OcrSecretKey = "other-sk";
        Assert.Null(OcrTestStatusStore.GetSaveBlockReason(appliedTencent, draftBaiduEdit));

        // 进程重启/离线后测试状态为空，但未改变 OCR 接口与凭据：仍允许保存
        Assert.Null(OcrTestStatusStore.GetSaveBlockReason(applied, applied.Clone()));
    }

    [Fact]
    public void SaveGate_NewProfileRequiresPassedInterfaceTest_NotOldProfileOrFailure()
    {
        var applied = Cfg(OcrProfileCatalog.BaiduGeneralBasic);
        var draft = applied.Clone();
        draft.OcrProvider = "Baidu";
        draft.Ocr.DefaultProfileId = OcrProfileCatalog.BaiduAccurateBasic;

        string? reason = OcrTestStatusStore.GetSaveBlockReason(applied, draft);
        Assert.NotNull(reason);
        Assert.Contains("测试此接口", reason);

        // 旧产品测试通过不能解锁新产品
        OcrTestStatusStore.MarkPassed(
            OcrTestStatusStore.BuildKey(OcrProfileCatalog.GetRequired(applied.Ocr.DefaultProfileId), applied),
            "old ok");
        Assert.NotNull(OcrTestStatusStore.GetSaveBlockReason(applied, draft));

        // 失败不能解锁
        string newKey = OcrTestStatusStore.BuildKey(
            OcrProfileCatalog.GetRequired(draft.Ocr.DefaultProfileId), draft);
        OcrTestStatusStore.MarkFailed(newKey, "boom");
        Assert.NotNull(OcrTestStatusStore.GetSaveBlockReason(applied, draft));

        // 新产品使用当前凭据测试通过后允许保存
        OcrTestStatusStore.MarkPassed(newKey, "ok");
        Assert.Null(OcrTestStatusStore.GetSaveBlockReason(applied, draft));

        // 同服务商切换到含位置版仍需单独测试
        var coordsDraft = applied.Clone();
        coordsDraft.OcrProvider = "Baidu";
        coordsDraft.Ocr.DefaultProfileId = OcrProfileCatalog.BaiduGeneral;
        Assert.NotNull(OcrTestStatusStore.GetSaveBlockReason(applied, coordsDraft));
        OcrTestStatusStore.MarkPassed(
            OcrTestStatusStore.BuildKey(OcrProfileCatalog.GetRequired(coordsDraft.Ocr.DefaultProfileId), coordsDraft),
            "ok");
        Assert.Null(OcrTestStatusStore.GetSaveBlockReason(applied, coordsDraft));
    }

    [Fact]
    public void SaveGate_CrossProviderSwitch_RequiresTestForNewProviderWithItsCredentials()
    {
        var applied = Cfg(OcrProfileCatalog.BaiduGeneralBasic);
        var draft = applied.Clone();
        draft.OcrProvider = "Tencent";
        draft.Ocr.DefaultProfileId = OcrProfileCatalog.TencentGeneralBasic;

        Assert.NotNull(OcrTestStatusStore.GetSaveBlockReason(applied, draft));

        // 用百度产品的通过状态无法解锁腾讯产品
        OcrTestStatusStore.MarkPassed(
            OcrTestStatusStore.BuildKey(OcrProfileCatalog.GetRequired(applied.Ocr.DefaultProfileId), applied),
            "baidu ok");
        Assert.NotNull(OcrTestStatusStore.GetSaveBlockReason(applied, draft));

        OcrTestStatusStore.MarkPassed(
            OcrTestStatusStore.BuildKey(OcrProfileCatalog.GetRequired(draft.Ocr.DefaultProfileId), draft),
            "tencent ok");
        Assert.Null(OcrTestStatusStore.GetSaveBlockReason(applied, draft));
    }

    [Fact]
    public void SaveGate_CredentialChangeRequiresRetestWithNewCredentials()
    {
        var applied = Cfg(OcrProfileCatalog.BaiduGeneralBasic, baiduAk: "ak1", baiduSk: "sk1");
        var draft = applied.Clone();
        draft.Baidu.OcrApiKey = "ak2";

        // 旧凭据的通过状态不能解锁新凭据
        OcrTestStatusStore.MarkPassed(
            OcrTestStatusStore.BuildKey(OcrProfileCatalog.GetRequired(applied.Ocr.DefaultProfileId), applied),
            "old key ok");
        Assert.NotNull(OcrTestStatusStore.GetSaveBlockReason(applied, draft));

        OcrTestStatusStore.MarkPassed(
            OcrTestStatusStore.BuildKey(OcrProfileCatalog.GetRequired(draft.Ocr.DefaultProfileId), draft),
            "new key ok");
        Assert.Null(OcrTestStatusStore.GetSaveBlockReason(applied, draft));

        // 再改 Secret Key 后再次失效
        var draftSk = draft.Clone();
        draftSk.Baidu.OcrSecretKey = "sk2";
        Assert.NotNull(OcrTestStatusStore.GetSaveBlockReason(applied, draftSk));
        OcrTestStatusStore.MarkPassed(
            OcrTestStatusStore.BuildKey(OcrProfileCatalog.GetRequired(draftSk.Ocr.DefaultProfileId), draftSk),
            "new secret ok");
        Assert.Null(OcrTestStatusStore.GetSaveBlockReason(applied, draftSk));

        // 腾讯 OCR 与翻译共用 SecretId/SecretKey：修改任一都需要重新测试腾讯 OCR 接口
        var appliedT = Cfg(OcrProfileCatalog.TencentGeneralAccurate, tencentSid: "sid1", tencentSkey: "skey1");
        var draftSid = appliedT.Clone();
        draftSid.Tencent.SecretId = "sid2";
        var tdef = OcrProfileCatalog.GetRequired(appliedT.Ocr.DefaultProfileId);
        OcrTestStatusStore.MarkPassed(OcrTestStatusStore.BuildKey(tdef, appliedT), "old tencent ok");
        Assert.NotNull(OcrTestStatusStore.GetSaveBlockReason(appliedT, draftSid));
        OcrTestStatusStore.MarkPassed(OcrTestStatusStore.BuildKey(tdef, draftSid), "new tencent ok");
        Assert.Null(OcrTestStatusStore.GetSaveBlockReason(appliedT, draftSid));

        // 纯翻译凭据变更不影响 OCR 保存门禁
        var translateOnly = appliedT.Clone();
        translateOnly.Baidu.TranslateSecretKey = "changed-translate";
        Assert.Null(OcrTestStatusStore.GetSaveBlockReason(appliedT, translateOnly));
    }

    [Fact]
    public void SaveGate_UnknownProfile_IsBlockedWithClearReason()
    {
        var applied = Cfg(OcrProfileCatalog.BaiduGeneralBasic);
        var draft = applied.Clone();
        draft.Ocr.DefaultProfileId = "missing.profile";
        string? reason = OcrTestStatusStore.GetSaveBlockReason(applied, draft);
        Assert.NotNull(reason);
        Assert.Contains("未知", reason);
        Assert.Contains("missing.profile", reason);
    }

    [Fact]
    public void SaveGate_FallbackProfile_EnabledOrChangedRequiresTest_DisabledDoesNot()
    {
        OcrTestStatusStore.Clear();
        var applied = Cfg(OcrProfileCatalog.BaiduGeneralBasic);

        var enabled = applied.Clone();
        enabled.Ocr.EnableFallback = true;
        enabled.Ocr.FallbackProfileId = OcrProfileCatalog.TencentGeneralAccurate;
        Assert.NotNull(OcrTestStatusStore.GetSaveBlockReason(applied, enabled));

        OcrTestStatusStore.MarkPassed(
            OcrTestStatusStore.BuildKey(OcrProfileCatalog.GetRequired(enabled.Ocr.FallbackProfileId), enabled),
            "fallback ok");
        Assert.Null(OcrTestStatusStore.GetSaveBlockReason(applied, enabled));

        // 更换备用产品（默认不变）同样需要该备用产品的通过状态
        var changed = enabled.Clone();
        changed.Ocr.FallbackProfileId = OcrProfileCatalog.TencentGeneralFast;
        Assert.NotNull(OcrTestStatusStore.GetSaveBlockReason(applied, changed));
        OcrTestStatusStore.MarkPassed(
            OcrTestStatusStore.BuildKey(OcrProfileCatalog.GetRequired(changed.Ocr.FallbackProfileId), changed),
            "fast ok");
        Assert.Null(OcrTestStatusStore.GetSaveBlockReason(applied, changed));

        // 备用已启用时，修改备用服务商凭据需要重新测试；关闭备用则不需要
        var appliedActive = changed.Clone();
        var draftKey = appliedActive.Clone();
        draftKey.Tencent.SecretId = "sid-new";
        Assert.NotNull(OcrTestStatusStore.GetSaveBlockReason(appliedActive, draftKey));
        OcrTestStatusStore.MarkPassed(
            OcrTestStatusStore.BuildKey(OcrProfileCatalog.GetRequired(draftKey.Ocr.FallbackProfileId), draftKey),
            "new key ok");
        Assert.Null(OcrTestStatusStore.GetSaveBlockReason(appliedActive, draftKey));

        var disabled = draftKey.Clone();
        disabled.Ocr.EnableFallback = false;
        Assert.Null(OcrTestStatusStore.GetSaveBlockReason(appliedActive, disabled));
    }

    [Fact]
    public void ConfigService_RoundTrip_PreservesEverySelectedProduct_AndUnrelatedSaveAllowedAfterRestart()
    {
        using var temp = new TempDirectory();
        foreach (var def in OcrProfileCatalog.All)
        {
            var cfg = Cfg(def.Id);
            ConfigService.Save(cfg, temp.Path);

            var load = ConfigService.LoadMain(temp.Path);
            Assert.True(load.Ok, load.Error);
            Assert.NotNull(load.Config);
            Assert.Equal(def.Id, load.Config!.Ocr.DefaultProfileId);
            Assert.Equal(def.Provider, load.Config.OcrProvider);

            // 模拟重启：测试状态不持久化，但未改变接口/凭据时仍允许保存无关设置
            OcrTestStatusStore.Clear();
            Assert.Null(OcrTestStatusStore.GetSaveBlockReason(load.Config, load.Config.Clone()));
            var unrelated = load.Config.Clone();
            unrelated.AutoStart = !unrelated.AutoStart;
            unrelated.Hotkeys.ScreenshotOcr = "F9";
            Assert.Null(OcrTestStatusStore.GetSaveBlockReason(load.Config, unrelated));
        }
    }

    [Fact]
    public void ConfigTransfer_PlainExport_PreservesSelection_DoesNotExportTestStatusOrCredentials()
    {
        using var temp = new TempDirectory();
        var cfg = Cfg(OcrProfileCatalog.TencentGeneralAccurate, tencentSid: "sid-plain", tencentSkey: "skey-plain");
        var def = OcrProfileCatalog.GetRequired(OcrProfileCatalog.TencentGeneralAccurate);
        OcrTestStatusStore.MarkPassed(OcrTestStatusStore.BuildKey(def, cfg), "local only pass");

        string path = temp.File("export-plain.json");
        var export = ConfigTransfer.Export(path, cfg, includeCredentials: false, password: null);
        Assert.True(export.Ok, export.Message);

        string json = File.ReadAllText(path);
        Assert.DoesNotContain("sid-plain", json);
        Assert.DoesNotContain("skey-plain", json);
        Assert.DoesNotContain("local only pass", json);
        Assert.DoesNotContain("TestStatus", json);
        Assert.DoesNotContain("Passed", json);

        var import = ConfigTransfer.Import(path);
        Assert.True(import.Ok, import.Message);
        Assert.NotNull(import.Config);
        Assert.False(import.IncludesCredentials);
        Assert.Equal(OcrProfileCatalog.TencentGeneralAccurate, import.Config!.Ocr.DefaultProfileId);

        // 测试状态不随配置包跨机器继承：模拟新机器（本地无状态）
        OcrTestStatusStore.Clear();
        var freshLocal = ConfigService.CreateDefault();
        var merged = ConfigTransfer.PrepareApply(freshLocal, import.Config, includesCredentials: false, out _);
        Assert.Equal(OcrProfileCatalog.TencentGeneralAccurate, merged.Ocr.DefaultProfileId);

        // 导入后未改变接口/凭据，允许保存无关设置
        Assert.Null(OcrTestStatusStore.GetSaveBlockReason(merged, merged.Clone()));
        var unrelated = merged.Clone();
        unrelated.AutoStart = !unrelated.AutoStart;
        Assert.Null(OcrTestStatusStore.GetSaveBlockReason(merged, unrelated));

        // 新机器上换到其它接口仍需重新“测试此接口”
        var switched = merged.Clone();
        switched.Ocr.DefaultProfileId = OcrProfileCatalog.TencentGeneralFast;
        switched.OcrProvider = "Tencent";
        Assert.NotNull(OcrTestStatusStore.GetSaveBlockReason(merged, switched));
    }

    [Fact]
    public void ConfigTransfer_EncryptedExport_RestoresSelectionAndCredentials_ButNotTestStatus()
    {
        using var temp = new TempDirectory();
        var cfg = Cfg(OcrProfileCatalog.TencentGeneralFast, tencentSid: "sid-enc", tencentSkey: "skey-enc");
        var def = OcrProfileCatalog.GetRequired(OcrProfileCatalog.TencentGeneralFast);
        OcrTestStatusStore.MarkPassed(OcrTestStatusStore.BuildKey(def, cfg), "local only pass");

        string path = temp.File("export-encrypted.json");
        var export = ConfigTransfer.Export(path, cfg, includeCredentials: true, password: "pass-123");
        Assert.True(export.Ok, export.Message);

        string json = File.ReadAllText(path);
        Assert.DoesNotContain("sid-enc", json);
        Assert.DoesNotContain("skey-enc", json);
        Assert.DoesNotContain("local only pass", json);
        Assert.DoesNotContain("TestStatus", json);

        var noPwd = ConfigTransfer.Import(path);
        Assert.False(noPwd.Ok);
        Assert.Equal(ConfigTransferStatus.NeedPassword, noPwd.Status);

        var import = ConfigTransfer.Import(path, "pass-123");
        Assert.True(import.Ok, import.Message);
        Assert.NotNull(import.Config);
        Assert.True(import.IncludesCredentials);
        Assert.Equal(OcrProfileCatalog.TencentGeneralFast, import.Config!.Ocr.DefaultProfileId);
        Assert.Equal("sid-enc", import.Config.Tencent.SecretId);
        Assert.Equal("skey-enc", import.Config.Tencent.SecretKey);

        OcrTestStatusStore.Clear();
        Assert.Null(OcrTestStatusStore.Get(OcrTestStatusStore.BuildKey(def, import.Config)));
    }

    [Fact]
    public void SaveGate_SceneProfiles_RequireTest_AndInheritOrClearAllowsSave()
    {
        OcrTestStatusStore.Clear();
        var applied = Cfg(OcrProfileCatalog.BaiduGeneralBasic);

        var draft = applied.Clone();
        draft.Ocr.ScreenshotProfileId = OcrProfileCatalog.BaiduAccurate;
        Assert.NotNull(OcrTestStatusStore.GetSaveBlockReason(applied, draft));
        OcrTestStatusStore.MarkPassed(
            OcrTestStatusStore.BuildKey(OcrProfileCatalog.GetRequired(OcrProfileCatalog.BaiduAccurate), draft),
            "screenshot ok");
        Assert.Null(OcrTestStatusStore.GetSaveBlockReason(applied, draft));

        var withClipboard = draft.Clone();
        withClipboard.Ocr.ClipboardProfileId = OcrProfileCatalog.TencentGeneralAccurate;
        Assert.NotNull(OcrTestStatusStore.GetSaveBlockReason(applied, withClipboard));
        OcrTestStatusStore.MarkPassed(
            OcrTestStatusStore.BuildKey(OcrProfileCatalog.GetRequired(OcrProfileCatalog.TencentGeneralAccurate), withClipboard),
            "clipboard ok");
        Assert.Null(OcrTestStatusStore.GetSaveBlockReason(applied, withClipboard));

        // 场景留空 = 继承默认；默认接口与凭据未变时无需额外测试
        var inherited = applied.Clone();
        inherited.Ocr.ScreenshotProfileId = "";
        inherited.Ocr.ClipboardProfileId = "";
        Assert.Null(OcrTestStatusStore.GetSaveBlockReason(applied, inherited));

        // 已生效场景接口对应凭据变更后需要重新测试；场景改回继承不再使用该服务商时允许保存
        var appliedScene = applied.Clone();
        appliedScene.Ocr.ScreenshotProfileId = OcrProfileCatalog.TencentGeneralAccurate;
        var changedCreds = appliedScene.Clone();
        changedCreds.Tencent.SecretId = "sid-new";
        Assert.NotNull(OcrTestStatusStore.GetSaveBlockReason(appliedScene, changedCreds));
        OcrTestStatusStore.MarkPassed(
            OcrTestStatusStore.BuildKey(OcrProfileCatalog.GetRequired(OcrProfileCatalog.TencentGeneralAccurate), changedCreds),
            "scene new key ok");
        Assert.Null(OcrTestStatusStore.GetSaveBlockReason(appliedScene, changedCreds));

        var sceneCleared = changedCreds.Clone();
        sceneCleared.Ocr.ScreenshotProfileId = "";
        Assert.Null(OcrTestStatusStore.GetSaveBlockReason(appliedScene, sceneCleared));
    }

    [Fact]
    public void SaveGate_DefaultChangeWithSceneOverride_RequiresBothUntestedInterfaces()
    {
        OcrTestStatusStore.Clear();
        var applied = Cfg(OcrProfileCatalog.BaiduGeneralBasic);
        var draft = applied.Clone();
        draft.Ocr.DefaultProfileId = OcrProfileCatalog.BaiduAccurate;
        draft.Ocr.ScreenshotProfileId = OcrProfileCatalog.TencentGeneralAccurate;

        // 只测试默认新产品仍被未测试的截图接口阻止
        OcrTestStatusStore.MarkPassed(
            OcrTestStatusStore.BuildKey(OcrProfileCatalog.GetRequired(OcrProfileCatalog.BaiduAccurate), draft),
            "default ok");
        Assert.NotNull(OcrTestStatusStore.GetSaveBlockReason(applied, draft));

        OcrTestStatusStore.MarkPassed(
            OcrTestStatusStore.BuildKey(OcrProfileCatalog.GetRequired(OcrProfileCatalog.TencentGeneralAccurate), draft),
            "screenshot ok");
        Assert.Null(OcrTestStatusStore.GetSaveBlockReason(applied, draft));
    }
}