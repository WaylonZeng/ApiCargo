using ApiCargo.Helpers;

namespace ApiCargo.Models;

/// <summary>
/// 服务商下的具体模型配置（支持模型级别路由）
/// </summary>
public class ProviderModel
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string ProviderId { get; set; } = string.Empty;
    /// <summary>模型名称（如 qwen3-coder-plus）</summary>
    public string ModelName { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    public int Priority { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>能力标签：coding, reasoning, vision, long-context, analysis, chat</summary>
    public string CapabilitiesRaw { get; set; } = string.Empty;
    /// <summary>上下文长度</summary>
    public int ContextWindow { get; set; }
    /// <summary>每百万输入 token 成本 (USD)</summary>
    public decimal CostPer1MInput { get; set; }
    /// <summary>每百万输出 token 成本 (USD)</summary>
    public decimal CostPer1MOutput { get; set; }
    /// <summary>响应速度评分 1-100</summary>
    public int SpeedScore { get; set; } = 50;
    /// <summary>代码能力评分 1-100</summary>
    public int CodingScore { get; set; } = 50;
    /// <summary>推理能力评分 1-100</summary>
    public int ReasoningScore { get; set; } = 50;
    /// <summary>分析能力评分 1-100</summary>
    public int AnalysisScore { get; set; } = 50;
    /// <summary>综合质量分 1-100</summary>
    public int QualityScore { get; set; } = 50;
    /// <summary>权重（用于 Shuffle 策略）</summary>
    public int Weight { get; set; } = 1;
    /// <summary>每分钟请求上限，0 表示不限制</summary>
    public int RpmLimit { get; set; }

    public List<string> Capabilities => ModelCapabilityHelper.ParseAndInferCapabilities(CapabilitiesRaw, ModelName, ContextWindow);
}
