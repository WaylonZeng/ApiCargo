namespace ApiCargo.Models;

public class ProjectRecord
{
    public string ProjectId { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = "";
    public string Goal { get; set; } = "";
    public string Description { get; set; } = "";
    public string Status { get; set; } = "planning";
    public string Owner { get; set; } = "";
    public int Priority { get; set; }
    public string MainAgentId { get; set; } = "";
    public int TotalProgress { get; set; }
    public string BlockerSummary { get; set; } = "";
    public string StrategyProfileJson { get; set; } = "";
    public string WorkspacePath { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class AgentNodeRecord
{
    public string AgentId { get; set; } = Guid.NewGuid().ToString();
    public string ProjectId { get; set; } = "";
    public string ParentAgentId { get; set; } = "";
    public string AgentName { get; set; } = "";
    public string AgentRole { get; set; } = "";
    public string AgentType { get; set; } = "custom";
    public string Status { get; set; } = "idle";
    public string SubKeyId { get; set; } = "";
    public string ToolBindingJson { get; set; } = "";
    public string ModelPolicyJson { get; set; } = "";
    public int ProgressPercent { get; set; }
    public string CurrentTaskId { get; set; } = "";
    public string LastHeartbeat { get; set; } = "";
    public int SortOrder { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class AgentKeyBindingRecord
{
    public string BindingId { get; set; } = Guid.NewGuid().ToString();
    public string ProjectId { get; set; } = "";
    public string AgentId { get; set; } = "";
    public string SubKeyId { get; set; } = "";
    public string AllowedProvidersRaw { get; set; } = "";
    public string AllowedModelsRaw { get; set; } = "";
    public decimal BudgetLimit { get; set; }
    public string RateLimitProfileJson { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class TaskItemRecord
{
    public string TaskId { get; set; } = Guid.NewGuid().ToString();
    public string ProjectId { get; set; } = "";
    public string AgentId { get; set; } = "";
    public string ParentTaskId { get; set; } = "";
    public string Title { get; set; } = "";
    public string Goal { get; set; } = "";
    public string TaskType { get; set; } = "custom";
    public string Status { get; set; } = "todo";
    public int Priority { get; set; }
    public int ProgressPercent { get; set; }
    public string BlockedByTaskIdsJson { get; set; } = "[]";
    public string ResultSummary { get; set; } = "";
    public string StartedAt { get; set; } = "";
    public string CompletedAt { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class ToolEndpointRecord
{
    public string ToolId { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = "";
    public string ToolType { get; set; } = "custom";
    public string LocationType { get; set; } = "local";
    public string Endpoint { get; set; } = "";
    public string AuthMode { get; set; } = "";
    public string CapabilitiesRaw { get; set; } = "";
    public string Status { get; set; } = "offline";
    public string LastSeenAt { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class ProjectEventRecord
{
    public string EventId { get; set; } = Guid.NewGuid().ToString();
    public string ProjectId { get; set; } = "";
    public string AgentId { get; set; } = "";
    public string TaskId { get; set; } = "";
    public string EventType { get; set; } = "";
    public string EventSummary { get; set; } = "";
    public string EventPayloadJson { get; set; } = "{}";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
