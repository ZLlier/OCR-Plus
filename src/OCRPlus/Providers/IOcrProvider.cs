namespace OCRPlus.Providers;

/// <summary>OCR 服务商抽象。新增服务商时实现本接口并在 ProviderFactory 注册即可。</summary>
public interface IOcrProvider
{
    string Name { get; }

    /// <summary>识别 PNG 图片字节，返回多行文本。</summary>
    Task<string> RecognizeAsync(byte[] imagePng, CancellationToken ct);

    /// <summary>仅验证鉴权/连通性，不识别真实图片。</summary>
    Task<string> TestAsync(CancellationToken ct);
}
