using System.Security.Cryptography;

namespace ApiCargo.Helpers;

/// <summary>
/// 管理 API Token 生成与遮罩显示
/// </summary>
public static class ManagementApiTokenHelper
{
    private const string Prefix = "ac_";
    private const int SuffixLength = 30; // ac_ + 30 位 = 33 字符总长

    /// <summary>
    /// 生成新 Token：ac_ + 30 位随机字母数字
    /// </summary>
    public static string Generate()
    {
        const string chars = "abcdefghijklmnopqrstuvwxyz0123456789";
        var bytes = new byte[SuffixLength];
        using (var rng = RandomNumberGenerator.Create())
            rng.GetBytes(bytes);
        var sb = new System.Text.StringBuilder(Prefix, Prefix.Length + SuffixLength);
        for (var i = 0; i < SuffixLength; i++)
            sb.Append(chars[bytes[i] % chars.Length]);
        return sb.ToString();
    }

    /// <summary>
    /// 遮罩显示：ac_**** 后四位（兼容旧 flx_ 前缀）
    /// </summary>
    public static string Mask(string? token)
    {
        if (string.IsNullOrEmpty(token)) return "";
        var prefix = token.StartsWith("ac_") ? "ac_" : (token.StartsWith("flx_") ? "flx_" : "***");
        if (token.Length <= 8) return prefix + "****";
        return prefix + "****" + token.Substring(token.Length - 4);
    }
}
