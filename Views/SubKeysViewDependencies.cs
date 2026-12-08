using ApiCargo.Models;
using Microsoft.Extensions.DependencyInjection;

namespace ApiCargo.Views;

internal sealed class SubKeysViewDependencies
{
    public required Func<string, string> ResolveProviderName { get; init; }
    public required Func<bool> IsLocked { get; init; }
    public required Action<EventHandler> AddLockStateChanged { get; init; }
    public required Action<EventHandler> RemoveLockStateChanged { get; init; }
    public required Action<EventHandler> AddUsageAdded { get; init; }
    public required Action<EventHandler> RemoveUsageAdded { get; init; }
    public required Func<IReadOnlyList<SubKey>> GetAllSubKeys { get; init; }
    public required Func<IReadOnlyDictionary<string, (long InputTokens, long OutputTokens, decimal Cost)>> GetStatsBySubKeyForCurrentMonth { get; init; }
    public required Func<IReadOnlyDictionary<string, IReadOnlyList<(string ProviderId, long InputTokens, long OutputTokens, decimal Cost)>>> GetStatsBySubKeyAndProviderForCurrentMonth { get; init; }
    public required Func<IReadOnlyList<Provider>> GetAllProviders { get; init; }
    public required Func<string, decimal, long, long, IReadOnlyList<string>, string> GenerateNewKey { get; init; }
    public required Action<SubKey> SaveSubKey { get; init; }
    public required Action<string> DeleteSubKey { get; init; }
    public required Func<string, int> DeleteProxyMemory { get; init; }
    public required Func<SubKeyGenerateWindow> CreateSubKeyGenerateWindow { get; init; }
    public required Func<SubKey, SubKeyEditWindow> CreateSubKeyEditWindow { get; init; }
    public required Func<string, SubKeyResultWindow> CreateSubKeyResultWindow { get; init; }

    internal static SubKeysViewDependencies CreateRuntime()
    {
        if (App.RootServiceProvider is { } sp)
            return sp.GetRequiredService<SubKeysViewDependencies>();

        return new()
        {
            ResolveProviderName = providerId => App.ProviderRepo.GetById(providerId)?.Name ?? providerId,
            IsLocked = () => App.IsLocked,
            AddLockStateChanged = handler => App.LockStateChanged += handler,
            RemoveLockStateChanged = handler => App.LockStateChanged -= handler,
            AddUsageAdded = handler => App.UsageLogRepo.UsageAdded += handler,
            RemoveUsageAdded = handler => App.UsageLogRepo.UsageAdded -= handler,
            GetAllSubKeys = () => App.SubKeyRepo.GetAll(),
            GetStatsBySubKeyForCurrentMonth = () => App.UsageLogRepo.GetStatsBySubKeyForCurrentMonth(),
            GetStatsBySubKeyAndProviderForCurrentMonth = () => App.UsageLogRepo.GetStatsBySubKeyAndProviderForCurrentMonth(),
            GetAllProviders = () => App.ProviderRepo.GetAll(),
            GenerateNewKey = (name, monthlyQuota, dailyTokenQuota, monthlyTokenQuota, allowedProviders) =>
                App.SubKeyRepo.GenerateNewKey(name, monthlyQuota, dailyTokenQuota, monthlyTokenQuota, allowedProviders, out _),
            SaveSubKey = subKey => App.SubKeyRepo.Save(subKey),
            DeleteSubKey = subKeyId => App.SubKeyRepo.Delete(subKeyId),
            DeleteProxyMemory = subKeyId => App.ProxyMemoryBankRepo.DeleteAll(subKeyId),
            CreateSubKeyGenerateWindow = static () => new SubKeyGenerateWindow(),
            CreateSubKeyEditWindow = subKey => new SubKeyEditWindow(subKey),
            CreateSubKeyResultWindow = fullKey => new SubKeyResultWindow(fullKey)
        };
    }
}
