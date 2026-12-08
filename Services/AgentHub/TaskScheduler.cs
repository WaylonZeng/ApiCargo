using System.Collections.Concurrent;
using Timer = System.Threading.Timer;

namespace ApiCargo.Services.AgentHub;

/// <summary>
/// 任务调度器
/// </summary>
public class TaskScheduler
{
    private readonly AgentRegistry _agentRegistry;
    private readonly TaskRepository _taskRepository;
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _runningTasks = new();
    private readonly Timer _schedulerTimer;
    private int _isScheduling;

    public TaskScheduler(AgentRegistry agentRegistry, TaskRepository taskRepository)
    {
        _agentRegistry = agentRegistry;
        _taskRepository = taskRepository;
        // 每秒检查一次待处理任务
        _schedulerTimer = new Timer(ScheduleNextTask, null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    public string SubmitTask(string payload, int priority = 0, string? targetAgentId = null)
    {
        var task = new TaskDto
        {
            TaskId = Guid.NewGuid().ToString("N")[..8],
            Status = string.IsNullOrWhiteSpace(targetAgentId) ? "pending" : "assigned",
            Priority = priority,
            Payload = payload,
            CreatedAt = DateTime.UtcNow.ToString("o"),
            AssignedAgentId = string.IsNullOrWhiteSpace(targetAgentId) ? null : targetAgentId
        };
        _taskRepository.CreateTask(task);

        if (!string.IsNullOrWhiteSpace(targetAgentId))
        {
            var agent = _agentRegistry.GetAgent(targetAgentId);
            if (agent != null)
            {
                _agentRegistry.UpdateActiveTasks(agent.Id, 1);
                _ = ExecuteTask(task, agent);
            }
        }

        return task.TaskId;
    }

    public void CancelTask(string taskId)
    {
        if (_runningTasks.TryGetValue(taskId, out var cts))
        {
            cts.Cancel();
            _runningTasks.TryRemove(taskId, out _);
        }
        _taskRepository.UpdateTaskStatus(taskId, "cancelled");
    }

    public TaskDto? GetTask(string taskId)
    {
        return _taskRepository.GetTask(taskId);
    }

    public IReadOnlyList<TaskDto> GetAllTasks()
    {
        return _taskRepository.GetAllTasks();
    }

    private void ScheduleNextTask(object? state)
    {
        if (Interlocked.Exchange(ref _isScheduling, 1) == 1)
        {
            return;
        }

        try
        {
            // 获取待处理任务
            var task = _taskRepository.GetNextPendingTask();
            if (task == null) return;

            // 查找可用 agent（在线且任务数最少的）
            var agents = _agentRegistry.GetOnlineAgents()
                .Where(a => a.Status == "online" && a.ActiveTasks < 5)
                .OrderBy(a => a.ActiveTasks)
                .ToList();

            if (agents.Count == 0) return;

            var agent = agents[0];
        
            // 分配任务
            if (!_taskRepository.TryAssignPendingTask(task.TaskId, agent.Id))
            {
                return;
            }

            _agentRegistry.UpdateActiveTasks(agent.Id, 1);

            // 异步执行任务（这里只是模拟，实际应该通过 WebSocket 或其他方式通知 agent）
            _ = ExecuteTask(task, agent);
        }
        finally
        {
            Interlocked.Exchange(ref _isScheduling, 0);
        }
    }

    private async Task ExecuteTask(TaskDto task, AgentDto agent)
    {
        var cts = new CancellationTokenSource();
        _runningTasks[task.TaskId] = cts;

        try
        {
            // 模拟任务执行（实际应该通过 WebSocket 推送给 agent）
            await Task.Delay(1000, cts.Token);
            
            // 任务完成
            _taskRepository.UpdateTaskStatus(task.TaskId, "completed", "{\"success\":true}");
        }
        catch (OperationCanceledException)
        {
            _taskRepository.UpdateTaskStatus(task.TaskId, "cancelled");
        }
        catch (Exception ex)
        {
            _taskRepository.UpdateTaskStatus(task.TaskId, "failed", $"{{\"error\":\"{ex.Message}\"}}");
        }
        finally
        {
            _runningTasks.TryRemove(task.TaskId, out _);
            _agentRegistry.UpdateActiveTasks(agent.Id, -1);
        }
    }
}
