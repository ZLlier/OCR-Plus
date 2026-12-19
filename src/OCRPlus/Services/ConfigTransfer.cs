using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using OCRPlus.Providers;

namespace OCRPlus.Services;

public enum ConfigTransferStatus
{
    Ok,
    NeedPassword,
    WrongPassword,
    DecryptFailed,
    InternalConfigFile,
    InvalidFormat,
    UnsupportedFormatVersion,
    UnsupportedConfig,
    CredentialsNotAllowed,
    InvalidPath,
    ReadFailed,
    WriteFailed,
    InvalidArgument,
}

public sealed class ConfigTransferResult
{
    public ConfigTransferStatus Status { get; init; }
    public string? Message { get; init; }
    public AppConfig? Config { get; init; }
    public bool IncludesCredentials { get; init; }
    public bool Ok => Status == ConfigTransferStatus.Ok;
}

/// <summary>
/// 配置导入/导出（C1）与配置应用准备（R1）：
/// - 普通导出：JSON 包装 Format=OCRPlusSettings / Version=1 / Settings，白名单字段，不含任何凭据；
/// - 含密钥导出：同一 JSON 包装使用 EncryptedPayload（Base64 的 PBKDF2 + AES-GCM 密文）；
/// - 旧版 .ocrp（魔数 OCRP + 类型字节：0=DPAPI，1=密码 AES）只支持导入；
/// - 所有结果通过结构化状态返回，不依赖提示文字判断是否需要密码；
/// - 导出先写同目录临时文件并校验，再原子替换，失败保留原文件。
/// </summary>
public static class ConfigTransfer
{
    public const string FormatName = "OCRPlusSettings";
    public const int FileFormatVersion = 1;

    private const string LegacyMagic = "OCRP";
    private const int Pbkdf2Iterations = 100_000;
    private const int SaltLen = 16;
    private const int NonceLen = 12;
    private const int TagLen = 16;
    private const int AesOverhead = SaltLen + NonceLen + TagLen; // 44

    private static readonly JsonSerializerOptions ExportJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly JsonSerializerOptions ImportJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static readonly HashSet<string> ForbiddenCredentialPropertyNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Baidu", "Tencent", "OcrApiKey", "OcrSecretKey", "TranslateAppId", "TranslateSecretKey",
        "SecretId", "SecretKey", "ApiKey", "Secret", "AppId", "AppSecret", "Token", "AccessToken", "Password",
    };

    private sealed class SettingsWrapper
    {
        public string Format { get; set; } = FormatName;
        public int Version { get; set; } = FileFormatVersion;
        public PortableSettings? Settings { get; set; }
        public string? EncryptedPayload { get; set; }
    }

    private sealed class PortableSettings
    {
        public int ConfigVersion { get; set; } = 1;
        public string OcrProvider { get; set; } = "Baidu";
        public string TranslateProvider { get; set; } = "Baidu";
        public OcrProfileSettings Ocr { get; set; } = new();
        public HotkeySettings Hotkeys { get; set; } = new();
        public bool AutoCopyAfterOcr { get; set; }
        public bool ShowProgressHint { get; set; }
        public bool EnableHistory { get; set; }
        public bool ConfirmLocalOcrTranslation { get; set; } = true;
        public string Theme { get; set; } = "System";
        public bool AutoStart { get; set; }
    }

    private sealed class PortableConfig
    {
        public int ConfigVersion { get; set; } = 1;
        public string OcrProvider { get; set; } = "Baidu";
        public string TranslateProvider { get; set; } = "Baidu";
        public BaiduKeys Baidu { get; set; } = new();
        public TencentKeys Tencent { get; set; } = new();
        public OcrProfileSettings Ocr { get; set; } = new();
        public HotkeySettings Hotkeys { get; set; } = new();
        public bool AutoCopyAfterOcr { get; set; }
        public bool ShowProgressHint { get; set; }
        public bool EnableHistory { get; set; }
        public bool ConfirmLocalOcrTranslation { get; set; } = true;
        public string Theme { get; set; } = "System";
        public bool AutoStart { get; set; }
    }

    // ---------- 导出 ----------

    public static ConfigTransferResult Export(string path, AppConfig cfg, bool includeCredentials, string? password)
    {
        var norm = ConfigMigration.Normalize(cfg.Clone());
        if (norm.Config == null)
            return Fail(ConfigTransferStatus.UnsupportedConfig, norm.Error ?? "配置无效");

        if (string.IsNullOrWhiteSpace(path))
            return Fail(ConfigTransferStatus.InvalidPath, "导出路径为空");
        if (ConfigService.IsProtectedPath(path))
            return Fail(ConfigTransferStatus.InvalidPath, "导出路径不能是程序正在使用的配置、旧备份或其临时文件，请选择其它位置。");
        if (includeCredentials && string.IsNullOrEmpty(password))
            return Fail(ConfigTransferStatus.InvalidArgument, "包含 API 密钥导出时必须设置非空密码");

        var c = norm.Config;
        string json;
        try
        {
            if (includeCredentials)
            {
                var payload = JsonSerializer.Serialize(ToPortableConfig(c), ExportJsonOptions);
                var encrypted = AesEncrypt(Encoding.UTF8.GetBytes(payload), password!);
                var wrapper = new SettingsWrapper { EncryptedPayload = Convert.ToBase64String(encrypted) };
                json = JsonSerializer.Serialize(wrapper, ExportJsonOptions);
            }
            else
            {
                var wrapper = new SettingsWrapper { Settings = ToPortableSettings(c) };
                json = JsonSerializer.Serialize(wrapper, ExportJsonOptions);
            }
        }
        catch (Exception ex)
        {
            return Fail(ConfigTransferStatus.WriteFailed, "生成导出内容失败：" + ex.Message);
        }

        var bytes = Encoding.UTF8.GetBytes(json);
        string tmpPath = path + ".tmp";
        try
        {
            File.WriteAllBytes(tmpPath, bytes);
            // 导出也遵循先校验、后替换
            if (!VerifyExportedJson(File.ReadAllBytes(tmpPath)))
                throw new IOException("导出文件校验失败");
            File.Move(tmpPath, path, overwrite: true);
            return new ConfigTransferResult { Status = ConfigTransferStatus.Ok };
        }
        catch (Exception ex)
        {
            TryDelete(tmpPath);
            return Fail(ConfigTransferStatus.WriteFailed, "导出失败：" + ex.Message);
        }
    }

    // ---------- 导入 ----------

    public static ConfigTransferResult Import(string path, string? password = null)
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception ex)
        {
            return Fail(ConfigTransferStatus.ReadFailed, "读取文件失败：" + ex.Message);
        }
        return ImportBytes(bytes, password);
    }

    public static ConfigTransferResult ImportBytes(byte[] bytes, string? password = null)
    {
        if (bytes.Length == 0)
            return Fail(ConfigTransferStatus.InvalidFormat, "文件内容为空");

        // 1) 旧版 .ocrp 兼容导入
        if (IsLegacyMagic(bytes))
            return ImportLegacyOcrp(bytes, password);

        // 2) 新版 JSON 导出文件
        string text;
        try
        {
            text = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF').TrimStart();
        }
        catch
        {
            text = "";
        }

        if (!text.StartsWith("{", StringComparison.Ordinal))
        {
            // 误选内部加密 config.json：优先明确识别，避免误报为密码错误
            if (LooksLikeInternalConfig(bytes))
            {
                return Fail(ConfigTransferStatus.InternalConfigFile,
                    "这是程序内部使用的加密配置文件，无法直接导入。请在原程序中使用「导出配置」生成导出文件后再导入。");
            }
            return Fail(ConfigTransferStatus.InvalidFormat,
                "无法识别的文件格式。若是程序目录下的 config.json，请使用原程序的「导出配置」功能。");
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(text);
        }
        catch (JsonException)
        {
            return Fail(ConfigTransferStatus.InvalidFormat, "文件不是有效的 JSON");
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return Fail(ConfigTransferStatus.InvalidFormat, "导出文件根元素必须是 JSON 对象");

            if (!root.TryGetProperty("Format", out var fmt) || fmt.ValueKind != JsonValueKind.String ||
                fmt.GetString() != FormatName)
                return Fail(ConfigTransferStatus.InvalidFormat, "缺少 OCRPlusSettings 格式标识");
            if (!root.TryGetProperty("Version", out var ver) || ver.ValueKind != JsonValueKind.Number ||
                !ver.TryGetInt32(out int version))
                return Fail(ConfigTransferStatus.InvalidFormat, "缺少导出文件版本");
            if (version != FileFormatVersion)
                return Fail(ConfigTransferStatus.UnsupportedFormatVersion, $"不支持的导出文件版本：{version}");

            bool hasSettings = root.TryGetProperty("Settings", out var settingsEl) &&
                               settingsEl.ValueKind == JsonValueKind.Object;
            bool hasEncrypted = root.TryGetProperty("EncryptedPayload", out var payloadEl) &&
                                payloadEl.ValueKind == JsonValueKind.String;
            if (hasSettings == hasEncrypted)
                return Fail(ConfigTransferStatus.InvalidFormat,
                    "导出文件必须且只能包含 Settings 或 EncryptedPayload 之一");

            if (hasSettings)
            {
                // 普通 JSON 不允许出现任何凭据字段
                string? forbidden = FindForbiddenProperty(settingsEl);
                if (forbidden != null)
                    return Fail(ConfigTransferStatus.CredentialsNotAllowed,
                        $"普通导出文件中不允许包含凭据字段：{forbidden}");

                PortableSettings? ps;
                try
                {
                    ps = settingsEl.Deserialize<PortableSettings>(ImportJsonOptions);
                }
                catch (JsonException)
                {
                    return Fail(ConfigTransferStatus.InvalidFormat, "Settings 内容无效");
                }
                if (ps == null)
                    return Fail(ConfigTransferStatus.InvalidFormat, "Settings 内容为空");

                var cfg = FromPortableSettings(ps);
                var norm = ConfigMigration.Normalize(cfg);
                if (norm.Config == null)
                    return Fail(ConfigTransferStatus.UnsupportedConfig, norm.Error ?? "配置校验失败");
                return new ConfigTransferResult
                {
                    Status = ConfigTransferStatus.Ok,
                    Config = norm.Config,
                    IncludesCredentials = false,
                };
            }

            // 加密导出文件
            string? b64 = payloadEl.GetString();
            if (string.IsNullOrWhiteSpace(b64))
                return Fail(ConfigTransferStatus.InvalidFormat, "加密数据为空");
            byte[] blob;
            try
            {
                blob = Convert.FromBase64String(b64);
            }
            catch (FormatException)
            {
                return Fail(ConfigTransferStatus.InvalidFormat, "加密数据不是有效的 Base64");
            }
            if (blob.Length <= AesOverhead)
                return Fail(ConfigTransferStatus.InvalidFormat, "加密数据不完整或已截断");
            if (string.IsNullOrEmpty(password))
                return Fail(ConfigTransferStatus.NeedPassword, "该配置文件已加密，请输入导出时设置的密码");

            byte[] jsonBytes;
            try
            {
                jsonBytes = AesDecrypt(blob, password);
            }
            catch (CryptographicException)
            {
                return Fail(ConfigTransferStatus.WrongPassword, "密码不正确或文件已损坏");
            }
            catch (ArgumentException)
            {
                return Fail(ConfigTransferStatus.InvalidFormat, "加密数据不完整或已截断");
            }

            return ParsePortableConfigJson(jsonBytes, includesCredentials: true);
        }
    }

    // ---------- 应用准备与说明 ----------

    /// <summary>
    /// 根据本地已生效配置与导入配置生成待应用配置：
    /// - 普通 JSON（无凭据）保留目标机全部凭据；
    /// - 含密钥导入替换凭据；
    /// - 保留本机 FirstRunDone；跨服务商备用策略未经本机确认保持关闭。
    /// </summary>
    public static AppConfig PrepareApply(AppConfig local, AppConfig imported, bool includesCredentials,
        out List<string> notices)
    {
        notices = new List<string>();
        var localNorm = ConfigMigration.Normalize(local.Clone());
        if (localNorm.Config == null)
            localNorm = ConfigMigration.Normalize(ConfigService.CreateDefault());
        var impNorm = ConfigMigration.Normalize(imported.Clone());
        if (impNorm.Config == null)
            throw new ConfigValidationException(impNorm.Error ?? "导入配置无效");

        var l = localNorm.Config!;
        var imp = impNorm.Config!;
        var result = l.Clone();
        result.ConfigVersion = imp.ConfigVersion;
        result.OcrProvider = imp.OcrProvider;
        result.TranslateProvider = imp.TranslateProvider;
        result.Ocr = imp.Ocr.Clone();
        result.Hotkeys = new HotkeySettings
        {
            ScreenshotOcr = imp.Hotkeys.ScreenshotOcr,
            ScreenshotTranslate = imp.Hotkeys.ScreenshotTranslate,
            RepeatLastRegion = imp.Hotkeys.RepeatLastRegion,
            ClipboardOcr = imp.Hotkeys.ClipboardOcr,
            TranslateSelection = imp.Hotkeys.TranslateSelection,
        };
        result.AutoCopyAfterOcr = imp.AutoCopyAfterOcr;
        result.ShowProgressHint = imp.ShowProgressHint;
        result.EnableHistory = imp.EnableHistory;
        result.ConfirmLocalOcrTranslation = imp.ConfirmLocalOcrTranslation;
        result.Theme = ThemeManager.Normalize(imp.Theme);
        result.AutoStart = imp.AutoStart;
        result.FirstRunDone = l.FirstRunDone;

        if (includesCredentials)
        {
            result.Baidu = new BaiduKeys
            {
                OcrApiKey = imp.Baidu.OcrApiKey,
                OcrSecretKey = imp.Baidu.OcrSecretKey,
                TranslateAppId = imp.Baidu.TranslateAppId,
                TranslateSecretKey = imp.Baidu.TranslateSecretKey,
            };
            result.Tencent = new TencentKeys
            {
                SecretId = imp.Tencent.SecretId,
                SecretKey = imp.Tencent.SecretKey,
            };
        }
        // 否则保留本地凭据（上面 result = l.Clone() 已复制）

        // 跨服务商备用接口未经本机确认保持关闭（任一场景主接口与备用服务商不同都算跨服务商）
        if (result.Ocr.EnableFallback && OcrProfileResolver.IsCrossProviderFallback(result))
        {
            result.Ocr.EnableFallback = false;
            notices.Add("导入的备用接口属于跨服务商，未经本机确认已保持关闭。");
        }

        var finalNorm = ConfigMigration.Normalize(result);
        if (finalNorm.Config == null)
            throw new ConfigValidationException(finalNorm.Error ?? "导入配置校验失败");
        return finalNorm.Config;
    }

    /// <summary>生成导入确认摘要（服务商、热键、自启动、备用接口、密钥处理方式）。</summary>
    public static string BuildImportSummary(AppConfig local, AppConfig target, bool includesCredentials,
        IReadOnlyList<string> notices)
    {
        var l = ConfigMigration.Normalize(local.Clone()).Config ?? ConfigService.CreateDefault();
        var t = ConfigMigration.Normalize(target.Clone()).Config ?? target;
        var sb = new StringBuilder();
        sb.AppendLine("将应用以下导入配置：");
        sb.AppendLine($"OCR 服务商/接口：{Change(OcrText(l), OcrText(t))}");
        sb.AppendLine($"翻译服务商：{Change(ProviderText(l.TranslateProvider), ProviderText(t.TranslateProvider))}");
        sb.AppendLine($"截图接口：{ProfileOrInherit(t.Ocr.ScreenshotProfileId)}");
        sb.AppendLine($"剪贴板接口：{ProfileOrInherit(t.Ocr.ClipboardProfileId)}");
        sb.AppendLine($"备用接口：{FallbackText(t)}");
        if (t.Ocr.EnableFallback && !string.IsNullOrWhiteSpace(t.Ocr.FallbackProfileId))
        {
            if (OcrProfileCatalog.IsLocalProfile(t.Ocr.FallbackProfileId))
                sb.AppendLine("备用接口提示：备用为本地离线 OCR，不会上传图片、不产生云端费用；本地识别错误不会触发云端回退。");
            else
                sb.AppendLine(
                    $"备用接口提示：仅对已核实的额度/配额错误码切换，会把当前图片再次发送给「{OcrProfileCatalog.FullDisplayName(t.Ocr.FallbackProfileId)}」，可能产生额外费用；免费额度用完后也可能直接计费，不保证切换。");
        }
        sb.AppendLine($"热键：截图={t.Hotkeys.ScreenshotOcr}，截图翻译={t.Hotkeys.ScreenshotTranslate}，重新识别上次区域={t.Hotkeys.RepeatLastRegion}，剪贴板={t.Hotkeys.ClipboardOcr}，划词={t.Hotkeys.TranslateSelection}");
        sb.AppendLine($"开机自启动：{OnOff(t.AutoStart)}");
        sb.AppendLine($"识别后自动复制：{OnOff(t.AutoCopyAfterOcr)}");
        sb.AppendLine($"显示识别进度提示：{OnOff(t.ShowProgressHint)}");
        sb.AppendLine($"保存 OCR 历史记录：{OnOff(t.EnableHistory)}（历史数据不进入配置包）");
        sb.AppendLine($"本地 OCR 结果翻译前确认：{OnOff(t.ConfirmLocalOcrTranslation)}");
        sb.AppendLine($"界面主题：{ThemeManager.DisplayName(t.Theme)}");
        sb.AppendLine($"密钥处理：{(includesCredentials ? "将替换为导入文件中的 API 凭据" : "保留本机现有 API 凭据")}");
        foreach (var n in notices)
            sb.AppendLine("注意：" + n);
        sb.AppendLine();
        sb.Append("确认应用以上配置？");
        return sb.ToString();
    }

    /// <summary>检查当前配置所需的 API 凭据是否缺失（返回缺失项说明）。</summary>
    public static List<string> GetMissingCredentials(AppConfig cfg)
    {
        var missing = new List<string>();
        var c = ConfigMigration.Normalize(cfg.Clone()).Config ?? cfg;

        var ocrProviders = new HashSet<string>(StringComparer.Ordinal);
        foreach (string id in OcrProfileResolver.ResolveEffectivePrimaryIds(c))
        {
            if (OcrProfileCatalog.TryGetProvider(id, out string p)) ocrProviders.Add(p);
        }
        if (c.Ocr.EnableFallback && !string.IsNullOrWhiteSpace(c.Ocr.FallbackProfileId) &&
            OcrProfileCatalog.TryGetProvider(c.Ocr.FallbackProfileId, out string fbProvider))
            ocrProviders.Add(fbProvider);
        if (ocrProviders.Count == 0)
        {
            string legacy = OcrProfileCatalog.NormalizeProvider(c.OcrProvider) ?? "Baidu";
            ocrProviders.Add(legacy);
        }

        bool baiduOcrMissing = ocrProviders.Contains("Baidu") &&
            (string.IsNullOrWhiteSpace(c.Baidu.OcrApiKey) || string.IsNullOrWhiteSpace(c.Baidu.OcrSecretKey));
        bool baiduTranslateMissing = c.TranslateProvider != "Tencent" &&
            (string.IsNullOrWhiteSpace(c.Baidu.TranslateAppId) || string.IsNullOrWhiteSpace(c.Baidu.TranslateSecretKey));
        bool tencentNeeded = ocrProviders.Contains("Tencent") || c.TranslateProvider == "Tencent";
        bool tencentMissing = tencentNeeded &&
            (string.IsNullOrWhiteSpace(c.Tencent.SecretId) || string.IsNullOrWhiteSpace(c.Tencent.SecretKey));

        if (baiduOcrMissing) missing.Add("百度 OCR 的 API Key / Secret Key");
        if (tencentMissing) missing.Add("腾讯云的 SecretId / SecretKey");
        if (baiduTranslateMissing) missing.Add("百度翻译的 APP ID / 密钥");
        return missing;
    }

    // ---------- 旧版 OCRP ----------

    private static bool IsLegacyMagic(byte[] bytes) =>
        bytes.Length >= 4 &&
        bytes[0] == (byte)'O' && bytes[1] == (byte)'C' && bytes[2] == (byte)'R' && bytes[3] == (byte)'P';

    private static ConfigTransferResult ImportLegacyOcrp(byte[] bytes, string? password)
    {
        if (bytes.Length < 5)
            return Fail(ConfigTransferStatus.InvalidFormat, "旧版配置文件已截断");
        byte type = bytes[4];
        byte[] payload = bytes[5..];

        if (type == 0)
        {
            if (payload.Length == 0)
                return Fail(ConfigTransferStatus.InvalidFormat, "旧版配置文件已截断");
            byte[] jsonBytes;
            try
            {
                jsonBytes = Encoding.UTF8.GetBytes(Dpapi.Unprotect(payload));
            }
            catch (CryptographicException)
            {
                return Fail(ConfigTransferStatus.DecryptFailed,
                    "旧版本机配置包无法在当前 Windows 用户下解密（或文件已损坏）。请使用原 Windows 用户，或改用密码导出迁移。");
            }
            catch (Exception)
            {
                return Fail(ConfigTransferStatus.InvalidFormat, "旧版配置文件内容无效");
            }
            return ParsePortableConfigJson(jsonBytes, includesCredentials: true);
        }

        if (type == 1)
        {
            if (payload.Length <= AesOverhead)
                return Fail(ConfigTransferStatus.InvalidFormat, "加密的旧版配置文件不完整或已截断");
            if (string.IsNullOrEmpty(password))
                return Fail(ConfigTransferStatus.NeedPassword, "该旧版配置文件已加密，请输入导出时设置的密码");
            byte[] jsonBytes;
            try
            {
                jsonBytes = AesDecrypt(payload, password);
            }
            catch (CryptographicException)
            {
                return Fail(ConfigTransferStatus.WrongPassword, "密码不正确或文件已损坏");
            }
            catch (ArgumentException)
            {
                return Fail(ConfigTransferStatus.InvalidFormat, "加密的旧版配置文件不完整或已截断");
            }
            return ParsePortableConfigJson(jsonBytes, includesCredentials: true);
        }

        return Fail(ConfigTransferStatus.InvalidFormat, $"不支持的旧版配置类型：{type}");
    }

    // ---------- 内部解析/转换 ----------

    private static ConfigTransferResult ParsePortableConfigJson(byte[] jsonBytes, bool includesCredentials)
    {
        PortableConfig? pc;
        try
        {
            pc = JsonSerializer.Deserialize<PortableConfig>(Encoding.UTF8.GetString(jsonBytes), ImportJsonOptions);
        }
        catch (Exception)
        {
            return Fail(ConfigTransferStatus.InvalidFormat, "配置内容不是有效的 JSON");
        }
        if (pc == null)
            return Fail(ConfigTransferStatus.InvalidFormat, "配置内容无效");

        var cfg = FromPortableConfig(pc);
        var norm = ConfigMigration.Normalize(cfg);
        if (norm.Config == null)
            return Fail(ConfigTransferStatus.UnsupportedConfig, norm.Error ?? "配置校验失败");
        return new ConfigTransferResult
        {
            Status = ConfigTransferStatus.Ok,
            Config = norm.Config,
            IncludesCredentials = includesCredentials,
        };
    }

    private static PortableSettings ToPortableSettings(AppConfig c) => new()
    {
        ConfigVersion = c.ConfigVersion,
        OcrProvider = c.OcrProvider,
        TranslateProvider = c.TranslateProvider,
        Ocr = c.Ocr.Clone(),
        Hotkeys = new HotkeySettings
        {
            ScreenshotOcr = c.Hotkeys.ScreenshotOcr,
            ScreenshotTranslate = c.Hotkeys.ScreenshotTranslate,
            RepeatLastRegion = c.Hotkeys.RepeatLastRegion,
            ClipboardOcr = c.Hotkeys.ClipboardOcr,
            TranslateSelection = c.Hotkeys.TranslateSelection,
        },
        AutoCopyAfterOcr = c.AutoCopyAfterOcr,
        ShowProgressHint = c.ShowProgressHint,
        EnableHistory = c.EnableHistory,
        ConfirmLocalOcrTranslation = c.ConfirmLocalOcrTranslation,
        Theme = ThemeManager.Normalize(c.Theme),
        AutoStart = c.AutoStart,
    };

    private static PortableConfig ToPortableConfig(AppConfig c) => new()
    {
        ConfigVersion = c.ConfigVersion,
        OcrProvider = c.OcrProvider,
        TranslateProvider = c.TranslateProvider,
        Baidu = new BaiduKeys
        {
            OcrApiKey = c.Baidu.OcrApiKey,
            OcrSecretKey = c.Baidu.OcrSecretKey,
            TranslateAppId = c.Baidu.TranslateAppId,
            TranslateSecretKey = c.Baidu.TranslateSecretKey,
        },
        Tencent = new TencentKeys
        {
            SecretId = c.Tencent.SecretId,
            SecretKey = c.Tencent.SecretKey,
        },
        Ocr = c.Ocr.Clone(),
        Hotkeys = new HotkeySettings
        {
            ScreenshotOcr = c.Hotkeys.ScreenshotOcr,
            ScreenshotTranslate = c.Hotkeys.ScreenshotTranslate,
            RepeatLastRegion = c.Hotkeys.RepeatLastRegion,
            ClipboardOcr = c.Hotkeys.ClipboardOcr,
            TranslateSelection = c.Hotkeys.TranslateSelection,
        },
        AutoCopyAfterOcr = c.AutoCopyAfterOcr,
        ShowProgressHint = c.ShowProgressHint,
        EnableHistory = c.EnableHistory,
        ConfirmLocalOcrTranslation = c.ConfirmLocalOcrTranslation,
        Theme = ThemeManager.Normalize(c.Theme),
        AutoStart = c.AutoStart,
    };

    private static AppConfig FromPortableSettings(PortableSettings p) => new()
    {
        ConfigVersion = p.ConfigVersion,
        OcrProvider = p.OcrProvider,
        TranslateProvider = p.TranslateProvider,
        Baidu = new BaiduKeys(),
        Tencent = new TencentKeys(),
        Ocr = p.Ocr ?? new OcrProfileSettings(),
        Hotkeys = p.Hotkeys ?? new HotkeySettings(),
        AutoCopyAfterOcr = p.AutoCopyAfterOcr,
        ShowProgressHint = p.ShowProgressHint,
        EnableHistory = p.EnableHistory,
        ConfirmLocalOcrTranslation = p.ConfirmLocalOcrTranslation,
        Theme = ThemeManager.Normalize(p.Theme),
        AutoStart = p.AutoStart,
        FirstRunDone = false,
    };

    private static AppConfig FromPortableConfig(PortableConfig p) => new()
    {
        ConfigVersion = p.ConfigVersion,
        OcrProvider = p.OcrProvider,
        TranslateProvider = p.TranslateProvider,
        Baidu = p.Baidu ?? new BaiduKeys(),
        Tencent = p.Tencent ?? new TencentKeys(),
        Ocr = p.Ocr ?? new OcrProfileSettings(),
        Hotkeys = p.Hotkeys ?? new HotkeySettings(),
        AutoCopyAfterOcr = p.AutoCopyAfterOcr,
        ShowProgressHint = p.ShowProgressHint,
        EnableHistory = p.EnableHistory,
        ConfirmLocalOcrTranslation = p.ConfirmLocalOcrTranslation,
        Theme = ThemeManager.Normalize(p.Theme),
        AutoStart = p.AutoStart,
        FirstRunDone = false,
    };

    private static bool LooksLikeInternalConfig(byte[] bytes)
    {
        try
        {
            var json = Dpapi.Unprotect(bytes);
            var cfg = JsonSerializer.Deserialize<AppConfig>(json);
            return cfg != null;
        }
        catch
        {
            return false;
        }
    }

    private static string? FindForbiddenProperty(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var prop in element.EnumerateObject())
                {
                    if (ForbiddenCredentialPropertyNames.Contains(prop.Name))
                        return prop.Name;
                    string? nested = FindForbiddenProperty(prop.Value);
                    if (nested != null) return nested;
                }
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    string? nested = FindForbiddenProperty(item);
                    if (nested != null) return nested;
                }
                break;
        }
        return null;
    }

    private static bool VerifyExportedJson(byte[] bytes)
    {
        try
        {
            using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(bytes));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;
            if (!root.TryGetProperty("Format", out var fmt) || fmt.GetString() != FormatName) return false;
            if (!root.TryGetProperty("Version", out var ver) || ver.ValueKind != JsonValueKind.Number) return false;
            bool hasSettings = root.TryGetProperty("Settings", out var s) && s.ValueKind == JsonValueKind.Object;
            bool hasEncrypted = root.TryGetProperty("EncryptedPayload", out var e) &&
                                e.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(e.GetString());
            if (hasSettings == hasEncrypted) return false;
            if (hasEncrypted)
            {
                var blob = Convert.FromBase64String(e.GetString()!);
                return blob.Length > AesOverhead;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static ConfigTransferResult Fail(ConfigTransferStatus status, string message) =>
        new() { Status = status, Message = message };

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    // ---------- 加密实现（沿用 PBKDF2 + AES-GCM 方案） ----------

    private static byte[] AesEncrypt(byte[] data, string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltLen);
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Pbkdf2Iterations, HashAlgorithmName.SHA256, 32);
        var nonce = RandomNumberGenerator.GetBytes(NonceLen);
        var cipher = new byte[data.Length];
        var tag = new byte[TagLen];
        using var aes = new AesGcm(key, TagLen);
        aes.Encrypt(nonce, data, cipher, tag);

        using var ms = new MemoryStream();
        ms.Write(salt);
        ms.Write(nonce);
        ms.Write(tag);
        ms.Write(cipher);
        return ms.ToArray();
    }

    private static byte[] AesDecrypt(byte[] blob, string? password)
    {
        if (string.IsNullOrEmpty(password))
            throw new CryptographicException("缺少密码");
        if (blob.Length < AesOverhead)
            throw new ArgumentException("加密数据长度不足");
        var salt = blob[..SaltLen];
        var nonce = blob[SaltLen..(SaltLen + NonceLen)];
        var tag = blob[(SaltLen + NonceLen)..AesOverhead];
        var cipher = blob[AesOverhead..];
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Pbkdf2Iterations, HashAlgorithmName.SHA256, 32);
        var plain = new byte[cipher.Length];
        using var aes = new AesGcm(key, TagLen);
        aes.Decrypt(nonce, cipher, tag, plain);
        return plain;
    }

    // ---------- 摘要辅助 ----------

    private static string OcrText(AppConfig c) => OcrProfileCatalog.FullDisplayName(c.Ocr.DefaultProfileId);

    private static string ProviderText(string provider) =>
        OcrProfileCatalog.NormalizeProvider(provider) switch
        {
            "Baidu" => "百度",
            "Tencent" => "腾讯云",
            "Local" => "本地 OCR",
            _ => provider,
        };

    private static string ProfileOrInherit(string id) =>
        string.IsNullOrWhiteSpace(id) ? "继承默认" : OcrProfileCatalog.FullDisplayName(id);

    private static string FallbackText(AppConfig c)
    {
        if (!c.Ocr.EnableFallback || string.IsNullOrWhiteSpace(c.Ocr.FallbackProfileId)) return "关闭";
        return OcrProfileCatalog.FullDisplayName(c.Ocr.FallbackProfileId) + "（已启用）";
    }

    private static string OnOff(bool b) => b ? "开" : "关";

    private static string Change(string oldValue, string newValue) =>
        oldValue == newValue ? newValue + "（不变）" : $"{oldValue} → {newValue}";
}