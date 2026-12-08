using ApiCargo.Helpers;

namespace ApiCargo.Models;

/// <summary>
/// 任务画像（分类结果）
/// </summary>
public class TaskProfile
{
    public TaskType Type { get; set; }
    public int EstimatedTokens { get; set; }
    public int RequestedOutputTokens { get; set; }
    public Complexity Complexity { get; set; }
    public bool RequiresVision { get; set; }
    public bool IsStreaming { get; set; }
    /// <summary>请求体中指定的 model，用于模型感知路由</summary>
    public string? RequestedModel { get; set; }
    public int RequiredContextTokens => EstimatedTokens + Math.Max(RequestedOutputTokens, 0);

    /// <summary>智能路由：与具体模型有效能力标签做软匹配的场景集合（去重、已规范化）。</summary>
    public List<string> ScenarioCapabilityHints { get; set; } = [];

    /// <summary>候选模型必须全部具备的能力（如 vision、tool-calls），用于硬过滤。</summary>
    public List<string> RequiredScenarioCapabilities { get; set; } = [];

    /// <summary>合并并规范化能力键到列表（去重）。</summary>
    public static void AddNormalizedCapability(ICollection<string> target, string? raw)
    {
        var key = ModelCapabilityHelper.NormalizeCapabilityKey(raw);
        if (string.IsNullOrEmpty(key))
            return;
        foreach (var existing in target)
        {
            if (string.Equals(existing, key, StringComparison.OrdinalIgnoreCase))
                return;
        }

        target.Add(key);
    }
}

/// <summary>
/// 任务复杂度
/// </summary>
public enum Complexity
{
    Simple,
    Medium,
    Complex
}
