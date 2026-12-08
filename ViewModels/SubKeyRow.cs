using System.Globalization;
using System.Linq;
using ApiCargo.Models;
using ApiCargo.Resources;

namespace ApiCargo.ViewModels;

public class SubKeyRow
{
    public SubKey SubKey { get; }
    private readonly long _inputTokens;
    private readonly long _outputTokens;
    private readonly IReadOnlyList<(string ProviderId, decimal Cost)> _costByProvider;
    private readonly IReadOnlyList<(string ProviderId, long InputTokens, long OutputTokens, decimal Cost)> _statsByProvider;
    private readonly Func<string, string> _resolveProviderName;

    public SubKeyRow(
        SubKey subKey,
        long inputTokens = 0,
        long outputTokens = 0,
        IReadOnlyList<(string ProviderId, decimal Cost)>? costByProvider = null,
        IReadOnlyList<(string ProviderId, long InputTokens, long OutputTokens, decimal Cost)>? statsByProvider = null,
        Func<string, string>? resolveProviderName = null)
    {
        SubKey = subKey;
        _inputTokens = inputTokens;
        _outputTokens = outputTokens;
        _costByProvider = costByProvider ?? Array.Empty<(string, decimal)>();
        _statsByProvider = statsByProvider ?? Array.Empty<(string, long, long, decimal)>();
        _resolveProviderName = resolveProviderName ?? (providerId => providerId);
    }

    public string Id => SubKey.Id;
    public string Name => SubKey.Name;
    public string KeyPrefix => SubKey.KeyPrefix;
    public int ProviderCount => SubKey.AllowedProviders.Count;
    public string ProviderCountDisplay => ProviderCount.ToString(CultureInfo.InvariantCulture);
    public string ProviderCountSummary => string.Format(LocalizedStrings.Instance.ProviderCountSummary, ProviderCountDisplay);
    public string CreatedAtDisplay => SubKey.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    public string AllowedProvidersDisplay => string.Join("\n", ResolveProviderNames());
    public string AllowedProvidersInlineDisplay => string.Join(", ", ResolveProviderNames());
    public string MonthlyQuotaDisplay => SubKey.MonthlyQuota > 0 ? SubKey.MonthlyQuota.ToString("F2") : LocalizedStrings.Instance.NoLimit;
    public string MonthlyUsageDisplay => SubKey.MonthlyUsage.ToString("F2");
    public string MonthlyQuotaSummary => SubKey.MonthlyQuota > 0
        ? $"${SubKey.MonthlyUsage:F2} / ${SubKey.MonthlyQuota:F2}"
        : $"${SubKey.MonthlyUsage:F2} / {LocalizedStrings.Instance.NoLimit}";
    public string TokenUsageDisplay => _inputTokens > 0 || _outputTokens > 0 ? $"{FormatTokens(_inputTokens)} / {FormatTokens(_outputTokens)}" : "--";
    public string TokenQuotaDisplay
    {
        get
        {
            var parts = new List<string>();
            if (SubKey.DailyTokenQuota > 0) parts.Add($"{FormatTokens(SubKey.DailyTokenQuota)}{LocalizedStrings.Instance.PerDaySuffix}");
            if (SubKey.MonthlyTokenQuota > 0) parts.Add($"{FormatTokens(SubKey.MonthlyTokenQuota)}{LocalizedStrings.Instance.PerMonthSuffix}");
            return parts.Count > 0 ? string.Join(" ", parts) : "--";
        }
    }

    public string TokenQuotaSummary
    {
        get
        {
            var parts = new List<string>();
            if (SubKey.DailyTokenQuota > 0) parts.Add(string.Format(LocalizedStrings.Instance.DailyTokenQuotaSummary, FormatTokens(SubKey.DailyTokenQuota)));
            if (SubKey.MonthlyTokenQuota > 0) parts.Add(string.Format(LocalizedStrings.Instance.MonthlyTokenQuotaSummary, FormatTokens(SubKey.MonthlyTokenQuota)));
            return parts.Count > 0 ? string.Join(" | ", parts) : LocalizedStrings.Instance.NoLimit;
        }
    }

    public string TokenUsageSummary => string.Format(LocalizedStrings.Instance.TokenUsageSummaryFormat, FormatTokens(SubKey.DailyTokenUsage), FormatTokens(SubKey.MonthlyTokenUsage));
    public string UsageVsQuotaDisplay => SubKey.MonthlyQuota > 0 ? $"{SubKey.MonthlyUsage:F2}/{SubKey.MonthlyQuota:F2}" : "--";
    public string UsageSummaryDisplay => string.Format(LocalizedStrings.Instance.UsageSummaryFormat, MonthlyQuotaSummary);
    public string TokenSummaryDisplay => string.Format(LocalizedStrings.Instance.TokenSummaryFormat, TokenUsageDisplay);

    public string UsdDisplay => SubKey.MonthlyUsage > 0 ? "$" + SubKey.MonthlyUsage.ToString("F2") : "--";

    public string UsdDisplayByProvider
    {
        get
        {
            var lookup = BuildStatsLookup();
            var costOnly = _costByProvider.ToDictionary(p => p.ProviderId, p => p.Cost, StringComparer.OrdinalIgnoreCase);
            if (lookup.Count == 0 && costOnly.Count == 0 && SubKey.AllowedProviders.Count == 0) return "--";
            var lines = SubKey.AllowedProviders.Select(id =>
            {
                var cost = lookup.TryGetValue(id, out var t) ? t.Cost : (costOnly.TryGetValue(id, out var c) ? c : 0m);
                return cost > 0 ? "$" + cost.ToString("F2") : "--";
            });
            return lines.Any() ? string.Join("\n", lines) : "--";
        }
    }

    public string UsageByProviderDisplay
    {
        get
        {
            var lookup = BuildStatsLookup();
            if (lookup.Count == 0) return string.Join("\n", SubKey.AllowedProviders.Select(_ => "--"));
            var lines = SubKey.AllowedProviders.Select(id =>
            {
                if (!lookup.TryGetValue(id, out var t)) return "--";
                return $"{FormatTokens(t.InputTokens)}/{FormatTokens(t.OutputTokens)} ${t.Cost:F2}";
            });
            return string.Join("\n", lines);
        }
    }

    public string RoutingDisplay => SubKey.UseIntelligentRouting
        ? $"{LocalizedStrings.Instance.SubKeyRoutingSmart} · {SubKey.RoutingStrategyRaw}"
        : LocalizedStrings.Instance.SubKeyRoutingManual;

    public string StatusDisplay => !SubKey.IsActive
        ? LocalizedStrings.Instance.StatusDisabled
        : (IsOverMonthlyQuota || IsOverDailyTokens || IsOverMonthlyTokens
            ? LocalizedStrings.Instance.OverQuota
            : LocalizedStrings.Instance.StatusNormal);

    public string StatusDisplayWithIcon => HasProblem ? "! " + StatusDisplay : StatusDisplay;
    public string ToggleButtonText => SubKey.IsActive ? LocalizedStrings.Instance.Disable : LocalizedStrings.Instance.Enable;
    public bool IsOverMonthlyQuota => SubKey.MonthlyQuota > 0 && SubKey.MonthlyUsage >= SubKey.MonthlyQuota;
    public bool IsOverDailyTokens => SubKey.DailyTokenQuota > 0 && SubKey.DailyTokenUsage >= SubKey.DailyTokenQuota;
    public bool IsOverMonthlyTokens => SubKey.MonthlyTokenQuota > 0 && SubKey.MonthlyTokenUsage >= SubKey.MonthlyTokenQuota;

    public bool HasProblem => !SubKey.IsActive || IsOverMonthlyQuota || IsOverDailyTokens || IsOverMonthlyTokens;

    public string ProblemReason
    {
        get
        {
            var reasons = new List<string>();
            if (!SubKey.IsActive) reasons.Add(LocalizedStrings.Instance.StatusDisabled);
            if (IsOverMonthlyQuota) reasons.Add(LocalizedStrings.Instance.OverQuota + " (USD)");
            if (IsOverDailyTokens) reasons.Add(LocalizedStrings.Instance.OverQuotaDailyTokens);
            if (IsOverMonthlyTokens) reasons.Add(LocalizedStrings.Instance.OverQuotaMonthlyTokens);
            return reasons.Count == 0 ? LocalizedStrings.Instance.SubKeyHealthyHint : string.Join(" | ", reasons);
        }
    }

    public string DetailSummary => string.Format(LocalizedStrings.Instance.DetailSummaryFormat, ProviderCountDisplay, RoutingDisplay);

    private Dictionary<string, (long InputTokens, long OutputTokens, decimal Cost)> BuildStatsLookup()
    {
        var dict = new Dictionary<string, (long, long, decimal)>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in _statsByProvider)
            dict[p.ProviderId] = (p.InputTokens, p.OutputTokens, p.Cost);
        return dict;
    }

    private IReadOnlyList<string> ResolveProviderNames()
    {
        return SubKey.AllowedProviders
            .Select(_resolveProviderName)
            .ToList();
    }

    private static string FormatTokens(long value)
    {
        if (value >= 1_000_000) return (value / 1_000_000.0).ToString("F1", CultureInfo.InvariantCulture) + "M";
        if (value >= 1_000) return (value / 1_000.0).ToString("F1", CultureInfo.InvariantCulture) + "k";
        return value.ToString(CultureInfo.InvariantCulture);
    }
}
