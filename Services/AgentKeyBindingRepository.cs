using ApiCargo.Models;
using Microsoft.Data.Sqlite;

namespace ApiCargo.Services;

public class AgentKeyBindingRepository(DatabaseService db)
{
    private readonly string _conn = db.ConnectionString;

    public void Save(AgentKeyBindingRecord binding)
    {
        using var conn = new SqliteConnection(_conn);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            INSERT OR REPLACE INTO AgentKeyBindings
            (BindingId, ProjectId, AgentId, SubKeyId, AllowedProvidersRaw, AllowedModelsRaw, BudgetLimit, RateLimitProfileJson, CreatedAt)
            VALUES
            (@BindingId, @ProjectId, @AgentId, @SubKeyId, @AllowedProvidersRaw, @AllowedModelsRaw, @BudgetLimit, @RateLimitProfileJson, @CreatedAt)";
        cmd.Parameters.AddWithValue("@BindingId", binding.BindingId);
        cmd.Parameters.AddWithValue("@ProjectId", binding.ProjectId);
        cmd.Parameters.AddWithValue("@AgentId", binding.AgentId);
        cmd.Parameters.AddWithValue("@SubKeyId", binding.SubKeyId);
        cmd.Parameters.AddWithValue("@AllowedProvidersRaw", binding.AllowedProvidersRaw);
        cmd.Parameters.AddWithValue("@AllowedModelsRaw", binding.AllowedModelsRaw);
        cmd.Parameters.AddWithValue("@BudgetLimit", binding.BudgetLimit);
        cmd.Parameters.AddWithValue("@RateLimitProfileJson", binding.RateLimitProfileJson);
        cmd.Parameters.AddWithValue("@CreatedAt", binding.CreatedAt.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyList<AgentKeyBindingRecord> GetByProjectId(string projectId)
    {
        var list = new List<AgentKeyBindingRecord>();
        using var conn = new SqliteConnection(_conn);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT BindingId, ProjectId, AgentId, SubKeyId, AllowedProvidersRaw, AllowedModelsRaw, BudgetLimit, RateLimitProfileJson, CreatedAt FROM AgentKeyBindings WHERE ProjectId = @ProjectId ORDER BY CreatedAt ASC";
        cmd.Parameters.AddWithValue("@ProjectId", projectId);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new AgentKeyBindingRecord
            {
                BindingId = reader.GetString(0),
                ProjectId = reader.GetString(1),
                AgentId = reader.GetString(2),
                SubKeyId = reader.GetString(3),
                AllowedProvidersRaw = reader.GetString(4),
                AllowedModelsRaw = reader.GetString(5),
                BudgetLimit = reader.IsDBNull(6) ? 0m : Convert.ToDecimal(reader.GetDouble(6)),
                RateLimitProfileJson = reader.GetString(7),
                CreatedAt = DateTime.Parse(reader.GetString(8)).ToUniversalTime()
            });
        }
        return list;
    }

    public IReadOnlyList<AgentKeyBindingRecord> GetAll()
    {
        var list = new List<AgentKeyBindingRecord>();
        using var conn = new SqliteConnection(_conn);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT BindingId, ProjectId, AgentId, SubKeyId, AllowedProvidersRaw, AllowedModelsRaw, BudgetLimit, RateLimitProfileJson, CreatedAt FROM AgentKeyBindings ORDER BY CreatedAt ASC";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new AgentKeyBindingRecord
            {
                BindingId = reader.GetString(0),
                ProjectId = reader.GetString(1),
                AgentId = reader.GetString(2),
                SubKeyId = reader.GetString(3),
                AllowedProvidersRaw = reader.GetString(4),
                AllowedModelsRaw = reader.GetString(5),
                BudgetLimit = reader.IsDBNull(6) ? 0m : Convert.ToDecimal(reader.GetDouble(6)),
                RateLimitProfileJson = reader.GetString(7),
                CreatedAt = DateTime.Parse(reader.GetString(8)).ToUniversalTime()
            });
        }
        return list;
    }

    public void DeleteByProjectId(string projectId)
    {
        using var conn = new SqliteConnection(_conn);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM AgentKeyBindings WHERE ProjectId = @ProjectId";
        cmd.Parameters.AddWithValue("@ProjectId", projectId);
        cmd.ExecuteNonQuery();
    }
}
