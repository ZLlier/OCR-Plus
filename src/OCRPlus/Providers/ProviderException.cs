namespace OCRPlus.Providers;

/// <summary>服务商返回的明确错误（携带服务商错误码；日志只记录错误码，不记录正文）。</summary>
public sealed class ProviderException : Exception
{
    public string ErrorCode { get; }

    public ProviderException(string errorCode, string message) : base(message)
    {
        ErrorCode = errorCode;
    }
}