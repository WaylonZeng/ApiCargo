using ApiCargo.Models;
using Microsoft.Extensions.DependencyInjection;

namespace ApiCargo.Views;

internal sealed class UsageViewDependencies
{
    public required Action<EventHandler> AddUsageAdded { get; init; }
    public required Action<EventHandler> RemoveUsageAdded { get; init; }
    public required Func<DateTime, DateTime, IReadOnlyList<UsageLog>> GetUsageLogsForRange { get; init; }
    public required Func<DateTime, DateTime, (decimal Cost, int Requests, long InputTokens, long OutputTokens)> GetUsageStatsForRange { get; init; }
    public required Func<IReadOnlyDictionary<string, Provider>> GetProviderCatalog { get; init; }
    public required Func<IReadOnlyDictionary<string, SubKey>> GetSubKeyCatalog { get; init; }

    internal static UsageViewDependencies CreateRuntime()
    {
        if (App.RootServiceProvider is { } sp)
            return sp.GetRequiredService<UsageViewDependencies>();

        return new()
        {
            AddUsageAdded = handler => App.UsageLogRepo.UsageAdded += handler,
            RemoveUsageAdded = handler => App.UsageLogRepo.UsageAdded -= handler,
            GetUsageLogsForRange = (fromUtc, toUtc) => App.UsageLogRepo.GetForRange(fromUtc, toUtc),
            GetUsageStatsForRange = (fromUtc, toUtc) => App.UsageLogRepo.GetStatsForRange(fromUtc, toUtc),
            GetProviderCatalog = () => App.ProviderRepo.GetAll().ToDictionary(provider => provider.Id, StringComparer.OrdinalIgnoreCase),
            GetSubKeyCatalog = () => App.SubKeyRepo.GetAll().ToDictionary(subKey => subKey.Id, StringComparer.OrdinalIgnoreCase)
        };
    }
}
