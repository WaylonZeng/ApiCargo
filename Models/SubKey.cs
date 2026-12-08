using System.Text.Json;

namespace ApiCargo.Models;

/// <summary>
/// 子 Key 数据模型
/// </summary>
public class SubKey
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = string.Empty;
    /// <summary>显示用前缀，如 sk-ar-xxxxx</summary>
    public string KeyPrefix { get; set; } = string.Empty;
    /// <summary>Key 的哈希值，用于验证请求</summary>
    public string KeyHash { get; set; } = string.Empty;
    /// <summary>允许的平台 ID 列表，逗号分隔</summary>
    public string AllowedProvidersRaw { get; set; } = string.Empty;
    /// <summary>按服务商限额 JSON：{ "providerId": { "monthlyUsd": 50, "dailyToken": 0, "monthlyToken": 0 } }，空或未设则用全局限额</summary>
    public string ProviderLimitsJson { get; set; } = string.Empty;
    public decimal MonthlyQuota { get; set; }
    public decimal MonthlyUsage { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>当月用量重置的年份月份 (yyyy-MM)</summary>
    public string UsageMonth { get; set; } = string.Empty;
    /// <summary>每日 Token 限额，0 表示不限制</summary>
    public long DailyTokenQuota { get; set; }
    /// <summary>每月 Token 限额，0 表示不限制</summary>
    public long MonthlyTokenQuota { get; set; }
    /// <summary>当日已用 Token 数（入+出）</summary>
    public long DailyTokenUsage { get; set; }
    /// <summary>当月已用 Token 数（入+出）</summary>
    public long MonthlyTokenUsage { get; set; }
    /// <summary>当日用量所属日期 (yyyy-MM-dd)，用于每日重置</summary>
    public string UsageDay { get; set; } = string.Empty;
    /// <summary>是否启用智能路由</summary>
    public bool UseIntelligentRouting { get; set; }
    /// <summary>路由策略：CostFirst, QualityFirst, Balanced</summary>
    public string RoutingStrategyRaw { get; set; } = "Balanced";

    public IReadOnlyList<string> AllowedProviders => string.IsNullOrWhiteSpace(AllowedProvidersRaw)
        ? Array.Empty<string>()
        : AllowedProvidersRaw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>取某服务商在此子 Key 上的有效限额（未单独设置则用全局）</summary>
    public (decimal MonthlyUsd, long DailyToken, long MonthlyToken) GetEffectiveLimitsForProvider(string providerId)
    {
        if (string.IsNullOrWhiteSpace(ProviderLimitsJson)) return (MonthlyQuota, DailyTokenQuota, MonthlyTokenQuota);
        try
        {
            var dict = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(ProviderLimitsJson);
            if (dict == null || !dict.TryGetValue(providerId, out var el)) return (MonthlyQuota, DailyTokenQuota, MonthlyTokenQuota);
            var monthlyUsd = el.TryGetProperty("monthlyUsd", out var mu) && mu.TryGetDecimal(out var m) ? m : MonthlyQuota;
            var dailyT = el.TryGetProperty("dailyToken", out var dt) && dt.TryGetInt64(out var d) ? d : DailyTokenQuota;
            var monthlyT = el.TryGetProperty("monthlyToken", out var mt) && mt.TryGetInt64(out var t) ? t : MonthlyTokenQuota;
            return (monthlyUsd, dailyT, monthlyT);
        }
        catch { return (MonthlyQuota, DailyTokenQuota, MonthlyTokenQuota); }
    }
}
