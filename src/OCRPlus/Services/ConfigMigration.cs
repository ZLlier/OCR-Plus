using OCRPlus.Providers;

namespace OCRPlus.Services;

public sealed class ConfigNormalizeResult
{
    public AppConfig? Config { get; init; }
    public string? Error { get; init; }
    public bool Migrated { get; init; }
    public bool Ok => Config != null;
}

/// <summary>
/// 配置正文版本迁移与校验（R1）：
/// - 缺少 ConfigVersion 或版本 0/1 视为旧版：百度 → baidu.general-basic，腾讯 → tencent.general-basic；
/// - 当前版本 2：校验 Ocr 接口 ID 均为内置产品，未知版本/接口给出明确错误，不静默改投其它接口。
/// </summary>
public static class ConfigMigration
{
    public const int CurrentVersion = 2;

    public static ConfigNormalizeResult Normalize(AppConfig? cfg)
    {
        if (cfg == null) return Fail("配置内容为空");

        // 防御性修补反序列化可能产生的 null 子对象
        cfg.Baidu ??= new BaiduKeys();
        cfg.Tencent ??= new TencentKeys();
        cfg.Hotkeys ??= new HotkeySettings();
        cfg.Ocr ??= new OcrProfileSettings();
        cfg.OcrProvider ??= "";
        cfg.TranslateProvider ??= "";
        cfg.Ocr.DefaultProfileId ??= "";
        cfg.Ocr.ScreenshotProfileId ??= "";
        cfg.Ocr.ClipboardProfileId ??= "";
        cfg.Ocr.FallbackProfileId ??= "";
        cfg.Hotkeys.ScreenshotTranslate ??= "";
        cfg.Hotkeys.RepeatLastRegion ??= "";

        if (cfg.ConfigVersion < 0)
            return Fail($"不支持的配置版本：{cfg.ConfigVersion}");

        bool migrated = false;
        if (cfg.ConfigVersion <= 1)
        {
            // 旧版迁移：先把服务商映射到内置接口 ID，然后按当前版本校验
            string legacyProvider = string.IsNullOrWhiteSpace(cfg.OcrProvider) ? "Baidu" : cfg.OcrProvider.Trim();
            string? normalizedProvider = OcrProfileCatalog.NormalizeProvider(legacyProvider);
            if (normalizedProvider == null)
                return Fail($"不支持的 OCR 服务商：{legacyProvider}");
            string? profileId = OcrProfileCatalog.ForProvider(normalizedProvider);
            if (profileId == null)
                return Fail($"无法为 OCR 服务商映射内置接口：{legacyProvider}");

            cfg.Ocr.DefaultProfileId = profileId;
            // 场景接口与备用接口在旧版中不存在，保持默认（继承默认 / 关闭）
            cfg.Ocr.ScreenshotProfileId = "";
            cfg.Ocr.ClipboardProfileId = "";
            cfg.Ocr.FallbackProfileId = "";
            cfg.Ocr.EnableFallback = false;
            cfg.ConfigVersion = CurrentVersion;
            migrated = true;
        }
        else if (cfg.ConfigVersion > CurrentVersion)
        {
            return Fail($"不支持的配置版本：{cfg.ConfigVersion}（当前支持版本 {CurrentVersion}）");
        }

        // 当前版本校验：默认接口必填且必须是内置产品 ID
        if (string.IsNullOrWhiteSpace(cfg.Ocr.DefaultProfileId))
            return Fail("OCR 接口配置无效：缺少默认接口 DefaultProfileId");
        if (!OcrProfileCatalog.TryGetProvider(cfg.Ocr.DefaultProfileId, out string provider))
            return Fail($"OCR 接口配置无效：未知的接口 ID：{cfg.Ocr.DefaultProfileId}");

        if (!ValidateScenarioId(cfg.Ocr.ScreenshotProfileId, "截图接口 ScreenshotProfileId", out string? error))
            return Fail(error!);
        if (!ValidateScenarioId(cfg.Ocr.ClipboardProfileId, "剪贴板接口 ClipboardProfileId", out error))
            return Fail(error!);
        if (!ValidateScenarioId(cfg.Ocr.FallbackProfileId, "备用接口 FallbackProfileId", out error))
            return Fail(error!);

        if (cfg.Ocr.EnableFallback && string.IsNullOrWhiteSpace(cfg.Ocr.FallbackProfileId))
            return Fail("OCR 接口配置无效：已启用备用接口但未设置 FallbackProfileId");

        // 旧版 OcrProvider 字段保持与接口配置一致（不参与运行决策，仅兼容展示/旧版读取）
        cfg.OcrProvider = provider;

        return new ConfigNormalizeResult { Config = cfg, Migrated = migrated };
    }

    private static bool ValidateScenarioId(string? id, string label, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(id)) return true;
        if (!OcrProfileCatalog.TryGet(id, out _))
        {
            error = $"OCR 接口配置无效：{label} 引用了未知的接口 ID：{id}";
            return false;
        }
        return true;
    }

    private static ConfigNormalizeResult Fail(string error) => new() { Error = error };
}