using System.IO.Compression;
using System.Net.Http;
using OCRPlus.Providers;

namespace OCRPlus.Services;

public sealed record OfflineOcrInstallProgress(long BytesReceived, long TotalBytes);

public sealed record OfflineOcrInstallResult(bool Ok, bool Cancelled, string Message, string? Directory);

/// <summary>
/// F5b 后续：离线 OCR 组件的在线下载安装与卸载。
/// - 下载源默认固定为 GitHub 仓库 Release 的最新版资产：ZLlier/OCR-Plus 的 OCRPlus-offline-ocr-1.0.0.zip；
///   可用环境变量 OCRPLUS_OFFLINE_COMPONENT_URL 覆盖（镜像/内网/测试）。
/// - 下载 zip 限制体积，安全解压到目标目录同级暂存目录，先按 component.json 校验版本/模型/运行库/许可 SHA-256，
///   通过后再替换已有组件；校验失败不破坏现有组件。
/// - 卸载仅允许删除程序已知安装位置的 offline-ocr 目录；调用前由 UI 释放本地 OCR 模型会话。
/// </summary>
public static class OfflineOcrInstaller
{
    public const string GitHubRepo = "ZLlier/OCR-Plus";
    public const string AssetFileName = "OCRPlus-offline-ocr-1.0.0.zip";
    public const string DefaultDownloadUrl =
        "https://github.com/ZLlier/OCR-Plus/releases/latest/download/" + AssetFileName;

    private const long MaxDownloadBytes = 128L * 1024 * 1024;
    private const long MaxExtractBytes = 256L * 1024 * 1024;
    private const string UserAgent = "OCRPlus/1.6.1";

    internal static string DownloadUrl { get; set; } = ResolveInitialUrl();
    internal static HttpClient Http { get; set; } = CreateHttpClient();

    private static string ResolveInitialUrl()
    {
        string? env = Environment.GetEnvironmentVariable("OCRPLUS_OFFLINE_COMPONENT_URL");
        return string.IsNullOrWhiteSpace(env) ? DefaultDownloadUrl : env.Trim();
    }

    private static HttpClient CreateHttpClient() => new(new HttpClientHandler
    {
        AllowAutoRedirect = true,
    })
    {
        Timeout = TimeSpan.FromMinutes(5),
    };

    /// <summary>允许删除/安装的组件目录：exe 同级 offline-ocr，或 %APPDATA%\OCRPlus\offline-ocr。</summary>
    public static IReadOnlyList<string> KnownDirectories()
    {
        var list = new List<string>();
        void Add(string dir)
        {
            string full = Path.GetFullPath(dir);
            if (!list.Contains(full, StringComparer.OrdinalIgnoreCase)) list.Add(full);
        }
        Add(Path.Combine(AppContext.BaseDirectory, LocalOcrComponent.FolderName));
        Add(Path.Combine(AppPaths.AppDataDir, LocalOcrComponent.FolderName));
        Add(Path.Combine(AppPaths.ConfigDir, LocalOcrComponent.FolderName));
        return list;
    }

    /// <summary>选择安装目录：已有组件则更新该位置；否则优先可写的 exe 同级目录，不可写则 %APPDATA%\OCRPlus\offline-ocr。</summary>
    public static string ChooseTargetDirectory()
    {
        foreach (string dir in KnownDirectories())
        {
            if (Directory.Exists(dir)) return dir;
        }
        string baseTarget = Path.Combine(AppContext.BaseDirectory, LocalOcrComponent.FolderName);
        return CanWriteDirectory(AppContext.BaseDirectory)
            ? Path.GetFullPath(baseTarget)
            : Path.GetFullPath(Path.Combine(AppPaths.AppDataDir, LocalOcrComponent.FolderName));
    }

    private static bool CanWriteDirectory(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            string probe = Path.Combine(dir, ".ocrplus_write_test_" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "t");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static async Task<OfflineOcrInstallResult> InstallAsync(
        IProgress<OfflineOcrInstallProgress>? progress = null,
        CancellationToken ct = default,
        string? explicitTarget = null,
        IReadOnlyDictionary<string, (long Size, string Sha256)>? expectedModels = null)
    {
        string target = string.IsNullOrWhiteSpace(explicitTarget)
            ? ChooseTargetDirectory()
            : Path.GetFullPath(explicitTarget!);
        if (!string.Equals(Path.GetFileName(target.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
                LocalOcrComponent.FolderName, StringComparison.OrdinalIgnoreCase))
            return new OfflineOcrInstallResult(false, false, "安装目录无效：目标文件夹必须名为 offline-ocr。", null);

        if (!Uri.TryCreate(DownloadUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            return new OfflineOcrInstallResult(false, false, "离线组件下载地址无效。", null);

        string tempRoot = Path.Combine(Path.GetTempPath(), "OCRPlus");
        Directory.CreateDirectory(tempRoot);
        string zipPath = Path.Combine(tempRoot, "offline-ocr-" + Guid.NewGuid().ToString("N") + ".zip");
        string parent = Path.GetDirectoryName(target)!;
        string stagingParent = Path.Combine(parent, "offline-ocr.staging-" + Guid.NewGuid().ToString("N"));
        string? backup = null;
        try
        {
            // 1) 下载到临时 zip（限制最大体积，报告进度）
            using (var request = new HttpRequestMessage(HttpMethod.Get, uri))
            {
                request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
                using var resp = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
                    .ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    return new OfflineOcrInstallResult(false, false,
                        $"下载失败：HTTP {(int)resp.StatusCode}。请确认 GitHub Release（{GitHubRepo}）已发布并上传 {AssetFileName}。",
                        null);
                }
                long total = resp.Content.Headers.ContentLength ?? -1;
                if (total > MaxDownloadBytes)
                    return new OfflineOcrInstallResult(false, false, "下载失败：组件包体积超过限制。", null);

                await using var input = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var output = new FileStream(zipPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    81920, useAsync: true);
                byte[] buffer = new byte[81920];
                long received = 0;
                progress?.Report(new OfflineOcrInstallProgress(0, total));
                int read;
                while ((read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0)
                {
                    received += read;
                    if (received > MaxDownloadBytes)
                        return new OfflineOcrInstallResult(false, false, "下载失败：组件包体积超过限制。", null);
                    await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    progress?.Report(new OfflineOcrInstallProgress(received, total));
                }
                await output.FlushAsync(ct).ConfigureAwait(false);
                if (received == 0)
                    return new OfflineOcrInstallResult(false, false, "下载失败：组件包为空。", null);
                if (total > 0 && received != total)
                    return new OfflineOcrInstallResult(false, false, "下载失败：组件包不完整（连接中断）。", null);
            }

            ct.ThrowIfCancellationRequested();

            // 2) 安全解压到目标同级暂存目录（只允许相对路径，防目录穿越，限制总大小）
            Directory.CreateDirectory(parent);
            Directory.CreateDirectory(stagingParent);
            long extractedTotal = 0;
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                string stagingFull = Path.GetFullPath(stagingParent);
                string stagingPrefix = stagingFull.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                foreach (var entry in zip.Entries)
                {
                    string rel = (entry.FullName ?? "").Replace('\\', '/');
                    if (string.IsNullOrEmpty(rel)) continue;
                    if (rel.StartsWith('/') || Path.IsPathRooted(rel) || rel.Contains("..", StringComparison.Ordinal))
                        return new OfflineOcrInstallResult(false, false, "下载的组件包包含不安全路径，已拒绝安装。", null);
                    string dest = Path.GetFullPath(Path.Combine(stagingFull, rel.Replace('/', Path.DirectorySeparatorChar)));
                    if (!dest.StartsWith(stagingPrefix, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(dest, stagingFull, StringComparison.OrdinalIgnoreCase))
                        return new OfflineOcrInstallResult(false, false, "下载的组件包包含不安全路径，已拒绝安装。", null);
                    if (rel.EndsWith('/'))
                    {
                        Directory.CreateDirectory(dest);
                        continue;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    using var entryStream = entry.Open();
                    using var outStream = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    byte[] buffer = new byte[81920];
                    int read;
                    while ((read = entryStream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        extractedTotal += read;
                        if (extractedTotal > MaxExtractBytes)
                            return new OfflineOcrInstallResult(false, false, "组件包解压后体积超过限制，已拒绝安装。", null);
                        outStream.Write(buffer, 0, read);
                    }
                }
            }

            string stagingComponent = Path.Combine(stagingParent, LocalOcrComponent.FolderName);
            if (!Directory.Exists(stagingComponent) ||
                !File.Exists(Path.Combine(stagingComponent, LocalOcrComponent.ManifestFileName)))
            {
                return new OfflineOcrInstallResult(false, false,
                    $"组件包格式不正确：压缩包内应包含 {LocalOcrComponent.FolderName}\\{LocalOcrComponent.ManifestFileName}。", null);
            }

            // 3) 安装前校验：组件版本/接口版本/模型与文件 SHA-256/许可/运行库
            string version;
            try
            {
                var info = LocalOcrComponent.ValidateCore(stagingComponent,
                    expectedModels ?? LocalOcrComponent.ExpectedModels);
                version = info.ComponentVersion;
            }
            catch (LocalOcrComponentException ex)
            {
                return new OfflineOcrInstallResult(false, false, $"组件校验失败：{ex.Message}", null);
            }

            // 4) 替换已有组件（先备份旧目录，成功后清理；失败恢复旧组件）
            bool hadExisting = Directory.Exists(target);
            if (hadExisting)
            {
                backup = target.TrimEnd(Path.DirectorySeparatorChar) + ".old-" + Guid.NewGuid().ToString("N");
                try
                {
                    Directory.Move(target, backup);
                }
                catch (Exception ex)
                {
                    return new OfflineOcrInstallResult(false, false,
                        $"无法替换现有离线 OCR 组件（文件可能正被占用）：{ex.Message}。请退出 OCR+ 后重试，或手动删除 offline-ocr 后重试。",
                        null);
                }
            }
            try
            {
                Directory.Move(stagingComponent, target);
            }
            catch (Exception ex)
            {
                if (hadExisting && backup != null && Directory.Exists(backup) && !Directory.Exists(target))
                    try { Directory.Move(backup, target); } catch { }
                return new OfflineOcrInstallResult(false, false,
                    $"无法写入离线 OCR 组件：{ex.Message}。请确认目标目录可写且组件文件未被占用。", null);
            }
            if (backup != null)
            {
                try { Directory.Delete(backup, true); } catch { /* 旧目录清理失败不影响新组件使用 */ }
            }

            return new OfflineOcrInstallResult(true, false,
                $"离线 OCR 组件 v{version} 已安装到：{target}", target);
        }
        catch (OperationCanceledException)
        {
            return new OfflineOcrInstallResult(false, true, "已取消下载安装。", null);
        }
        catch (Exception ex)
        {
            return new OfflineOcrInstallResult(false, false, $"安装离线 OCR 组件失败：{ex.Message}", null);
        }
        finally
        {
            try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { }
            try { if (Directory.Exists(stagingParent)) Directory.Delete(stagingParent, true); } catch { }
        }
    }

    /// <summary>卸载组件：删除程序管理的 offline-ocr 目录（模型/运行库/许可）。</summary>
    public static OfflineOcrInstallResult Uninstall(string? explicitDirectory = null)
    {
        string dir;
        if (!string.IsNullOrWhiteSpace(explicitDirectory))
        {
            dir = Path.GetFullPath(explicitDirectory!);
        }
        else
        {
            dir = LocalOcrComponent.ResolveDirectory();
        }

        string leaf = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (!string.Equals(leaf, LocalOcrComponent.FolderName, StringComparison.OrdinalIgnoreCase))
            return new OfflineOcrInstallResult(false, false, "卸载失败：目标不是 offline-ocr 组件目录。", null);
        if (string.IsNullOrWhiteSpace(explicitDirectory) &&
            !KnownDirectories().Any(d => string.Equals(Path.GetFullPath(d), dir, StringComparison.OrdinalIgnoreCase)))
            return new OfflineOcrInstallResult(false, false, "卸载失败：组件目录不在程序管理的安装位置。", null);
        if (!Directory.Exists(dir))
            return new OfflineOcrInstallResult(true, false, "未安装离线 OCR 组件。", dir);

        try
        {
            Directory.Delete(dir, true);
            return new OfflineOcrInstallResult(true, false, "离线 OCR 组件已卸载。", dir);
        }
        catch (Exception ex)
        {
            return new OfflineOcrInstallResult(false, false,
                $"卸载失败：{ex.Message}。请退出 OCR+ 后重试，或手动删除该 offline-ocr 文件夹。", dir);
        }
    }
}