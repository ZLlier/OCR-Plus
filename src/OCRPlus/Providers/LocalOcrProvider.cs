using System.Diagnostics;
using System.Runtime.InteropServices;
using OCRPlus.Services;

namespace OCRPlus.Providers;

/// <summary>本地 OCR 推理引擎抽象（测试可注入假实现；生产实现为 LocalOcrEngine）。</summary>
internal interface ILocalOcrEngine : IDisposable
{
    string Recognize(byte[] imagePng, CancellationToken ct);
}

/// <summary>
/// F5b 本地离线 OCR Provider（实现 IOcrProvider）：
/// - 不依赖任何云端凭据，不包含网络调用；
/// - 构造时不读取组件/不加载模型；首次识别或测试时校验组件版本与模型 SHA-256 后按需加载模型；
/// - 缺少组件、版本不兼容、文件损坏、可用内存不足、推理失败均抛出本地错误（ProviderException），
///   错误码不以额度/配额形式出现，绝不触发云端备用接口上传图片；
/// - Dispose/配置切换时释放 ONNX 会话（进行中的请求完成后释放）。
/// </summary>
public sealed class LocalOcrProvider : IOcrProvider, IDisposable
{
    private readonly OcrEndpointDefinition _endpoint;
    private readonly string? _componentDirectory;
    private readonly Func<string, ILocalOcrEngine>? _engineFactory;
    private readonly bool _validateComponent;
    private readonly Func<bool> _hasEnoughMemory;
    private readonly IReadOnlyDictionary<string, (long Size, string Sha256)>? _expectedModels;

    private readonly object _gate = new();
    private ILocalOcrEngine? _engine;
    private bool _disposed;
    private int _activeCalls;

    public LocalOcrProvider(OcrEndpointDefinition endpoint)
        : this(endpoint, null, null, validateComponent: true,
            hasEnoughMemory: DefaultHasEnoughMemory)
    {
    }

    internal LocalOcrProvider(OcrEndpointDefinition endpoint, string? componentDirectory,
        Func<string, ILocalOcrEngine>? engineFactory, bool validateComponent = true,
        Func<bool>? hasEnoughMemory = null,
        IReadOnlyDictionary<string, (long Size, string Sha256)>? expectedModels = null)
    {
        _endpoint = endpoint ?? throw new ArgumentNullException(nameof(endpoint));
        _componentDirectory = componentDirectory;
        _engineFactory = engineFactory;
        _validateComponent = validateComponent;
        _hasEnoughMemory = hasEnoughMemory ?? DefaultHasEnoughMemory;
        _expectedModels = expectedModels;
    }

    public string Name => "本地 OCR";

    public string ProfileId => _endpoint.Id;

    public string ComponentDirectory => LocalOcrComponent.ResolveDirectory(_componentDirectory);

    public async Task<string> RecognizeAsync(byte[] imagePng, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (imagePng == null || imagePng.Length == 0)
            throw new ProviderException("local_ocr_error", "本地 OCR 未收到有效图片。");

        EnterCall();
        try
        {
            return await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                ILocalOcrEngine engine = EnsureEngine(ct);
                ct.ThrowIfCancellationRequested();
                try
                {
                    string text = engine.Recognize(imagePng, ct);
                    ct.ThrowIfCancellationRequested();
                    return text ?? "";
                }
                catch (LocalOcrComponentException) { throw; }
                catch (OperationCanceledException) { throw; }
                catch (OutOfMemoryException)
                {
                    throw new LocalOcrComponentException("local_out_of_memory",
                        "本机可用内存不足，离线 OCR 识别失败。请关闭部分程序后重试。");
                }
                catch (Exception ex)
                {
                    throw new LocalOcrComponentException("local_ocr_error", $"本地 OCR 识别失败：{ex.Message}");
                }
            }, ct).ConfigureAwait(false);
        }
        catch (LocalOcrComponentException ex)
        {
            throw new ProviderException(ex.ErrorCode, ex.Message);
        }
        catch (ProviderException) { throw; }
        catch (OperationCanceledException) { throw; }
        catch (OutOfMemoryException)
        {
            throw new ProviderException("local_out_of_memory",
                "本机可用内存不足，离线 OCR 识别失败。请关闭部分程序后重试。");
        }
        finally
        {
            ExitCall();
        }
    }

    /// <summary>验证组件版本与完整性（本地哈希校验；不加载模型会话、不联网、不需要凭据）。</summary>
    public Task<string> ValidateCredentialsAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            var info = LocalOcrComponent.ValidateCore(ComponentDirectory,
                _expectedModels ?? LocalOcrComponent.ExpectedModels);
            return Task.FromResult(
                $"离线 OCR 组件 v{info.ComponentVersion} 完整，模型版本与 SHA-256 校验通过");
        }
        catch (OperationCanceledException) { throw; }
        catch (LocalOcrComponentException ex)
        {
            throw new ProviderException(ex.ErrorCode, ex.Message);
        }
        catch (Exception ex)
        {
            throw new ProviderException("local_ocr_error", $"本地 OCR 组件校验失败：{ex.Message}");
        }
    }

    /// <summary>测试本地 OCR：校验内置样图并实际执行一次本地识别（无网络、无费用）。</summary>
    public async Task<string> TestProfileAsync(byte[] sampleImagePng, CancellationToken ct)
    {
        if (!OcrTestSample.IsValidPng(sampleImagePng))
            throw new ProviderException("invalid_sample", "内置文字样图无效或不完整");
        var sw = Stopwatch.StartNew();
        try
        {
            string text = await RecognizeAsync(sampleImagePng, ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(text) || !text.Any(char.IsLetterOrDigit))
                throw new ProviderException("empty_result", "本地 OCR 返回空结果，未通过测试");
            sw.Stop();
            DiagLog.Log("ocr_test", sw.ElapsedMilliseconds, text.Length, Name, "ok", _endpoint.Id);
            return $"本地 OCR 组件测试通过（识别返回 {text.Length} 字）";
        }
        catch (Exception ex)
        {
            sw.Stop();
            string code = ex is ProviderException pe ? pe.ErrorCode : ex.GetType().Name;
            DiagLog.Log("ocr_test", sw.ElapsedMilliseconds, null, Name, code, _endpoint.Id);
            throw;
        }
    }

    private ILocalOcrEngine EnsureEngine(CancellationToken ct)
    {
        lock (_gate)
        {
            if (_disposed)
                throw new ProviderException("local_ocr_error", "本地 OCR 已释放，请重试。");
            if (_engine != null) return _engine;
        }

        if (!_hasEnoughMemory())
            throw new ProviderException("local_out_of_memory",
                "本机可用内存不足，无法加载离线 OCR 模型。请关闭部分程序后重试。");

        string dir = ComponentDirectory;
        if (_validateComponent)
        {
            try
            {
                LocalOcrComponent.ValidateCore(dir, _expectedModels ?? LocalOcrComponent.ExpectedModels);
            }
            catch (LocalOcrComponentException ex)
            {
                throw new ProviderException(ex.ErrorCode, ex.Message);
            }
        }
        ct.ThrowIfCancellationRequested();

        ILocalOcrEngine created;
        try
        {
            created = _engineFactory != null ? _engineFactory(dir) : new LocalOcrEngine(dir);
        }
        catch (LocalOcrComponentException ex)
        {
            throw new ProviderException(ex.ErrorCode, ex.Message);
        }
        catch (OutOfMemoryException)
        {
            throw new ProviderException("local_out_of_memory",
                "本机可用内存不足，无法加载离线 OCR 模型。请关闭部分程序后重试。");
        }
        catch (Exception ex)
        {
            throw new ProviderException("local_ocr_error", $"离线 OCR 模型加载失败：{ex.Message}");
        }

        bool disposeNew = false;
        lock (_gate)
        {
            if (_disposed)
            {
                disposeNew = true;
            }
            else if (_engine == null)
            {
                _engine = created;
                return _engine;
            }
            else
            {
                disposeNew = true;
                return _engine;
            }
        }
        if (disposeNew)
        {
            try { created.Dispose(); } catch { }
            throw new ProviderException("local_ocr_error", "本地 OCR 已释放，请重试。");
        }
        throw new ProviderException("local_ocr_error", "本地 OCR 引擎加载异常");
    }

    private void EnterCall()
    {
        lock (_gate)
        {
            if (_disposed)
                throw new ProviderException("local_ocr_error", "本地 OCR 已释放，请重试。");
            _activeCalls++;
        }
    }

    private void ExitCall()
    {
        ILocalOcrEngine? toDispose = null;
        lock (_gate)
        {
            _activeCalls = Math.Max(0, _activeCalls - 1);
            if (_disposed && _activeCalls == 0 && _engine != null)
            {
                toDispose = _engine;
                _engine = null;
            }
        }
        if (toDispose != null)
        {
            try { toDispose.Dispose(); } catch { }
        }
    }

    /// <summary>释放模型会话；若有进行中的请求，待其结束后释放。</summary>
    public void Dispose()
    {
        ILocalOcrEngine? toDispose = null;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            if (_activeCalls == 0 && _engine != null)
            {
                toDispose = _engine;
                _engine = null;
            }
        }
        if (toDispose != null)
        {
            try { toDispose.Dispose(); } catch { }
        }
    }

    // ---- 可用物理内存检查（Windows GlobalMemoryStatusEx） ----
    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    private const ulong MinAvailablePhysicalBytes = 256UL * 1024 * 1024;

    private static bool DefaultHasEnoughMemory()
    {
        try
        {
            var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (!GlobalMemoryStatusEx(ref status)) return true;
            return status.ullAvailPhys >= MinAvailablePhysicalBytes;
        }
        catch
        {
            return true; // 查询失败不阻塞，真正 OOM 时仍会被捕获为本地错误
        }
    }
}