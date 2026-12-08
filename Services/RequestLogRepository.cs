using ApiCargo.Models;
using Microsoft.Data.Sqlite;

namespace ApiCargo.Services;

public class RequestLogRepository
{
    private readonly string _conn;

    public RequestLogRepository(DatabaseService db) => _conn = db.ConnectionString;

    public event EventHandler? RequestAdded;

    public void Add(RequestLog log)
    {
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand(@"
            INSERT INTO RequestLogs (Id, TraceId, SubKeyId, ProviderId, Model, Status, RetryCount, FallbackUsed, CacheSource, CacheScope, DurationMs, Cost, CreatedAt)
            VALUES (@id, @traceId, @subKeyId, @providerId, @model, @status, @retryCount, @fallbackUsed, @cacheSource, @cacheScope, @durationMs, @cost, @createdAt)", c);
        cmd.Parameters.AddWithValue("@id", log.Id);
        cmd.Parameters.AddWithValue("@traceId", log.TraceId ?? string.Empty);
        cmd.Parameters.AddWithValue("@subKeyId", log.SubKeyId);
        cmd.Parameters.AddWithValue("@providerId", log.ProviderId);
        cmd.Parameters.AddWithValue("@model", log.Model);
        cmd.Parameters.AddWithValue("@status", log.Status);
        cmd.Parameters.AddWithValue("@retryCount", log.RetryCount);
        cmd.Parameters.AddWithValue("@fallbackUsed", log.FallbackUsed ? 1 : 0);
        cmd.Parameters.AddWithValue("@cacheSource", log.CacheSource ?? string.Empty);
        cmd.Parameters.AddWithValue("@cacheScope", log.CacheScope ?? string.Empty);
        cmd.Parameters.AddWithValue("@durationMs", log.DurationMs);
        cmd.Parameters.AddWithValue("@cost", log.Cost);
        cmd.Parameters.AddWithValue("@createdAt", log.CreatedAt.ToString("O"));
        cmd.ExecuteNonQuery();
        RequestAdded?.Invoke(this, EventArgs.Empty);
    }

    public IReadOnlyList<RequestLog> GetPaged(int skip, int take)
    {
        var list = new List<RequestLog>();
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand(@"
            SELECT Id, TraceId, SubKeyId, ProviderId, Model, Status, RetryCount, FallbackUsed, CacheSource, CacheScope, DurationMs, Cost, CreatedAt
            FROM RequestLogs
            ORDER BY CreatedAt DESC
            LIMIT @take OFFSET @skip", c);
        cmd.Parameters.AddWithValue("@take", take);
        cmd.Parameters.AddWithValue("@skip", skip);
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(ReadRow(r));
        return list;
    }

    public IReadOnlyList<RequestLog> GetByTraceId(string traceId, int take = 100)
    {
        var list = new List<RequestLog>();
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand(@"
            SELECT Id, TraceId, SubKeyId, ProviderId, Model, Status, RetryCount, FallbackUsed, CacheSource, CacheScope, DurationMs, Cost, CreatedAt
            FROM RequestLogs
            WHERE TraceId = @traceId
            ORDER BY CreatedAt ASC
            LIMIT @take", c);
        cmd.Parameters.AddWithValue("@traceId", traceId);
        cmd.Parameters.AddWithValue("@take", take);
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(ReadRow(r));
        return list;
    }

    public void Clear()
    {
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand("DELETE FROM RequestLogs", c);
        cmd.ExecuteNonQuery();
        RequestAdded?.Invoke(this, EventArgs.Empty);
    }

    private static RequestLog ReadRow(SqliteDataReader r)
    {
        var createdAt = DateTime.UtcNow;
        var createdAtStr = r.IsDBNull(12) ? null : r.GetString(12);
        if (!string.IsNullOrEmpty(createdAtStr) &&
            DateTime.TryParse(createdAtStr, null, System.Globalization.DateTimeStyles.RoundtripKind, out var parsed))
        {
            createdAt = parsed;
        }

        return new RequestLog
        {
            Id = r.GetString(0),
            TraceId = r.IsDBNull(1) ? string.Empty : r.GetString(1),
            SubKeyId = r.GetString(2),
            ProviderId = r.GetString(3),
            Model = r.GetString(4),
            Status = r.GetString(5),
            RetryCount = r.IsDBNull(6) ? 0 : r.GetInt32(6),
            FallbackUsed = !r.IsDBNull(7) && r.GetInt32(7) == 1,
            CacheSource = r.IsDBNull(8) ? string.Empty : r.GetString(8),
            CacheScope = r.IsDBNull(9) ? string.Empty : r.GetString(9),
            DurationMs = r.GetInt64(10),
            Cost = (decimal)r.GetDouble(11),
            CreatedAt = createdAt
        };
    }
}
