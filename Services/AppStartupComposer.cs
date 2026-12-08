using System.IO;
using ApiCargo.Helpers;
using ApiCargo.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ApiCargo.Services;

public sealed class AppStartupContext
{
    public required AppSettings Settings { get; init; }
    public required DatabaseService Database { get; init; }
    public required ProviderRepository ProviderRepo { get; init; }
    public required ProviderModelRepository ModelRepo { get; init; }
    public required SubKeyRepository SubKeyRepo { get; init; }
    public required ProxyMemoryBankRepository ProxyMemoryBankRepo { get; init; }
    public required ProxyMemoryBankService ProxyMemoryBankService { get; init; }
    public required MemoryBankSidecarStatsRepository MemoryBankSidecarStatsRepo { get; init; }
    public required UsageLogRepository UsageLogRepo { get; init; }
    public required RequestLogRepository RequestLogRepo { get; init; }
    public required CompressionLogRepository CompressionLogRepo { get; init; }
    public required SettingsService SettingsService { get; init; }
    public required ProxyService ProxyService { get; init; }
    public required BackupService BackupService { get; init; }
    public required RoutingLogRepository RoutingLogRepo { get; init; }
    public required CompressionSettingsRepository CompressionSettingsRepo { get; init; }
    public required ProviderCooldownService CooldownService { get; init; }
    public required CircuitBreakerService CircuitBreakerService { get; init; }
    public required ProviderHealthService ProviderHealthService { get; init; }
    public required ProviderLoadTracker LoadTracker { get; init; }
    public required ProviderRpmTracker RpmTracker { get; init; }
    public required ResponseCacheService SmartCache { get; init; }
    public required AlertService AlertService { get; init; }
    public required TokenRateLimitService TokenRateLimitService { get; init; }
    public required RetryPolicyService RetryPolicyService { get; init; }
    public required TokenMonitorService TokenMonitor { get; init; }
    public required PromptCompressionService PromptCompression { get; init; }
    public required ManagementApiHost ManagementApiHost { get; init; }
    public required ApiCargo.Services.AgentHub.AgentRegistry AgentRegistry { get; init; }
    public required ApiCargo.Services.AgentHub.TaskRepository TaskRepository { get; init; }
    public required ApiCargo.Services.AgentHub.TaskScheduler TaskScheduler { get; init; }
    public required ApiCargo.Services.AgentHub.MentionRouter MentionRouter { get; init; }
}

public sealed class AppCompositionRoot : IDisposable
{
    private readonly IHost _host;

    public AppCompositionRoot(IHost host, AppStartupContext startupContext)
    {
        _host = host;
        StartupContext = startupContext;
    }

    public IHost Host => _host;

    public IServiceProvider Services => _host.Services;

    public AppStartupContext StartupContext { get; }

    public void Dispose()
    {
        _host.Dispose();
    }
}

public static class AppStartupComposer
{
    public static void PrepareEnvironment()
    {
        SecureFolderHelper.MigrateLegacyAppDataToApiCargo();
        SecureFolderHelper.EnsureAppDataFolderRestricted();
        ApplyPendingRestoreIfPresent();
    }

    public static AppCompositionRoot ComposeRoot()
    {
        var host = Host.CreateDefaultBuilder()
            .ConfigureServices((_, services) => AppServiceRegistration.AddAppServices(services))
            .Build();
        var startupContext = host.Services.GetRequiredService<AppStartupContext>();
        return new AppCompositionRoot(host, startupContext);
    }

    public static AppStartupContext Compose()
    {
        using var root = ComposeRoot();
        return root.StartupContext;
    }

    private static void ApplyPendingRestoreIfPresent()
    {
        var dbPath = DatabaseService.GetDatabasePath();
        var pendingPath = dbPath + ".pending_restore";
        if (!File.Exists(pendingPath))
        {
            return;
        }

        File.Copy(pendingPath, dbPath, true);
        File.Delete(pendingPath);
    }

    internal static void SyncProviderCatalogs(ProviderRepository providerRepo, ProviderModelRepository modelRepo)
    {
        var providers = providerRepo.GetAll().ToList();
        var migratedProviderModels = modelRepo.MigrateProvidersFromModelsRaw(providers);
        if (migratedProviderModels > 0)
        {
            DiagnosticLog.Write("Startup", $"Migrated {migratedProviderModels} provider model entries from legacy ModelsRaw.");
        }

        var normalizedProviderModels = modelRepo.NormalizeKnownModelNames();
        if (normalizedProviderModels > 0)
        {
            DiagnosticLog.Write("Startup", $"Normalized {normalizedProviderModels} provider model identifiers to canonical names.");
        }

        var syncedLegacyCatalogs = 0;
        foreach (var provider in providers)
        {
            var enabledModelsRaw = string.Join(", ",
                modelRepo.GetByProviderId(provider.Id)
                    .Where(model => model.IsEnabled)
                    .Select(model => model.ModelName.Trim())
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .Distinct(StringComparer.OrdinalIgnoreCase));

            if (string.IsNullOrWhiteSpace(enabledModelsRaw) ||
                string.Equals(provider.ModelsRaw ?? "", enabledModelsRaw, StringComparison.Ordinal))
            {
                continue;
            }

            provider.ModelsRaw = enabledModelsRaw;
            providerRepo.Save(provider);
            syncedLegacyCatalogs++;
        }

        if (syncedLegacyCatalogs > 0)
        {
            DiagnosticLog.Write("Startup", $"Synced {syncedLegacyCatalogs} legacy ModelsRaw catalogs from ProviderModels.");
        }
    }
}
