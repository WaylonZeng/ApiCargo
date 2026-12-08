using System.Text.Json.Serialization;

namespace ApiCargo.DTOs;

/// <summary>
/// 子 Key API 模型
/// </summary>
public class SubKeyDto
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    /// <summary>仅创建时或 regenerate 后返回一次，列表/详情不返回</summary>
    [JsonPropertyName("key")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Key { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("providerIds")]
    public List<string> ProviderIds { get; set; } = new();

    [JsonPropertyName("dailyLimit")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? DailyLimit { get; set; }

    [JsonPropertyName("monthlyLimit")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? MonthlyLimit { get; set; }

    [JsonPropertyName("isEnabled")]
    public bool IsEnabled { get; set; } = true;

    [JsonPropertyName("createdAt")]
    public DateTime CreatedAt { get; set; }

    [JsonPropertyName("allowedModels")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? AllowedModels { get; set; }
}
