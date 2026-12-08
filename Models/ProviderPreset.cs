namespace ApiCargo.Models;

/// <summary>
/// 服务商预设：用于「快速填入」的常见 API 与模型列表
/// </summary>
public class ProviderPreset
{
    public string Name { get; set; } = string.Empty;
    public string ApiBase { get; set; } = string.Empty;
    public string ModelsRaw { get; set; } = string.Empty;
    /// <summary>能力标签，用于智能路由预设</summary>
    public string CapabilitiesRaw { get; set; } = string.Empty;
    public int ContextWindow { get; set; }
    public decimal CostPer1MInput { get; set; }
    public decimal CostPer1MOutput { get; set; }
    public int SpeedScore { get; set; } = 50;
    public int CodingScore { get; set; } = 50;
    public int ReasoningScore { get; set; } = 50;
    public int AnalysisScore { get; set; } = 50;
}
