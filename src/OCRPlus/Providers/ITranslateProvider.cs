namespace OCRPlus.Providers;

/// <summary>翻译服务商抽象。from 可为 "auto"，目标语言由上层按文本内容判断。</summary>
public interface ITranslateProvider
{
    string Name { get; }

    Task<string> TranslateAsync(string text, string from, string to, CancellationToken ct);

    /// <summary>仅验证鉴权/连通性。</summary>
    Task<string> TestAsync(CancellationToken ct);
}
