namespace OCRPlus.Providers;

/// <summary>OCR 服务商抽象。新增服务商/产品时按内置接口目录实现并在 ProviderFactory 注册。</summary>
public interface IOcrProvider
{
    string Name { get; }

    /// <summary>当前生效的内置接口（产品）ID。</summary>
    string ProfileId { get; }

    /// <summary>识别 PNG 图片字节，返回多行文本。</summary>
    Task<string> RecognizeAsync(byte[] imagePng, CancellationToken ct);

    /// <summary>验证凭据有效性（不执行产品识别，不标记接口测试通过）。</summary>
    Task<string> ValidateCredentialsAsync(CancellationToken ct);

    /// <summary>使用有效内置文字样图实际调用当前产品（可能计费）；返回结果摘要，失败抛出异常。</summary>
    Task<string> TestProfileAsync(byte[] sampleImagePng, CancellationToken ct);
}