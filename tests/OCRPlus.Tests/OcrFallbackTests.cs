using System.IO;
using OCRPlus.Providers;
using OCRPlus.Services;

namespace OCRPlus.Tests;

/// <summary>R3：场景/备用解析、允许清单、OcrService 单次切换、取消/失败不循环与调用统计日志。</summary>
public class OcrFallbackTests : IDisposable
{
    private readonly TempDirectory _dir = new();
    private readonly bool _oldDiagEnabled;
    private readonly string _oldDiagPath;

    public OcrFallbackTests()
    {
        _oldDiagEnabled = DiagLog.Enabled;
        _oldDiagPath = DiagLog.LogFilePath;
    }

    public void Dispose()
    {
        DiagLog.Enabled = _oldDiagEnabled;
        DiagLog.LogFilePath = _oldDiagPath;
        _dir.Dispose();
    }

    private static FakeOcrProvider Provider(string profileId, string name,
        Func<byte[], CancellationToken, Task<string>> handler)
        => new() { ProfileId = profileId, Name = name, Handler = handler };

    [Fact]
    public void Resolver_ScenesInheritDefault_OverridesAndFallbackRules()
    {
        var cfg = new AppConfig
        {
            ConfigVersion = 2,
            Ocr = new OcrProfileSettings
            {
                DefaultProfileId = OcrProfileCatalog.BaiduGeneralBasic,
            },
        };

        var def = OcrProfileResolver.Resolve(cfg, OcrScene.Default);
        Assert.Equal(OcrProfileCatalog.BaiduGeneralBasic, def.PrimaryProfileId);
        Assert.Null(def.FallbackProfileId);
        Assert.False(def.HasFallback);
        Assert.Equal(OcrProfileCatalog.BaiduGeneralBasic,
            OcrProfileResolver.Resolve(cfg, OcrScene.Screenshot).PrimaryProfileId);
        Assert.Equal(OcrProfileCatalog.BaiduGeneralBasic,
            OcrProfileResolver.Resolve(cfg, OcrScene.Clipboard).PrimaryProfileId);

        cfg.Ocr.ScreenshotProfileId = OcrProfileCatalog.TencentGeneralAccurate;
        cfg.Ocr.ClipboardProfileId = OcrProfileCatalog.BaiduAccurate;
        Assert.Equal(OcrProfileCatalog.TencentGeneralAccurate,
            OcrProfileResolver.Resolve(cfg, OcrScene.Screenshot).PrimaryProfileId);
        Assert.Equal(OcrProfileCatalog.BaiduAccurate,
            OcrProfileResolver.Resolve(cfg, OcrScene.Clipboard).PrimaryProfileId);
        Assert.Equal(OcrProfileCatalog.BaiduGeneralBasic,
            OcrProfileResolver.Resolve(cfg, OcrScene.Default).PrimaryProfileId);

        // 备用关闭时即使填写了备用 ID 也不生效
        cfg.Ocr.FallbackProfileId = OcrProfileCatalog.TencentGeneralFast;
        cfg.Ocr.EnableFallback = false;
        Assert.Null(OcrProfileResolver.Resolve(cfg, OcrScene.Default).FallbackProfileId);

        // 备用开启：默认场景切换到不同备用；场景主接口与备用相同时跳过备用
        cfg.Ocr.EnableFallback = true;
        var defWithFb = OcrProfileResolver.Resolve(cfg, OcrScene.Default);
        Assert.Equal(OcrProfileCatalog.TencentGeneralFast, defWithFb.FallbackProfileId);
        Assert.True(defWithFb.HasFallback);
        Assert.True(OcrProfileResolver.Resolve(cfg, OcrScene.Screenshot).HasFallback);

        cfg.Ocr.ClipboardProfileId = OcrProfileCatalog.TencentGeneralFast;
        Assert.Null(OcrProfileResolver.Resolve(cfg, OcrScene.Clipboard).FallbackProfileId);
        Assert.False(OcrProfileResolver.Resolve(cfg, OcrScene.Clipboard).HasFallback);

        var effective = OcrProfileResolver.ResolveEffectivePrimaryIds(cfg);
        Assert.Equal(new[]
        {
            OcrProfileCatalog.BaiduGeneralBasic,
            OcrProfileCatalog.TencentGeneralAccurate,
            OcrProfileCatalog.TencentGeneralFast,
        }, effective.ToArray());
    }

    [Fact]
    public void CrossProviderFallback_ConsidersAllScenePrimaryProfiles()
    {
        var cfg = new AppConfig
        {
            ConfigVersion = 2,
            Ocr = new OcrProfileSettings
            {
                DefaultProfileId = OcrProfileCatalog.BaiduGeneralBasic,
                EnableFallback = true,
                FallbackProfileId = OcrProfileCatalog.BaiduGeneral,
            },
        };
        Assert.False(OcrProfileResolver.IsCrossProviderFallback(cfg));

        // 截图场景使用腾讯接口后，百度备用即构成跨服务商
        cfg.Ocr.ScreenshotProfileId = OcrProfileCatalog.TencentGeneralBasic;
        Assert.True(OcrProfileResolver.IsCrossProviderFallback(cfg));

        cfg.Ocr.ScreenshotProfileId = "";
        cfg.Ocr.FallbackProfileId = OcrProfileCatalog.TencentGeneralFast;
        Assert.True(OcrProfileResolver.IsCrossProviderFallback(cfg));

        cfg.Ocr.EnableFallback = false;
        Assert.False(OcrProfileResolver.IsCrossProviderFallback(cfg));
    }

    [Theory]
    [InlineData("Baidu", "17", true)]
    [InlineData("Baidu", "19", true)]
    [InlineData("Baidu", "216604", true)]
    [InlineData("Baidu", "18", false)]
    [InlineData("Baidu", "6", false)]
    [InlineData("Baidu", "4", false)]
    [InlineData("Baidu", "110", false)]
    [InlineData("Baidu", "missing_config", false)]
    [InlineData("Tencent", "FailedOperation.ResourcePackExhausted", true)]
    [InlineData("Tencent", "FailedOperation.CountLimitError", true)]
    [InlineData("Tencent", "LimitExceeded", true)]
    [InlineData("Tencent", "ResourceUnavailable.ResourcePackageRunOut", true)]
    [InlineData("Tencent", "RequestLimitExceeded", false)]
    [InlineData("Tencent", "FailedOperation.UnOpenError", false)]
    [InlineData("Tencent", "ResourceUnavailable.InArrears", false)]
    [InlineData("Tencent", "ResourceInsufficient", false)]
    [InlineData("Tencent", "AuthFailure.UnauthorizedOperation", false)]
    [InlineData("Unknown", "17", false)]
    public void FallbackPolicy_AllowList_IsConservative(string provider, string code, bool expected)
    {
        Assert.Equal(expected, OcrFallbackPolicy.IsSwitchableProvider(provider, code));
    }

    [Fact]
    public async Task AllowedError_SwitchesOnceAndReturnsActualFallbackMetadata()
    {
        using var service = new OcrService();
        int primaryCalls = 0, fallbackCalls = 0;
        OcrFallbackInfo? notified = null;
        var primary = Provider(OcrProfileCatalog.BaiduGeneralBasic, "百度主接口", (_, _) =>
        {
            Interlocked.Increment(ref primaryCalls);
            throw new ProviderException("17", "daily limit");
        });
        var fallback = Provider(OcrProfileCatalog.TencentGeneralFast, "腾讯备用", (_, _) =>
        {
            Interlocked.Increment(ref fallbackCalls);
            return Task.FromResult("备用识别成功");
        });
        var request = service.Start(new byte[] { 1, 2 }, new OcrInvocation
        {
            Scene = OcrScene.Screenshot,
            PrimaryProfileId = OcrProfileCatalog.BaiduGeneralBasic,
            Primary = primary,
            FallbackProfileId = OcrProfileCatalog.TencentGeneralFast,
            Fallback = fallback,
            OnFallback = info => notified = info,
        });

        var result = await request.Task;

        Assert.Equal(OcrOutcome.Success, result.Outcome);
        Assert.Equal("备用识别成功", result.Text);
        Assert.Equal(1, primaryCalls);
        Assert.Equal(1, fallbackCalls);
        Assert.Equal(2, result.Attempts);
        Assert.True(result.UsedFallback);
        Assert.Equal(OcrProfileCatalog.TencentGeneralFast, result.ProfileId);
        Assert.Equal("腾讯备用", result.ProviderName);
        Assert.Contains("腾讯云", result.ProviderDisplayName);
        Assert.Contains("GeneralFastOCR", result.ProviderDisplayName);
        Assert.Equal(OcrProfileCatalog.BaiduGeneralBasic, result.PrimaryProfileId);
        Assert.Equal("17", result.PrimaryErrorCode);
        Assert.Contains("17", result.FallbackNotice);
        Assert.Contains("百度智能云", result.FallbackNotice);
        Assert.Contains("腾讯云", result.FallbackNotice);
        Assert.NotNull(notified);
        Assert.Equal("17", notified!.ErrorCode);
        Assert.Equal(result.ProfileId, notified.ToProfileId);
        Assert.Equal(OcrScene.Screenshot, result.Scene);
    }

    [Fact]
    public async Task FallbackFailure_EndsImmediately_AfterSingleFallbackCall()
    {
        using var service = new OcrService();
        int primaryCalls = 0, fallbackCalls = 0;
        var primary = Provider(OcrProfileCatalog.TencentGeneralBasic, "腾讯主接口", (_, _) =>
        {
            Interlocked.Increment(ref primaryCalls);
            throw new ProviderException("FailedOperation.ResourcePackExhausted", "主接口资源包耗尽");
        });
        var fallback = Provider(OcrProfileCatalog.BaiduGeneralBasic, "百度备用", (_, _) =>
        {
            Interlocked.Increment(ref fallbackCalls);
            throw new ProviderException("RequestLimitExceeded", "备用也失败");
        });
        var result = await service.Start(new byte[] { 1 }, new OcrInvocation
        {
            Scene = OcrScene.Default,
            PrimaryProfileId = OcrProfileCatalog.TencentGeneralBasic,
            Primary = primary,
            FallbackProfileId = OcrProfileCatalog.BaiduGeneralBasic,
            Fallback = fallback,
        }).Task;

        Assert.Equal(OcrOutcome.Error, result.Outcome);
        Assert.Equal("RequestLimitExceeded", result.ErrorCode);
        Assert.Equal("备用也失败", result.ErrorMessage);
        Assert.Equal(1, primaryCalls);
        Assert.Equal(1, fallbackCalls);
        Assert.Equal(2, result.Attempts);
        Assert.True(result.UsedFallback);
        Assert.Equal(OcrProfileCatalog.BaiduGeneralBasic, result.ProfileId);
        Assert.Contains("百度智能云", result.ProviderDisplayName);
        Assert.Contains("通用文字识别（标准版）", result.ProviderDisplayName);
        Assert.NotNull(result.FallbackNotice);
    }

    [Theory]
    [InlineData(OcrProfileCatalog.BaiduGeneralBasic, "6")]
    [InlineData(OcrProfileCatalog.BaiduGeneralBasic, "18")]
    [InlineData(OcrProfileCatalog.BaiduGeneralBasic, "110")]
    [InlineData(OcrProfileCatalog.BaiduGeneralBasic, "invalid_response")]
    [InlineData(OcrProfileCatalog.TencentGeneralBasic, "RequestLimitExceeded")]
    [InlineData(OcrProfileCatalog.TencentGeneralBasic, "FailedOperation.UnOpenError")]
    [InlineData(OcrProfileCatalog.TencentGeneralBasic, "ResourceUnavailable.InArrears")]
    [InlineData(OcrProfileCatalog.TencentGeneralBasic, "ResourceInsufficient")]
    [InlineData(OcrProfileCatalog.TencentGeneralBasic, "invalid_response")]
    public async Task NonAllowListedError_DoesNotFallback(string primaryId, string code)
    {
        using var service = new OcrService();
        int fallbackCalls = 0;
        var primary = Provider(primaryId, "primary", (_, _) => throw new ProviderException(code, "err"));
        var fallback = Provider(primaryId.StartsWith("baidu") ? OcrProfileCatalog.TencentGeneralFast : OcrProfileCatalog.BaiduGeneral,
            "fallback", (_, _) =>
            {
                Interlocked.Increment(ref fallbackCalls);
                return Task.FromResult("should-not-run");
            });
        var result = await service.Start(new byte[] { 1 }, new OcrInvocation
        {
            PrimaryProfileId = primaryId,
            Primary = primary,
            FallbackProfileId = fallback.ProfileId,
            Fallback = fallback,
        }).Task;

        Assert.Equal(OcrOutcome.Error, result.Outcome);
        Assert.Equal(code, result.ErrorCode);
        Assert.Equal(0, fallbackCalls);
        Assert.False(result.UsedFallback);
        Assert.Equal(1, result.Attempts);
        Assert.Equal(primaryId, result.ProfileId);
    }

    [Fact]
    public async Task EmptyGenericErrorAndTimeout_DoNotFallback()
    {
        using var service = new OcrService();
        int fallbackCalls = 0;
        FakeOcrProvider MakeFallback() => Provider(OcrProfileCatalog.TencentGeneralFast, "fallback", (_, _) =>
        {
            Interlocked.Increment(ref fallbackCalls);
            return Task.FromResult("fallback");
        });

        var empty = await service.Start(new byte[] { 1 }, new OcrInvocation
        {
            PrimaryProfileId = OcrProfileCatalog.BaiduGeneralBasic,
            Primary = Provider(OcrProfileCatalog.BaiduGeneralBasic, "p", (_, _) => Task.FromResult("  \n ")),
            FallbackProfileId = OcrProfileCatalog.TencentGeneralFast,
            Fallback = MakeFallback(),
        }).Task;
        Assert.Equal(OcrOutcome.Empty, empty.Outcome);
        Assert.False(empty.UsedFallback);

        var generic = await service.Start(new byte[] { 1 }, new OcrInvocation
        {
            PrimaryProfileId = OcrProfileCatalog.BaiduGeneralBasic,
            Primary = Provider(OcrProfileCatalog.BaiduGeneralBasic, "p", (_, _) => throw new InvalidOperationException("boom")),
            FallbackProfileId = OcrProfileCatalog.TencentGeneralFast,
            Fallback = MakeFallback(),
        }).Task;
        Assert.Equal(OcrOutcome.Error, generic.Outcome);
        Assert.Equal(nameof(InvalidOperationException), generic.ErrorCode);
        Assert.False(generic.UsedFallback);

        var never = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var timeout = await service.Start(new byte[] { 1 }, new OcrInvocation
        {
            PrimaryProfileId = OcrProfileCatalog.BaiduGeneralBasic,
            Primary = Provider(OcrProfileCatalog.BaiduGeneralBasic, "p", (_, _) => never.Task),
            FallbackProfileId = OcrProfileCatalog.TencentGeneralFast,
            Fallback = MakeFallback(),
        }, TimeSpan.FromMilliseconds(80)).Task;
        Assert.Equal(OcrOutcome.Timeout, timeout.Outcome);
        Assert.False(timeout.UsedFallback);
        Assert.Equal(0, fallbackCalls);
    }

    [Fact]
    public async Task SamePrimaryAndFallbackProfile_SkipsFallback()
    {
        using var service = new OcrService();
        int fallbackCalls = 0;
        var primary = Provider(OcrProfileCatalog.BaiduGeneralBasic, "primary", (_, _) => throw new ProviderException("17", "limit"));
        var fallback = Provider(OcrProfileCatalog.BaiduGeneralBasic, "fallback", (_, _) =>
        {
            Interlocked.Increment(ref fallbackCalls);
            return Task.FromResult("x");
        });
        var result = await service.Start(new byte[] { 1 }, new OcrInvocation
        {
            PrimaryProfileId = OcrProfileCatalog.BaiduGeneralBasic,
            Primary = primary,
            FallbackProfileId = OcrProfileCatalog.BaiduGeneralBasic,
            Fallback = fallback,
        }).Task;
        Assert.Equal(OcrOutcome.Error, result.Outcome);
        Assert.Equal("17", result.ErrorCode);
        Assert.Equal(0, fallbackCalls);
        Assert.False(result.UsedFallback);
    }

    [Fact]
    public async Task CancelBeforeFallback_DoesNotUploadToFallback()
    {
        using var service = new OcrService();
        int fallbackCalls = 0;
        var primary = Provider(OcrProfileCatalog.BaiduGeneralBasic, "primary", (_, _) => throw new ProviderException("17", "limit"));
        var fallback = Provider(OcrProfileCatalog.TencentGeneralFast, "fallback", (_, _) =>
        {
            Interlocked.Increment(ref fallbackCalls);
            return Task.FromResult("fallback");
        });
        var request = service.Start(new byte[] { 1 }, new OcrInvocation
        {
            PrimaryProfileId = OcrProfileCatalog.BaiduGeneralBasic,
            Primary = primary,
            FallbackProfileId = OcrProfileCatalog.TencentGeneralFast,
            Fallback = fallback,
            OnFallback = _ => service.CancelCurrent(), // 模拟切换通知期间用户取消
        });
        var result = await request.Task;
        Assert.Equal(OcrOutcome.Cancelled, result.Outcome);
        Assert.Equal(0, fallbackCalls);
        Assert.Equal(1, result.Attempts);
    }

    [Fact]
    public async Task SupersededBeforeFallback_DoesNotUploadToFallback()
    {
        using var service = new OcrService();
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int fallbackCalls = 0;
        var slowPrimary = Provider(OcrProfileCatalog.BaiduGeneralBasic, "primary", async (_, _) =>
        {
            await gate.Task; // 忽略取消令牌
            throw new ProviderException("17", "limit");
        });
        var fallback = Provider(OcrProfileCatalog.TencentGeneralFast, "fallback", (_, _) =>
        {
            Interlocked.Increment(ref fallbackCalls);
            return Task.FromResult("fallback");
        });
        var reqA = service.Start(new byte[] { 1 }, new OcrInvocation
        {
            PrimaryProfileId = OcrProfileCatalog.BaiduGeneralBasic,
            Primary = slowPrimary,
            FallbackProfileId = OcrProfileCatalog.TencentGeneralFast,
            Fallback = fallback,
        });
        var reqB = service.Start(new byte[] { 2 }, Provider(OcrProfileCatalog.BaiduGeneralBasic, "new", (_, _) => Task.FromResult("B")));
        Assert.Equal(OcrOutcome.Success, (await reqB.Task).Outcome);
        gate.TrySetResult(true);
        var resA = await reqA.Task;
        Assert.Equal(OcrOutcome.Cancelled, resA.Outcome);
        Assert.Equal(0, fallbackCalls);
    }

    [Fact]
    public async Task FallbackAttempts_AreLoggedSeparatelyWithInterfaceId_AndNoText()
    {
        DiagLog.Enabled = true;
        DiagLog.LogFilePath = _dir.File("diag.log");
        using var service = new OcrService();
        const string secretText = "OCR_SECRET_FALLBACK_TEXT_8A7B";
        var primary = Provider(OcrProfileCatalog.BaiduGeneralBasic, "百度主接口",
            (_, _) => throw new ProviderException("17", $"MESSAGE_{secretText}"));
        var fallback = Provider(OcrProfileCatalog.TencentGeneralFast, "腾讯备用",
            (_, _) => Task.FromResult(secretText));
        var result = await service.Start(new byte[] { 1 }, new OcrInvocation
        {
            PrimaryProfileId = OcrProfileCatalog.BaiduGeneralBasic,
            Primary = primary,
            FallbackProfileId = OcrProfileCatalog.TencentGeneralFast,
            Fallback = fallback,
        }).Task;
        Assert.Equal(OcrOutcome.Success, result.Outcome);

        string log = File.ReadAllText(_dir.File("diag.log"));
        var ocrLines = log.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(l => l.Contains("op=ocr ")).ToArray();
        Assert.Equal(2, ocrLines.Length);
        Assert.Contains(ocrLines, l => l.Contains("iface=baidu.general-basic") && l.Contains("errorCode=17"));
        Assert.Contains(ocrLines, l => l.Contains("iface=tencent.general-fast") && l.Contains("errorCode=ok"));
        Assert.DoesNotContain(secretText, log);
    }
}