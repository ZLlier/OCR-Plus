using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Threading;
using OCRPlus.Providers;
using OCRPlus.Services;

namespace OCRPlus.Tests;

/// <summary>
/// F5b 本地离线 OCR：组件版本/完整性校验、按需加载与释放、本地错误、零云端请求、配置/保存门禁、
/// 以及本地 OCR 后翻译前确认（拒绝保留原文且不发送请求）。
/// </summary>
public class LocalOcrTests : IDisposable
{
    private readonly TempDirectory _dir = new();
    private readonly HttpClient _originalHttp = TencentCloudClient.Http;
    private readonly HttpClient _originalInstallerHttp = OfflineOcrInstaller.Http;
    private readonly string _originalInstallerUrl = OfflineOcrInstaller.DownloadUrl;

    private sealed class SyncProgress<T> : IProgress<T>
    {
        public List<T> Items { get; } = new();
        public void Report(T value) => Items.Add(value);
    }

    public void Dispose()
    {
        TencentCloudClient.Http = _originalHttp;
        OfflineOcrInstaller.Http = _originalInstallerHttp;
        OfflineOcrInstaller.DownloadUrl = _originalInstallerUrl;
        ProviderFactory.ResetCache();
        OcrTestStatusStore.Clear();
        _dir.Dispose();
    }

    private sealed class FakeLocalEngine : ILocalOcrEngine
    {
        public int Calls;
        public int Disposed;
        public Func<byte[], CancellationToken, string> Handler = (_, _) => "本地识别文本";

        public string Recognize(byte[] imagePng, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            ct.ThrowIfCancellationRequested();
            return Handler(imagePng, ct);
        }

        public void Dispose() => Interlocked.Increment(ref Disposed);
    }

    private static string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private string CreateDummyComponent(string version = "1.0.0", int apiVersion = 1,
        string minApp = "1.6.0")
    {
        string dir = Path.Combine(_dir.Path, "comp_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "models"));
        Directory.CreateDirectory(Path.Combine(dir, "runtime"));
        var expected = new Dictionary<string, (long Size, string Sha256)>();
        var files = new List<object>();
        void Add(string rel, byte[] content, bool expectedModel = false)
        {
            string full = Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, content);
            string sha = Sha(content);
            files.Add(new { file = rel, size = content.Length, sha256 = sha });
            if (expectedModel) expected[rel] = (content.Length, sha);
        }
        Add("models/a.onnx", Encoding.UTF8.GetBytes("MODEL-A"), expectedModel: true);
        Add("models/b.onnx", Encoding.UTF8.GetBytes("MODEL-B"), expectedModel: true);
        Add("models/c.onnx", Encoding.UTF8.GetBytes("MODEL-C"), expectedModel: true);
        Add(LocalOcrComponent.RapidOcrLicenseFile, Encoding.UTF8.GetBytes("Apache-2.0"));
        Add(LocalOcrComponent.ModelLicensesFile, Encoding.UTF8.GetBytes("model licenses"));
        Add(LocalOcrComponent.OnnxRuntimeLicenseFile, Encoding.UTF8.GetBytes("MIT"));
        foreach (string rt in LocalOcrComponent.RequiredRuntimeFiles)
            Add(rt, Encoding.UTF8.GetBytes("RUNTIME-" + rt));
        var manifest = new
        {
            schema = LocalOcrComponent.Schema,
            apiVersion,
            componentVersion = version,
            name = "test",
            minAppVersion = minApp,
            files,
        };
        File.WriteAllText(Path.Combine(dir, LocalOcrComponent.ManifestFileName),
            JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
        _lastExpected = expected;
        return dir;
    }

    private Dictionary<string, (long Size, string Sha256)> _lastExpected = new();

    [Fact]
    public void Component_ValidateCore_ChecksVersionFilesAndHashes()
    {
        string dir = CreateDummyComponent();
        var info = LocalOcrComponent.ValidateCore(dir, _lastExpected);
        Assert.True(info.Valid);
        Assert.Equal("1.0.0", info.ComponentVersion);

        // 内容被篡改（大小不变）→ 完整性失败
        string modelFile = Path.Combine(dir, "models", "a.onnx");
        byte[] orig = File.ReadAllBytes(modelFile);
        byte[] tampered = (byte[])orig.Clone();
        tampered[0] ^= 0xFF;
        File.WriteAllBytes(modelFile, tampered);
        var ex = Assert.Throws<LocalOcrComponentException>(() => LocalOcrComponent.ValidateCore(dir, _lastExpected));
        Assert.Equal("local_component_corrupt", ex.ErrorCode);
        File.WriteAllBytes(modelFile, orig);

        // 版本不兼容
        string badVer = CreateDummyComponent(version: "9.9.9");
        var verEx = Assert.Throws<LocalOcrComponentException>(() => LocalOcrComponent.ValidateCore(badVer, _lastExpected));
        Assert.Equal("local_component_incompatible", verEx.ErrorCode);

        string badApi = CreateDummyComponent(apiVersion: 2);
        Assert.Equal("local_component_incompatible",
            Assert.Throws<LocalOcrComponentException>(() => LocalOcrComponent.ValidateCore(badApi, _lastExpected)).ErrorCode);

        string futureApp = CreateDummyComponent(minApp: "99.0.0");
        Assert.Equal("local_component_incompatible",
            Assert.Throws<LocalOcrComponentException>(() => LocalOcrComponent.ValidateCore(futureApp, _lastExpected)).ErrorCode);

        // 清单里的模型哈希与程序期望不一致（用自定义期望哈希模拟）
        string hashDir = CreateDummyComponent();
        var wrongExpected = new Dictionary<string, (long Size, string Sha256)>();
        foreach (var kv in _lastExpected) wrongExpected[kv.Key] = (kv.Value.Size, new string('0', 64));
        Assert.Equal("local_component_incompatible",
            Assert.Throws<LocalOcrComponentException>(() => LocalOcrComponent.ValidateCore(hashDir, wrongExpected)).ErrorCode);

        // 缺失组件目录
        string missing = Path.Combine(_dir.Path, "does_not_exist");
        var missEx = Assert.Throws<LocalOcrComponentException>(() => LocalOcrComponent.ValidateCore(missing, _lastExpected));
        Assert.Equal("local_component_missing", missEx.ErrorCode);
        var inspect = LocalOcrComponent.Inspect(missing);
        Assert.False(inspect.Valid);
        Assert.Equal("local_component_missing", inspect.ErrorCode);

        // 缺少运行库文件
        string noRuntime = CreateDummyComponent();
        File.Delete(Path.Combine(noRuntime, LocalOcrComponent.RequiredRuntimeFiles[0].Replace('/', Path.DirectorySeparatorChar)));
        Assert.Equal("local_component_corrupt",
            Assert.Throws<LocalOcrComponentException>(() => LocalOcrComponent.ValidateCore(noRuntime, _lastExpected)).ErrorCode);
    }

    [Fact]
    public async Task Provider_LazyLoad_ErrorsAndLocalErrorCodes()
    {
        string dir = CreateDummyComponent();
        LocalOcrProvider Make(Func<string, ILocalOcrEngine> factory, bool validate = true, bool memory = true)
            => new(OcrProfileCatalog.GetRequired(OcrProfileCatalog.LocalPpOcrV6), dir, factory, validate,
                () => memory, new Dictionary<string, (long, string)>(_lastExpected));

        var engine = new FakeLocalEngine { Handler = (_, _) => " 本地结果 " };
        int created = 0;
        var provider = Make(_ => { created++; return engine; });
        // 构造时不加载模型
        Assert.Equal(0, created);

        // 校验只检查组件完整性，不加载模型
        string validated = await provider.ValidateCredentialsAsync(CancellationToken.None);
        Assert.Contains("1.0.0", validated);
        Assert.Equal(0, created);

        string text = await provider.RecognizeAsync(new byte[] { 1 }, CancellationToken.None);
        Assert.Equal(" 本地结果 ", text);
        Assert.Equal(1, created);
        Assert.Equal(1, engine.Calls);
        await provider.RecognizeAsync(new byte[] { 2 }, CancellationToken.None);
        Assert.Equal(1, created); // 复用同一引擎
        provider.Dispose();
        Assert.Equal(1, engine.Disposed);
        var exDisposed = await Assert.ThrowsAsync<ProviderException>(() =>
            provider.RecognizeAsync(new byte[] { 3 }, CancellationToken.None));
        Assert.Equal("local_ocr_error", exDisposed.ErrorCode);

        // 引擎异常分类
        var oom = Make(_ => new FakeLocalEngine { Handler = (_, _) => throw new OutOfMemoryException() });
        var exOom = await Assert.ThrowsAsync<ProviderException>(() => oom.RecognizeAsync(new byte[] { 1 }, CancellationToken.None));
        Assert.Equal("local_out_of_memory", exOom.ErrorCode);

        var bad = Make(_ => new FakeLocalEngine { Handler = (_, _) => throw new InvalidOperationException("boom") });
        var exBad = await Assert.ThrowsAsync<ProviderException>(() => bad.RecognizeAsync(new byte[] { 1 }, CancellationToken.None));
        Assert.Equal("local_ocr_error", exBad.ErrorCode);

        // 内存不足预检查：不加载模型，返回本地错误
        int lowCreated = 0;
        var lowMem = Make(_ => { lowCreated++; return new FakeLocalEngine(); }, memory: false);
        var exMem = await Assert.ThrowsAsync<ProviderException>(() => lowMem.RecognizeAsync(new byte[] { 1 }, CancellationToken.None));
        Assert.Equal("local_out_of_memory", exMem.ErrorCode);
        Assert.Equal(0, lowCreated);

        // 组件缺失/损坏：本地错误码，不落到云端
        var missingDirProvider = new LocalOcrProvider(
            OcrProfileCatalog.GetRequired(OcrProfileCatalog.LocalPpOcrV6),
            Path.Combine(_dir.Path, "missing_component"),
            _ => new FakeLocalEngine(), validateComponent: true, hasEnoughMemory: () => true);
        var exMissing = await Assert.ThrowsAsync<ProviderException>(() =>
            missingDirProvider.RecognizeAsync(new byte[] { 1 }, CancellationToken.None));
        Assert.Equal("local_component_missing", exMissing.ErrorCode);
        var exValidateMissing = await Assert.ThrowsAsync<ProviderException>(() =>
            missingDirProvider.ValidateCredentialsAsync(CancellationToken.None));
        Assert.Equal("local_component_missing", exValidateMissing.ErrorCode);

        // 测试本地组件：无效样图拒绝；有效样图要求非空字母数字
        Assert.Equal("invalid_sample", (await Assert.ThrowsAsync<ProviderException>(() =>
            provider.TestProfileAsync(new byte[] { 1 }, CancellationToken.None))).ErrorCode);
        var good = Make(_ => new FakeLocalEngine { Handler = (_, _) => "OCR TEST 12345" });
        string msg = await good.TestProfileAsync(OcrTestSample.Png, CancellationToken.None);
        Assert.Contains("本地 OCR 组件测试通过", msg);
        var empty = Make(_ => new FakeLocalEngine { Handler = (_, _) => " ... " });
        Assert.Equal("empty_result", (await Assert.ThrowsAsync<ProviderException>(() =>
            empty.TestProfileAsync(OcrTestSample.Png, CancellationToken.None))).ErrorCode);

        // 取消
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Make(_ => new FakeLocalEngine()).RecognizeAsync(new byte[] { 1 }, cts.Token));
    }

    [Fact]
    public async Task LocalFailure_DoesNotTriggerCloudFallback_AndZeroCloudRequests()
    {
        var handler = new FakeHttpHandler((_, _, _) => throw new InvalidOperationException("不应发起云端请求"));
        using var http = new HttpClient(handler);
        TencentCloudClient.Http = http;

        // 本地缺失组件作为主接口 + 云端备用：本地错误码不在配额允许清单，禁止切换/上传
        using var ocrService = new OcrService();
        var fallback = new FakeOcrProvider
        {
            ProfileId = OcrProfileCatalog.TencentGeneralBasic,
            Handler = (_, _) => Task.FromResult("不应调用备用"),
        };
        var local = new LocalOcrProvider(
            OcrProfileCatalog.GetRequired(OcrProfileCatalog.LocalPpOcrV6),
            Path.Combine(_dir.Path, "missing_component"),
            null, validateComponent: true, hasEnoughMemory: () => true);
        var result = await ocrService.Start(new byte[] { 1 }, new OcrInvocation
        {
            Scene = OcrScene.Default,
            PrimaryProfileId = OcrProfileCatalog.LocalPpOcrV6,
            Primary = local,
            FallbackProfileId = OcrProfileCatalog.TencentGeneralBasic,
            Fallback = fallback,
        }).Task;
        Assert.Equal(OcrOutcome.Error, result.Outcome);
        Assert.Equal("local_component_missing", result.ErrorCode);
        Assert.False(result.UsedFallback);
        Assert.Equal(0, fallback.Calls);
        Assert.Empty(handler.Urls);
        Assert.False(OcrFallbackPolicy.IsSwitchable(OcrProfileCatalog.LocalPpOcrV6, "local_component_missing"));
        Assert.False(OcrFallbackPolicy.IsSwitchable(OcrProfileCatalog.LocalPpOcrV6, "17"));

        // 本地成功链路 + 伪造云端服务计数：0 次云端请求
        var engine = new FakeLocalEngine { Handler = (_, _) => "本地成功文本" };
        var okProvider = new LocalOcrProvider(
            OcrProfileCatalog.GetRequired(OcrProfileCatalog.LocalPpOcrV6),
            null, _ => engine, validateComponent: false, hasEnoughMemory: () => true);
        var ok = await ocrService.Start(new byte[] { 1 }, new OcrInvocation
        {
            Scene = OcrScene.Screenshot,
            PrimaryProfileId = OcrProfileCatalog.LocalPpOcrV6,
            Primary = okProvider,
            FallbackProfileId = OcrProfileCatalog.TencentGeneralBasic,
            Fallback = fallback,
        }).Task;
        Assert.Equal(OcrOutcome.Success, ok.Outcome);
        Assert.Equal("本地成功文本", ok.Text);
        Assert.False(ok.UsedFallback);
        Assert.Empty(handler.Urls);
    }

    [Fact]
    public void TranslationConsent_RefusalKeepsSourceAndSendsZeroRequests()
    {
        var handler = new FakeHttpHandler((_, _, _) => throw new InvalidOperationException("不应发起任何请求"));
        using var http = new HttpClient(handler);
        TencentCloudClient.Http = http;

        var confirmations = new List<string>();
        int factoryCalls = 0;
        var fakeTranslate = new FakeTranslateProvider { Handler = (_, _, _, _) => Task.FromResult("translated") };
        var controller = new AppController(new ScreenshotRegionService(), new HistoryService(_dir.File("hist.dat")),
            providerName => { confirmations.Add(providerName); return false; },
            _ => { factoryCalls++; return fakeTranslate; });
        try
        {
            // 拒绝：明确告知目标服务商；不创建翻译窗/不调用翻译 provider/不发起任何 HTTP 请求；返回 false 保留原文
            bool started = controller.TranslateText("本地识别原文", null, localOcrSource: true);
            Assert.False(started);
            Assert.Equal(new[] { "百度翻译" }, confirmations);
            Assert.Equal(0, factoryCalls);
            Assert.Empty(fakeTranslate.Calls);
            Assert.Empty(handler.Urls);
            Assert.Equal("腾讯云机器翻译", AppController.TranslationProviderDisplayName("Tencent"));
            Assert.Equal("百度翻译", AppController.TranslationProviderDisplayName("Baidu"));
        }
        finally
        {
            controller.Dispose();
        }
    }

    [Fact]
    public void LocalProfile_ConfigMigrationTransferSaveGateAndFallback()
    {
        // 迁移/校验：本地接口 ID 合法
        var cfg = ConfigService.CreateDefault();
        cfg.Ocr.DefaultProfileId = OcrProfileCatalog.LocalPpOcrV6;
        cfg.OcrProvider = "Local";
        cfg.Baidu.OcrApiKey = "";
        cfg.Baidu.OcrSecretKey = "";
        cfg.TranslateProvider = "Baidu";
        cfg.Baidu.TranslateAppId = "";
        cfg.Baidu.TranslateSecretKey = "";
        var norm = ConfigMigration.Normalize(cfg.Clone());
        Assert.True(norm.Ok, norm.Error);
        Assert.Equal("Local", norm.Config!.OcrProvider);

        // 导出/导入保留本地接口
        string plain = _dir.File("local-export.json");
        Assert.True(ConfigTransfer.Export(plain, cfg, false, null).Ok);
        var imported = ConfigTransfer.Import(plain);
        Assert.True(imported.Ok, imported.Message);
        Assert.Equal(OcrProfileCatalog.LocalPpOcrV6, imported.Config!.Ocr.DefaultProfileId);
        Assert.Equal("Local", imported.Config.OcrProvider);
        Assert.Empty(ConfigTransfer.GetMissingCredentials(cfg).Where(m => m.Contains("百度 OCR") || m.Contains("腾讯云")));
        var summary = ConfigTransfer.BuildImportSummary(ConfigService.CreateDefault(), cfg, false, new List<string>());
        Assert.Contains("本地 OCR", summary);

        // 备用为本地 OCR：不视为跨服务商上传，摘要不写额外费用
        var withLocalFallback = cfg.Clone();
        withLocalFallback.Ocr.DefaultProfileId = OcrProfileCatalog.BaiduGeneralBasic;
        withLocalFallback.OcrProvider = "Baidu";
        withLocalFallback.Baidu.OcrApiKey = "ak";
        withLocalFallback.Baidu.OcrSecretKey = "sk";
        withLocalFallback.Ocr.EnableFallback = true;
        withLocalFallback.Ocr.FallbackProfileId = OcrProfileCatalog.LocalPpOcrV6;
        Assert.False(OcrProfileResolver.IsCrossProviderFallback(withLocalFallback));
        var prepared = ConfigTransfer.PrepareApply(ConfigService.CreateDefault(), withLocalFallback, true, out var notices);
        Assert.True(prepared.Ocr.EnableFallback); // 本地备用不会上传，无需按跨服务商关闭
        string fallbackSummary = ConfigTransfer.BuildImportSummary(ConfigService.CreateDefault(), withLocalFallback, false, new List<string>());
        Assert.Contains("不会上传图片", fallbackSummary);

        // 保存门禁：切换/选择本地接口不要求测试；从未启用本地切回云端仍需测试云端
        OcrTestStatusStore.Clear();
        var cloud = ConfigService.CreateDefault();
        cloud.Ocr.DefaultProfileId = OcrProfileCatalog.BaiduGeneralBasic;
        cloud.OcrProvider = "Baidu";
        cloud.Baidu.OcrApiKey = "ak";
        cloud.Baidu.OcrSecretKey = "sk";
        var draftLocal = cloud.Clone();
        draftLocal.Ocr.DefaultProfileId = OcrProfileCatalog.LocalPpOcrV6;
        draftLocal.OcrProvider = "Local";
        Assert.Null(OcrTestStatusStore.GetSaveBlockReason(cloud, draftLocal));

        var appliedLocal = draftLocal.Clone();
        var draftCloud = cloud.Clone();
        draftCloud.Baidu.OcrApiKey = "new-ak";
        Assert.NotNull(OcrTestStatusStore.GetSaveBlockReason(appliedLocal, draftCloud));

        // 本地 BuildKey 不受百度/腾讯凭据变化影响
        var localDef = OcrProfileCatalog.GetRequired(OcrProfileCatalog.LocalPpOcrV6);
        string k1 = OcrTestStatusStore.BuildKey(localDef, draftLocal);
        var changedCreds = draftLocal.Clone();
        changedCreds.Baidu.OcrApiKey = "other";
        changedCreds.Tencent.SecretId = "other";
        Assert.Equal(k1, OcrTestStatusStore.BuildKey(localDef, changedCreds));
    }

    [Fact]
    public void ProviderFactory_RoutesLocalProfileAndCachesByProfile()
    {
        ProviderFactory.ResetCache();
        var cfg = ConfigService.CreateDefault();
        cfg.Ocr.DefaultProfileId = OcrProfileCatalog.LocalPpOcrV6;
        cfg.OcrProvider = "Local";
        var local = ProviderFactory.CreateOcrProvider(cfg);
        Assert.IsType<LocalOcrProvider>(local);
        Assert.Equal(OcrProfileCatalog.LocalPpOcrV6, local.ProfileId);
        Assert.Same(local, ProviderFactory.CreateOcrProvider(cfg));

        // 切换离开本地接口后缓存被替换；再次选回本地得到新实例（旧实例已在工厂切换时 Dispose）
        cfg.Ocr.DefaultProfileId = OcrProfileCatalog.BaiduGeneralBasic;
        cfg.OcrProvider = "Baidu";
        cfg.Baidu.OcrApiKey = "ak";
        cfg.Baidu.OcrSecretKey = "sk";
        var cloud = ProviderFactory.CreateOcrProvider(cfg);
        Assert.IsType<BaiduOcrProvider>(cloud);
        cfg.Ocr.DefaultProfileId = OcrProfileCatalog.LocalPpOcrV6;
        cfg.OcrProvider = "Local";
        var local2 = ProviderFactory.CreateOcrProvider(cfg);
        Assert.NotSame(local, local2);
        ProviderFactory.ResetCache();
    }

    [Fact]
    public async Task OfflineInstaller_DownloadValidateInstallReplaceUninstallAndErrors()
    {
        // 把测试用组件目录打成与正式包同结构的 zip（顶层 offline-ocr/）
        string component = CreateDummyComponent();
        var expected = new Dictionary<string, (long Size, string Sha256)>(_lastExpected);
        string zipSource = Path.Combine(_dir.Path, "zipsrc");
        string top = Path.Combine(zipSource, "offline-ocr");
        CopyDirectory(component, top);
        string zipPath = _dir.File("offline-ocr-test.zip");
        ZipFile.CreateFromDirectory(zipSource, zipPath);
        byte[] zipBytes = File.ReadAllBytes(zipPath);

        OfflineOcrInstaller.DownloadUrl = "https://example.test/releases/latest/download/OCRPlus-offline-ocr-1.0.0.zip";
        var handler = new FakeHttpHandler((req, url, _) =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zipBytes) };
            resp.Content.Headers.ContentLength = zipBytes.Length;
            return Task.FromResult(resp);
        });
        OfflineOcrInstaller.Http = new HttpClient(handler);

        string target = Path.Combine(_dir.Path, "installroot", "offline-ocr");
        var progress = new SyncProgress<OfflineOcrInstallProgress>();
        var ok = await OfflineOcrInstaller.InstallAsync(progress, CancellationToken.None, target, expected);
        Assert.True(ok.Ok, ok.Message);
        Assert.Contains("1.0.0", ok.Message);
        Assert.Equal(target, ok.Directory);
        Assert.NotEmpty(handler.Urls);
        Assert.Contains("OCRPlus-offline-ocr-1.0.0.zip", handler.Urls[0]);
        Assert.NotEmpty(progress.Items);
        Assert.Contains(progress.Items, x => x.BytesReceived == zipBytes.Length);
        Assert.True(LocalOcrComponent.ValidateCore(target, expected).Valid);
        Assert.True(File.Exists(Path.Combine(target, "component.json")));
        Assert.True(File.Exists(Path.Combine(target, "models", "a.onnx")));
        Assert.False(Directory.Exists(target + ".old"));
        // 无遗留暂存目录
        Assert.DoesNotContain(Directory.GetDirectories(Path.GetDirectoryName(target)!),
            d => Path.GetFileName(d).StartsWith("offline-ocr.staging-"));

        // 损坏包（模型被篡改）不得覆盖已有组件
        string badSource = Path.Combine(_dir.Path, "badsrc");
        CopyDirectory(component, Path.Combine(badSource, "offline-ocr"));
        string badModel = Path.Combine(badSource, "offline-ocr", "models", "a.onnx");
        byte[] modelBytes = File.ReadAllBytes(badModel);
        modelBytes[0] ^= 0xFF;
        File.WriteAllBytes(badModel, modelBytes);
        string badZipPath = _dir.File("bad.zip");
        ZipFile.CreateFromDirectory(badSource, badZipPath);
        byte[] badZipBytes = File.ReadAllBytes(badZipPath);
        OfflineOcrInstaller.Http = new HttpClient(new FakeHttpHandler((_, _, _) =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(badZipBytes) };
            resp.Content.Headers.ContentLength = badZipBytes.Length;
            return Task.FromResult(resp);
        }));
        var bad = await OfflineOcrInstaller.InstallAsync(null, CancellationToken.None, target, expected);
        Assert.False(bad.Ok);
        Assert.Contains("校验失败", bad.Message);
        Assert.True(LocalOcrComponent.ValidateCore(target, expected).Valid); // 旧组件仍完整
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(target)!, "component.json", SearchOption.AllDirectories));

        // HTTP 404 给出明确下载失败提示
        OfflineOcrInstaller.Http = new HttpClient(new FakeHttpHandler((_, _, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound))));
        var notFound = await OfflineOcrInstaller.InstallAsync(null, CancellationToken.None, target, expected);
        Assert.False(notFound.Ok);
        Assert.Contains("HTTP 404", notFound.Message);
        Assert.Contains("GitHub Release", notFound.Message);

        // 不安全路径 zip 被拒绝
        string evilZip = _dir.File("evil.zip");
        using (var za = ZipFile.Open(evilZip, ZipArchiveMode.Create))
        {
            var entry = za.CreateEntry("../evil.txt");
            using var w = new StreamWriter(entry.Open());
            w.Write("evil");
        }
        byte[] evilBytes = File.ReadAllBytes(evilZip);
        OfflineOcrInstaller.Http = new HttpClient(new FakeHttpHandler((_, _, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(evilBytes) })));
        var evil = await OfflineOcrInstaller.InstallAsync(null, CancellationToken.None, target, expected);
        Assert.False(evil.Ok);
        Assert.Contains("不安全路径", evil.Message);
        Assert.False(File.Exists(Path.Combine(_dir.Path, "installroot", "evil.txt")));

        // 卸载：删除组件目录；重复卸载返回未安装
        var uninstall = OfflineOcrInstaller.Uninstall(target);
        Assert.True(uninstall.Ok, uninstall.Message);
        Assert.False(Directory.Exists(target));
        var again = OfflineOcrInstaller.Uninstall(target);
        Assert.True(again.Ok);
        Assert.Contains("未安装", again.Message);

        // 卸载接口拒绝非 offline-ocr 目录
        string other = Path.Combine(_dir.Path, "other");
        Directory.CreateDirectory(other);
        Assert.False(OfflineOcrInstaller.Uninstall(other).Ok);
    }

    [Fact]
    public void LocalTranslationConfirmSetting_DefaultTransferAndPolicy()
    {
        var cfg = ConfigService.CreateDefault();
        Assert.True(cfg.ConfirmLocalOcrTranslation);
        Assert.True(cfg.Clone().ConfirmLocalOcrTranslation);
        Assert.True(AppController.NeedsLocalOcrTranslationConfirmation(true, cfg));
        Assert.False(AppController.NeedsLocalOcrTranslationConfirmation(false, cfg));
        var off = cfg.Clone();
        off.ConfirmLocalOcrTranslation = false;
        Assert.False(AppController.NeedsLocalOcrTranslationConfirmation(true, off));
        Assert.False(off.Clone().ConfirmLocalOcrTranslation);

        cfg.ConfirmLocalOcrTranslation = false;
        string plain = _dir.File("confirm-off.json");
        Assert.True(ConfigTransfer.Export(plain, cfg, false, null).Ok);
        var imported = ConfigTransfer.Import(plain);
        Assert.True(imported.Ok, imported.Message);
        Assert.False(imported.Config!.ConfirmLocalOcrTranslation);
        string summary = ConfigTransfer.BuildImportSummary(ConfigService.CreateDefault(), cfg, false, new List<string>());
        Assert.Contains("本地 OCR 结果翻译前确认：关", summary);

        // 旧导出 JSON 缺少该字段时使用默认开启
        string oldJson = "{\"Format\":\"OCRPlusSettings\",\"Version\":1,\"Settings\":{\"ConfigVersion\":2,\"OcrProvider\":\"Baidu\",\"TranslateProvider\":\"Baidu\",\"Ocr\":{\"DefaultProfileId\":\"baidu.general-basic\"},\"Hotkeys\":{}}}";
        string oldPath = _dir.File("old-no-confirm.json");
        File.WriteAllText(oldPath, oldJson, new UTF8Encoding(false));
        var oldImported = ConfigTransfer.Import(oldPath);
        Assert.True(oldImported.Ok, oldImported.Message);
        Assert.True(oldImported.Config!.ConfirmLocalOcrTranslation);
    }

    private static void CopyDirectory(string source, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (string file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(dest, Path.GetFileName(file)), overwrite: true);
        foreach (string dir in Directory.GetDirectories(source))
            CopyDirectory(dir, Path.Combine(dest, Path.GetFileName(dir)));
    }
}

#pragma warning restore xUnit1031