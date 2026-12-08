using Microsoft.Data.Sqlite;

namespace ApiCargo.Services;

/// <summary>记忆库侧车（嵌入 / 调度员）token 统计，与代理子 Key 用量分离。</summary>
public sealed class MemoryBankSidecarStatsRepository
{
    private readonly string _conn;

    public MemoryBankSidecarStatsRepository(DatabaseService db) => _conn = db.ConnectionString;

    public void AddEmbedding(int promptTokens)
    {
        promptTokens = Math.Max(0, promptTokens);
        using var c = Open();
        EnsureRow(c);
        using var cmd = c.CreateCommand();
        cmd.CommandText = @"
            UPDATE MemoryBankSidecarStats
            SET EmbedCalls = EmbedCalls + 1,
                EmbedPromptTokens = EmbedPromptTokens + @p
            WHERE Id = 1";
        cmd.Parameters.AddWithValue("@p", promptTokens);
        cmd.ExecuteNonQuery();
    }

    public void AddDispatcher(int promptTokens, int completionTokens)
    {
        promptTokens = Math.Max(0, promptTokens);
        completionTokens = Math.Max(0, completionTokens);
        using var c = Open();
        EnsureRow(c);
        using var cmd = c.CreateCommand();
        cmd.CommandText = @"
            UPDATE MemoryBankSidecarStats
            SET DispatchCalls = DispatchCalls + 1,
                DispatchPromptTokens = DispatchPromptTokens + @p,
                DispatchCompletionTokens = DispatchCompletionTokens + @c
            WHERE Id = 1";
        cmd.Parameters.AddWithValue("@p", promptTokens);
        cmd.Parameters.AddWithValue("@c", completionTokens);
        cmd.ExecuteNonQuery();
    }

    public MemoryBankSidecarTotals GetTotals()
    {
        using var c = Open();
        EnsureRow(c);
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT EmbedCalls, EmbedPromptTokens, DispatchCalls, DispatchPromptTokens, DispatchCompletionTokens FROM MemoryBankSidecarStats WHERE Id = 1";
        using var r = cmd.ExecuteReader();
        if (!r.Read())
            return default;
        return new MemoryBankSidecarTotals(
            r.GetInt64(0),
            r.GetInt64(1),
            r.GetInt64(2),
            r.GetInt64(3),
            r.GetInt64(4));
    }

    private SqliteConnection Open()
    {
        var c = new SqliteConnection(_conn);
        c.Open();
        return c;
    }

    private static void EnsureRow(SqliteConnection c)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT OR IGNORE INTO MemoryBankSidecarStats (Id) VALUES (1)";
        cmd.ExecuteNonQuery();
    }
}

public readonly record struct MemoryBankSidecarTotals(
    long EmbedCalls,
    long EmbedPromptTokens,
    long DispatchCalls,
    long DispatchPromptTokens,
    long DispatchCompletionTokens);
