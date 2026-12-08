namespace ApiCargo.Models;

public class CompressionLog
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string SubKeyId { get; set; } = string.Empty;
    public string ProviderId { get; set; } = string.Empty;
    public string RequestedModel { get; set; } = string.Empty;
    public string ActualModel { get; set; } = string.Empty;
    public string Decision { get; set; } = string.Empty;
    public bool WasCompressed { get; set; }
    public bool IsStreaming { get; set; }
    public int ReferencesUsed { get; set; }
    public int OriginalEstimatedTokens { get; set; }
    public int? CompressedEstimatedTokens { get; set; }
    public int? ActualPromptTokens { get; set; }
    public int? ActualCompletionTokens { get; set; }
    public int? ActualTotalTokens { get; set; }
    public int? EstimatedSavedTokens { get; set; }
    public int? ActualSavedTokens { get; set; }
    public int? EstimationDriftTokens { get; set; }
    public long DurationMs { get; set; }
    public bool Success { get; set; } = true;
    public string Status { get; set; } = "success";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
