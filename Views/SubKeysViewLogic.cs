using ApiCargo.Models;
using ApiCargo.ViewModels;

namespace ApiCargo.Views;

internal sealed class SubKeysViewSnapshot
{
    public required IReadOnlyList<SubKeyRow> Rows { get; init; }
    public required int Total { get; init; }
    public required int Active { get; init; }
    public required decimal MonthUsage { get; init; }
    public required int OverQuota { get; init; }
    public required IReadOnlyList<Provider> Providers { get; init; }
}

internal static class SubKeysViewLogic
{
    internal static SubKeysViewSnapshot BuildSnapshot(
        IReadOnlyList<SubKey> subKeys,
        IReadOnlyDictionary<string, (long InputTokens, long OutputTokens, decimal Cost)> stats,
        IReadOnlyDictionary<string, IReadOnlyList<(string ProviderId, long InputTokens, long OutputTokens, decimal Cost)>> statsByProvider,
        IReadOnlyList<Provider> providers,
        Func<string, string> resolveProviderName,
        string currentMonth)
    {
        var rows = subKeys.Select(subKey =>
        {
            var totals = stats.GetValueOrDefault(subKey.Id, (InputTokens: 0L, OutputTokens: 0L, Cost: 0m));
            var byProvider = statsByProvider.GetValueOrDefault(subKey.Id, Array.Empty<(string, long, long, decimal)>());
            if (subKey.UsageMonth == currentMonth &&
                subKey.MonthlyUsage == 0 &&
                subKey.MonthlyTokenUsage == 0 &&
                subKey.DailyTokenUsage == 0)
            {
                totals = (0L, 0L, 0m);
                byProvider = Array.Empty<(string, long, long, decimal)>();
            }

            return new SubKeyRow(subKey, totals.InputTokens, totals.OutputTokens, statsByProvider: byProvider, resolveProviderName: resolveProviderName);
        })
        .OrderByDescending(row => row.HasProblem)
        .ThenByDescending(row => row.SubKey.CreatedAt)
        .ToList();

        return new SubKeysViewSnapshot
        {
            Rows = rows,
            Total = subKeys.Count,
            Active = subKeys.Count(x => x.IsActive),
            MonthUsage = subKeys.Sum(x => x.MonthlyUsage),
            OverQuota = subKeys.Count(x => x.IsActive && x.MonthlyQuota > 0 && x.MonthlyUsage >= x.MonthlyQuota),
            Providers = providers
        };
    }
}
