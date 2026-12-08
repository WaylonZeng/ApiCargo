using System.Collections.Concurrent;
using System.Data;
using Microsoft.Data.Sqlite;
using Timer = System.Threading.Timer;

namespace ApiCargo.Services.AgentHub;

/// <summary>
/// Agent 注册管理
/// </summary>
public class AgentRegistry
{
    private readonly string _connectionString;
    private readonly ConcurrentDictionary<string, AgentDto> _cache = new();
    private readonly Timer _cleanupTimer;

    public AgentRegistry(DatabaseService database)
    {
        _connectionString = database.ConnectionString;
        LoadAllAgents();
        // 每 30 秒清理一次过期 agent（超过 90 秒无心跳）
        _cleanupTimer = new Timer(CleanupExpiredAgents, null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
    }

    private void LoadAllAgents()
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM Agents";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var agent = MapAgent(reader);
            _cache[agent.Id] = agent;
        }
    }

    public AgentDto RegisterAgent(string id, string name, string? capabilities = null)
    {
        var now = DateTime.UtcNow.ToString("o");
        var existing = _cache.TryGetValue(id, out var cached) ? cached : null;

        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            INSERT INTO Agents (Id, Name, Status, Capabilities, LastHeartbeat, ActiveTasks, CreatedAt)
            VALUES (@Id, @Name, @Status, @Capabilities, @LastHeartbeat, @ActiveTasks, @CreatedAt)
            ON CONFLICT(Id) DO UPDATE SET
                Name = excluded.Name,
                Status = excluded.Status,
                Capabilities = excluded.Capabilities,
                LastHeartbeat = excluded.LastHeartbeat
        ";
        cmd.Parameters.AddWithValue("@Id", id);
        cmd.Parameters.AddWithValue("@Name", name);
        cmd.Parameters.AddWithValue("@Status", "online");
        cmd.Parameters.AddWithValue("@Capabilities", capabilities ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@LastHeartbeat", now);
        cmd.Parameters.AddWithValue("@ActiveTasks", existing?.ActiveTasks ?? 0);
        cmd.Parameters.AddWithValue("@CreatedAt", existing?.CreatedAt ?? now);
        cmd.ExecuteNonQuery();

        var agent = new AgentDto
        {
            Id = id,
            Name = name,
            Status = "online",
            Capabilities = capabilities,
            LastHeartbeat = now,
            ActiveTasks = existing?.ActiveTasks ?? 0,
            CreatedAt = existing?.CreatedAt ?? now
        };
        _cache[id] = agent;
        return agent;
    }

    public bool Heartbeat(string id)
    {
        if (!_cache.ContainsKey(id))
        {
            // Agent 未注册，拒绝心跳
            return false;
        }

        var now = DateTime.UtcNow.ToString("o");

        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE Agents SET Status = 'online', LastHeartbeat = @LastHeartbeat WHERE Id = @Id";
        cmd.Parameters.AddWithValue("@LastHeartbeat", now);
        cmd.Parameters.AddWithValue("@Id", id);
        if (cmd.ExecuteNonQuery() == 0)
            return false;

        if (_cache.TryGetValue(id, out var agent))
        {
            agent.Status = "online";
            agent.LastHeartbeat = now;
        }

        return true;
    }

    public void UnregisterAgent(string id)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM Agents WHERE Id = @Id";
        cmd.Parameters.AddWithValue("@Id", id);
        cmd.ExecuteNonQuery();
        _cache.TryRemove(id, out _);
    }

    public AgentDto? GetAgent(string id)
    {
        return _cache.TryGetValue(id, out var agent) ? agent : null;
    }

    public IReadOnlyList<AgentDto> GetAllAgents()
    {
        return _cache.Values.ToList();
    }

    public IReadOnlyList<AgentDto> GetOnlineAgents()
    {
        return _cache.Values.Where(a => a.Status == "online").ToList();
    }

    public void UpdateActiveTasks(string agentId, int delta)
    {
        if (_cache.TryGetValue(agentId, out var agent))
        {
            agent.ActiveTasks = Math.Max(0, agent.ActiveTasks + delta);
            using var conn = new SqliteConnection(_connectionString);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE Agents SET ActiveTasks = @ActiveTasks WHERE Id = @Id";
            cmd.Parameters.AddWithValue("@ActiveTasks", agent.ActiveTasks);
            cmd.Parameters.AddWithValue("@Id", agentId);
            cmd.ExecuteNonQuery();
        }
    }

    private void CleanupExpiredAgents(object? state)
    {
        var threshold = DateTime.UtcNow.AddSeconds(-90);
        var expiredIds = _cache.Values
            .Where(a => string.IsNullOrEmpty(a.LastHeartbeat) || 
                        DateTime.TryParse(a.LastHeartbeat, out var hb) && hb < threshold)
            .Select(a => a.Id)
            .ToList();

        foreach (var id in expiredIds)
        {
            if (_cache.TryGetValue(id, out var agent))
            {
                agent.Status = "offline";
            }
        }

        if (expiredIds.Count > 0)
        {
            using var conn = new SqliteConnection(_connectionString);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE Agents SET Status = 'offline' WHERE Id IN (" + 
                              string.Join(",", expiredIds.Select((_, i) => "@id" + i)) + ")";
            for (int i = 0; i < expiredIds.Count; i++)
            {
                cmd.Parameters.AddWithValue("@id" + i, expiredIds[i]);
            }
            cmd.ExecuteNonQuery();
        }
    }

    private static AgentDto MapAgent(IDataRecord reader)
    {
        return new AgentDto
        {
            Id = reader.GetString(reader.GetOrdinal("Id")),
            Name = reader.GetString(reader.GetOrdinal("Name")),
            Status = reader.GetString(reader.GetOrdinal("Status")),
            Capabilities = reader.IsDBNull(reader.GetOrdinal("Capabilities")) ? null : reader.GetString(reader.GetOrdinal("Capabilities")),
            LastHeartbeat = reader.IsDBNull(reader.GetOrdinal("LastHeartbeat")) ? null : reader.GetString(reader.GetOrdinal("LastHeartbeat")),
            ActiveTasks = reader.GetInt32(reader.GetOrdinal("ActiveTasks")),
            CreatedAt = reader.IsDBNull(reader.GetOrdinal("CreatedAt")) ? null : reader.GetString(reader.GetOrdinal("CreatedAt"))
        };
    }
}

public class AgentDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Status { get; set; } = "offline";
    public string? Capabilities { get; set; }
    public string? LastHeartbeat { get; set; }
    public int ActiveTasks { get; set; }
    public string? CreatedAt { get; set; }
}
