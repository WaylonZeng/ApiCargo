using ApiCargo.Models;
using ApiCargo.Services;
using Microsoft.Extensions.DependencyInjection;

namespace ApiCargo.Views;

internal sealed class SettingsViewDependencies
{
    public required Func<AppSettings> LoadSettings { get; init; }
    public required Action<AppSettings> SaveSettings { get; init; }
    public required Func<CompressionSettings> GetCompressionSettings { get; init; }
    public required Action<CompressionSettings> SaveCompressionSettings { get; init; }
    public required Func<string> GetDefaultBackupFolder { get; init; }
    public required Action<EventHandler> AddLockStateChanged { get; init; }
    public required Action<EventHandler> RemoveLockStateChanged { get; init; }
    public required Func<bool> IsLocked { get; init; }
    public required Func<bool> IsProxyRunning { get; init; }
    public required Func<Task> StopProxyAsync { get; init; }
    public required Action<int> StartProxy { get; init; }
    public required Action<int, int> ConfigureCooldown { get; init; }
    public required Action<bool, int> ConfigureSmartCache { get; init; }
    public required Action RefreshAutoBackup { get; init; }
    public required Func<string?, string?> CreateEncryptedBackup { get; init; }
    public required Func<string, (bool Success, string? ErrorMessage)> RestoreFromBackup { get; init; }
    public required Action ClearUsageLogs { get; init; }
    public required Func<bool> IsMultiSubKeyDeployment { get; init; }
    public required Func<AppSettings, bool> NeedsMultiUserRiskAcknowledgement { get; init; }
    public required Func<int> DeleteAllGlobalMemoryBank { get; init; }
    public required Func<IReadOnlyList<Provider>> GetAllProviders { get; init; }
    public required Func<IReadOnlyList<ProviderModel>> GetAllModels { get; init; }
    public required Func<string, IReadOnlyList<ProviderModel>> GetModelsByProviderId { get; init; }
    public required Func<string, ProviderModel?> GetModelById { get; init; }
    public required Func<MemoryBankSidecarTotals> GetMemoryBankSidecarTotals { get; init; }
    public required Func<Task> RefreshProviderCatalogNowAsync { get; init; }

    internal static SettingsViewDependencies CreateRuntime()
    {
        if (App.RootServiceProvider is { } sp)
            return sp.GetRequiredService<SettingsViewDependencies>();

        return new()
        {
            LoadSettings = () => App.SettingsService.Load(),
            SaveSettings = settings => App.SettingsService.Save(settings),
            GetCompressionSettings = () => App.CompressionSettingsRepo.Get(),
            SaveCompressionSettings = settings => App.CompressionSettingsRepo.Save(settings),
            GetDefaultBackupFolder = () => BackupService.GetDefaultBackupFolder(),
            AddLockStateChanged = handler => App.LockStateChanged += handler,
            RemoveLockStateChanged = handler => App.LockStateChanged -= handler,
            IsLocked = () => App.IsLocked,
            IsProxyRunning = () => App.ProxyService.IsRunning,
            StopProxyAsync = () => App.ProxyService.StopAsync(),
            StartProxy = port => App.ProxyService.Start(port),
            ConfigureCooldown = (seconds, allowedFails) => App.CooldownService.Configure(seconds, allowedFails),
            ConfigureSmartCache = (enabled, ttlMinutes) => App.SmartCache.Configure(enabled, ttlMinutes),
            RefreshAutoBackup = () => App.BackupService.RefreshAutoBackup(),
            CreateEncryptedBackup = folder => App.BackupService.CreateBackup(folder, encrypted: true),
            RestoreFromBackup = path =>
            {
                var success = App.BackupService.RestoreFromBackup(path, out var errorMessage);
                return (success, errorMessage);
            },
            ClearUsageLogs = () => App.UsageLogRepo.Clear(),
            IsMultiSubKeyDeployment = () => App.ProxyMemoryBankService.IsMultiSubKeyDeployment(),
            NeedsMultiUserRiskAcknowledgement = settings => App.ProxyMemoryBankService.NeedsMultiUserRiskAcknowledgement(settings),
            DeleteAllGlobalMemoryBank = () => App.ProxyMemoryBankRepo.DeleteAllGlobal(),
            GetAllProviders = () => App.ProviderRepo.GetAll(),
            GetAllModels = () => App.ModelRepo.GetAll(),
            GetModelsByProviderId = providerId => App.ModelRepo.GetByProviderId(providerId),
            GetModelById = providerModelId => App.ModelRepo.GetById(providerModelId),
            GetMemoryBankSidecarTotals = () => App.MemoryBankSidecarStatsRepo.GetTotals(),
            RefreshProviderCatalogNowAsync = () => App.RootServiceProvider?.GetRequiredService<ProviderCatalogRefreshService>().RefreshNowAsync()
                ?? Task.CompletedTask
        };
    }
}
