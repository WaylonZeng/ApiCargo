using System.Text.Json.Serialization;

namespace ApiCargo.DTOs;

/// <summary>
/// 全局设置 API 模型
/// </summary>
public class GlobalSettingsDto
{
    [JsonPropertyName("promptCompressionThreshold")]
    public int PromptCompressionThreshold { get; set; }

    [JsonPropertyName("responseCacheEnabled")]
    public bool ResponseCacheEnabled { get; set; }

    [JsonPropertyName("responseCacheTTL")]
    public int ResponseCacheTTL { get; set; }

    [JsonPropertyName("defaultRoutingStrategy")]
    public string DefaultRoutingStrategy { get; set; } = "Balanced";

    [JsonPropertyName("modelFallbackChain")]
    public string ModelFallbackChain { get; set; } = "";

    [JsonPropertyName("routingOverridesClientModel")]
    public bool RoutingOverridesClientModel { get; set; }

    [JsonPropertyName("routingWeightTaskFit")]
    public double RoutingWeightTaskFit { get; set; } = 1.0;

    [JsonPropertyName("routingWeightQuality")]
    public double RoutingWeightQuality { get; set; } = 1.0;

    [JsonPropertyName("routingWeightReliability")]
    public double RoutingWeightReliability { get; set; } = 1.0;

    [JsonPropertyName("routingWeightDelivery")]
    public double RoutingWeightDelivery { get; set; } = 1.0;

    [JsonPropertyName("routingWeightCost")]
    public double RoutingWeightCost { get; set; } = 1.0;

    [JsonPropertyName("routingWeightContext")]
    public double RoutingWeightContext { get; set; } = 1.0;

    [JsonPropertyName("routingWeightLoad")]
    public double RoutingWeightLoad { get; set; } = 1.0;

    [JsonPropertyName("routingWeightRpm")]
    public double RoutingWeightRpm { get; set; } = 1.0;

    [JsonPropertyName("tokenRateLimitEnabled")]
    public bool TokenRateLimitEnabled { get; set; }

    [JsonPropertyName("tokenRateLimitRequestsPerMinute")]
    public int TokenRateLimitRequestsPerMinute { get; set; } = 60;

    [JsonPropertyName("tokenRateLimitInputTokensPerMinute")]
    public int TokenRateLimitInputTokensPerMinute { get; set; } = 120000;

    [JsonPropertyName("tokenRateLimitTotalTokensPerMinute")]
    public int TokenRateLimitTotalTokensPerMinute { get; set; } = 180000;
}
