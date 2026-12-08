using ApiCargo.Models;
using Microsoft.Extensions.DependencyInjection;

namespace ApiCargo.Views;

internal sealed class ProvidersViewDependencies
{
    public required Func<bool> IsLocked { get; init; }
    public required Action<EventHandler> AddLockStateChanged { get; init; }
    public required Action<EventHandler> RemoveLockStateChanged { get; init; }
    public required Func<AppSettings> LoadSettings { get; init; }
    public required Action<AppSettings> SaveSettings { get; init; }
    public required Func<IReadOnlyDictionary<string, decimal>> GetTodayCostByProvider { get; init; }
    public required Func<IReadOnlyList<UsageLog>> GetRecentUsageLogs { get; init; }
    public required Func<IReadOnlyList<Provider>> GetAllProviders { get; init; }
    public required Func<string, int> GetModelCountByProviderId { get; init; }
    public required Func<string, (bool IsInCooldown, double RemainingSeconds)> GetCooldownState { get; init; }
    public required Func<(decimal TotalCost, int RequestCount, long InputTokens, long OutputTokens)> GetTodayStats { get; init; }
    public required Action<Provider> SaveProvider { get; init; }
    public required Func<IReadOnlyList<SubKey>> GetAllSubKeys { get; init; }
    public required Action<string> DeleteModelsByProviderId { get; init; }
    public required Action<string> DeleteProvider { get; init; }
    public required Func<Provider?, Action<Provider>, ProviderEditWindow> CreateProviderEditWindow { get; init; }

    internal static ProvidersViewDependencies CreateRuntime()
    {
        if (App.RootServiceProvider is { } sp)
            return sp.GetRequiredService<ProvidersViewDependencies>();

        return new()
        {
            IsLocked = () => App.IsLocked,
            AddLockStateChanged = handler => App.LockStateChanged += handler,
            RemoveLockStateChanged = handler => App.LockStateChanged -= handler,
            LoadSettings = () => App.SettingsService.Load(),
            SaveSettings = settings => App.SettingsService.Save(settings),
            GetTodayCostByProvider = () => App.UsageLogRepo.GetTodayCostByProvider(),
            GetRecentUsageLogs = () => App.UsageLogRepo.GetForRange(DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddMinutes(1)),
            GetAllProviders = () => App.ProviderRepo.GetAll(),
            GetModelCountByProviderId = providerId => App.ModelRepo.GetByProviderId(providerId).Count,
            GetCooldownState = providerId => App.CooldownService == null
                ? (false, 0d)
                : (App.CooldownService.IsInCooldown(providerId), App.CooldownService.GetRemainingCooldown(providerId)),
            GetTodayStats = () => App.UsageLogRepo.GetTodayStats(),
            SaveProvider = provider => App.ProviderRepo.Save(provider),
            GetAllSubKeys = () => App.SubKeyRepo.GetAll(),
            DeleteModelsByProviderId = providerId => App.ModelRepo.DeleteByProviderId(providerId),
            DeleteProvider = providerId => App.ProviderRepo.Delete(providerId),
            CreateProviderEditWindow = (provider, onSave) => new ProviderEditWindow(provider, onSave)
        };
    }
}
