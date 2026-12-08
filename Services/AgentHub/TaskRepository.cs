using System.Data;
using Microsoft.Data.Sqlite;

namespace ApiCargo.Services.AgentHub;

/// <summary>
/// 任务数据库操作
/// </summary>
public class TaskRepository
{
    private readonly string _connectionString;

    public TaskRepository(DatabaseService database)
    {
        _connectionString = database.ConnectionString;
    }

    public void CreateTask(TaskDto task)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            INSERT INTO Tasks (TaskId, Status, Priority, Payload, Result, CreatedAt, AssignedAgentId, CompletedAt)
            VALUES (@TaskId, @Status, @Priority, @Payload, @Result, @CreatedAt, @AssignedAgentId, @CompletedAt)
        ";
        cmd.Parameters.AddWithValue("@TaskId", task.TaskId);
        cmd.Parameters.AddWithValue("@Status", task.Status);
        cmd.Parameters.AddWithValue("@Priority", task.Priority);
        cmd.Parameters.AddWithValue("@Payload", task.Payload ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@Result", task.Result ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@CreatedAt", task.CreatedAt);
        cmd.Parameters.AddWithValue("@AssignedAgentId", task.AssignedAgentId ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@CompletedAt", task.CompletedAt ?? (object)DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public bool TryAssignPendingTask(string taskId, string agentId)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            UPDATE Tasks
            SET AssignedAgentId = @AgentId, Status = 'assigned'
            WHERE TaskId = @TaskId AND Status = 'pending'
        ";
        cmd.Parameters.AddWithValue("@TaskId", taskId);
        cmd.Parameters.AddWithValue("@AgentId", agentId);
        return cmd.ExecuteNonQuery() == 1;
    }

    public TaskDto? GetTask(string taskId)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM Tasks WHERE TaskId = @TaskId";
        cmd.Parameters.AddWithValue("@TaskId", taskId);
        using var reader = cmd.ExecuteReader();
        if (reader.Read())
        {
            return MapTask(reader);
        }
        return null;
    }

    public IReadOnlyList<TaskDto> GetAllTasks(int limit = 100)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM Tasks ORDER BY CreatedAt DESC LIMIT @Limit";
        cmd.Parameters.AddWithValue("@Limit", limit);
        var tasks = new List<TaskDto>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            tasks.Add(MapTask(reader));
        }
        return tasks;
    }

    public IReadOnlyList<TaskDto> GetTasksByStatus(string status, int limit = 100)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM Tasks WHERE Status = @Status ORDER BY CreatedAt DESC LIMIT @Limit";
        cmd.Parameters.AddWithValue("@Status", status);
        cmd.Parameters.AddWithValue("@Limit", limit);
        var tasks = new List<TaskDto>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            tasks.Add(MapTask(reader));
        }
        return tasks;
    }

    public IReadOnlyList<TaskDto> GetTasksByAgent(string agentId, int limit = 100)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM Tasks WHERE AssignedAgentId = @AgentId ORDER BY CreatedAt DESC LIMIT @Limit";
        cmd.Parameters.AddWithValue("@AgentId", agentId);
        cmd.Parameters.AddWithValue("@Limit", limit);
        var tasks = new List<TaskDto>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            tasks.Add(MapTask(reader));
        }
        return tasks;
    }

    public void UpdateTaskStatus(string taskId, string status, string? result = null)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            UPDATE Tasks 
            SET Status = @Status, Result = @Result, CompletedAt = @CompletedAt
            WHERE TaskId = @TaskId
        ";
        cmd.Parameters.AddWithValue("@TaskId", taskId);
        cmd.Parameters.AddWithValue("@Status", status);
        cmd.Parameters.AddWithValue("@Result", result ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@CompletedAt", status is "completed" or "failed" ? DateTime.UtcNow.ToString("o") : (object)DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public void AssignTask(string taskId, string agentId)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE Tasks SET AssignedAgentId = @AgentId, Status = 'assigned' WHERE TaskId = @TaskId";
        cmd.Parameters.AddWithValue("@TaskId", taskId);
        cmd.Parameters.AddWithValue("@AgentId", agentId);
        cmd.ExecuteNonQuery();
    }

    public TaskDto? GetNextPendingTask()
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM Tasks WHERE Status = 'pending' ORDER BY Priority DESC, CreatedAt ASC LIMIT 1";
        using var reader = cmd.ExecuteReader();
        if (reader.Read())
        {
            return MapTask(reader);
        }
        return null;
    }

    public int GetPendingCount()
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM Tasks WHERE Status = 'pending'";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    private static TaskDto MapTask(IDataRecord reader)
    {
        return new TaskDto
        {
            TaskId = reader.GetString(reader.GetOrdinal("TaskId")),
            Status = reader.GetString(reader.GetOrdinal("Status")),
            Priority = reader.GetInt32(reader.GetOrdinal("Priority")),
            Payload = reader.IsDBNull(reader.GetOrdinal("Payload")) ? null : reader.GetString(reader.GetOrdinal("Payload")),
            Result = reader.IsDBNull(reader.GetOrdinal("Result")) ? null : reader.GetString(reader.GetOrdinal("Result")),
            CreatedAt = reader.GetString(reader.GetOrdinal("CreatedAt")),
            AssignedAgentId = reader.IsDBNull(reader.GetOrdinal("AssignedAgentId")) ? null : reader.GetString(reader.GetOrdinal("AssignedAgentId")),
            CompletedAt = reader.IsDBNull(reader.GetOrdinal("CompletedAt")) ? null : reader.GetString(reader.GetOrdinal("CompletedAt"))
        };
    }
}

public class TaskDto
{
    public string TaskId { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Status { get; set; } = "pending";
    public int Priority { get; set; }
    public string? Payload { get; set; }
    public string? Result { get; set; }
    public string CreatedAt { get; set; } = DateTime.UtcNow.ToString("o");
    public string? AssignedAgentId { get; set; }
    public string? CompletedAt { get; set; }
}
