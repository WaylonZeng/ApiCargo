namespace ApiCargo.Models;

/// <summary>
/// 任务类型（用于智能路由分类）
/// </summary>
public enum TaskType
{
    Chat,
    Coding,
    Debugging,
    Reasoning,
    Vision,
    Analysis,
    LongContext
}
