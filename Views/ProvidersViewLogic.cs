using ApiCargo.Models;
using ApiCargo.Resources;
using ApiCargo.ViewModels;

namespace ApiCargo.Views;

internal sealed class ProviderHealthSnapshot
{
    public required string Label { get; init; }
    public required string Summary { get; init; }
    public required string BrushKey { get; init; }
    public required int ModelCount { get; init; }
    public bool Healthy { get; init; }
    public bool Warning { get; init; }
    public bool Error { get; init; }
}

internal sealed class ProviderPageSnapshot
{
    public required List<ProviderRow> Rows { get; init; }
    public required List<Provider> Providers { get; init; }
    public required decimal TotalCost { get; init; }
    public required int RequestCount { get; init; }
    public required long InputTokens { get; init; }
    public required long OutputTokens { get; init; }
    public required int HealthyCount { get; init; }
    public required int WarningCount { get; init; }
    public required int RiskCount { get; init; }
}

internal static class ProvidersViewLogic
{
    internal static ProviderPageSnapshot BuildPageSnapshot(
        IReadOnlyList<Provider> providers,
        IReadOnlyDictionary<string, decimal> todayByProvider,
        IReadOnlyDictionary<string, IReadOnlyList<UsageLog>> recentLogsByProvider,
        Func<string, int> getModelCountByProviderId,
        Func<string, (bool IsInCooldown, double RemainingSeconds)> getCooldownState,
        (decimal TotalCost, int RequestCount, long InputTokens, long OutputTokens) todayStats)
    {
        var healthyCount = 0;
        var warningCount = 0;
        var riskCount = 0;
        var rows = providers.Select(provider =>
        {
            var todayCost = todayByProvider.TryGetValue(provider.Id, out var cost) ? cost : 0m;
            var modelCount = getModelCountByProviderId(provider.Id);
            recentLogsByProvider.TryGetValue(provider.Id, out var providerLogs);
            var cooldownState = getCooldownState(provider.Id);
            var health = BuildProviderHealth(provider, modelCount, providerLogs ?? [], cooldownState.IsInCooldown, cooldownState.RemainingSeconds);
            if (health.Healthy) healthyCount++;
            else if (health.Warning) warningCount++;
            else if (health.Error) riskCount++;

            return new ProviderRow(provider, todayCost)
            {
                HealthLabel = health.Label,
                HealthSummary = health.Summary,
                HealthBrushKey = health.BrushKey,
                ModelCount = health.ModelCount
            };
        }).ToList();

        return new ProviderPageSnapshot
        {
            Rows = rows,
            Providers = providers.ToList(),
            TotalCost = todayStats.TotalCost,
            RequestCount = todayStats.RequestCount,
            InputTokens = todayStats.InputTokens,
            OutputTokens = todayStats.OutputTokens,
            HealthyCount = healthyCount,
            WarningCount = warningCount,
            RiskCount = riskCount
        };
    }

    internal static ProviderHealthSnapshot BuildProviderHealth(
        Provider provider,
        int modelCount,
        IReadOnlyList<UsageLog> logs,
        bool isInCooldown,
        double remainingCooldownSeconds)
    {
        if (!provider.IsEnabled)
        {
            return new ProviderHealthSnapshot
            {
                Label = LocalizedStrings.Instance.ProviderHealthDisabled,
                Summary = LocalizedStrings.Instance.ProviderHealthDisabledHint,
                BrushKey = "SecondaryTextBrush",
                ModelCount = modelCount
            };
        }

        if (modelCount <= 0)
        {
            return new ProviderHealthSnapshot
            {
                Label = LocalizedStrings.Instance.ProviderHealthCatalogMissing,
                Summary = LocalizedStrings.Instance.ProviderHealthCatalogMissingHint,
                BrushKey = "ErrorBrush",
                ModelCount = 0,
                Error = true
            };
        }

        if (isInCooldown)
        {
            var seconds = Math.Max(1, (int)Math.Ceiling(remainingCooldownSeconds));
            return new ProviderHealthSnapshot
            {
                Label = LocalizedStrings.Instance.ProviderHealthCoolingDown,
                Summary = string.Format(LocalizedStrings.Instance.ProviderHealthCoolingDownHint, seconds),
                BrushKey = "WarningBrush",
                ModelCount = modelCount,
                Warning = true
            };
        }

        if (logs.Count == 0)
        {
            return new ProviderHealthSnapshot
            {
                Label = LocalizedStrings.Instance.ProviderHealthReady,
                Summary = string.Format(LocalizedStrings.Instance.ProviderHealthReadyHint, modelCount),
                BrushKey = "SuccessBrush",
                ModelCount = modelCount,
                Healthy = true
            };
        }

        var total = logs.Count;
        var success = logs.Count(log => string.Equals(log.Status, "success", StringComparison.OrdinalIgnoreCase) || string.Equals(log.Status, "cache-hit", StringComparison.OrdinalIgnoreCase));
        var failure = logs.Count(log => !string.Equals(log.Status, "success", StringComparison.OrdinalIgnoreCase) && !string.Equals(log.Status, "cache-hit", StringComparison.OrdinalIgnoreCase));
        var timeout = logs.Count(log => string.Equals(log.Status, "timeout", StringComparison.OrdinalIgnoreCase));
        var avgLatency = logs.Count > 0 ? logs.Average(log => (double)Math.Max(0, log.DurationMs)) : 0;
        var successRate = total > 0 ? (double)success / total : 1.0;

        if (failure >= 3 && successRate < 0.70)
        {
            return new ProviderHealthSnapshot
            {
                Label = LocalizedStrings.Instance.ProviderHealthUnstable,
                Summary = string.Format(LocalizedStrings.Instance.ProviderHealthUnstableHint, modelCount, failure, avgLatency),
                BrushKey = "ErrorBrush",
                ModelCount = modelCount,
                Error = true
            };
        }

        if (failure > 0 || timeout > 0)
        {
            return new ProviderHealthSnapshot
            {
                Label = LocalizedStrings.Instance.ProviderHealthAttention,
                Summary = string.Format(LocalizedStrings.Instance.ProviderHealthAttentionHint, modelCount, successRate, avgLatency),
                BrushKey = "WarningBrush",
                ModelCount = modelCount,
                Warning = true
            };
        }

        return new ProviderHealthSnapshot
        {
            Label = LocalizedStrings.Instance.ProviderHealthHealthy,
            Summary = string.Format(LocalizedStrings.Instance.ProviderHealthHealthyHint, modelCount, avgLatency),
            BrushKey = "SuccessBrush",
            ModelCount = modelCount,
            Healthy = true
        };
    }

    internal static List<Provider> ReorderProviders(IReadOnlyList<Provider> providers, string providerId, bool moveDown)
    {
        var list = providers.ToList();
        var index = list.FindIndex(provider => string.Equals(provider.Id, providerId, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
            return list;

        var targetIndex = moveDown ? index + 1 : index - 1;
        if (targetIndex < 0 || targetIndex >= list.Count)
            return list;

        var selected = list[index];
        list.RemoveAt(index);
        list.Insert(targetIndex, selected);

        for (var i = 0; i < list.Count; i++)
            list[i].Priority = i;

        return list;
    }
}
