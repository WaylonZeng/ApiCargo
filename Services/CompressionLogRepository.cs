using ApiCargo.Models;
using Microsoft.Data.Sqlite;

namespace ApiCargo.Services;

public class CompressionLogRepository(DatabaseService db)
{
    private readonly string _conn = db.ConnectionString;

    public event EventHandler? CompressionAdded;

    public void Add(CompressionLog log)
    {
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand(@"
            INSERT INTO CompressionLogs (
                Id, SubKeyId, ProviderId, RequestedModel, ActualModel, Decision, WasCompressed, IsStreaming,
                ReferencesUsed, OriginalEstimatedTokens, CompressedEstimatedTokens, ActualPromptTokens,
                ActualCompletionTokens, ActualTotalTokens, EstimatedSavedTokens, ActualSavedTokens,
                EstimationDriftTokens, DurationMs, Success, Status, CreatedAt
            )
            VALUES (
                @id, @subKeyId, @providerId, @requestedModel, @actualModel, @decision, @wasCompressed, @isStreaming,
                @referencesUsed, @originalEstimatedTokens, @compressedEstimatedTokens, @actualPromptTokens,
                @actualCompletionTokens, @actualTotalTokens, @estimatedSavedTokens, @actualSavedTokens,
                @estimationDriftTokens, @durationMs, @success, @status, @createdAt
            )", c);
        cmd.Parameters.AddWithValue("@id", log.Id);
        cmd.Parameters.AddWithValue("@subKeyId", log.SubKeyId);
        cmd.Parameters.AddWithValue("@providerId", log.ProviderId);
        cmd.Parameters.AddWithValue("@requestedModel", log.RequestedModel);
        cmd.Parameters.AddWithValue("@actualModel", log.ActualModel);
        cmd.Parameters.AddWithValue("@decision", log.Decision);
        cmd.Parameters.AddWithValue("@wasCompressed", log.WasCompressed ? 1 : 0);
        cmd.Parameters.AddWithValue("@isStreaming", log.IsStreaming ? 1 : 0);
        cmd.Parameters.AddWithValue("@referencesUsed", log.ReferencesUsed);
        cmd.Parameters.AddWithValue("@originalEstimatedTokens", log.OriginalEstimatedTokens);
        cmd.Parameters.AddWithValue("@compressedEstimatedTokens", log.CompressedEstimatedTokens ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@actualPromptTokens", log.ActualPromptTokens ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@actualCompletionTokens", log.ActualCompletionTokens ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@actualTotalTokens", log.ActualTotalTokens ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@estimatedSavedTokens", log.EstimatedSavedTokens ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@actualSavedTokens", log.ActualSavedTokens ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@estimationDriftTokens", log.EstimationDriftTokens ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@durationMs", log.DurationMs);
        cmd.Parameters.AddWithValue("@success", log.Success ? 1 : 0);
        cmd.Parameters.AddWithValue("@status", log.Status);
        cmd.Parameters.AddWithValue("@createdAt", log.CreatedAt.ToString("O"));
        cmd.ExecuteNonQuery();
        CompressionAdded?.Invoke(this, EventArgs.Empty);
    }

    public IReadOnlyList<CompressionLog> GetPaged(int skip, int take)
    {
        var list = new List<CompressionLog>();
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand(@"
            SELECT Id, SubKeyId, ProviderId, RequestedModel, ActualModel, Decision, WasCompressed, IsStreaming,
                   ReferencesUsed, OriginalEstimatedTokens, CompressedEstimatedTokens, ActualPromptTokens,
                   ActualCompletionTokens, ActualTotalTokens, EstimatedSavedTokens, ActualSavedTokens,
                   EstimationDriftTokens, DurationMs, Success, Status, CreatedAt
            FROM CompressionLogs
            ORDER BY CreatedAt DESC
            LIMIT @take OFFSET @skip", c);
        cmd.Parameters.AddWithValue("@take", take);
        cmd.Parameters.AddWithValue("@skip", skip);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new CompressionLog
            {
                Id = r.GetString(0),
                SubKeyId = r.GetString(1),
                ProviderId = r.GetString(2),
                RequestedModel = r.IsDBNull(3) ? "" : r.GetString(3),
                ActualModel = r.IsDBNull(4) ? "" : r.GetString(4),
                Decision = r.IsDBNull(5) ? "" : r.GetString(5),
                WasCompressed = !r.IsDBNull(6) && r.GetInt32(6) == 1,
                IsStreaming = !r.IsDBNull(7) && r.GetInt32(7) == 1,
                ReferencesUsed = r.IsDBNull(8) ? 0 : r.GetInt32(8),
                OriginalEstimatedTokens = r.IsDBNull(9) ? 0 : r.GetInt32(9),
                CompressedEstimatedTokens = r.IsDBNull(10) ? null : r.GetInt32(10),
                ActualPromptTokens = r.IsDBNull(11) ? null : r.GetInt32(11),
                ActualCompletionTokens = r.IsDBNull(12) ? null : r.GetInt32(12),
                ActualTotalTokens = r.IsDBNull(13) ? null : r.GetInt32(13),
                EstimatedSavedTokens = r.IsDBNull(14) ? null : r.GetInt32(14),
                ActualSavedTokens = r.IsDBNull(15) ? null : r.GetInt32(15),
                EstimationDriftTokens = r.IsDBNull(16) ? null : r.GetInt32(16),
                DurationMs = r.IsDBNull(17) ? 0 : r.GetInt64(17),
                Success = !r.IsDBNull(18) && r.GetInt32(18) == 1,
                Status = r.IsDBNull(19) ? "unknown" : r.GetString(19),
                CreatedAt = r.IsDBNull(20) ? DateTime.UtcNow : DateTime.Parse(r.GetString(20)).ToUniversalTime()
            });
        }

        return list;
    }

    public void Clear()
    {
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand("DELETE FROM CompressionLogs", c);
        cmd.ExecuteNonQuery();
    }
}
