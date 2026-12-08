using System.Text.Json;

namespace ApiCargo.Services.AgentHub;

/// <summary>
/// @mention 智能路由
/// </summary>
public class MentionRouter
{
    private readonly AgentRegistry _agentRegistry;
    private readonly TaskScheduler _taskScheduler;

    public MentionRouter(AgentRegistry agentRegistry, TaskScheduler taskScheduler)
    {
        _agentRegistry = agentRegistry;
        _taskScheduler = taskScheduler;
    }

    /// <summary>
    /// 处理@mention 请求，路由到合适的 Agent
    /// </summary>
    /// <param name="mention">被提及的 agent 名称或能力</param>
    /// <param name="query">用户查询内容</param>
    /// <returns>路由结果</returns>
    public MentionResult Route(string mention, string query)
    {
        // 1. 尝试精确匹配 agent 名称
        var agents = _agentRegistry.GetAllAgents();
        var targetAgent = agents.FirstOrDefault(a => 
            a.Name.Equals(mention, StringComparison.OrdinalIgnoreCase) ||
            a.Id.Equals(mention, StringComparison.OrdinalIgnoreCase));

        if (targetAgent != null && targetAgent.Status == "online")
        {
            var taskId = _taskScheduler.SubmitTask(query, priority: 1, targetAgentId: targetAgent.Id);
            return new MentionResult
            {
                Success = true,
                RoutedTo = targetAgent.Id,
                RoutedToName = targetAgent.Name,
                TaskId = taskId,
                Message = $"Task routed to {targetAgent.Name}"
            };
        }

        // 2. 尝试匹配 agent 能力（capabilities）
        if (!string.IsNullOrEmpty(mention))
        {
            var capableAgents = agents.Where(a => 
                a.Status == "online" && 
                !string.IsNullOrEmpty(a.Capabilities) &&
                a.Capabilities.Contains(mention, StringComparison.OrdinalIgnoreCase))
                .OrderBy(a => a.ActiveTasks)
                .ToList();

            if (capableAgents.Count > 0)
            {
                var selected = capableAgents[0];
                var taskId = _taskScheduler.SubmitTask(query, priority: 1, targetAgentId: selected.Id);
                return new MentionResult
                {
                    Success = true,
                    RoutedTo = selected.Id,
                    RoutedToName = selected.Name,
                    TaskId = taskId,
                    Message = $"Task routed to {selected.Name} (capability match)"
                };
            }
        }

        // 3. 无匹配，返回错误
        return new MentionResult
        {
            Success = false,
            Message = $"No online agent found for '@{mention}'"
        };
    }
}

public class MentionResult
{
    public bool Success { get; set; }
    public string? RoutedTo { get; set; }
    public string? RoutedToName { get; set; }
    public string? TaskId { get; set; }
    public string Message { get; set; } = "";
}
