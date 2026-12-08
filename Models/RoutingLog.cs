namespace ApiCargo.Models;

/// <summary>
/// 路由决策日志
/// </summary>
public class RoutingLog
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string TraceId { get; set; } = string.Empty;
    public string SubKeyId { get; set; } = string.Empty;
    public string? RequestSummary { get; set; }
    public string ClassifiedType { get; set; } = string.Empty;
    public string SelectedProviderId { get; set; } = string.Empty;
    public string? CandidatesJson { get; set; }
    public int? LatencyMs { get; set; }
    public bool Success { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
