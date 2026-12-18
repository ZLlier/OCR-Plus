using System.Drawing;
using System.Text;
using OCRPlus.Services;

namespace OCRPlus.Tests;

/// <summary>F3：固定区域记忆（仅内存）、布局/缩放变化与越界校验、负坐标、实时重新抓取、普通 OCR 策略。</summary>
public class ScreenshotRegionServiceTests
{
    private static ScreenLayoutInfo DualLayout(uint secondaryDpi = 144)
    {
        var monitors = new[]
        {
            new MonitorLayout(new Rectangle(0, 0, 1920, 1080), 96, 96, true),
            new MonitorLayout(new Rectangle(-1920, 0, 1920, 1080), secondaryDpi, secondaryDpi, false),
        };
        return new ScreenLayoutInfo(new Rectangle(-1920, 0, 3840, 1080), monitors);
    }

    private static ScreenLayoutInfo SingleLayout(double scaleDpi = 96)
    {
        var dpi = (uint)scaleDpi;
        return new ScreenLayoutInfo(new Rectangle(0, 0, 1920, 1080),
            new[] { new MonitorLayout(new Rectangle(0, 0, 1920, 1080), dpi, dpi, true) });
    }

    [Fact]
    public void Remember_NegativeCoordinateRegion_AndRecallSameLayout()
    {
        var layout = DualLayout();
        var service = new ScreenshotRegionService(() => layout, _ => new byte[] { 1 });
        var region = new Rectangle(-800, 120, 320, 200); // 副屏负坐标

        Assert.True(service.Remember(region));
        var recall = service.PrepareRecall();
        Assert.Equal(RegionRecallStatus.Ok, recall.Status);
        Assert.Equal(region, recall.Region);
    }

    [Fact]
    public void CapturePng_RereadsCurrentScreenEachTime_DoesNotCacheOldImage()
    {
        var layout = SingleLayout();
        string currentScreen = "A";
        int captureCalls = 0;
        var service = new ScreenshotRegionService(() => layout, region =>
        {
            captureCalls++;
            return Encoding.UTF8.GetBytes(currentScreen);
        });
        var region = new Rectangle(100, 100, 400, 200);
        Assert.True(service.Remember(region));
        Assert.Equal("A", Encoding.UTF8.GetString(service.CapturePng(region)));

        // 同一区域画面由 A 改为 B：重复识别必须重新抓取当前屏幕得到 B
        currentScreen = "B";
        var recall = service.PrepareRecall();
        Assert.Equal(RegionRecallStatus.Ok, recall.Status);
        Assert.Equal("B", Encoding.UTF8.GetString(service.CapturePng(recall.Region)));
        Assert.Equal(2, captureCalls);
    }

    [Fact]
    public void FirstUse_InvalidOrOutOfBoundsRegion_IsNotRemembered()
    {
        var layout = SingleLayout();
        var service = new ScreenshotRegionService(() => layout, _ => new byte[] { 1 });

        Assert.Equal(RegionRecallStatus.None, service.PrepareRecall().Status);
        Assert.False(service.Remember(new Rectangle(0, 0, 1, 10)));          // 过小
        Assert.False(service.Remember(new Rectangle(1800, 1000, 400, 400))); // 越界
        Assert.Equal(RegionRecallStatus.None, service.PrepareRecall().Status);

        Assert.True(service.Remember(new Rectangle(10, 10, 100, 100)));
        Assert.Equal(RegionRecallStatus.Ok, service.PrepareRecall().Status);
        service.Clear();
        Assert.Equal(RegionRecallStatus.None, service.PrepareRecall().Status);
    }

    [Fact]
    public void LayoutOrScaleChange_RequiresReselect()
    {
        var layout = SingleLayout(96);
        var service = new ScreenshotRegionService(() => layout, _ => new byte[] { 1 });
        Assert.True(service.Remember(new Rectangle(100, 100, 300, 200)));
        Assert.Equal(RegionRecallStatus.Ok, service.PrepareRecall().Status);

        // 相同边界但缩放变化（100% → 150%）
        layout = SingleLayout(144);
        Assert.Equal(RegionRecallStatus.LayoutChanged, service.PrepareRecall().Status);

        // 增删/重排显示器（区域仍在主屏内，但布局签名变化）
        layout = DualLayout();
        Assert.Equal(RegionRecallStatus.LayoutChanged, service.PrepareRecall().Status);
    }

    [Fact]
    public void SecondaryMonitorUnplugged_WithRegionOnSecondary_ReportsOutOfBounds()
    {
        var layout = DualLayout();
        var service = new ScreenshotRegionService(() => layout, _ => new byte[] { 1 });
        var secondaryRegion = new Rectangle(-800, 100, 300, 200);
        Assert.True(service.Remember(secondaryRegion));

        // 拔出副屏：虚拟屏缩回主屏，旧区域越界，必须重新框选
        layout = SingleLayout();
        var recall = service.PrepareRecall();
        Assert.Equal(RegionRecallStatus.OutOfBounds, recall.Status);
        Assert.NotEmpty(recall.Message);
    }

    [Fact]
    public void ScreenLayoutSignature_IsDeterministic_AndDetectsDpiAndBoundsChanges()
    {
        var m1 = new MonitorLayout(new Rectangle(0, 0, 1920, 1080), 96, 96, true);
        var m2 = new MonitorLayout(new Rectangle(-1920, 0, 1920, 1080), 144, 144, false);
        var a = new ScreenLayoutInfo(new Rectangle(-1920, 0, 3840, 1080), new[] { m1, m2 });
        var b = new ScreenLayoutInfo(new Rectangle(-1920, 0, 3840, 1080), new[] { m2, m1 });
        Assert.Equal(a.Signature, b.Signature); // 与枚举顺序无关

        var dpiChanged = new ScreenLayoutInfo(a.VirtualScreen, new[]
        {
            m1, new MonitorLayout(m2.Bounds, 192, 192, false),
        });
        Assert.NotEqual(a.Signature, dpiChanged.Signature);

        var moved = new ScreenLayoutInfo(a.VirtualScreen, new[]
        {
            m1, new MonitorLayout(new Rectangle(-1920, 200, 1920, 1080), 144, 144, false),
        });
        Assert.NotEqual(a.Signature, moved.Signature);
    }

    [Fact]
    public void CurrentLayout_FromRealSystem_HasMonitorsAndVirtualScreen()
    {
        var layout = ScreenLayoutInfo.CaptureCurrent();
        Assert.NotEmpty(layout.Monitors);
        Assert.True(layout.VirtualScreen.Width > 0 && layout.VirtualScreen.Height > 0);
        Assert.False(string.IsNullOrWhiteSpace(layout.Signature));
        Assert.All(layout.Monitors, m =>
        {
            Assert.True(m.Bounds.Width > 0 && m.Bounds.Height > 0);
            Assert.True(m.DpiX >= 96 && m.DpiY >= 96);
            Assert.True(layout.VirtualScreen.Contains(m.Bounds));
        });
    }

    [Fact]
    public void RepeatAction_UsesScreenshotScene_AndNormalOcrPolicy()
    {
        Assert.Equal(OcrScene.Screenshot, AppController.SceneFor(OcrActionKind.RepeatLastRegion));
        Assert.False(AppController.ShouldTranslateAfterOcr(OcrActionKind.RepeatLastRegion, OcrOutcome.Success));
        Assert.True(AppController.ShouldAutoCopy(OcrActionKind.RepeatLastRegion, true, OcrOutcome.Success));
        Assert.False(AppController.ShouldAutoCopy(OcrActionKind.RepeatLastRegion, false, OcrOutcome.Success));
    }
}
