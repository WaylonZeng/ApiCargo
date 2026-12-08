using ApiCargo.Helpers;

namespace ApiCargo.Models;

/// <summary>
/// 服务商（AI 平台）数据模型
/// 注：能力评分字段在 Provider 级别作为默认值，模型级别配置在 ProviderModel 中可覆盖
/// </summary>
public class Provider
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = string.Empty;
    public string ApiBase { get; set; } = string.Empty;
    /// <summary>加密后的 API Key</summary>
    public string ApiKeyEncrypted { get; set; } = string.Empty;
    /// <summary>支持的模型列表，逗号分隔存储</summary>
    public string ModelsRaw { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    public int Priority { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>能力标签，逗号分隔：coding, reasoning, vision, long-context, analysis, chat（向后兼容，新代码请用 ProviderModel）</summary>
    public string CapabilitiesRaw { get; set; } = string.Empty;
    /// <summary>上下文长度（向后兼容）</summary>
    public int ContextWindow { get; set; }
    /// <summary>每百万输入 token 成本 (USD)（向后兼容）</summary>
    public decimal CostPer1MInput { get; set; }
    /// <summary>每百万输出 token 成本 (USD)（向后兼容）</summary>
    public decimal CostPer1MOutput { get; set; }
    /// <summary>响应速度评分 1-100（向后兼容）</summary>
    public int SpeedScore { get; set; } = 50;
    /// <summary>代码能力评分 1-100（向后兼容）</summary>
    public int CodingScore { get; set; } = 50;
    /// <summary>推理能力评分 1-100（向后兼容）</summary>
    public int ReasoningScore { get; set; } = 50;
    /// <summary>分析能力评分 1-100（向后兼容）</summary>
    public int AnalysisScore { get; set; } = 50;
    /// <summary>综合质量分 1-100（向后兼容）</summary>
    public int QualityScore { get; set; } = 50;
    /// <summary>权重（用于 Shuffle 策略）</summary>
    public int Weight { get; set; } = 1;
    /// <summary>每分钟请求上限，0 表示不限制</summary>
    public int RpmLimit { get; set; }

    public IReadOnlyList<string> Models => string.IsNullOrWhiteSpace(ModelsRaw)
        ? []
        : ModelsRaw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public List<string> Capabilities => ModelCapabilityHelper.ParseAndInferCapabilities(CapabilitiesRaw, providerName: Name, apiBase: ApiBase);
}
