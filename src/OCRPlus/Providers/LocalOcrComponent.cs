using System.Security.Cryptography;
using System.Text.Json;
using OCRPlus.Services;

namespace OCRPlus.Providers;

/// <summary>离线 OCR 组件缺失/版本不兼容/校验失败/本地推理失败等本地错误（绝不触发云端回退）。</summary>
public sealed class LocalOcrComponentException : Exception
{
    public string ErrorCode { get; }

    public LocalOcrComponentException(string errorCode, string message) : base(message)
    {
        ErrorCode = errorCode;
    }
}

/// <summary>离线 OCR 组件目录的轻量检查结果（Inspect 不计算模型哈希；Validate 做完整版本/完整性校验）。</summary>
public sealed class LocalOcrComponentInfo
{
    public string Directory { get; init; } = "";
    public bool Installed { get; init; }
    public bool Valid { get; init; }
    public string ComponentVersion { get; init; } = "";
    public int ApiVersion { get; init; }
    public string? ErrorCode { get; init; }
    public string? Error { get; init; }
}

/// <summary>
/// F5b 离线 OCR 可选组件：独立 offline-ocr 目录，包含 component.json 清单、3 个 ONNX 模型和许可文件。
/// 版本/模型 SHA-256 固定校验；未启用/未调用时不读取模型；不依赖云端凭据。
/// </summary>
public static class LocalOcrComponent
{
    public const string FolderName = "offline-ocr";
    public const string ManifestFileName = "component.json";
    public const string Schema = "ocrplus-offline-ocr-component";
    public const int SupportedApiVersion = 1;
    public const string ExpectedComponentVersion = "1.0.0";

    public const string DetFile = "models/PP-OCRv6_det_small.onnx";
    public const string ClsFile = "models/ch_ppocr_mobile_v2.0_cls_mobile.onnx";
    public const string RecFile = "models/PP-OCRv6_rec_small.onnx";

    public const string RapidOcrLicenseFile = "LICENSE-RapidOCR.txt";
    public const string ModelLicensesFile = "MODEL_LICENSES.md";
    public const string OnnxRuntimeLicenseFile = "LICENSE-ONNXRuntime.txt";

    public const string MsvcRuntimeFolder = "runtime";
    public static readonly string[] RequiredRuntimeFiles =
    {
        MsvcRuntimeFolder + "/msvcp140.dll",
        MsvcRuntimeFolder + "/msvcp140_1.dll",
        MsvcRuntimeFolder + "/vcruntime140.dll",
        MsvcRuntimeFolder + "/vcruntime140_1.dll",
    };

    internal static readonly IReadOnlyDictionary<string, (long Size, string Sha256)> ExpectedModels =
        new Dictionary<string, (long, string)>(StringComparer.OrdinalIgnoreCase)
        {
            [DetFile] = (9_929_594L, "090f04abcd9d9a7498bc4ebf677e4cb9bdce1fe4197ddb7e529f1ef44e1ff94f"),
            [ClsFile] = (585_532L, "e47acedf663230f8863ff1ab0e64dd2d82b838fceb5957146dab185a89d6215c"),
            [RecFile] = (21_234_383L, "6f327246b50388f3c176ae304bd95767ea6dc0c9ae92153ef8cbe210b3c14884"),
        };

    internal static readonly string[] RequiredLicenseFiles =
    {
        RapidOcrLicenseFile, ModelLicensesFile, OnnxRuntimeLicenseFile,
    };

    private sealed class ComponentManifest
    {
        public string Schema { get; set; } = "";
        public int ApiVersion { get; set; }
        public string ComponentVersion { get; set; } = "";
        public string Name { get; set; } = "";
        public string MinAppVersion { get; set; } = "";
        public List<ComponentFile> Files { get; set; } = new();
    }

    private sealed class ComponentFile
    {
        public string File { get; set; } = "";
        public long Size { get; set; }
        public string Sha256 { get; set; } = "";
    }

    /// <summary>定位组件目录：显式路径 &gt; exe 同级 offline-ocr &gt; %APPDATA%\OCRPlus\offline-ocr。</summary>
    public static string ResolveDirectory(string? explicitDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitDirectory))
            return Path.GetFullPath(explicitDirectory!);

        var candidates = new List<string>();
        void Add(string dir)
        {
            if (!candidates.Contains(dir, StringComparer.OrdinalIgnoreCase)) candidates.Add(dir);
        }
        Add(Path.Combine(AppContext.BaseDirectory, FolderName));
        Add(Path.Combine(AppPaths.AppDataDir, FolderName));
        Add(Path.Combine(AppPaths.ConfigDir, FolderName));

        foreach (string dir in candidates)
        {
            if (Directory.Exists(dir)) return dir;
        }
        return candidates[0];
    }

    /// <summary>轻量检查（不读取/哈希模型）：用于设置页显示，不加载模型。</summary>
    public static LocalOcrComponentInfo Inspect(string? explicitDirectory = null)
    {
        string dir = ResolveDirectory(explicitDirectory);
        try
        {
            if (!Directory.Exists(dir))
                return Fail(dir, "local_component_missing",
                    $"未安装离线 OCR 组件（缺少 {FolderName} 文件夹）。请按离线安装说明解压组件到程序所在目录。");

            var manifest = LoadManifest(dir);
            ValidateManifestHeader(manifest);

            foreach (var kv in ExpectedModels)
            {
                string path = Path.Combine(dir, kv.Key);
                var fi = new FileInfo(path);
                if (!fi.Exists)
                    return Fail(dir, "local_component_corrupt",
                        $"离线 OCR 组件不完整：缺少 {kv.Key}。请重新安装组件。", manifest.ComponentVersion, manifest.ApiVersion);
                if (fi.Length != kv.Value.Size)
                    return Fail(dir, "local_component_corrupt",
                        $"离线 OCR 组件文件大小不符：{kv.Key}。请重新安装组件。", manifest.ComponentVersion, manifest.ApiVersion);
            }
            foreach (string license in RequiredLicenseFiles)
            {
                string path = Path.Combine(dir, license);
                if (!File.Exists(path))
                    return Fail(dir, "local_component_corrupt",
                        $"离线 OCR 组件缺少许可文件：{license}。请重新安装组件。", manifest.ComponentVersion, manifest.ApiVersion);
            }
            foreach (string runtime in RequiredRuntimeFiles)
            {
                string path = Path.Combine(dir, runtime.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(path) || new FileInfo(path).Length == 0)
                    return Fail(dir, "local_component_corrupt",
                        $"离线 OCR 组件缺少运行库文件：{runtime}。请重新安装组件。", manifest.ComponentVersion, manifest.ApiVersion);
            }

            return new LocalOcrComponentInfo
            {
                Directory = dir,
                Installed = true,
                Valid = true,
                ComponentVersion = manifest.ComponentVersion,
                ApiVersion = manifest.ApiVersion,
            };
        }
        catch (LocalOcrComponentException ex)
        {
            return Fail(dir, ex.ErrorCode, ex.Message);
        }
        catch (Exception ex)
        {
            return Fail(dir, "local_component_invalid", $"无法检查离线 OCR 组件：{ex.Message}");
        }
    }

    /// <summary>完整校验组件版本与文件完整性（存在性、大小、SHA-256）。失败抛出 LocalOcrComponentException。</summary>
    public static LocalOcrComponentInfo Validate(string? explicitDirectory = null)
        => ValidateCore(ResolveDirectory(explicitDirectory), ExpectedModels);

    /// <summary>测试可注入期望模型哈希；生产使用固定 ExpectedModels。</summary>
    internal static LocalOcrComponentInfo ValidateCore(string dir,
        IReadOnlyDictionary<string, (long Size, string Sha256)> expectedModels)
    {
        if (!Directory.Exists(dir))
            throw new LocalOcrComponentException("local_component_missing",
                $"未安装离线 OCR 组件（缺少 {FolderName} 文件夹）。请按离线安装说明解压组件到程序所在目录。");

        var manifest = LoadManifest(dir);
        ValidateManifestHeader(manifest);

        // 清单中所有声明的文件都校验路径安全、存在性、大小和 SHA-256
        var declared = new Dictionary<string, ComponentFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in manifest.Files)
        {
            string rel = NormalizeRelative(entry.File);
            if (string.IsNullOrWhiteSpace(rel))
                throw new LocalOcrComponentException("local_component_invalid", "离线 OCR 组件清单包含无效文件路径。");
            declared[rel] = entry;
            string full = ResolveInside(dir, rel);
            var fi = new FileInfo(full);
            if (!fi.Exists)
                throw new LocalOcrComponentException("local_component_corrupt",
                    $"离线 OCR 组件不完整：缺少 {rel}。请重新安装组件。");
            if (fi.Length != entry.Size)
                throw new LocalOcrComponentException("local_component_corrupt",
                    $"离线 OCR 组件文件大小不符：{rel}。请重新安装组件。");
            if (entry.Sha256.Length != 64 || !string.Equals(Sha256File(full), entry.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new LocalOcrComponentException("local_component_corrupt",
                    $"离线 OCR 组件文件校验失败：{rel}。请重新安装组件。");
        }

        foreach (var kv in expectedModels)
        {
            if (!declared.TryGetValue(kv.Key, out var entry) ||
                entry.Size != kv.Value.Size ||
                !string.Equals(entry.Sha256, kv.Value.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new LocalOcrComponentException("local_component_incompatible",
                    $"离线 OCR 组件模型与当前版本不匹配：{kv.Key}。请安装与 OCR+ v{AppInfo.Version} 匹配的组件。");

            string full = ResolveInside(dir, kv.Key);
            var fi = new FileInfo(full);
            if (!fi.Exists || fi.Length != kv.Value.Size ||
                !string.Equals(Sha256File(full), kv.Value.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new LocalOcrComponentException("local_component_corrupt",
                    $"离线 OCR 组件模型校验失败：{kv.Key}。请重新安装组件。");
        }

        foreach (string license in RequiredLicenseFiles)
        {
            if (!declared.ContainsKey(license))
                throw new LocalOcrComponentException("local_component_corrupt",
                    $"离线 OCR 组件缺少许可文件：{license}。请重新安装组件。");
            string full = ResolveInside(dir, license);
            var fi = new FileInfo(full);
            if (!fi.Exists || fi.Length == 0)
                throw new LocalOcrComponentException("local_component_corrupt",
                    $"离线 OCR 组件许可文件无效：{license}。请重新安装组件。");
        }
        foreach (string runtime in RequiredRuntimeFiles)
        {
            if (!declared.ContainsKey(runtime))
                throw new LocalOcrComponentException("local_component_corrupt",
                    $"离线 OCR 组件缺少运行库文件：{runtime}。请重新安装组件。");
            string full = ResolveInside(dir, runtime);
            var fi = new FileInfo(full);
            if (!fi.Exists || fi.Length == 0)
                throw new LocalOcrComponentException("local_component_corrupt",
                    $"离线 OCR 组件运行库文件无效：{runtime}。请重新安装组件。");
        }

        return new LocalOcrComponentInfo
        {
            Directory = dir,
            Installed = true,
            Valid = true,
            ComponentVersion = manifest.ComponentVersion,
            ApiVersion = manifest.ApiVersion,
        };
    }

    public static string ModelPath(string componentDirectory, string relativeFile)
        => ResolveInside(componentDirectory, relativeFile);

    private static LocalOcrComponentInfo Fail(string dir, string code, string message,
        string version = "", int apiVersion = 0)
        => new()
        {
            Directory = dir,
            Installed = false,
            Valid = false,
            ComponentVersion = version,
            ApiVersion = apiVersion,
            ErrorCode = code,
            Error = message,
        };

    private static ComponentManifest LoadManifest(string dir)
    {
        string manifestPath = Path.Combine(dir, ManifestFileName);
        if (!File.Exists(manifestPath))
            throw new LocalOcrComponentException("local_component_invalid",
                $"离线 OCR 组件清单不存在（{ManifestFileName}）。请重新安装组件。");
        ComponentManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<ComponentManifest>(
                File.ReadAllText(manifestPath), new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    ReadCommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true,
                });
        }
        catch (Exception ex)
        {
            throw new LocalOcrComponentException("local_component_invalid",
                $"离线 OCR 组件清单格式无效：{ex.Message}");
        }
        if (manifest == null)
            throw new LocalOcrComponentException("local_component_invalid", "离线 OCR 组件清单为空。");
        manifest.Files ??= new List<ComponentFile>();
        return manifest;
    }

    private static void ValidateManifestHeader(ComponentManifest manifest)
    {
        if (!string.Equals(manifest.Schema, Schema, StringComparison.Ordinal))
            throw new LocalOcrComponentException("local_component_invalid", "离线 OCR 组件类型不匹配。");
        if (manifest.ApiVersion != SupportedApiVersion)
            throw new LocalOcrComponentException("local_component_incompatible",
                $"离线 OCR 组件接口版本不兼容（当前支持 {SupportedApiVersion}，组件为 {manifest.ApiVersion}）。请安装匹配版本。");
        if (!string.Equals(manifest.ComponentVersion, ExpectedComponentVersion, StringComparison.Ordinal))
            throw new LocalOcrComponentException("local_component_incompatible",
                $"离线 OCR 组件版本不兼容（需要 {ExpectedComponentVersion}，发现 {manifest.ComponentVersion}）。请安装匹配版本。");

        if (!string.IsNullOrWhiteSpace(manifest.MinAppVersion))
        {
            if (!Version.TryParse(manifest.MinAppVersion, out var min) ||
                !Version.TryParse(AppInfo.Version, out var app))
                throw new LocalOcrComponentException("local_component_incompatible", "离线 OCR 组件版本信息无效。");
            if (app < min)
                throw new LocalOcrComponentException("local_component_incompatible",
                    $"离线 OCR 组件需要 OCR+ {manifest.MinAppVersion} 或更高版本（当前 v{AppInfo.Version}）。");
        }
    }

    private static string NormalizeRelative(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        string rel = path.Replace('\\', '/').TrimStart('/');
        if (rel.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(rel)) return "";
        return rel;
    }

    private static string ResolveInside(string dir, string relative)
    {
        string normalized = NormalizeRelative(relative);
        if (string.IsNullOrWhiteSpace(normalized))
            throw new LocalOcrComponentException("local_component_invalid", $"组件文件路径无效：{relative}");
        string fullDir = Path.GetFullPath(dir);
        string full = Path.GetFullPath(Path.Combine(fullDir, normalized.Replace('/', Path.DirectorySeparatorChar)));
        string prefix = fullDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new LocalOcrComponentException("local_component_invalid", $"组件文件路径越界：{relative}");
        return full;
    }

    private static string Sha256File(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }
}