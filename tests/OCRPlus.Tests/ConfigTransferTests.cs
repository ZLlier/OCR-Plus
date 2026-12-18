using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OCRPlus.Providers;
using OCRPlus.Services;

namespace OCRPlus.Tests;

/// <summary>C1：JSON 配置导入导出（普通/加密）、旧 .ocrp 兼容、结构化错误状态与原子写入。</summary>
public class ConfigTransferTests : IDisposable
{
    private readonly TempDirectory _dir = new();

    public void Dispose() => _dir.Dispose();

    private static AppConfig CfgA(string tag = "A") => new()
    {
        ConfigVersion = 2,
        OcrProvider = "Baidu",
        TranslateProvider = "Tencent",
        Baidu = new BaiduKeys
        {
            OcrApiKey = "MARK_AK_" + tag,
            OcrSecretKey = "MARK_SK_" + tag,
            TranslateAppId = "MARK_APP_" + tag,
            TranslateSecretKey = "MARK_TSK_" + tag,
        },
        Tencent = new TencentKeys { SecretId = "MARK_SID_" + tag, SecretKey = "MARK_SKEY_" + tag },
        Ocr = new OcrProfileSettings
        {
            DefaultProfileId = OcrProfileCatalog.BaiduGeneralBasic,
            ScreenshotProfileId = OcrProfileCatalog.TencentGeneralBasic,
        },
        Hotkeys = new HotkeySettings
        {
            ScreenshotOcr = "F6",
            ClipboardOcr = "Ctrl+Shift+F6",
            TranslateSelection = "Ctrl+Shift+T",
        },
        AutoCopyAfterOcr = true,
        AutoStart = true,
        FirstRunDone = true,
    };

    private static AppConfig CfgB(string tag = "B") => new()
    {
        ConfigVersion = 2,
        OcrProvider = "Baidu",
        TranslateProvider = "Baidu",
        Baidu = new BaiduKeys
        {
            OcrApiKey = "LOCAL_AK_" + tag,
            OcrSecretKey = "LOCAL_SK_" + tag,
            TranslateAppId = "LOCAL_APP_" + tag,
            TranslateSecretKey = "LOCAL_TSK_" + tag,
        },
        Tencent = new TencentKeys { SecretId = "LOCAL_SID_" + tag, SecretKey = "LOCAL_SKEY_" + tag },
        Ocr = new OcrProfileSettings { DefaultProfileId = OcrProfileCatalog.BaiduGeneralBasic },
        Hotkeys = new HotkeySettings
        {
            ScreenshotOcr = "F4",
            ClipboardOcr = "Ctrl+Shift+F4",
            TranslateSelection = "Ctrl+Shift+D",
        },
        AutoCopyAfterOcr = false,
        AutoStart = false,
        FirstRunDone = true,
    };

    private static byte[] TestAesEncrypt(byte[] data, string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, 100_000, HashAlgorithmName.SHA256, 32);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[data.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(nonce, data, cipher, tag);
        using var ms = new MemoryStream();
        ms.Write(salt);
        ms.Write(nonce);
        ms.Write(tag);
        ms.Write(cipher);
        return ms.ToArray();
    }

    private static string BuildEncryptedJson(string innerJson, string password)
    {
        var blob = TestAesEncrypt(Encoding.UTF8.GetBytes(innerJson), password);
        return JsonSerializer.Serialize(new
        {
            Format = "OCRPlusSettings",
            Version = 1,
            EncryptedPayload = Convert.ToBase64String(blob),
        });
    }

    private string WriteLegacyOcrp(string innerJson, bool passwordType, string? password = null)
    {
        string path = _dir.File("legacy-" + Guid.NewGuid().ToString("N") + ".ocrp");
        using var fs = File.Create(path);
        fs.Write(Encoding.ASCII.GetBytes("OCRP"));
        if (passwordType)
        {
            fs.WriteByte(1);
            fs.Write(TestAesEncrypt(Encoding.UTF8.GetBytes(innerJson), password ?? "pw"));
        }
        else
        {
            fs.WriteByte(0);
            fs.Write(Dpapi.Protect(innerJson));
        }
        return path;
    }

    [Fact]
    public void PlainExport_IsJsonWrapper_WhiteListed_NoCredentials()
    {
        string path = _dir.File("OCRPlus-settings.json");
        var cfg = CfgA();

        var r = ConfigTransfer.Export(path, cfg, includeCredentials: false, password: null);

        Assert.True(r.Ok, $"status={r.Status} msg={r.Message}");
        Assert.False(File.Exists(path + ".tmp"));
        string text = File.ReadAllText(path);
        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        Assert.Equal("OCRPlusSettings", root.GetProperty("Format").GetString());
        Assert.Equal(1, root.GetProperty("Version").GetInt32());
        Assert.True(root.TryGetProperty("Settings", out var settings));
        Assert.False(root.TryGetProperty("EncryptedPayload", out _));

        Assert.Equal(2, settings.GetProperty("ConfigVersion").GetInt32());
        Assert.Equal(OcrProfileCatalog.BaiduGeneralBasic, settings.GetProperty("Ocr").GetProperty("DefaultProfileId").GetString());
        Assert.Equal("F6", settings.GetProperty("Hotkeys").GetProperty("ScreenshotOcr").GetString());
        Assert.True(settings.GetProperty("AutoStart").GetBoolean());
        Assert.False(settings.TryGetProperty("FirstRunDone", out _));
        Assert.False(settings.TryGetProperty("Baidu", out _));
        Assert.False(settings.TryGetProperty("Tencent", out _));

        // 普通 JSON 不得包含任何凭据字段名或值
        foreach (var marker in new[]
                 {
                     "MARK_AK_A", "MARK_SK_A", "MARK_APP_A", "MARK_TSK_A", "MARK_SID_A", "MARK_SKEY_A",
                 })
        {
            Assert.DoesNotContain(marker, text);
            Assert.DoesNotContain(marker, settings.GetRawText());
        }
        foreach (var field in new[]
                 {
                     "OcrApiKey", "OcrSecretKey", "TranslateAppId", "TranslateSecretKey",
                     "SecretId", "SecretKey", "FirstRunDone",
                 })
        {
            Assert.DoesNotContain(field, settings.GetRawText());
        }
    }

    [Fact]
    public void EncryptedExport_IsJsonWrapper_NoPlaintext_AndRoundtrips()
    {
        string path = _dir.File("encrypted.json");
        var cfg = CfgA();
        const string pwd = "P@ssw0rd!";

        var export = ConfigTransfer.Export(path, cfg, includeCredentials: true, password: pwd);
        Assert.True(export.Ok, export.Message);
        string text = File.ReadAllText(path);
        using (var doc = JsonDocument.Parse(text))
        {
            Assert.Equal("OCRPlusSettings", doc.RootElement.GetProperty("Format").GetString());
            Assert.Equal(1, doc.RootElement.GetProperty("Version").GetInt32());
            Assert.True(doc.RootElement.TryGetProperty("EncryptedPayload", out var payload));
            Assert.False(doc.RootElement.TryGetProperty("Settings", out _));
            Assert.False(string.IsNullOrWhiteSpace(payload.GetString()));
        }
        Assert.DoesNotContain("MARK_AK_A", text);
        Assert.DoesNotContain("MARK_SID_A", text);

        var noPwd = ConfigTransfer.Import(path, null);
        Assert.Equal(ConfigTransferStatus.NeedPassword, noPwd.Status);
        Assert.Null(noPwd.Config);

        var wrong = ConfigTransfer.Import(path, "wrong-password");
        Assert.Equal(ConfigTransferStatus.WrongPassword, wrong.Status);

        var ok = ConfigTransfer.Import(path, pwd);
        Assert.True(ok.Ok, ok.Message);
        Assert.True(ok.IncludesCredentials);
        Assert.Equal("MARK_AK_A", ok.Config!.Baidu.OcrApiKey);
        Assert.Equal("MARK_TSK_A", ok.Config.Baidu.TranslateSecretKey);
        Assert.Equal("MARK_SID_A", ok.Config.Tencent.SecretId);
        Assert.Equal("F6", ok.Config.Hotkeys.ScreenshotOcr);
        Assert.Equal(OcrProfileCatalog.TencentGeneralBasic, ok.Config.Ocr.ScreenshotProfileId);
        Assert.False(ok.Config.FirstRunDone); // 首次运行标记不随导出文件往返
    }

    [Fact]
    public void PlainImport_PreservesTargetCredentials_AndAppliesSettings()
    {
        string path = _dir.File("plain.json");
        Assert.True(ConfigTransfer.Export(path, CfgA(), false, null).Ok);

        var imported = ConfigTransfer.Import(path, null);
        Assert.True(imported.Ok, imported.Message);
        Assert.False(imported.IncludesCredentials);
        Assert.Equal("", imported.Config!.Baidu.OcrApiKey); // 导出文件本来就不含凭据

        var local = CfgB();
        var merged = ConfigTransfer.PrepareApply(local, imported.Config, imported.IncludesCredentials, out var notices);
        Assert.Empty(notices);

        // 设置来自 A，凭据保留本机 B
        Assert.Equal("Tencent", merged.TranslateProvider);
        Assert.Equal("F6", merged.Hotkeys.ScreenshotOcr);
        Assert.Equal("LOCAL_AK_B", merged.Baidu.OcrApiKey);
        Assert.Equal("LOCAL_SID_B", merged.Tencent.SecretId);
        Assert.Equal("", imported.Config.Baidu.OcrApiKey);
    }

    [Fact]
    public void PlainImport_OnExistingMachine_KeepsAllLocalCredentials()
    {
        string path = _dir.File("plain2.json");
        Assert.True(ConfigTransfer.Export(path, CfgA(), false, null).Ok);
        var imported = ConfigTransfer.Import(path, null).Config!;
        var local = CfgB();
        var merged = ConfigTransfer.PrepareApply(local, imported, false, out _);

        Assert.Equal("LOCAL_AK_B", merged.Baidu.OcrApiKey);
        Assert.Equal("LOCAL_SK_B", merged.Baidu.OcrSecretKey);
        Assert.Equal("LOCAL_APP_B", merged.Baidu.TranslateAppId);
        Assert.Equal("LOCAL_TSK_B", merged.Baidu.TranslateSecretKey);
        Assert.Equal("LOCAL_SID_B", merged.Tencent.SecretId);
        Assert.Equal("LOCAL_SKEY_B", merged.Tencent.SecretKey);

        // 设置来自导入文件
        Assert.Equal("Tencent", merged.TranslateProvider);
        Assert.Equal("F6", merged.Hotkeys.ScreenshotOcr);
        Assert.Equal("Ctrl+Shift+F6", merged.Hotkeys.ClipboardOcr);
        Assert.Equal("Ctrl+Shift+T", merged.Hotkeys.TranslateSelection);
        Assert.True(merged.AutoStart);
        Assert.True(merged.AutoCopyAfterOcr);
        Assert.Equal(OcrProfileCatalog.TencentGeneralBasic, merged.Ocr.ScreenshotProfileId);
        Assert.True(merged.FirstRunDone);

        Assert.Empty(ConfigTransfer.GetMissingCredentials(merged));
    }

    [Fact]
    public void PlainImport_OnNewMachine_DetectsMissingCredentials()
    {
        string path = _dir.File("plain3.json");
        Assert.True(ConfigTransfer.Export(path, CfgA(), false, null).Ok);
        var imported = ConfigTransfer.Import(path, null).Config!;
        var local = ConfigService.CreateDefault(); // 新机器：无凭据

        var merged = ConfigTransfer.PrepareApply(local, imported, false, out _);
        Assert.Equal("", merged.Baidu.OcrApiKey);
        Assert.Equal("", merged.Tencent.SecretId);

        var missing = ConfigTransfer.GetMissingCredentials(merged);
        Assert.Contains(missing, m => m.Contains("百度 OCR"));
        Assert.Contains(missing, m => m.Contains("腾讯云"));
    }

    [Fact]
    public void EncryptedImport_ReplacesCredentials_PreservesLocalFirstRunFlag()
    {
        string path = _dir.File("enc.json");
        Assert.True(ConfigTransfer.Export(path, CfgA(), true, "pw-1234").Ok);
        var imported = ConfigTransfer.Import(path, "pw-1234");
        Assert.True(imported.Ok, imported.Message);
        Assert.True(imported.IncludesCredentials);

        var local = CfgB();
        local.FirstRunDone = false;
        var merged = ConfigTransfer.PrepareApply(local, imported.Config!, true, out _);

        Assert.Equal("MARK_AK_A", merged.Baidu.OcrApiKey);
        Assert.Equal("MARK_TSK_A", merged.Baidu.TranslateSecretKey);
        Assert.Equal("MARK_SID_A", merged.Tencent.SecretId);
        Assert.Equal("MARK_SKEY_A", merged.Tencent.SecretKey);
        Assert.False(merged.FirstRunDone); // 保留本机标记
        Assert.Equal("F6", merged.Hotkeys.ScreenshotOcr);
    }

    [Fact]
    public void LegacyOcrp_Type0_DPAPI_ImportsAndMigrates()
    {
        string legacyJson = JsonSerializer.Serialize(new
        {
            OcrProvider = "Tencent",
            Tencent = new { SecretId = "SID_OLD", SecretKey = "SKEY_OLD" },
            Hotkeys = new { ScreenshotOcr = "F7", ClipboardOcr = "Ctrl+Shift+F7", TranslateSelection = "Ctrl+Shift+D" },
            AutoStart = true,
            FirstRunDone = true,
        });
        string path = WriteLegacyOcrp(legacyJson, passwordType: false);

        var r = ConfigTransfer.Import(path, null);

        Assert.True(r.Ok, r.Message);
        Assert.True(r.IncludesCredentials);
        Assert.Equal(2, r.Config!.ConfigVersion);
        Assert.Equal(OcrProfileCatalog.TencentGeneralBasic, r.Config.Ocr.DefaultProfileId);
        Assert.Equal("Tencent", r.Config.OcrProvider);
        Assert.Equal("SID_OLD", r.Config.Tencent.SecretId);
        Assert.Equal("F7", r.Config.Hotkeys.ScreenshotOcr);
        Assert.True(r.Config.AutoStart);
        Assert.False(r.Config.FirstRunDone);
    }

    [Fact]
    public void LegacyOcrp_Type0_CorruptOrForeignUser_ReturnsDecryptFailedWithoutPasswordPrompt()
    {
        string path = WriteLegacyOcrp("{\"OcrProvider\":\"Baidu\"}", passwordType: false);
        var bytes = File.ReadAllBytes(path);
        bytes[^1] ^= 0xFF;
        File.WriteAllBytes(path, bytes);

        var r = ConfigTransfer.Import(path, null);
        Assert.Equal(ConfigTransferStatus.DecryptFailed, r.Status);
        Assert.NotEqual(ConfigTransferStatus.NeedPassword, r.Status);
    }

    [Fact]
    public void LegacyOcrp_Type1_Password_StructuredStatuses_AndImport()
    {
        string legacyJson = JsonSerializer.Serialize(new
        {
            ConfigVersion = 1,
            OcrProvider = "Baidu",
            Baidu = new { OcrApiKey = "AK_OCRP", OcrSecretKey = "SK_OCRP" },
        });
        string path = WriteLegacyOcrp(legacyJson, passwordType: true, password: "oldpw");

        var noPwd = ConfigTransfer.Import(path, null);
        Assert.Equal(ConfigTransferStatus.NeedPassword, noPwd.Status);

        var wrong = ConfigTransfer.Import(path, "bad");
        Assert.Equal(ConfigTransferStatus.WrongPassword, wrong.Status);

        var ok = ConfigTransfer.Import(path, "oldpw");
        Assert.True(ok.Ok, ok.Message);
        Assert.True(ok.IncludesCredentials);
        Assert.Equal(2, ok.Config!.ConfigVersion);
        Assert.Equal(OcrProfileCatalog.BaiduGeneralBasic, ok.Config.Ocr.DefaultProfileId);
        Assert.Equal("AK_OCRP", ok.Config.Baidu.OcrApiKey);
        Assert.Equal("SK_OCRP", ok.Config.Baidu.OcrSecretKey);
    }

    [Fact]
    public void LegacyOcrp_InvalidTypeOrTruncated_ReturnsInvalidFormat()
    {
        string p1 = _dir.File("t1.ocrp");
        File.WriteAllBytes(p1, Encoding.ASCII.GetBytes("OCRP"));
        Assert.Equal(ConfigTransferStatus.InvalidFormat, ConfigTransfer.Import(p1, null).Status);

        string p2 = _dir.File("t2.ocrp");
        File.WriteAllBytes(p2, new byte[] { (byte)'O', (byte)'C', (byte)'R', (byte)'P', 9, 1, 2, 3 });
        Assert.Equal(ConfigTransferStatus.InvalidFormat, ConfigTransfer.Import(p2, null).Status);

        string p3 = _dir.File("t3.ocrp");
        using (var fs = File.Create(p3))
        {
            fs.Write(Encoding.ASCII.GetBytes("OCRP"));
            fs.WriteByte(1);
            fs.Write(new byte[10]); // 加密载荷长度不足
        }
        Assert.Equal(ConfigTransferStatus.InvalidFormat, ConfigTransfer.Import(p3, "pw").Status);
    }

    [Fact]
    public void Import_InternalConfigFile_DetectedWithHint()
    {
        string path = _dir.File("config.json");
        File.WriteAllBytes(path, Dpapi.Protect(JsonSerializer.Serialize(CfgA())));

        var r = ConfigTransfer.Import(path, null);

        Assert.Equal(ConfigTransferStatus.InternalConfigFile, r.Status);
        Assert.Contains("导出配置", r.Message!);
    }

    [Fact]
    public void Import_InvalidFormats_ReturnStructuredStatuses()
    {
        string text = _dir.File("plain.txt");
        File.WriteAllText(text, "hello world");
        Assert.Equal(ConfigTransferStatus.InvalidFormat, ConfigTransfer.Import(text, null).Status);

        string badJson = _dir.File("bad.json");
        File.WriteAllText(badJson, "{\"Format\":\"Other\",\"Version\":1,\"Settings\":{}}");
        Assert.Equal(ConfigTransferStatus.InvalidFormat, ConfigTransfer.Import(badJson, null).Status);

        string v2 = _dir.File("v2.json");
        File.WriteAllText(v2, "{\"Format\":\"OCRPlusSettings\",\"Version\":2,\"Settings\":{}}");
        Assert.Equal(ConfigTransferStatus.UnsupportedFormatVersion, ConfigTransfer.Import(v2, null).Status);

        string both = _dir.File("both.json");
        File.WriteAllText(both, "{\"Format\":\"OCRPlusSettings\",\"Version\":1,\"Settings\":{},\"EncryptedPayload\":\"AAAA\"}");
        Assert.Equal(ConfigTransferStatus.InvalidFormat, ConfigTransfer.Import(both, null).Status);

        string neither = _dir.File("neither.json");
        File.WriteAllText(neither, "{\"Format\":\"OCRPlusSettings\",\"Version\":1}");
        Assert.Equal(ConfigTransferStatus.InvalidFormat, ConfigTransfer.Import(neither, null).Status);

        string truncated = _dir.File("trunc.json");
        File.WriteAllText(truncated, "{");
        Assert.Equal(ConfigTransferStatus.InvalidFormat, ConfigTransfer.Import(truncated, null).Status);

        string badB64 = _dir.File("badb64.json");
        File.WriteAllText(badB64, "{\"Format\":\"OCRPlusSettings\",\"Version\":1,\"EncryptedPayload\":\"not base64!\"}");
        Assert.Equal(ConfigTransferStatus.InvalidFormat, ConfigTransfer.Import(badB64, "pw").Status);

        string shortPayload = _dir.File("short.json");
        File.WriteAllText(shortPayload, "{\"Format\":\"OCRPlusSettings\",\"Version\":1,\"EncryptedPayload\":\"QUJD\"}");
        Assert.Equal(ConfigTransferStatus.InvalidFormat, ConfigTransfer.Import(shortPayload, "pw").Status);
    }

    [Fact]
    public void Import_PlainJsonWithCredentialFields_Rejected()
    {
        string p1 = _dir.File("leak1.json");
        File.WriteAllText(p1,
            "{\"Format\":\"OCRPlusSettings\",\"Version\":1,\"Settings\":{\"ConfigVersion\":2,\"OcrProvider\":\"Baidu\",\"TranslateProvider\":\"Baidu\",\"Ocr\":{\"DefaultProfileId\":\"baidu.general-basic\"},\"Hotkeys\":{},\"OcrApiKey\":\"LEAK\"}}");
        var r1 = ConfigTransfer.Import(p1, null);
        Assert.Equal(ConfigTransferStatus.CredentialsNotAllowed, r1.Status);
        Assert.Contains("OcrApiKey", r1.Message!);

        string p2 = _dir.File("leak2.json");
        File.WriteAllText(p2,
            "{\"Format\":\"OCRPlusSettings\",\"Version\":1,\"Settings\":{\"ConfigVersion\":2,\"OcrProvider\":\"Baidu\",\"TranslateProvider\":\"Baidu\",\"Ocr\":{\"DefaultProfileId\":\"baidu.general-basic\"},\"Hotkeys\":{},\"Baidu\":{\"OcrApiKey\":\"LEAK\"}}}");
        var r2 = ConfigTransfer.Import(p2, null);
        Assert.Equal(ConfigTransferStatus.CredentialsNotAllowed, r2.Status);
        Assert.Contains("Baidu", r2.Message!);
    }

    [Fact]
    public void Import_PlainJson_UnknownConfigVersionOrProfile_Rejected()
    {
        string p1 = _dir.File("cfgv3.json");
        File.WriteAllText(p1,
            "{\"Format\":\"OCRPlusSettings\",\"Version\":1,\"Settings\":{\"ConfigVersion\":3,\"OcrProvider\":\"Baidu\",\"TranslateProvider\":\"Baidu\",\"Ocr\":{\"DefaultProfileId\":\"baidu.general-basic\"},\"Hotkeys\":{}}}");
        var r1 = ConfigTransfer.Import(p1, null);
        Assert.Equal(ConfigTransferStatus.UnsupportedConfig, r1.Status);
        Assert.Contains("版本", r1.Message!);

        string p2 = _dir.File("badprofile.json");
        File.WriteAllText(p2,
            "{\"Format\":\"OCRPlusSettings\",\"Version\":1,\"Settings\":{\"ConfigVersion\":2,\"OcrProvider\":\"Baidu\",\"TranslateProvider\":\"Baidu\",\"Ocr\":{\"DefaultProfileId\":\"baidu.unknown\"},\"Hotkeys\":{}}}");
        var r2 = ConfigTransfer.Import(p2, null);
        Assert.Equal(ConfigTransferStatus.UnsupportedConfig, r2.Status);
        Assert.Contains("baidu.unknown", r2.Message!);
    }

    [Fact]
    public void Import_EncryptedJson_UnknownProfile_RejectedAfterPassword()
    {
        string inner = "{\"ConfigVersion\":2,\"OcrProvider\":\"Baidu\",\"TranslateProvider\":\"Baidu\",\"Ocr\":{\"DefaultProfileId\":\"baidu.unknown\"},\"Hotkeys\":{},\"Baidu\":{\"OcrApiKey\":\"x\",\"OcrSecretKey\":\"y\"}}";
        string path = _dir.File("enc-bad.json");
        File.WriteAllText(path, BuildEncryptedJson(inner, "pw"));

        Assert.Equal(ConfigTransferStatus.NeedPassword, ConfigTransfer.Import(path, null).Status);
        var r = ConfigTransfer.Import(path, "pw");
        Assert.Equal(ConfigTransferStatus.UnsupportedConfig, r.Status);
        Assert.Contains("baidu.unknown", r.Message!);
    }

    [Fact]
    public void Export_ToProtectedConfigPath_Rejected()
    {
        string protectedMain = Path.Combine(AppPaths.ConfigDir, "config.json");
        var r1 = ConfigTransfer.Export(protectedMain, CfgA(), false, null);
        Assert.Equal(ConfigTransferStatus.InvalidPath, r1.Status);

        string protectedBak = Path.Combine(AppPaths.ConfigDir, "config.json.bak");
        var r2 = ConfigTransfer.Export(protectedBak, CfgA(), false, null);
        Assert.Equal(ConfigTransferStatus.InvalidPath, r2.Status);
    }

    [Fact]
    public void Export_ExistingExportFile_WriteFailureKeepsOriginalAndCleansTemp()
    {
        string target = _dir.File("manual-export.json");
        File.WriteAllText(target, "OLD-CONTENT");

        using (var hold = new FileStream(target, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var r = ConfigTransfer.Export(target, CfgA(), false, null);
            Assert.Equal(ConfigTransferStatus.WriteFailed, r.Status);
        }

        Assert.Equal("OLD-CONTENT", File.ReadAllText(target));
        Assert.False(File.Exists(target + ".tmp"));
    }

    [Fact]
    public void Export_LegacyConfig_NormalizesToV2InOutput()
    {
        var legacy = new AppConfig
        {
            ConfigVersion = 1,
            OcrProvider = "Tencent",
            Tencent = new TencentKeys { SecretId = "SID_L", SecretKey = "SKEY_L" },
        };
        string path = _dir.File("legacy-export.json");
        var r = ConfigTransfer.Export(path, legacy, false, null);
        Assert.True(r.Ok, r.Message);
        string text = File.ReadAllText(path);
        Assert.Contains("\"ConfigVersion\": 2", text);
        Assert.Contains("tencent.general-basic", text);
        Assert.DoesNotContain("SID_L", text);
    }

    [Fact]
    public void PrepareApply_DisablesCrossProviderFallback_WithNotice()
    {
        var local = ConfigService.CreateDefault();
        var imported = CfgA();
        imported.Ocr.DefaultProfileId = OcrProfileCatalog.BaiduGeneralBasic;
        imported.Ocr.FallbackProfileId = OcrProfileCatalog.TencentGeneralBasic;
        imported.Ocr.EnableFallback = true;

        var merged = ConfigTransfer.PrepareApply(local, imported, false, out var notices);
        Assert.False(merged.Ocr.EnableFallback);
        Assert.Contains(notices, n => n.Contains("跨服务商"));

        // 同服务商备用（且场景未覆盖为其它服务商）保持导入设置
        imported.Ocr.ScreenshotProfileId = "";
        imported.Ocr.ClipboardProfileId = "";
        imported.Ocr.FallbackProfileId = OcrProfileCatalog.BaiduGeneralBasic;
        var same = ConfigTransfer.PrepareApply(local, imported, false, out var notices2);
        Assert.True(same.Ocr.EnableFallback);
        Assert.Empty(notices2);
    }

    [Fact]
    public void BuildImportSummary_IncludesProvidersHotkeysAutostartFallbackAndCredentialHandling()
    {
        var local = CfgB();
        var target = ConfigTransfer.PrepareApply(local, CfgA(), false, out var notices);
        string summary = ConfigTransfer.BuildImportSummary(local, target, false, notices);

        Assert.Contains("OCR", summary);
        Assert.Contains("翻译服务商", summary);
        Assert.Contains("热键", summary);
        Assert.Contains("开机自启动", summary);
        Assert.Contains("备用接口", summary);
        Assert.Contains("保留本机现有 API 凭据", summary);

        string summary2 = ConfigTransfer.BuildImportSummary(local, target, true, notices);
        Assert.Contains("替换为导入文件中的 API 凭据", summary2);
    }

    [Fact]
    public void Import_Apply_Save_Reload_Roundtrip_NoBackupCreated()
    {
        var local = CfgB();
        ConfigService.Save(local, _dir.Path);
        string exportPath = _dir.File("export.json");
        Assert.True(ConfigTransfer.Export(exportPath, CfgA(), false, null).Ok);

        var imported = ConfigTransfer.Import(exportPath, null);
        Assert.True(imported.Ok, imported.Message);
        var merged = ConfigTransfer.PrepareApply(local, imported.Config!, false, out _);
        ConfigService.Save(merged, _dir.Path);

        var reloaded = ConfigService.LoadMain(_dir.Path);
        Assert.True(reloaded.Ok, reloaded.Error);
        Assert.Equal("Tencent", reloaded.Config!.TranslateProvider);
        Assert.Equal("F6", reloaded.Config.Hotkeys.ScreenshotOcr);
        Assert.Equal("LOCAL_AK_B", reloaded.Config.Baidu.OcrApiKey);
        Assert.Equal("LOCAL_SID_B", reloaded.Config.Tencent.SecretId);

        var names = Directory.GetFiles(_dir.Path).Select(Path.GetFileName).OrderBy(x => x).ToArray();
        Assert.Equal(new[] { "config.json", "export.json" }, names);
    }
}