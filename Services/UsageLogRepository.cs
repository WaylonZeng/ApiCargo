using System.Linq;
using ApiCargo.Models;
using Microsoft.Data.Sqlite;

namespace ApiCargo.Services;

public class UsageLogRepository
{
    private readonly string _conn;

    public UsageLogRepository(DatabaseService db) => _conn = db.ConnectionString;

    /// <summary>新增一条用量记录后触发，供用量统计、子 Key 等界面实时刷新。</summary>
    public event EventHandler? UsageAdded;

    public void Add(UsageLog log)
    {
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand(@"
            INSERT INTO UsageLogs (Id, SubKeyId, ProviderId, Model, InputTokens, OutputTokens, Cost, Status, CacheSource, CacheScope, DurationMs, CreatedAt)
            VALUES (@id, @subKeyId, @providerId, @model, @inputTokens, @outputTokens, @cost, @status, @cacheSource, @cacheScope, @durationMs, @createdAt)", c);
        cmd.Parameters.AddWithValue("@id", log.Id);
        cmd.Parameters.AddWithValue("@subKeyId", log.SubKeyId);
        cmd.Parameters.AddWithValue("@providerId", log.ProviderId);
        cmd.Parameters.AddWithValue("@model", log.Model);
        cmd.Parameters.AddWithValue("@inputTokens", log.InputTokens);
        cmd.Parameters.AddWithValue("@outputTokens", log.OutputTokens);
        cmd.Parameters.AddWithValue("@cost", log.Cost);
        cmd.Parameters.AddWithValue("@status", log.Status);
        cmd.Parameters.AddWithValue("@cacheSource", log.CacheSource);
        cmd.Parameters.AddWithValue("@cacheScope", log.CacheScope);
        cmd.Parameters.AddWithValue("@durationMs", log.DurationMs);
        cmd.Parameters.AddWithValue("@createdAt", log.CreatedAt.ToString("O"));
        cmd.ExecuteNonQuery();
        UsageAdded?.Invoke(this, EventArgs.Empty);
    }

    public IReadOnlyList<UsageLog> GetPaged(int skip, int take, DateTime? from = null, DateTime? to = null)
    {
        var list = new List<UsageLog>();
        using var c = new SqliteConnection(_conn);
        c.Open();
        var sql = "SELECT Id, SubKeyId, ProviderId, Model, InputTokens, OutputTokens, Cost, Status, CacheSource, CacheScope, DurationMs, CreatedAt FROM UsageLogs WHERE 1=1";
        if (from.HasValue) sql += " AND CreatedAt >= @from";
        if (to.HasValue) sql += " AND CreatedAt <= @to";
        sql += " ORDER BY CreatedAt DESC LIMIT @take OFFSET @skip";
        using var cmd = new SqliteCommand(sql, c);
        if (from.HasValue) cmd.Parameters.AddWithValue("@from", from.Value.ToString("O"));
        if (to.HasValue) cmd.Parameters.AddWithValue("@to", to.Value.ToString("O"));
        cmd.Parameters.AddWithValue("@take", take);
        cmd.Parameters.AddWithValue("@skip", skip);
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(ReadRow(r));
        return list;
    }

    public IReadOnlyDictionary<string, decimal> GetTodayCostByProvider()
    {
        var startLocal = DateTime.Now.Date;
        var endLocal = startLocal.AddDays(1);
        var startUtc = startLocal.ToUniversalTime();
        var endUtc = endLocal.ToUniversalTime();
        var dict = new Dictionary<string, decimal>();
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand("SELECT ProviderId, SUM(Cost) FROM UsageLogs WHERE CreatedAt >= @start AND CreatedAt < @end GROUP BY ProviderId", c);
        cmd.Parameters.AddWithValue("@start", startUtc.ToString("O"));
        cmd.Parameters.AddWithValue("@end", endUtc.ToString("O"));
        using var r = cmd.ExecuteReader();
        while (r.Read())
            dict[r.GetString(0)] = (decimal)r.GetDouble(1);
        return dict;
    }

    public (decimal Cost, int RequestCount, long InputTokens, long OutputTokens) GetTodayStats()
    {
        var startLocal = DateTime.Now.Date;
        var endLocal = startLocal.AddDays(1);
        var startUtc = startLocal.ToUniversalTime();
        var endUtc = endLocal.ToUniversalTime();
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand(@"
            SELECT COALESCE(SUM(Cost),0), COUNT(*), COALESCE(SUM(InputTokens),0), COALESCE(SUM(OutputTokens),0)
            FROM UsageLogs WHERE CreatedAt >= @start AND CreatedAt < @end", c);
        cmd.Parameters.AddWithValue("@start", startUtc.ToString("O"));
        cmd.Parameters.AddWithValue("@end", endUtc.ToString("O"));
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return (0, 0, 0, 0);
        return ((decimal)r.GetDouble(0), r.GetInt32(1), r.GetInt64(2), r.GetInt64(3));
    }

    public (decimal Cost, int RequestCount, long InputTokens, long OutputTokens) GetStatsForRange(DateTime from, DateTime to)
    {
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand(@"
            SELECT COALESCE(SUM(Cost),0), COUNT(*), COALESCE(SUM(InputTokens),0), COALESCE(SUM(OutputTokens),0)
            FROM UsageLogs WHERE CreatedAt >= @from AND CreatedAt < @to", c);
        cmd.Parameters.AddWithValue("@from", from.ToString("O"));
        cmd.Parameters.AddWithValue("@to", to.ToString("O"));
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return (0, 0, 0, 0);
        return ((decimal)r.GetDouble(0), r.GetInt32(1), r.GetInt64(2), r.GetInt64(3));
    }

    /// <summary>当月各子 Key 的 Token 用量与费用（以系统本地时间的当月为准）</summary>
    public IReadOnlyDictionary<string, (long InputTokens, long OutputTokens, decimal Cost)> GetStatsBySubKeyForCurrentMonth()
    {
        var now = DateTime.Now;
        var startLocal = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Local);
        var endLocal = startLocal.AddMonths(1);
        var startUtc = startLocal.ToUniversalTime();
        var endUtc = endLocal.ToUniversalTime();
        var dict = new Dictionary<string, (long InputTokens, long OutputTokens, decimal Cost)>();
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand(@"
            SELECT SubKeyId, COALESCE(SUM(InputTokens),0), COALESCE(SUM(OutputTokens),0), COALESCE(SUM(Cost),0)
            FROM UsageLogs WHERE CreatedAt >= @start AND CreatedAt < @end GROUP BY SubKeyId", c);
        cmd.Parameters.AddWithValue("@start", startUtc.ToString("O"));
        cmd.Parameters.AddWithValue("@end", endUtc.ToString("O"));
        using var r = cmd.ExecuteReader();
        while (r.Read())
            dict[r.GetString(0)] = (InputTokens: r.GetInt64(1), OutputTokens: r.GetInt64(2), Cost: (decimal)r.GetDouble(3));
        return dict;
    }

    /// <summary>当月各子 Key 按服务商汇总费用（以系统本地时间的当月为准），用于分开显示不同 AI 商计费</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<(string ProviderId, decimal Cost)>> GetCostBySubKeyAndProviderForCurrentMonth()
    {
        var now = DateTime.Now;
        var startLocal = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Local);
        var endLocal = startLocal.AddMonths(1);
        var startUtc = startLocal.ToUniversalTime();
        var endUtc = endLocal.ToUniversalTime();
        var dict = new Dictionary<string, List<(string ProviderId, decimal Cost)>>();
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand(@"
            SELECT SubKeyId, ProviderId, COALESCE(SUM(Cost),0)
            FROM UsageLogs WHERE CreatedAt >= @start AND CreatedAt < @end
            GROUP BY SubKeyId, ProviderId", c);
        cmd.Parameters.AddWithValue("@start", startUtc.ToString("O"));
        cmd.Parameters.AddWithValue("@end", endUtc.ToString("O"));
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var subKeyId = r.GetString(0);
            var providerId = r.GetString(1);
            var cost = (decimal)r.GetDouble(2);
            if (cost <= 0) continue;
            if (!dict.TryGetValue(subKeyId, out var list))
            {
                list = new List<(string, decimal)>();
                dict[subKeyId] = list;
            }
            list.Add((providerId, cost));
        }
        return dict.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<(string, decimal)>)kv.Value.OrderByDescending(x => x.Cost).ToList());
    }

    /// <summary>当月各子 Key 按服务商汇总：Token 用量与费用，用于分别显示各 AI 商数据</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<(string ProviderId, long InputTokens, long OutputTokens, decimal Cost)>> GetStatsBySubKeyAndProviderForCurrentMonth()
    {
        var now = DateTime.Now;
        var startLocal = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Local);
        var endLocal = startLocal.AddMonths(1);
        var startUtc = startLocal.ToUniversalTime();
        var endUtc = endLocal.ToUniversalTime();
        var dict = new Dictionary<string, List<(string, long, long, decimal)>>();
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand(@"
            SELECT SubKeyId, ProviderId, COALESCE(SUM(InputTokens),0), COALESCE(SUM(OutputTokens),0), COALESCE(SUM(Cost),0)
            FROM UsageLogs WHERE CreatedAt >= @start AND CreatedAt < @end
            GROUP BY SubKeyId, ProviderId", c);
        cmd.Parameters.AddWithValue("@start", startUtc.ToString("O"));
        cmd.Parameters.AddWithValue("@end", endUtc.ToString("O"));
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var subKeyId = r.GetString(0);
            var providerId = r.GetString(1);
            var inputT = r.GetInt64(2);
            var outputT = r.GetInt64(3);
            var cost = (decimal)r.GetDouble(4);
            if (!dict.TryGetValue(subKeyId, out var list))
            {
                list = new List<(string, long, long, decimal)>();
                dict[subKeyId] = list;
            }
            list.Add((providerId, inputT, outputT, cost));
        }
        return dict.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<(string, long, long, decimal)>)kv.Value.OrderByDescending(x => x.Item4).ToList());
    }

    /// <summary>当月单一子 Key 按服务商汇总：仅查该子 Key，用于转发请求限额检查，避免全表汇总</summary>
    public IReadOnlyList<(string ProviderId, long InputTokens, long OutputTokens, decimal Cost)> GetStatsBySubKeyAndProviderForCurrentMonth(string subKeyId)
    {
        var now = DateTime.Now;
        var startLocal = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Local);
        var endLocal = startLocal.AddMonths(1);
        var startUtc = startLocal.ToUniversalTime();
        var endUtc = endLocal.ToUniversalTime();
        var list = new List<(string, long, long, decimal)>();
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand(@"
            SELECT ProviderId, COALESCE(SUM(InputTokens),0), COALESCE(SUM(OutputTokens),0), COALESCE(SUM(Cost),0)
            FROM UsageLogs WHERE SubKeyId = @sk AND CreatedAt >= @start AND CreatedAt < @end
            GROUP BY ProviderId", c);
        cmd.Parameters.AddWithValue("@sk", subKeyId);
        cmd.Parameters.AddWithValue("@start", startUtc.ToString("O"));
        cmd.Parameters.AddWithValue("@end", endUtc.ToString("O"));
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add((r.GetString(0), r.GetInt64(1), r.GetInt64(2), (decimal)r.GetDouble(3)));
        return list.OrderByDescending(x => x.Item4).ToList();
    }

    /// <summary>当日某子 Key 某服务商的 Token 用量（入+出），用于按服务商限额检查</summary>
    public long GetDailyTokenUsageBySubKeyAndProvider(string subKeyId, string providerId)
    {
        var startLocal = DateTime.Now.Date;
        var endLocal = startLocal.AddDays(1);
        var startUtc = startLocal.ToUniversalTime();
        var endUtc = endLocal.ToUniversalTime();
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand(@"
            SELECT COALESCE(SUM(InputTokens + OutputTokens), 0)
            FROM UsageLogs WHERE SubKeyId = @sk AND ProviderId = @p AND CreatedAt >= @start AND CreatedAt < @end", c);
        cmd.Parameters.AddWithValue("@sk", subKeyId);
        cmd.Parameters.AddWithValue("@p", providerId);
        cmd.Parameters.AddWithValue("@start", startUtc.ToString("O"));
        cmd.Parameters.AddWithValue("@end", endUtc.ToString("O"));
        var o = cmd.ExecuteScalar();
        return o != null && o != DBNull.Value ? Convert.ToInt64(o) : 0;
    }

    /// <summary>获取指定时间范围内的所有用量记录（用于图表）</summary>
    public IReadOnlyList<UsageLog> GetForRange(DateTime from, DateTime to)
    {
        var list = new List<UsageLog>();
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand(@"
            SELECT Id, SubKeyId, ProviderId, Model, InputTokens, OutputTokens, Cost, Status, CacheSource, CacheScope, DurationMs, CreatedAt 
            FROM UsageLogs WHERE CreatedAt >= @from AND CreatedAt < @to 
            ORDER BY CreatedAt", c);
        cmd.Parameters.AddWithValue("@from", from.ToString("O"));
        cmd.Parameters.AddWithValue("@to", to.ToString("O"));
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(ReadRow(r));
        return list;
    }

    public void Clear()
    {
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand("DELETE FROM UsageLogs", c);
        cmd.ExecuteNonQuery();
        UsageAdded?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>删除指定子 Key 的所有用量记录（用于该 Key 的用量归零）</summary>
    public void DeleteBySubKeyId(string subKeyId)
    {
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand("DELETE FROM UsageLogs WHERE SubKeyId = @id", c);
        cmd.Parameters.AddWithValue("@id", subKeyId);
        cmd.ExecuteNonQuery();
        UsageAdded?.Invoke(this, EventArgs.Empty);
    }

    private static UsageLog ReadRow(SqliteDataReader r)
    {
        var createdAt = DateTime.UtcNow;
        var createdAtStr = r.IsDBNull(11) ? null : r.GetString(11);
        if (!string.IsNullOrEmpty(createdAtStr) && DateTime.TryParse(createdAtStr, null, System.Globalization.DateTimeStyles.RoundtripKind, out var parsed))
            createdAt = parsed;
        return new UsageLog
        {
            Id = r.GetString(0),
            SubKeyId = r.GetString(1),
            ProviderId = r.GetString(2),
            Model = r.GetString(3),
            InputTokens = r.GetInt32(4),
            OutputTokens = r.GetInt32(5),
            Cost = (decimal)r.GetDouble(6),
            Status = r.GetString(7),
            CacheSource = r.IsDBNull(8) ? string.Empty : r.GetString(8),
            CacheScope = r.IsDBNull(9) ? string.Empty : r.GetString(9),
            DurationMs = r.GetInt64(10),
            CreatedAt = createdAt
        };
    }
}
