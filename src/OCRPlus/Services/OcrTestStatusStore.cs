using System.Security.Cryptography;
using System.Text;
using OCRPlus.Providers;

namespace OCRPlus.Services;

public sealed record OcrTestStatus(bool Passed, DateTime Timestamp, string Message);

/// <summary>
/// OCR 接口测试状态（R2）：仅保存在当前进程内存，不写入 config.json、不进入配置导出包或诊断日志。
/// 状态键包含接口 ID、服务商、端点定义（路径/Action/版本/地域/允许参数）与对应服务商凭据指纹；
/// 凭据或产品参数改变后旧状态自动失效。
/// </summary>
public static class OcrTestStatusStore
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, OcrTestStatus> Map = new();

    public static string BuildKey(OcrEndpointDefinition def, AppConfig cfg)
    {
        var c = ConfigMigration.Normalize(cfg.Clone()).Config ?? cfg;
        string creds = def.Provider == "Local"
            ? ""
            : def.Provider == "Tencent"
                ? (c.Tencent.SecretId ?? "") + "\u0000" + (c.Tencent.SecretKey ?? "")
                : (c.Baidu.OcrApiKey ?? "") + "\u0000" + (c.Baidu.OcrSecretKey ?? "");
        string raw = string.Join("\u0000",
            def.Id, def.Provider, def.Endpoint, def.ApiVersion, def.DefaultRegion,
            string.Join(",", def.AllowedParams), creds);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
    }

    public static void MarkPassed(string key, string message)
    {
        lock (Gate) Map[key] = new OcrTestStatus(true, DateTime.Now, message);
    }

    public static void MarkFailed(string key, string message)
    {
        lock (Gate) Map[key] = new OcrTestStatus(false, DateTime.Now, message);
    }

    public static OcrTestStatus? Get(string key)
    {
        lock (Gate) return Map.TryGetValue(key, out var s) ? s : null;
    }

    public static void Clear()
    {
        lock (Gate) Map.Clear();
    }

    /// <summary>
    /// 保存前校验（R2）：
    /// 仅当默认/已启用备用 OCR 接口或对应凭据相较已生效配置发生变化时，
    /// 要求相关接口在应用当前凭据后已有通过的接口测试状态；
    /// 未变更接口/凭据时（例如离线修改热键等无关设置、关闭备用）允许保存，升级保留原默认值。
    /// 返回 null 表示允许保存，否则返回阻止原因。
    /// </summary>
    public static string? GetSaveBlockReason(AppConfig applied, AppConfig draft)
    {
        var a = ConfigMigration.Normalize(applied.Clone()).Config;
        var d = ConfigMigration.Normalize(draft.Clone()).Config;
        if (d == null)
        {
            // 草稿包含未知接口 ID 时直接阻止并给出明确原因；其它非法配置由 ConfigService 报错
            string? rawId = draft.Ocr?.DefaultProfileId;
            if (!string.IsNullOrWhiteSpace(rawId) && !OcrProfileCatalog.TryGet(rawId, out _))
                return $"未知的 OCR 接口配置：{rawId}";
            return null;
        }
        if (a == null) return null; // 已生效配置无效的情况由启动/保存流程处理

        const string blockMessage = "已更改 OCR 接口或凭据，请先点击「测试此接口」并测试通过后再保存。";

        if (!OcrProfileCatalog.TryGet(d.Ocr.DefaultProfileId, out var defaultDef))
            return $"未知的 OCR 接口配置：{d.Ocr.DefaultProfileId}";

        // 默认接口：一直生效；ID 或对应服务商凭据变化后需重新测试通过
        if (RoleNeedsTest(a, d, defaultDef, a.Ocr.DefaultProfileId, d.Ocr.DefaultProfileId))
            return blockMessage;

        // 截图 / 剪贴板场景接口：仅在其非空（未继承默认）时单独校验
        if (!string.IsNullOrWhiteSpace(d.Ocr.ScreenshotProfileId))
        {
            var def = OcrProfileCatalog.GetRequired(d.Ocr.ScreenshotProfileId);
            if (RoleNeedsTest(a, d, def, a.Ocr.ScreenshotProfileId, d.Ocr.ScreenshotProfileId))
                return blockMessage;
        }
        if (!string.IsNullOrWhiteSpace(d.Ocr.ClipboardProfileId))
        {
            var def = OcrProfileCatalog.GetRequired(d.Ocr.ClipboardProfileId);
            if (RoleNeedsTest(a, d, def, a.Ocr.ClipboardProfileId, d.Ocr.ClipboardProfileId))
                return blockMessage;
        }

        // 备用接口：仅在启用时校验；关闭备用不阻止保存
        if (d.Ocr.EnableFallback && !string.IsNullOrWhiteSpace(d.Ocr.FallbackProfileId))
        {
            var fallbackDef = OcrProfileCatalog.GetRequired(d.Ocr.FallbackProfileId);
            bool fallbackChanged = !a.Ocr.EnableFallback ||
                !string.Equals(a.Ocr.FallbackProfileId, d.Ocr.FallbackProfileId, StringComparison.Ordinal);
            bool fallbackCredsChanged = CredentialsChangedFor(a, d, fallbackDef.Provider);
            if (fallbackDef.Provider != "Local" && (fallbackChanged || fallbackCredsChanged))
            {
                if (!StatusPassed(fallbackDef, d)) return blockMessage;
            }
        }

        return null;
    }

    private static bool RoleNeedsTest(AppConfig a, AppConfig d, OcrEndpointDefinition def,
        string? oldProfileId, string? newProfileId)
    {
        if (string.IsNullOrWhiteSpace(newProfileId)) return false;
        if (def.Provider == "Local") return false; // 离线组件无云端凭据/计费；缺少组件时允许保存并由本地错误提示
        bool idChanged = !string.Equals(oldProfileId, newProfileId, StringComparison.Ordinal);
        bool credsChanged = CredentialsChangedFor(a, d, def.Provider);
        if (!idChanged && !credsChanged) return false;
        return !StatusPassed(def, d);
    }

    private static bool CredentialsChangedFor(AppConfig a, AppConfig d, string provider) =>
        provider == "Local"
            ? false
            : provider == "Tencent"
                ? a.Tencent.SecretId != d.Tencent.SecretId || a.Tencent.SecretKey != d.Tencent.SecretKey
                : a.Baidu.OcrApiKey != d.Baidu.OcrApiKey || a.Baidu.OcrSecretKey != d.Baidu.OcrSecretKey;

    private static bool StatusPassed(OcrEndpointDefinition def, AppConfig d) =>
        Get(BuildKey(def, d)) is { Passed: true };
}