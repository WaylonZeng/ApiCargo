using System.Security.Cryptography;
using System.Text;

namespace ApiCargo.Helpers;

/// <summary>
/// 锁定密码以 PBKDF2 盐+哈希储存，仅用于验证，不储存明码。
/// </summary>
public static class PasswordHashHelper
{
    private const int SaltSize = 16;
    private const int HashSize = 32;
    private const int Iterations = 10000;

    /// <summary>设置密码：产生盐并哈希，返回 (saltBase64, hashBase64)。</summary>
    public static (string SaltBase64, string HashBase64) HashPassword(string password)
    {
        if (string.IsNullOrEmpty(password)) return ("", "");
        var salt = new byte[SaltSize];
        RandomNumberGenerator.Fill(salt);
        var hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256, HashSize);
        return (Convert.ToBase64String(salt), Convert.ToBase64String(hash));
    }

    /// <summary>验证密码是否与储存的盐+哈希相符。</summary>
    public static bool VerifyPassword(string password, string saltBase64, string hashBase64)
    {
        if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(saltBase64) || string.IsNullOrEmpty(hashBase64)) return false;
        try
        {
            var salt = Convert.FromBase64String(saltBase64);
            var storedHash = Convert.FromBase64String(hashBase64);
            if (salt.Length != SaltSize || storedHash.Length != HashSize) return false;
            var computed = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256, HashSize);
            return CryptographicOperations.FixedTimeEquals(storedHash, computed);
        }
        catch { return false; }
    }
}
