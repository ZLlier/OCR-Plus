using System.Security.Cryptography;
using System.Text;

namespace OCRPlus.Services;

/// <summary>
/// DPAPI 加解密（当前用户级），用于保护配置中的 API Key。
/// 加密后的数据只有本机当前用户可解开，配置文件被拷走也无法直接读取密钥。
/// </summary>
public static class Dpapi
{
    public static byte[] Protect(string plain) =>
        ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), null, DataProtectionScope.CurrentUser);

    public static string Unprotect(byte[] data) =>
        Encoding.UTF8.GetString(ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser));
}
