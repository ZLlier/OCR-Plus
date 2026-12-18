using System.IO;
using System.Text;
using System.Text.Json;
using OCRPlus.Services;

namespace OCRPlus.Tests;

/// <summary>S1：配置原子写入、备份轮换、备份恢复与旧配置兼容。</summary>
public class ConfigServiceTests : IDisposable
{
    private readonly TempDirectory _dir = new();

    public void Dispose() => _dir.Dispose();

    private AppConfig Cfg(string key) => new()
    {
        OcrProvider = "Baidu",
        TranslateProvider = "Baidu",
        Baidu = new BaiduKeys { OcrApiKey = "AK_" + key, OcrSecretKey = "SK_" + key },
        Hotkeys = new HotkeySettings { ScreenshotOcr = "F4", ClipboardOcr = "Ctrl+Shift+F4", TranslateSelection = "Ctrl+Shift+D" },
        AutoCopyAfterOcr = true,
        AutoStart = false,
        FirstRunDone = true,
    };

    [Fact]
    public void SaveLoad_Roundtrip_EncryptedAndNoTempLeft()
    {
        var cfg = Cfg("roundtrip");
        ConfigService.Save(cfg, _dir.Path);

        Assert.True(File.Exists(_dir.File("config.json")));
        Assert.False(File.Exists(_dir.File("config.json.tmp")));

        // 落盘内容经 DPAPI 加密，不含明文
        var raw = File.ReadAllBytes(_dir.File("config.json"));
        Assert.DoesNotContain("AK_roundtrip", Encoding.UTF8.GetString(raw));

        var loaded = ConfigService.Load(_dir.Path);
        Assert.Equal("AK_roundtrip", loaded.Baidu.OcrApiKey);
        Assert.Equal("SK_roundtrip", loaded.Baidu.OcrSecretKey);
        Assert.Equal("F4", loaded.Hotkeys.ScreenshotOcr);
        Assert.True(loaded.AutoCopyAfterOcr);
    }

    [Fact]
    public void FirstSave_DoesNotCreateBackup()
    {
        ConfigService.Save(Cfg("first"), _dir.Path);
        Assert.False(File.Exists(_dir.File("config.json.bak")));
    }

    [Fact]
    public void SecondSave_RotatesValidMainIntoBackup()
    {
        ConfigService.Save(Cfg("v1"), _dir.Path);
        ConfigService.Save(Cfg("v2"), _dir.Path);

        Assert.True(File.Exists(_dir.File("config.json.bak")));
        Assert.Equal("AK_v2", ConfigService.Load(_dir.Path).Baidu.OcrApiKey);

        // 损坏主配置后应能从备份恢复出上一份有效配置 v1
        File.WriteAllBytes(_dir.File("config.json"), new byte[] { 1, 2, 3 });
        Assert.Equal("AK_v1", ConfigService.Load(_dir.Path).Baidu.OcrApiKey);
    }

    [Fact]
    public void Save_DoesNotRotateBackupFromCorruptMain()
    {
        ConfigService.Save(Cfg("v1"), _dir.Path);
        ConfigService.Save(Cfg("v2"), _dir.Path); // backup = v1

        // 损坏主配置，再保存 v3：不能把损坏的主配置写成备份
        File.WriteAllBytes(_dir.File("config.json"), new byte[] { 9, 9, 9 });
        ConfigService.Save(Cfg("v3"), _dir.Path);

        Assert.Equal("AK_v3", ConfigService.Load(_dir.Path).Baidu.OcrApiKey);

        // 再次损坏主配置：应仍能读出 v1（备份未被损坏内容覆盖）
        File.WriteAllBytes(_dir.File("config.json"), new byte[] { 8, 8, 8 });
        Assert.Equal("AK_v1", ConfigService.Load(_dir.Path).Baidu.OcrApiKey);
    }

    [Fact]
    public void Load_CorruptMain_RecoversFromBackup_AndRestoresMain()
    {
        ConfigService.Save(Cfg("v1"), _dir.Path);
        ConfigService.Save(Cfg("v2"), _dir.Path);
        File.WriteAllBytes(_dir.File("config.json"), new byte[] { 7, 7, 7 });

        var loaded = ConfigService.Load(_dir.Path);
        Assert.Equal("AK_v1", loaded.Baidu.OcrApiKey);

        // 恢复已写回主配置：再次加载直接命中主配置
        var mainBytes = File.ReadAllBytes(_dir.File("config.json"));
        Assert.True(mainBytes.Length > 10);
        Assert.Equal("AK_v1", ConfigService.Load(_dir.Path).Baidu.OcrApiKey);
    }

    [Fact]
    public void Load_CorruptMain_BackupValid_RecoveryWriteFails_BackupStillReadableAfterRestart()
    {
        ConfigService.Save(Cfg("v1"), _dir.Path);
        ConfigService.Save(Cfg("v2"), _dir.Path); // backup = v1
        File.WriteAllBytes(_dir.File("config.json"), new byte[] { 6, 6, 6 }); // 主配置损坏

        // 独占打开主配置，模拟恢复写入失败（File.Move 覆盖失败）
        using (var hold = new FileStream(_dir.File("config.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var recovered = ConfigService.Load(_dir.Path);
            Assert.Equal("AK_v1", recovered.Baidu.OcrApiKey);
        }

        // 释放占用后模拟"重启"：仍应读出原备份（备份未被破坏），且最终恢复写回主配置
        Assert.True(File.Exists(_dir.File("config.json.bak")));
        var afterRestart = ConfigService.Load(_dir.Path);
        Assert.Equal("AK_v1", afterRestart.Baidu.OcrApiKey);

        // 主配置已恢复为有效配置
        Assert.Equal("AK_v1", ConfigService.Load(_dir.Path).Baidu.OcrApiKey);
        Assert.False(File.Exists(_dir.File("config.json.tmp")));
    }

    [Fact]
    public void Load_AllCorrupt_ReturnsDefaults()
    {
        File.WriteAllBytes(_dir.File("config.json"), new byte[] { 1 });
        File.WriteAllBytes(_dir.File("config.json.bak"), new byte[] { 2 });

        var cfg = ConfigService.Load(_dir.Path);
        Assert.Equal("Baidu", cfg.OcrProvider);
        Assert.Equal("F4", cfg.Hotkeys.ScreenshotOcr);
        Assert.Equal("", cfg.Baidu.OcrApiKey);
    }

    [Fact]
    public void Load_OldConfigMissingFields_UsesDefaults()
    {
        // 模拟旧版配置：缺少部分字段
        var oldJson = "{\"OcrProvider\":\"Tencent\"}";
        File.WriteAllBytes(_dir.File("config.json"), Dpapi.Protect(oldJson));

        var cfg = ConfigService.Load(_dir.Path);
        Assert.Equal("Tencent", cfg.OcrProvider);
        Assert.Equal("Baidu", cfg.TranslateProvider);
        Assert.Equal("Ctrl+Shift+F4", cfg.Hotkeys.ClipboardOcr);
        Assert.Equal("Ctrl+Shift+D", cfg.Hotkeys.TranslateSelection);
        Assert.False(cfg.AutoCopyAfterOcr);
        Assert.NotNull(cfg.Baidu);
        Assert.NotNull(cfg.Tencent);
    }

    [Fact]
    public void Load_AppDataFallback_RestoresMain()
    {
        var appData = new TempDirectory();
        try
        {
            ConfigService.Save(Cfg("appdata"), appData.Path);
            var cfg = ConfigService.Load(_dir.Path, appData.Path);
            Assert.Equal("AK_appdata", cfg.Baidu.OcrApiKey);
            Assert.True(File.Exists(_dir.File("config.json")));
        }
        finally
        {
            appData.Dispose();
        }
    }
}