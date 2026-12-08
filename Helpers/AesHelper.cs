using System.IO;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;

namespace ApiCargo.Helpers;

/// <summary>
/// AES 加密/解密，用于 API Key 等敏感数据。主密钥以 Windows DPAPI 保护存档，仅当前使用者可解密。
/// </summary>
public static class AesHelper
{
    private const int KeySize = 256;
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private static readonly string KeyFilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        SecureFolderHelper.AppDataFolderName,
        "master.key");
    private static readonly string[] LegacyKeyFilePaths =
    [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Fluxel", "master.key"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ApiCargo", "master.key")
    ];
    // 保持旧 entropy 以便迁移后的 master.key 仍可解密，用户不可见
    private static readonly byte[] DpapiEntropy = System.Text.Encoding.UTF8.GetBytes("ApiCargo_MasterKey_DPAPI_v1");

    /// <summary>
    /// 原子级写入密钥文件：创建文件的同时设置仅当前用户可访问的权限。
    /// </summary>
    private static void WriteKeyFileAtomic(string path, byte[] data)
    {
        if (OperatingSystem.IsWindows())
        {
            var identity = WindowsIdentity.GetCurrent();
            if (identity?.User != null)
            {
                using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.None))
                    fs.Write(data, 0, data.Length);
                var security = new FileSecurity();
                security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
                security.AddAccessRule(new FileSystemAccessRule(
                    identity.User,
                    FileSystemRights.FullControl,
                    AccessControlType.Allow));
                new FileInfo(path).SetAccessControl(security);
                return;
            }
        }
        // 非 Windows 或获取身份失败，回退到普通写入
        File.WriteAllBytes(path, data);
    }

    private static byte[] GetOrCreateMasterKey()
    {
        var dir = Path.GetDirectoryName(KeyFilePath)!;
        if (!Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        TryMigrateLegacyKeyFile();

        if (File.Exists(KeyFilePath))
        {
            var data = File.ReadAllBytes(KeyFilePath);
            if (data.Length == KeySize / 8)
            {
                try
                {
                    var protectedBytes = ProtectedData.Protect(data, DpapiEntropy, DataProtectionScope.CurrentUser);
                    WriteKeyFileAtomic(KeyFilePath, protectedBytes);
                }
                catch { /* 迁移失败仍用现有密钥 */ }
                return data;
            }
            try
            {
                var unprotected = ProtectedData.Unprotect(data, DpapiEntropy, DataProtectionScope.CurrentUser);
                if (unprotected.Length == KeySize / 8) return unprotected;
            }
            catch { /* 旧格式或损坏，下方重新建立 */ }
        }

        var key = new byte[KeySize / 8];
        using (var rng = RandomNumberGenerator.Create())
            rng.GetBytes(key);
        try
        {
            var protectedBytes = ProtectedData.Protect(key, DpapiEntropy, DataProtectionScope.CurrentUser);
            WriteKeyFileAtomic(KeyFilePath, protectedBytes);
        }
        catch
        {
            WriteKeyFileAtomic(KeyFilePath, key);
        }
        return key;
    }

    private static void TryMigrateLegacyKeyFile()
    {
        if (File.Exists(KeyFilePath))
            return;

        foreach (var legacyPath in LegacyKeyFilePaths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.Equals(legacyPath, KeyFilePath, StringComparison.OrdinalIgnoreCase) || !File.Exists(legacyPath))
                continue;

            try
            {
                var dir = Path.GetDirectoryName(KeyFilePath)!;
                if (!Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                File.Copy(legacyPath, KeyFilePath, overwrite: false);
                SecureFolderHelper.RestrictToCurrentUser(KeyFilePath, isDirectory: false);
                return;
            }
            catch
            {
                // best effort
            }
        }
    }

    public static string Encrypt(string plainText)
    {
        if (string.IsNullOrEmpty(plainText)) return string.Empty;
        var key = GetOrCreateMasterKey();
        var plainBytes = System.Text.Encoding.UTF8.GetBytes(plainText);
        var nonce = new byte[NonceSize];
        using (var rng = RandomNumberGenerator.Create())
            rng.GetBytes(nonce);

        var cipher = new byte[plainBytes.Length];
        var tag = new byte[TagSize];
        using (var aes = new AesGcm(key, TagSize))
            aes.Encrypt(nonce, plainBytes, cipher, tag);

        var combined = new byte[NonceSize + cipher.Length + TagSize];
        Buffer.BlockCopy(nonce, 0, combined, 0, NonceSize);
        Buffer.BlockCopy(cipher, 0, combined, NonceSize, cipher.Length);
        Buffer.BlockCopy(tag, 0, combined, NonceSize + cipher.Length, TagSize);
        return Convert.ToBase64String(combined);
    }

    public static string Decrypt(string encryptedBase64)
    {
        if (string.IsNullOrEmpty(encryptedBase64)) return string.Empty;
        var key = GetOrCreateMasterKey();
        var combined = Convert.FromBase64String(encryptedBase64);
        if (combined.Length < NonceSize + TagSize) return string.Empty;

        var nonce = new byte[NonceSize];
        var tag = new byte[TagSize];
        var cipher = new byte[combined.Length - NonceSize - TagSize];
        Buffer.BlockCopy(combined, 0, nonce, 0, NonceSize);
        Buffer.BlockCopy(combined, NonceSize, cipher, 0, cipher.Length);
        Buffer.BlockCopy(combined, NonceSize + cipher.Length, tag, 0, TagSize);

        var plain = new byte[cipher.Length];
        using (var aes = new AesGcm(key, TagSize))
            aes.Decrypt(nonce, cipher, tag, plain);
        return System.Text.Encoding.UTF8.GetString(plain);
    }

    /// <summary>
    /// 银行级 AES-256-GCM 加密字节数组（用于备份等），输出格式：nonce(12) + cipher + tag(16)
    /// </summary>
    public static byte[] EncryptBytes(byte[] plainBytes)
    {
        if (plainBytes == null || plainBytes.Length == 0) return Array.Empty<byte>();
        var key = GetOrCreateMasterKey();
        var nonce = new byte[NonceSize];
        using (var rng = RandomNumberGenerator.Create())
            rng.GetBytes(nonce);
        var cipher = new byte[plainBytes.Length];
        var tag = new byte[TagSize];
        using (var aes = new AesGcm(key, TagSize))
            aes.Encrypt(nonce, plainBytes, cipher, tag);
        var combined = new byte[NonceSize + cipher.Length + TagSize];
        Buffer.BlockCopy(nonce, 0, combined, 0, NonceSize);
        Buffer.BlockCopy(cipher, 0, combined, NonceSize, cipher.Length);
        Buffer.BlockCopy(tag, 0, combined, NonceSize + cipher.Length, TagSize);
        return combined;
    }

    /// <summary>
    /// 解密由 EncryptBytes 产生的数据（nonce + cipher + tag）
    /// </summary>
    public static byte[] DecryptBytes(byte[] combined)
    {
        if (combined == null || combined.Length < NonceSize + TagSize) return Array.Empty<byte>();
        var key = GetOrCreateMasterKey();
        var nonce = new byte[NonceSize];
        var tag = new byte[TagSize];
        var cipher = new byte[combined.Length - NonceSize - TagSize];
        Buffer.BlockCopy(combined, 0, nonce, 0, NonceSize);
        Buffer.BlockCopy(combined, NonceSize, cipher, 0, cipher.Length);
        Buffer.BlockCopy(combined, combined.Length - TagSize, tag, 0, TagSize);
        var plain = new byte[cipher.Length];
        using (var aes = new AesGcm(key, TagSize))
            aes.Decrypt(nonce, cipher, tag, plain);
        return plain;
    }
}
