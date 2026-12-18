using System.IO;
using System.Text;
using System.Text.Json;
using OCRPlus.Providers;
using OCRPlus.Services;

namespace OCRPlus.Tests;

/// <summary>C1 + R1：单份本地配置、原子保存、取消自动备份、显式恢复与旧配置迁移。</summary>
public class ConfigServiceTests : IDisposable
{
    private readonly TempDirectory _dir = new();

    public void Dispose() => _dir.Dispose();

    private AppConfig Cfg(string tag) => new()
    {
        ConfigVersion = 2,
        OcrProvider = "Baidu",
        TranslateProvider = "Baidu",
        Baidu = new BaiduKeys { OcrApiKey = "AK_" + tag, OcrSecretKey = "SK_" + tag },
        Ocr = new OcrProfileSettings { DefaultProfileId = OcrProfileCatalog.BaiduGeneralBasic },
        Hotkeys = new HotkeySettings
        {
            ScreenshotOcr = "F4",
            ClipboardOcr = "Ctrl+Shift+F4",
            TranslateSelection = "Ctrl+Shift+D",
        },
        AutoCopyAfterOcr = true,
        FirstRunDone = true,
    };

    private static string MainPath(string dir) => Path.Combine(dir, ConfigService.ConfigFileName);
    private static string BakPath(string dir) => Path.Combine(dir, ConfigService.BackupFileName);

    private static void WriteDpapiJson(string path, object payload) =>
        File.WriteAllBytes(path, Dpapi.Protect(JsonSerializer.Serialize(payload)));

    [Fact]
    public void SaveLoad_Roundtrip_EncryptedAndNoTempLeft()
    {
        var cfg = Cfg("roundtrip");
        ConfigService.Save(cfg, _dir.Path);

        Assert.True(File.Exists(MainPath(_dir.Path)));
        Assert.False(File.Exists(BakPath(_dir.Path)));
        Assert.False(File.Exists(Path.Combine(_dir.Path, ConfigService.TempFileName)));

        // 落盘内容经 DPAPI 加密，不含明文
        var raw = File.ReadAllBytes(MainPath(_dir.Path));
        Assert.DoesNotContain("AK_roundtrip", Encoding.UTF8.GetString(raw));

        var load = ConfigService.LoadMain(_dir.Path);
        Assert.True(load.Ok, load.Error);
        Assert.Equal(2, load.Config!.ConfigVersion);
        Assert.Equal("AK_roundtrip", load.Config.Baidu.OcrApiKey);
        Assert.Equal("SK_roundtrip", load.Config.Baidu.OcrSecretKey);
        Assert.Equal(OcrProfileCatalog.BaiduGeneralBasic, load.Config.Ocr.DefaultProfileId);
        Assert.Equal("F4", load.Config.Hotkeys.ScreenshotOcr);
        Assert.True(load.Config.AutoCopyAfterOcr);
    }

    [Fact]
    public void TenConsecutiveSaves_KeepSingleMainConfig_NoBackupOrTempLeft()
    {
        for (int i = 0; i < 10; i++)
            ConfigService.Save(Cfg("v" + i), _dir.Path);

        var files = Directory.GetFiles(_dir.Path).Select(Path.GetFileName).OrderBy(x => x).ToArray();
        Assert.Equal(new[] { "config.json" }, files);
        Assert.Equal("AK_v9", ConfigService.LoadMain(_dir.Path).Config!.Baidu.OcrApiKey);
    }

    [Fact]
    public void Save_DoesNotCreateOrTouchExistingBackup()
    {
        // 预先存在一个旧备份（兼容恢复用），保存主配置不得创建/覆盖/删除它
        var legacyBackup = new
        {
            OcrProvider = "Baidu",
            Baidu = new { OcrApiKey = "AK_OLD_BAK", OcrSecretKey = "SK_OLD_BAK" },
        };
        WriteDpapiJson(BakPath(_dir.Path), legacyBackup);
        var before = File.ReadAllBytes(BakPath(_dir.Path));

        ConfigService.Save(Cfg("v1"), _dir.Path);
        ConfigService.Save(Cfg("v2"), _dir.Path);

        Assert.True(File.Exists(BakPath(_dir.Path)));
        Assert.Equal(before, File.ReadAllBytes(BakPath(_dir.Path)));
        Assert.False(File.Exists(BakPath(_dir.Path) + ".tmp"));
        Assert.Equal("AK_v2", ConfigService.LoadMain(_dir.Path).Config!.Baidu.OcrApiKey);
    }

    [Fact]
    public void Save_ReplaceFailure_KeepsOldConfigAndCleansTemp()
    {
        ConfigService.Save(Cfg("v1"), _dir.Path);

        using (var hold = new FileStream(MainPath(_dir.Path), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.ThrowsAny<Exception>(() => ConfigService.Save(Cfg("v2"), _dir.Path));
        }

        Assert.False(File.Exists(Path.Combine(_dir.Path, ConfigService.TempFileName)));
        Assert.False(File.Exists(BakPath(_dir.Path)));
        Assert.Equal("AK_v1", ConfigService.LoadMain(_dir.Path).Config!.Baidu.OcrApiKey);
    }

    [Fact]
    public void Save_ValidationFailure_ThrowsAndKeepsOldConfig()
    {
        ConfigService.Save(Cfg("v1"), _dir.Path);
        var invalid = Cfg("bad");
        invalid.Ocr.DefaultProfileId = "baidu.unknown-profile";

        Assert.Throws<ConfigValidationException>(() => ConfigService.Save(invalid, _dir.Path));

        Assert.Equal("AK_v1", ConfigService.LoadMain(_dir.Path).Config!.Baidu.OcrApiKey);
        Assert.False(File.Exists(Path.Combine(_dir.Path, ConfigService.TempFileName)));
    }

    [Fact]
    public void LoadMain_Missing_ReturnsMissing_NoFileCreated()
    {
        var r = ConfigService.LoadMain(_dir.Path);
        Assert.Equal(ConfigLoadStatus.Missing, r.Status);
        Assert.Null(r.Config);
        Assert.Empty(Directory.GetFiles(_dir.Path));
    }

    [Fact]
    public void LoadMain_Corrupt_DoesNotSilentlyRecoverFromBackup_ExplicitRestoreWorks()
    {
        WriteDpapiJson(BakPath(_dir.Path), new
        {
            ConfigVersion = 1,
            OcrProvider = "Baidu",
            Baidu = new { OcrApiKey = "AK_BAK", OcrSecretKey = "SK_BAK" },
        });
        var bakBefore = File.ReadAllBytes(BakPath(_dir.Path));
        File.WriteAllBytes(MainPath(_dir.Path), new byte[] { 1, 2, 3 });
        var corruptMainBefore = File.ReadAllBytes(MainPath(_dir.Path));

        // 主配置损坏：不静默回退到旧备份，也不自动覆盖主配置
        var load = ConfigService.LoadMain(_dir.Path);
        Assert.Equal(ConfigLoadStatus.Corrupt, load.Status);
        Assert.Null(load.Config);
        Assert.Equal(corruptMainBefore, File.ReadAllBytes(MainPath(_dir.Path)));
        Assert.Equal(bakBefore, File.ReadAllBytes(BakPath(_dir.Path)));

        // 发现可恢复来源，供用户确认
        var candidates = ConfigService.FindRecoveryCandidates(_dir.Path);
        var cand = Assert.Single(candidates);
        Assert.Equal("旧备份文件", cand.SourceKind);
        Assert.Equal(BakPath(_dir.Path), cand.Path);
        Assert.Equal("AK_BAK", cand.Config.Baidu.OcrApiKey);

        // 用户确认后恢复（按 C1 原子保存；旧备份不删除不改写）
        ConfigService.Save(cand.Config, _dir.Path);
        var after = ConfigService.LoadMain(_dir.Path);
        Assert.True(after.Ok, after.Error);
        Assert.Equal("AK_BAK", after.Config!.Baidu.OcrApiKey);
        Assert.Equal(bakBefore, File.ReadAllBytes(BakPath(_dir.Path)));
    }

    [Fact]
    public void LoadMain_Missing_ListsBackupAndAppDataCandidates_WithoutAutoRestore()
    {
        var appData = new TempDirectory();
        try
        {
            WriteDpapiJson(BakPath(_dir.Path), new
            {
                ConfigVersion = 1,
                OcrProvider = "Baidu",
                Baidu = new { OcrApiKey = "AK_BAK", OcrSecretKey = "SK_BAK" },
            });
            WriteDpapiJson(Path.Combine(appData.Path, ConfigService.ConfigFileName), new
            {
                ConfigVersion = 1,
                OcrProvider = "Tencent",
                Tencent = new { SecretId = "SID_APP", SecretKey = "SKEY_APP" },
            });

            var load = ConfigService.LoadMain(_dir.Path);
            Assert.Equal(ConfigLoadStatus.Missing, load.Status);
            Assert.False(File.Exists(MainPath(_dir.Path))); // 不自动恢复

            var candidates = ConfigService.FindRecoveryCandidates(_dir.Path, appData.Path);
            Assert.Equal(2, candidates.Count);
            Assert.Contains(candidates, c => c.SourceKind == "旧备份文件" && c.Config.Baidu.OcrApiKey == "AK_BAK");
            Assert.Contains(candidates, c => c.SourceKind == "旧目录配置" && c.Config.Tencent.SecretId == "SID_APP");
            Assert.Equal(OcrProfileCatalog.TencentGeneralBasic, candidates.Single(c => c.SourceKind == "旧目录配置").Config.Ocr.DefaultProfileId);
        }
        finally
        {
            appData.Dispose();
        }
    }

    [Fact]
    public void FindRecoveryCandidates_SameDirectory_NoDuplicateAndIgnoresCorrupt()
    {
        var appData = new TempDirectory();
        try
        {
            // appData 配置损坏；backup 有效
            File.WriteAllBytes(Path.Combine(appData.Path, ConfigService.ConfigFileName), new byte[] { 9 });
            WriteDpapiJson(BakPath(_dir.Path), new
            {
                ConfigVersion = 1,
                OcrProvider = "Baidu",
                Baidu = new { OcrApiKey = "AK_BAK", OcrSecretKey = "SK_BAK" },
            });

            Assert.Single(ConfigService.FindRecoveryCandidates(_dir.Path, appData.Path));
            // 同目录时不把 config.json 当“旧目录配置”候选
            Assert.Single(ConfigService.FindRecoveryCandidates(_dir.Path, _dir.Path));
        }
        finally
        {
            appData.Dispose();
        }
    }

    [Theory]
    [InlineData("Baidu", "AK_L", "SK_L", OcrProfileCatalog.BaiduGeneralBasic)]
    [InlineData("Tencent", "SID_L", "SKEY_L", OcrProfileCatalog.TencentGeneralBasic)]
    public void LoadMain_LegacyConfig_MigratesToV2_AndPersistsIdempotently(string provider, string key1, string key2, string expectedProfile)
    {
        // 旧版配置：缺少 ConfigVersion / Ocr / TranslateProvider / 部分开关字段
        string json = provider == "Baidu"
            ? JsonSerializer.Serialize(new
            {
                OcrProvider = "Baidu",
                Baidu = new { OcrApiKey = key1, OcrSecretKey = key2 },
                Hotkeys = new { ScreenshotOcr = "F9", ClipboardOcr = "Ctrl+Shift+F9", TranslateSelection = "Ctrl+Shift+D" },
                AutoCopyAfterOcr = true,
                AutoStart = true,
                FirstRunDone = true,
            })
            : JsonSerializer.Serialize(new
            {
                OcrProvider = "Tencent",
                Tencent = new { SecretId = key1, SecretKey = key2 },
                TranslateProvider = "Tencent",
                Hotkeys = new { ScreenshotOcr = "F9", ClipboardOcr = "Ctrl+Shift+F9", TranslateSelection = "Ctrl+Shift+D" },
                AutoCopyAfterOcr = true,
                AutoStart = true,
                FirstRunDone = true,
            });
        File.WriteAllBytes(MainPath(_dir.Path), Dpapi.Protect(json));

        var load = ConfigService.LoadMain(_dir.Path);
        Assert.True(load.Ok, load.Error);
        Assert.True(load.Migrated);
        var cfg = load.Config!;
        Assert.Equal(2, cfg.ConfigVersion);
        Assert.Equal(expectedProfile, cfg.Ocr.DefaultProfileId);
        Assert.Equal(provider, cfg.OcrProvider);
        Assert.Equal("F9", cfg.Hotkeys.ScreenshotOcr);
        Assert.Equal("Ctrl+Shift+F9", cfg.Hotkeys.ClipboardOcr);
        Assert.True(cfg.AutoCopyAfterOcr);
        Assert.True(cfg.AutoStart);
        Assert.True(cfg.FirstRunDone);
        Assert.Equal("", cfg.Ocr.ScreenshotProfileId);
        Assert.Equal("", cfg.Ocr.ClipboardProfileId);
        Assert.Equal("", cfg.Ocr.FallbackProfileId);
        Assert.False(cfg.Ocr.EnableFallback);
        if (provider == "Baidu")
        {
            Assert.Equal("AK_L", cfg.Baidu.OcrApiKey);
            Assert.Equal("SK_L", cfg.Baidu.OcrSecretKey);
        }
        else
        {
            Assert.Equal("SID_L", cfg.Tencent.SecretId);
            Assert.Equal("SKEY_L", cfg.Tencent.SecretKey);
            Assert.Equal("Tencent", cfg.TranslateProvider);
        }

        // 迁移结果已按 C1 原子保存；无备份轮换、无临时文件
        Assert.False(File.Exists(BakPath(_dir.Path)));
        Assert.False(File.Exists(Path.Combine(_dir.Path, ConfigService.TempFileName)));
        var onDisk = ConfigService.ReadFileAsResult(MainPath(_dir.Path));
        Assert.True(onDisk.Ok);
        Assert.Equal(2, onDisk.Config!.ConfigVersion);
        Assert.Equal(expectedProfile, onDisk.Config.Ocr.DefaultProfileId);

        // 重复加载迁移结果保持一致（不再迁移）
        var second = ConfigService.LoadMain(_dir.Path);
        Assert.True(second.Ok);
        Assert.False(second.Migrated);
        Assert.Equal(expectedProfile, second.Config!.Ocr.DefaultProfileId);
        Assert.Equal(cfg.OcrProvider, second.Config.OcrProvider);
    }

    [Fact]
    public void LoadMain_MigrationSaveFailure_ReturnsMigratedConfigWithWarning_OldFileKeptUntilRetry()
    {
        string legacyJson = JsonSerializer.Serialize(new
        {
            OcrProvider = "Baidu",
            Baidu = new { OcrApiKey = "AK_MIG", OcrSecretKey = "SK_MIG" },
        });
        var legacyBytes = Dpapi.Protect(legacyJson);
        File.WriteAllBytes(MainPath(_dir.Path), legacyBytes);

        using (var hold = new FileStream(MainPath(_dir.Path), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var r = ConfigService.LoadMain(_dir.Path);
            Assert.True(r.Ok, r.Error);
            Assert.True(r.Migrated);
            Assert.NotNull(r.Warning);
            Assert.Equal(2, r.Config!.ConfigVersion);
            Assert.Equal(OcrProfileCatalog.BaiduGeneralBasic, r.Config.Ocr.DefaultProfileId);
            Assert.Equal(legacyBytes, File.ReadAllBytes(MainPath(_dir.Path)));
        }

        // 释放占用后再次加载：完成迁移保存，警告消失
        var retry = ConfigService.LoadMain(_dir.Path);
        Assert.True(retry.Ok);
        Assert.True(retry.Migrated);
        Assert.Null(retry.Warning);
        var third = ConfigService.LoadMain(_dir.Path);
        Assert.True(third.Ok);
        Assert.False(third.Migrated);
        Assert.False(File.Exists(BakPath(_dir.Path)));
    }

    [Fact]
    public void LoadMain_UnknownConfigVersion_UnsupportedWithClearError()
    {
        WriteDpapiJson(MainPath(_dir.Path), new
        {
            ConfigVersion = 3,
            OcrProvider = "Baidu",
            Baidu = new { OcrApiKey = "AK_X", OcrSecretKey = "SK_X" },
        });

        var r = ConfigService.LoadMain(_dir.Path);
        Assert.Equal(ConfigLoadStatus.Unsupported, r.Status);
        Assert.Null(r.Config);
        Assert.NotNull(r.Error);
        Assert.Contains("3", r.Error);
        Assert.Contains("版本", r.Error!);
    }

    [Fact]
    public void LoadMain_UnknownProfileId_UnsupportedWithClearError()
    {
        WriteDpapiJson(MainPath(_dir.Path), new
        {
            ConfigVersion = 2,
            OcrProvider = "Baidu",
            Ocr = new { DefaultProfileId = "baidu.ultra" },
            Baidu = new { OcrApiKey = "AK_X", OcrSecretKey = "SK_X" },
        });

        var r = ConfigService.LoadMain(_dir.Path);
        Assert.Equal(ConfigLoadStatus.Unsupported, r.Status);
        Assert.Contains("baidu.ultra", r.Error!);
    }

    [Fact]
    public void LoadMain_LegacyUnknownProvider_Unsupported()
    {
        WriteDpapiJson(MainPath(_dir.Path), new { OcrProvider = "AcmeOCR" });
        var r = ConfigService.LoadMain(_dir.Path);
        Assert.Equal(ConfigLoadStatus.Unsupported, r.Status);
        Assert.Contains("AcmeOCR", r.Error!);
    }

    [Fact]
    public void CreateDefault_IsCurrentVersion_WithBaiduGeneralBasic()
    {
        var def = ConfigService.CreateDefault();
        Assert.Equal(2, def.ConfigVersion);
        Assert.Equal(OcrProfileCatalog.BaiduGeneralBasic, def.Ocr.DefaultProfileId);
        Assert.Equal("Baidu", def.OcrProvider);
        Assert.False(def.FirstRunDone);
        Assert.False(def.AutoStart);
        Assert.Equal("F4", def.Hotkeys.ScreenshotOcr);
    }

    [Fact]
    public void VerifyBytes_RejectsCorruptOrNonConfigData()
    {
        Assert.False(ConfigService.VerifyBytes(new byte[] { 1, 2, 3 }));
        Assert.False(ConfigService.VerifyBytes(Encoding.UTF8.GetBytes("not-dpapi")));
        var valid = Dpapi.Protect(JsonSerializer.Serialize(Cfg("verify")));
        Assert.True(ConfigService.VerifyBytes(valid));
    }

    [Fact]
    public void IsProtectedPath_DetectsConfigBackupTempOnly()
    {
        Assert.True(ConfigService.IsProtectedPath(Path.Combine(AppPaths.ConfigDir, "config.json")));
        Assert.True(ConfigService.IsProtectedPath(Path.Combine(AppPaths.ConfigDir, "config.json.bak")));
        Assert.True(ConfigService.IsProtectedPath(Path.Combine(AppPaths.ConfigDir, "config.json.tmp")));
        Assert.True(ConfigService.IsProtectedPath(Path.Combine(AppPaths.AppDataDir, "config.json")));
        Assert.False(ConfigService.IsProtectedPath(Path.Combine(_dir.Path, "OCRPlus-settings.json")));
    }
}