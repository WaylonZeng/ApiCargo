using ApiCargo.Models;
using Microsoft.Data.Sqlite;

namespace ApiCargo.Services;

public class RoutingLogRepository(DatabaseService db)
{
    private readonly string _conn = db.ConnectionString;

    public event EventHandler? RoutingAdded;

    public void Add(RoutingLog log)
    {
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand(@"
            INSERT INTO RoutingLogs (Id, TraceId, SubKeyId, RequestSummary, ClassifiedType, SelectedProviderId, CandidatesJson, LatencyMs, Success, CreatedAt)
            VALUES (@id, @traceId, @subKeyId, @requestSummary, @classifiedType, @selectedProviderId, @candidatesJson, @latencyMs, @success, @createdAt)", c);
        cmd.Parameters.AddWithValue("@id", log.Id);
        cmd.Parameters.AddWithValue("@traceId", log.TraceId ?? string.Empty);
        cmd.Parameters.AddWithValue("@subKeyId", log.SubKeyId);
        cmd.Parameters.AddWithValue("@requestSummary", log.RequestSummary ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@classifiedType", log.ClassifiedType);
        cmd.Parameters.AddWithValue("@selectedProviderId", log.SelectedProviderId);
        cmd.Parameters.AddWithValue("@candidatesJson", log.CandidatesJson ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@latencyMs", log.LatencyMs.HasValue ? log.LatencyMs.Value : (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@success", log.Success ? 1 : 0);
        cmd.Parameters.AddWithValue("@createdAt", log.CreatedAt.ToString("O"));
        cmd.ExecuteNonQuery();
        RoutingAdded?.Invoke(this, EventArgs.Empty);
    }

    public IReadOnlyList<RoutingLog> GetPaged(int skip, int take)
    {
        var list = new List<RoutingLog>();
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand(@"
            SELECT Id, TraceId, SubKeyId, RequestSummary, ClassifiedType, SelectedProviderId, CandidatesJson, LatencyMs, Success, CreatedAt
            FROM RoutingLogs
            ORDER BY CreatedAt DESC
            LIMIT @take OFFSET @skip", c);
        cmd.Parameters.AddWithValue("@take", take);
        cmd.Parameters.AddWithValue("@skip", skip);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new RoutingLog
            {
                Id = r.GetString(0),
                TraceId = r.IsDBNull(1) ? "" : r.GetString(1),
                SubKeyId = r.GetString(2),
                RequestSummary = r.IsDBNull(3) ? null : r.GetString(3),
                ClassifiedType = r.IsDBNull(4) ? "" : r.GetString(4),
                SelectedProviderId = r.IsDBNull(5) ? "" : r.GetString(5),
                CandidatesJson = r.IsDBNull(6) ? null : r.GetString(6),
                LatencyMs = r.IsDBNull(7) ? null : r.GetInt32(7),
                Success = !r.IsDBNull(8) && r.GetInt32(8) == 1,
                CreatedAt = r.IsDBNull(9) ? DateTime.UtcNow : DateTime.Parse(r.GetString(9)).ToUniversalTime()
            });
        }
        return list;
    }

    public IReadOnlyList<RoutingLog> GetByTraceId(string traceId, int take = 100)
    {
        var list = new List<RoutingLog>();
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand(@"
            SELECT Id, TraceId, SubKeyId, RequestSummary, ClassifiedType, SelectedProviderId, CandidatesJson, LatencyMs, Success, CreatedAt
            FROM RoutingLogs
            WHERE TraceId = @traceId
            ORDER BY CreatedAt ASC
            LIMIT @take", c);
        cmd.Parameters.AddWithValue("@traceId", traceId);
        cmd.Parameters.AddWithValue("@take", take);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new RoutingLog
            {
                Id = r.GetString(0),
                TraceId = r.IsDBNull(1) ? "" : r.GetString(1),
                SubKeyId = r.GetString(2),
                RequestSummary = r.IsDBNull(3) ? null : r.GetString(3),
                ClassifiedType = r.IsDBNull(4) ? "" : r.GetString(4),
                SelectedProviderId = r.IsDBNull(5) ? "" : r.GetString(5),
                CandidatesJson = r.IsDBNull(6) ? null : r.GetString(6),
                LatencyMs = r.IsDBNull(7) ? null : r.GetInt32(7),
                Success = !r.IsDBNull(8) && r.GetInt32(8) == 1,
                CreatedAt = r.IsDBNull(9) ? DateTime.UtcNow : DateTime.Parse(r.GetString(9)).ToUniversalTime()
            });
        }
        return list;
    }

    public void Clear()
    {
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand("DELETE FROM RoutingLogs", c);
        cmd.ExecuteNonQuery();
    }
}
