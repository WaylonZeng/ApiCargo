using System.Security.Cryptography;
using System.Text;
using ApiCargo.Models;
using Microsoft.Data.Sqlite;

namespace ApiCargo.Services;

public class SubKeyRepository
{
    private readonly string _conn;
    private const string KeyPrefix = "sk-ar-";

    public SubKeyRepository(DatabaseService db) => _conn = db.ConnectionString;

    public IReadOnlyList<SubKey> GetAll()
    {
        var list = new List<SubKey>();
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand(
            "SELECT Id, Name, KeyPrefix, KeyHash, AllowedProvidersRaw, ProviderLimitsJson, MonthlyQuota, MonthlyUsage, IsActive, CreatedAt, UsageMonth, DailyTokenQuota, MonthlyTokenQuota, DailyTokenUsage, MonthlyTokenUsage, UsageDay, UseIntelligentRouting, RoutingStrategyRaw FROM SubKeys ORDER BY CreatedAt DESC", c);
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(ReadRow(r));
        return list;
    }

    public SubKey? GetById(string id)
    {
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand("SELECT Id, Name, KeyPrefix, KeyHash, AllowedProvidersRaw, ProviderLimitsJson, MonthlyQuota, MonthlyUsage, IsActive, CreatedAt, UsageMonth, DailyTokenQuota, MonthlyTokenQuota, DailyTokenUsage, MonthlyTokenUsage, UsageDay, UseIntelligentRouting, RoutingStrategyRaw FROM SubKeys WHERE Id = @id", c);
        cmd.Parameters.AddWithValue("@id", id);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadRow(r) : null;
    }

    public SubKey? GetByKeyHash(string keyHash)
    {
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand("SELECT Id, Name, KeyPrefix, KeyHash, AllowedProvidersRaw, ProviderLimitsJson, MonthlyQuota, MonthlyUsage, IsActive, CreatedAt, UsageMonth, DailyTokenQuota, MonthlyTokenQuota, DailyTokenUsage, MonthlyTokenUsage, UsageDay, UseIntelligentRouting, RoutingStrategyRaw FROM SubKeys WHERE KeyHash = @h", c);
        cmd.Parameters.AddWithValue("@h", keyHash);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadRow(r) : null;
    }

    /// <summary>生成新子 Key，返回完整 Key（仅此时显示），并写入数据库</summary>
    public string GenerateNewKey(string name, decimal monthlyQuota, long dailyTokenQuota, long monthlyTokenQuota, IReadOnlyList<string> allowedProviders, out SubKey entity)
    {
        var rawKey = KeyPrefix + Guid.NewGuid().ToString("N") + "-" + Guid.NewGuid().ToString("N").AsSpan(0, 8).ToString();
        var hash = ComputeHash(rawKey);
        var prefix = KeyPrefix + rawKey.Substring(KeyPrefix.Length, Math.Min(8, rawKey.Length - KeyPrefix.Length)) + "…";
        var month = DateTime.Now.ToString("yyyy-MM");
        var day = DateTime.Now.ToString("yyyy-MM-dd");
        entity = new SubKey
        {
            Id = Guid.NewGuid().ToString(),
            Name = name,
            KeyPrefix = prefix,
            KeyHash = hash,
            AllowedProvidersRaw = string.Join(",", allowedProviders),
            MonthlyQuota = monthlyQuota,
            MonthlyUsage = 0,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            UsageMonth = month,
            DailyTokenQuota = dailyTokenQuota,
            MonthlyTokenQuota = monthlyTokenQuota,
            DailyTokenUsage = 0,
            MonthlyTokenUsage = 0,
            UsageDay = day,
            UseIntelligentRouting = false,
            RoutingStrategyRaw = "Balanced"
        };
        Save(entity);
        return rawKey;
    }

    public void Save(SubKey s)
    {
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand(@"
            INSERT OR REPLACE INTO SubKeys (Id, Name, KeyPrefix, KeyHash, AllowedProvidersRaw, ProviderLimitsJson, MonthlyQuota, MonthlyUsage, IsActive, CreatedAt, UsageMonth, DailyTokenQuota, MonthlyTokenQuota, DailyTokenUsage, MonthlyTokenUsage, UsageDay, UseIntelligentRouting, RoutingStrategyRaw)
            VALUES (@id, @name, @keyPrefix, @keyHash, @allowed, @providerLimits, @quota, @usage, @active, @createdAt, @usageMonth, @dailyTQ, @monthlyTQ, @dailyTU, @monthlyTU, @usageDay, @useIntelligentRouting, @routingStrategyRaw)", c);
        cmd.Parameters.AddWithValue("@id", s.Id);
        cmd.Parameters.AddWithValue("@name", s.Name);
        cmd.Parameters.AddWithValue("@keyPrefix", s.KeyPrefix);
        cmd.Parameters.AddWithValue("@keyHash", s.KeyHash);
        cmd.Parameters.AddWithValue("@allowed", s.AllowedProvidersRaw ?? "");
        cmd.Parameters.AddWithValue("@providerLimits", s.ProviderLimitsJson ?? "");
        cmd.Parameters.AddWithValue("@quota", s.MonthlyQuota);
        cmd.Parameters.AddWithValue("@usage", s.MonthlyUsage);
        cmd.Parameters.AddWithValue("@active", s.IsActive ? 1 : 0);
        cmd.Parameters.AddWithValue("@createdAt", s.CreatedAt.ToString("O"));
        cmd.Parameters.AddWithValue("@usageMonth", s.UsageMonth ?? "");
        cmd.Parameters.AddWithValue("@dailyTQ", s.DailyTokenQuota);
        cmd.Parameters.AddWithValue("@monthlyTQ", s.MonthlyTokenQuota);
        cmd.Parameters.AddWithValue("@dailyTU", s.DailyTokenUsage);
        cmd.Parameters.AddWithValue("@monthlyTU", s.MonthlyTokenUsage);
        cmd.Parameters.AddWithValue("@usageDay", s.UsageDay ?? "");
        cmd.Parameters.AddWithValue("@useIntelligentRouting", s.UseIntelligentRouting ? 1 : 0);
        cmd.Parameters.AddWithValue("@routingStrategyRaw", s.RoutingStrategyRaw ?? "Balanced");
        cmd.ExecuteNonQuery();
    }

    public void Delete(string id)
    {
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand("DELETE FROM SubKeys WHERE Id = @id", c);
        cmd.Parameters.AddWithValue("@id", id);
        cmd.ExecuteNonQuery();
    }

    public static string ComputeHash(string rawKey)
    {
        var bytes = Encoding.UTF8.GetBytes(rawKey);
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static SubKey ReadRow(SqliteDataReader r)
    {
        var sk = new SubKey
        {
            Id = r.GetString(0),
            Name = r.GetString(1),
            KeyPrefix = r.GetString(2),
            KeyHash = r.GetString(3),
            AllowedProvidersRaw = r.IsDBNull(4) ? "" : r.GetString(4),
            ProviderLimitsJson = r.FieldCount > 5 && !r.IsDBNull(5) ? r.GetString(5) : "",
            MonthlyQuota = (decimal)r.GetDouble(6),
            MonthlyUsage = (decimal)r.GetDouble(7),
            IsActive = r.GetInt64(8) != 0,
            CreatedAt = ParseDateTimeSafe(r.IsDBNull(9) ? null : r.GetString(9)),
            UsageMonth = r.IsDBNull(10) ? "" : r.GetString(10)
        };
        if (r.FieldCount >= 16)
        {
            sk.DailyTokenQuota = r.GetInt64(11);
            sk.MonthlyTokenQuota = r.GetInt64(12);
            sk.DailyTokenUsage = r.GetInt64(13);
            sk.MonthlyTokenUsage = r.GetInt64(14);
            sk.UsageDay = r.IsDBNull(15) ? "" : r.GetString(15);
        }
        if (r.FieldCount >= 18)
        {
            sk.UseIntelligentRouting = r.GetInt64(16) != 0;
            sk.RoutingStrategyRaw = r.IsDBNull(17) ? "Balanced" : r.GetString(17);
        }
        return sk;
    }

    private static DateTime ParseDateTimeSafe(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return DateTime.UtcNow;
        return DateTime.TryParse(s, null, System.Globalization.DateTimeStyles.RoundtripKind, out var d) ? d : DateTime.UtcNow;
    }
}
