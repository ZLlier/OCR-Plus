using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OCRPlus.Services;

/// <summary>
/// 配置导出/导入：
/// - 无密码：DPAPI 包（仅本机当前用户可解，作本机备份）
/// - 有密码：AES-GCM + PBKDF2 包（跨机器可迁移）
/// 文件格式：魔数 "OCRP" + 1 字节类型(0=DPAPI,1=AES) + 载荷
/// </summary>
public static class ConfigTransfer
{
    private const string Magic = "OCRP";
    private const int Pbkdf2Iterations = 100_000;

    public static void Export(AppConfig cfg, string path, string? password)
    {
        var json = JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true });
        var jsonBytes = Encoding.UTF8.GetBytes(json);

        byte[] payload;
        byte type;
        if (string.IsNullOrEmpty(password))
        {
            type = 0;
            payload = ProtectedData.Protect(jsonBytes, null, DataProtectionScope.CurrentUser);
        }
        else
        {
            type = 1;
            payload = AesEncrypt(jsonBytes, password);
        }

        using var fs = File.Create(path);
        fs.Write(Encoding.ASCII.GetBytes(Magic));
        fs.WriteByte(type);
        fs.Write(payload);
    }

    /// <summary>导入配置。失败时返回 error 说明原因。</summary>
    public static AppConfig? Import(string path, string? password, out string error)
    {
        error = string.Empty;
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception ex)
        {
            error = "读取文件失败：" + ex.Message;
            return null;
        }
        if (bytes.Length < 5 || Encoding.ASCII.GetString(bytes, 0, 4) != Magic)
        {
            error = "不是有效的 OCR+ 配置文件";
            return null;
        }

        byte[] jsonBytes;
        try
        {
            jsonBytes = bytes[4] == 0
                ? ProtectedData.Unprotect(bytes[5..], null, DataProtectionScope.CurrentUser)
                : AesDecrypt(bytes[5..], password);
        }
        catch (CryptographicException)
        {
            if (bytes[4] == 1 && string.IsNullOrEmpty(password))
                error = "该文件已加密，需要密码";
            else
                error = "解密失败：密码不正确或文件已损坏";
            return null;
        }
        catch (Exception ex)
        {
            error = "解密失败：" + ex.Message;
            return null;
        }

        try
        {
            var cfg = JsonSerializer.Deserialize<AppConfig>(Encoding.UTF8.GetString(jsonBytes));
            if (cfg == null)
            {
                error = "文件内容无效";
                return null;
            }
            return cfg;
        }
        catch
        {
            error = "文件内容无效";
            return null;
        }
    }

    private static byte[] AesEncrypt(byte[] data, string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Pbkdf2Iterations, HashAlgorithmName.SHA256, 32);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[data.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(key);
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
        var salt = blob[..16];
        var nonce = blob[16..28];
        var tag = blob[28..44];
        var cipher = blob[44..];
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Pbkdf2Iterations, HashAlgorithmName.SHA256, 32);
        var plain = new byte[cipher.Length];
        using var aes = new AesGcm(key);
        aes.Decrypt(nonce, cipher, tag, plain);
        return plain;
    }
}
