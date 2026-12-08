namespace ApiCargo.Models;

/// <summary>
/// 用量/请求日志
/// </summary>
public class UsageLog
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string SubKeyId { get; set; } = string.Empty;
    public string ProviderId { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public int InputTokens { get; set; }
    public int OutputTokens { get; set; }
    public decimal Cost { get; set; }
    public string Status { get; set; } = "success"; // success / error / timeout / cache-hit
    public string CacheSource { get; set; } = string.Empty;
    public string CacheScope { get; set; } = string.Empty;
    public long DurationMs { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
