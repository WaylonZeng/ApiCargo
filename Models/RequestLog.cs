namespace ApiCargo.Models;

/// <summary>
/// 请求日志，仅用于界面日志查看与导出，不参与统计汇总。
/// </summary>
public class RequestLog
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string TraceId { get; set; } = string.Empty;
    public string SubKeyId { get; set; } = string.Empty;
    public string ProviderId { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string Status { get; set; } = "success";
    public int RetryCount { get; set; }
    public bool FallbackUsed { get; set; }
    public string CacheSource { get; set; } = string.Empty;
    public string CacheScope { get; set; } = string.Empty;
    public long DurationMs { get; set; }
    public decimal Cost { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
