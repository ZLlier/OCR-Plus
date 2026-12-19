using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using OCRPlus.Services;

namespace OCRPlus.Tests;

/// <summary>v1.6.2：主题配置/导入导出/切换与图标绘制。</summary>
public class ThemeAndIconTests : IDisposable
{
    private readonly TempDirectory _dir = new();

    public void Dispose()
    {
        try { ThemeManager.Apply(ThemeManager.FollowSystem); } catch { }
        _dir.Dispose();
    }

    [Fact]
    public void ThemeConfig_DefaultTransferSummaryAndOldJsonDefault()
    {
        var cfg = ConfigService.CreateDefault();
        Assert.Equal(ThemeManager.FollowSystem, cfg.Theme);
        Assert.Equal(ThemeManager.FollowSystem, cfg.Clone().Theme);
        Assert.Equal("跟随系统", ThemeManager.DisplayName(cfg.Theme));
        Assert.Equal("深色", ThemeManager.DisplayName("Dark"));
        Assert.Equal("浅色", ThemeManager.DisplayName("Light"));
        Assert.Equal(ThemeManager.Dark, ThemeManager.Normalize("dark"));

        cfg.Theme = ThemeManager.Dark;
        string path = _dir.File("theme-dark.json");
        Assert.True(ConfigTransfer.Export(path, cfg, false, null).Ok);
        var imported = ConfigTransfer.Import(path);
        Assert.True(imported.Ok, imported.Message);
        Assert.Equal(ThemeManager.Dark, imported.Config!.Theme);
        string summary = ConfigTransfer.BuildImportSummary(ConfigService.CreateDefault(), cfg, false, new List<string>());
        Assert.Contains("界面主题：深色", summary);

        // 旧导出 JSON 缺 Theme 字段 → 默认跟随系统
        string oldJson = "{\"Format\":\"OCRPlusSettings\",\"Version\":1,\"Settings\":{\"ConfigVersion\":2,\"OcrProvider\":\"Baidu\",\"TranslateProvider\":\"Baidu\",\"Ocr\":{\"DefaultProfileId\":\"baidu.general-basic\"},\"Hotkeys\":{}}}";
        string oldPath = _dir.File("old-no-theme.json");
        File.WriteAllText(oldPath, oldJson, new UTF8Encoding(false));
        var oldImported = ConfigTransfer.Import(oldPath);
        Assert.True(oldImported.Ok, oldImported.Message);
        Assert.Equal(ThemeManager.FollowSystem, oldImported.Config!.Theme);

        // PrepareApply 规范化非法主题值
        var bad = cfg.Clone();
        bad.Theme = "Rainbow";
        var prepared = ConfigTransfer.PrepareApply(ConfigService.CreateDefault(), bad, false, out _);
        Assert.Equal(ThemeManager.FollowSystem, prepared.Theme);
    }

    [Fact]
    public void ThemeManager_AppliesPaletteResources_AndIconFactoryDrawsIcon()
    {
        TestUtil.RunSta(() =>
        {
            TestUtil.EnsureApp();
            ThemeManager.Apply(ThemeManager.Dark);
            var darkBg = ((SolidColorBrush)Application.Current.Resources["AppBg"]).Color;
            Assert.Equal(Color.FromRgb(0x0F, 0x17, 0x2A), darkBg);
            var darkPrimary = ((SolidColorBrush)Application.Current.Resources["PrimaryBg"]).Color;
            Assert.Equal(Color.FromRgb(0x3B, 0x6C, 0xCB), darkPrimary);
            Assert.True(ThemeManager.IsDark);

            ThemeManager.Apply(ThemeManager.Light);
            var lightBg = ((SolidColorBrush)Application.Current.Resources["AppBg"]).Color;
            Assert.Equal(Color.FromRgb(0xF5, 0xF7, 0xFB), lightBg);
            var lightMuted = ((SolidColorBrush)Application.Current.Resources["TextMuted"]).Color;
            Assert.Equal(Color.FromRgb(0x5F, 0x6E, 0x82), lightMuted);
            Assert.False(ThemeManager.IsDark);

            foreach (var key in new[] { "PanelBg", "PanelBg2", "HeaderBg", "Border", "TextPrimary", "TextSecondary", "TextMuted", "Accent", "AccentSoft", "PrimaryBg", "PrimaryHover", "PrimaryText", "ButtonBg", "InputBg", "Success", "Danger", "Warning", "ScrollThumb", "ScrollThumbHover" })
            {
                Assert.True(Application.Current.Resources.Contains(key), "缺少主题资源：" + key);
            }
            ThemeManager.Apply(ThemeManager.FollowSystem);
        });

        using var icon = IconFactory.CreateTrayIcon();
        Assert.NotNull(icon);
        Assert.True(icon.Width > 0);
        using var bmp = IconFactory.DrawIconBitmap(66);
        Assert.Equal(66, bmp.Width);
        Assert.Equal(66, bmp.Height);
        var center = bmp.GetPixel(33, 33);
        Assert.True(center.A > 0); // 图标主体非透明
    }
}