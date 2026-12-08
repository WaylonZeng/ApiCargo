using ApiCargo.Helpers;
using ApiCargo.Models;
using ApiCargo.Services.Hosted;
using ApiCargo.ViewModels;
using ApiCargo.Views;
using Microsoft.Extensions.DependencyInjection;
using AgentTaskScheduler = ApiCargo.Services.AgentHub.TaskScheduler;

namespace ApiCargo.Services;

public static class AppServiceRegistration
{
    public static IServiceCollection AddAppServices(IServiceCollection services)
    {
        services.AddSingleton<DatabaseService>();
        services.AddSingleton(sp => new ProviderRepository(sp.GetRequiredService<DatabaseService>()));
        services.AddSingleton(sp => new ProviderModelRepository(sp.GetRequiredService<DatabaseService>()));
        services.AddSingleton(sp => new SubKeyRepository(sp.GetRequiredService<DatabaseService>()));
        services.AddSingleton(sp => new ProxyMemoryBankRepository(sp.GetRequiredService<DatabaseService>()));
        services.AddSingleton(sp =>
        {
            MemoryBankOpenAiSidecar.Configure(
                () => sp.GetRequiredService<SettingsService>().Load(),
                provider => sp.GetRequiredService<ProviderRepository>().DecryptApiKey(provider));
            return new ProxyMemoryBankService(
                sp.GetRequiredService<ProxyMemoryBankRepository>(),
                sp.GetRequiredService<ProviderRepository>(),
                sp.GetRequiredService<ProviderModelRepository>(),
                sp.GetRequiredService<MemoryBankSidecarStatsRepository>(),
                sp.GetRequiredService<SubKeyRepository>());
        });
        services.AddSingleton(sp => new MemoryBankSidecarStatsRepository(sp.GetRequiredService<DatabaseService>()));
        services.AddSingleton(sp => new UsageLogRepository(sp.GetRequiredService<DatabaseService>()));
        services.AddSingleton(sp => new RequestLogRepository(sp.GetRequiredService<DatabaseService>()));
        services.AddSingleton(sp => new CompressionLogRepository(sp.GetRequiredService<DatabaseService>()));
        services.AddSingleton(sp => new SettingsService(sp.GetRequiredService<DatabaseService>()));
        services.AddSingleton<ILockStateService, LockStateService>();
        services.AddSingleton(sp => new RoutingLogRepository(sp.GetRequiredService<DatabaseService>()));
        services.AddSingleton(sp => new CompressionSettingsRepository(sp.GetRequiredService<DatabaseService>()));
        services.AddSingleton(sp =>
        {
            var providerRepo = sp.GetRequiredService<ProviderRepository>();
            var modelRepo = sp.GetRequiredService<ProviderModelRepository>();
            AppStartupComposer.SyncProviderCatalogs(providerRepo, modelRepo);

            var settingsService = sp.GetRequiredService<SettingsService>();
            var settings = settingsService.Load();
            AppStartupSettingsCoordinator.EnsureManagementApiToken(
                settings,
                ManagementApiTokenHelper.Generate,
                settingsService.Save);
            return settings;
        });

        services.AddSingleton<ProviderCooldownService>(sp =>
        {
            var settings = sp.GetRequiredService<AppSettings>();
            var providerRepo = sp.GetRequiredService<ProviderRepository>();
            var alertService = sp.GetRequiredService<AlertService>();
            var cooldownService = new ProviderCooldownService();
            StartupHelper.SetRunAtStartup(settings.RunAtStartup);
            cooldownService.Configure(settings.CooldownTimeSeconds, settings.AllowedFailsPerMinute);
            cooldownService.OnCooldownTriggered += providerId =>
            {
                var name = providerRepo.GetById(providerId)?.Name ?? providerId;
                alertService.FireCooldown(providerId, name);
            };
            return cooldownService;
        });
        services.AddSingleton<CircuitBreakerService>(sp =>
        {
            var providerRepo = sp.GetRequiredService<ProviderRepository>();
            var circuitBreakerService = new CircuitBreakerService();
            circuitBreakerService.OnCircuitOpened += (providerId, modelName) =>
            {
                var providerName = providerRepo.GetById(providerId)?.Name ?? providerId;
                var scope = string.IsNullOrWhiteSpace(modelName) ? providerName : $"{providerName} / {modelName}";
                DiagnosticLog.Write("CircuitBreaker", $"Circuit opened for {scope}");
            };
            return circuitBreakerService;
        });
        services.AddSingleton<ProviderLoadTracker>();
        services.AddSingleton<ProviderRpmTracker>();
        services.AddSingleton(sp => new AlertService(
            () => sp.GetRequiredService<SettingsService>().Load()));
        services.AddSingleton(sp => new ApiCargo.Services.AgentHub.AgentRegistry(sp.GetRequiredService<DatabaseService>()));
        services.AddSingleton(sp => new ApiCargo.Services.AgentHub.TaskRepository(sp.GetRequiredService<DatabaseService>()));
        services.AddSingleton<AgentTaskScheduler>(sp => new AgentTaskScheduler(
            sp.GetRequiredService<ApiCargo.Services.AgentHub.AgentRegistry>(),
            sp.GetRequiredService<ApiCargo.Services.AgentHub.TaskRepository>()));
        services.AddSingleton(sp => new ApiCargo.Services.AgentHub.MentionRouter(
            sp.GetRequiredService<ApiCargo.Services.AgentHub.AgentRegistry>(),
            sp.GetRequiredService<AgentTaskScheduler>()));
        services.AddSingleton<TaskClassifier>();
        services.AddSingleton<ProviderPerformanceTracker>();
        services.AddSingleton(sp => new ProviderHealthService(
            sp.GetRequiredService<ProviderPerformanceTracker>(),
            sp.GetRequiredService<ProviderCooldownService>(),
            sp.GetRequiredService<CircuitBreakerService>()));
        services.AddSingleton(sp => new RoutingEngine(
            sp.GetRequiredService<TaskClassifier>(),
            sp.GetRequiredService<ProviderRepository>(),
            sp.GetRequiredService<ProviderModelRepository>(),
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<ProviderCooldownService>(),
            sp.GetRequiredService<CircuitBreakerService>(),
            sp.GetRequiredService<ProviderHealthService>(),
            sp.GetRequiredService<ProviderLoadTracker>(),
            sp.GetRequiredService<ProviderRpmTracker>(),
            sp.GetRequiredService<ProviderPerformanceTracker>()));
        services.AddSingleton<TokenRateLimitService>(sp =>
        {
            var settings = sp.GetRequiredService<AppSettings>();
            var tokenRateLimitService = new TokenRateLimitService();
            tokenRateLimitService.Configure(
                settings.TokenRateLimitEnabled,
                settings.TokenRateLimitRequestsPerMinute,
                settings.TokenRateLimitInputTokensPerMinute,
                settings.TokenRateLimitTotalTokensPerMinute);
            return tokenRateLimitService;
        });
        services.AddSingleton<RetryPolicyService>(_ =>
        {
            var retryPolicyService = new RetryPolicyService();
            retryPolicyService.Configure();
            return retryPolicyService;
        });
        services.AddSingleton<TokenMonitorService>();
        services.AddSingleton(sp => new PromptCompressionService(sp.GetRequiredService<CompressionSettingsRepository>()));
        services.AddSingleton<ResponseCacheService>(sp =>
        {
            var settings = sp.GetRequiredService<AppSettings>();
            var smartCache = new ResponseCacheService();
            smartCache.Configure(settings.CacheEnabled, settings.CacheTtlMinutes);
            return smartCache;
        });
        services.AddSingleton(sp => new ProxyService(
            routingEngine: sp.GetRequiredService<RoutingEngine>(),
            cooldown: sp.GetRequiredService<ProviderCooldownService>(),
            circuitBreaker: sp.GetRequiredService<CircuitBreakerService>(),
            loadTracker: sp.GetRequiredService<ProviderLoadTracker>(),
            rpmTracker: sp.GetRequiredService<ProviderRpmTracker>(),
            smartCache: sp.GetRequiredService<ResponseCacheService>(),
            alertService: sp.GetRequiredService<AlertService>(),
            perfTracker: sp.GetRequiredService<ProviderPerformanceTracker>(),
            tokenMonitor: sp.GetRequiredService<TokenMonitorService>(),
            tokenRateLimit: sp.GetRequiredService<TokenRateLimitService>(),
            retryPolicy: sp.GetRequiredService<RetryPolicyService>(),
            promptCompression: sp.GetRequiredService<PromptCompressionService>(),
            database: sp.GetRequiredService<DatabaseService>(),
            settingsService: sp.GetRequiredService<SettingsService>(),
            providerRepo: sp.GetRequiredService<ProviderRepository>(),
            providerModelRepo: sp.GetRequiredService<ProviderModelRepository>(),
            subKeyRepo: sp.GetRequiredService<SubKeyRepository>(),
            usageLogRepo: sp.GetRequiredService<UsageLogRepository>(),
            compressionLogRepo: sp.GetRequiredService<CompressionLogRepository>(),
            requestLogRepo: sp.GetRequiredService<RequestLogRepository>(),
            routingLogRepo: sp.GetRequiredService<RoutingLogRepository>(),
            compressionSettingsRepo: sp.GetRequiredService<CompressionSettingsRepository>(),
            proxyMemoryBankService: sp.GetRequiredService<ProxyMemoryBankService>()));
        services.AddSingleton(sp => new BackupService(
            sp.GetRequiredService<DatabaseService>(),
            sp.GetRequiredService<SettingsService>()));
        services.AddSingleton(sp => new ManagementApiHostDependencies
        {
            ProviderRepo = sp.GetRequiredService<ProviderRepository>(),
            ModelRepo = sp.GetRequiredService<ProviderModelRepository>(),
            SubKeyRepo = sp.GetRequiredService<SubKeyRepository>(),
            SettingsService = sp.GetRequiredService<SettingsService>(),
            UsageLogRepo = sp.GetRequiredService<UsageLogRepository>(),
            CompressionSettingsRepo = sp.GetRequiredService<CompressionSettingsRepository>(),
            ProviderHealthService = sp.GetRequiredService<ProviderHealthService>(),
            CircuitBreakerService = sp.GetRequiredService<CircuitBreakerService>(),
            TokenRateLimitService = sp.GetRequiredService<TokenRateLimitService>(),
            RequestLogRepo = sp.GetRequiredService<RequestLogRepository>(),
            RoutingLogRepo = sp.GetRequiredService<RoutingLogRepository>(),
            ConfigureSmartCache = (enabled, ttlMinutes) => sp.GetRequiredService<ResponseCacheService>().Configure(enabled, ttlMinutes),
            ConfigureTokenRateLimit = (enabled, requestsPerMinute, inputTokensPerMinute, totalTokensPerMinute) =>
                sp.GetRequiredService<TokenRateLimitService>().Configure(
                    enabled,
                    requestsPerMinute,
                    inputTokensPerMinute,
                    totalTokensPerMinute)
        });
        services.AddSingleton(sp => new ManagementApiHost(
            AppStartupSettingsCoordinator.CreateManagementApiOptions(sp.GetRequiredService<AppSettings>()),
            sp.GetRequiredService<ManagementApiHostDependencies>()));
        services.AddHostedService<ManagementApiHostedService>();
        services.AddSingleton<ProviderCatalogRefreshService>();
        services.AddHostedService<ProviderCatalogRefreshHostedService>();
        services.AddSingleton(sp =>
        {
            var settings = sp.GetRequiredService<AppSettings>();
            var database = sp.GetRequiredService<DatabaseService>();
            var providerRepo = sp.GetRequiredService<ProviderRepository>();
            var modelRepo = sp.GetRequiredService<ProviderModelRepository>();
            var subKeyRepo = sp.GetRequiredService<SubKeyRepository>();
            var proxyMemoryBankRepo = sp.GetRequiredService<ProxyMemoryBankRepository>();
            var proxyMemoryBankService = sp.GetRequiredService<ProxyMemoryBankService>();
            var memoryBankSidecarStatsRepo = sp.GetRequiredService<MemoryBankSidecarStatsRepository>();
            var usageLogRepo = sp.GetRequiredService<UsageLogRepository>();
            var requestLogRepo = sp.GetRequiredService<RequestLogRepository>();
            var compressionLogRepo = sp.GetRequiredService<CompressionLogRepository>();
            var settingsService = sp.GetRequiredService<SettingsService>();
            var proxyService = sp.GetRequiredService<ProxyService>();
            var backupService = sp.GetRequiredService<BackupService>();
            var routingLogRepo = sp.GetRequiredService<RoutingLogRepository>();
            var compressionSettingsRepo = sp.GetRequiredService<CompressionSettingsRepository>();
            var cooldownService = sp.GetRequiredService<ProviderCooldownService>();
            var circuitBreakerService = sp.GetRequiredService<CircuitBreakerService>();
            var providerHealthService = sp.GetRequiredService<ProviderHealthService>();
            var loadTracker = sp.GetRequiredService<ProviderLoadTracker>();
            var rpmTracker = sp.GetRequiredService<ProviderRpmTracker>();
            var smartCache = sp.GetRequiredService<ResponseCacheService>();
            var alertService = sp.GetRequiredService<AlertService>();
            var tokenRateLimitService = sp.GetRequiredService<TokenRateLimitService>();
            var retryPolicyService = sp.GetRequiredService<RetryPolicyService>();
            var tokenMonitor = sp.GetRequiredService<TokenMonitorService>();
            var promptCompression = sp.GetRequiredService<PromptCompressionService>();
            var managementApiHost = sp.GetRequiredService<ManagementApiHost>();
            var agentRegistry = sp.GetRequiredService<ApiCargo.Services.AgentHub.AgentRegistry>();
            var taskRepository = sp.GetRequiredService<ApiCargo.Services.AgentHub.TaskRepository>();
            var taskScheduler = sp.GetRequiredService<AgentTaskScheduler>();
            var mentionRouter = sp.GetRequiredService<ApiCargo.Services.AgentHub.MentionRouter>();

            return new AppStartupContext
            {
                Settings = settings,
                Database = database,
                ProviderRepo = providerRepo,
                ModelRepo = modelRepo,
                SubKeyRepo = subKeyRepo,
                ProxyMemoryBankRepo = proxyMemoryBankRepo,
                ProxyMemoryBankService = proxyMemoryBankService,
                MemoryBankSidecarStatsRepo = memoryBankSidecarStatsRepo,
                UsageLogRepo = usageLogRepo,
                RequestLogRepo = requestLogRepo,
                CompressionLogRepo = compressionLogRepo,
                SettingsService = settingsService,
                ProxyService = proxyService,
                BackupService = backupService,
                RoutingLogRepo = routingLogRepo,
                CompressionSettingsRepo = compressionSettingsRepo,
                CooldownService = cooldownService,
                CircuitBreakerService = circuitBreakerService,
                ProviderHealthService = providerHealthService,
                LoadTracker = loadTracker,
                RpmTracker = rpmTracker,
                SmartCache = smartCache,
                AlertService = alertService,
                TokenRateLimitService = tokenRateLimitService,
                RetryPolicyService = retryPolicyService,
                TokenMonitor = tokenMonitor,
                PromptCompression = promptCompression,
                ManagementApiHost = managementApiHost,
                AgentRegistry = agentRegistry,
                TaskRepository = taskRepository,
                TaskScheduler = taskScheduler,
                MentionRouter = mentionRouter
            };
        });
        // Production UI wiring now resolves from DI. CreateRuntime() stays only as a
        // compatibility fallback for direct construction and incremental migration.
        services.AddTransient(sp =>
        {
            var lockState = sp.GetRequiredService<ILockStateService>();
            return new MainWindowDependencies
            {
            LoadSettings = () => sp.GetRequiredService<SettingsService>().Load(),
            SaveSettings = settings => sp.GetRequiredService<SettingsService>().Save(settings),
            StartProxy = port => sp.GetRequiredService<ProxyService>().Start(port),
            IsProxyRunning = () => sp.GetRequiredService<ProxyService>().IsRunning,
            AddProxyStateChanged = handler => sp.GetRequiredService<ProxyService>().OnStateChanged += handler,
            RemoveProxyStateChanged = handler => sp.GetRequiredService<ProxyService>().OnStateChanged -= handler,
            IsLocked = () => lockState.IsLocked,
            SetLocked = lockState.SetLocked,
            AddLockStateChanged = handler => lockState.LockStateChanged += handler,
            RemoveLockStateChanged = handler => lockState.LockStateChanged -= handler,
            Navigation = new MainWindowNavigationService(
                createProvidersView: () => sp.GetRequiredService<ProvidersView>(),
                createSubKeysView: () => sp.GetRequiredService<SubKeysView>(),
                createUsageView: () => sp.GetRequiredService<UsageView>(),
                createLogsView: filter => sp.GetRequiredService<Func<UsageLogFilterRequest?, LogsView>>()(filter),
                createSettingsView: () => sp.GetRequiredService<SettingsView>()),
            CreateCloseChoiceWindow = static () => new CloseChoiceWindow(),
            CreateUnlockWindow = static () => new UnlockWindow()
            };
        });
        services.AddTransient(sp => CreateProvidersViewDependencies(sp));
        services.AddTransient(sp => CreateSubKeysViewDependencies(sp));
        services.AddTransient(sp => CreateUsageViewDependencies(sp));
        services.AddTransient(sp => CreateLogsViewDependencies(sp));
        services.AddTransient(sp => CreateProviderEditorDependencies(sp));
        services.AddTransient(sp => CreateSubKeyWindowDependencies(sp));
        services.AddTransient(sp => CreateSettingsViewDependencies(sp));
        services.AddTransient(sp => new MainWindow(sp.GetRequiredService<MainWindowDependencies>()));
        services.AddTransient<EulaWindow>();
        services.AddTransient(sp => new ProvidersView(sp.GetRequiredService<ProvidersViewDependencies>()));
        services.AddTransient(sp => new SubKeysView(sp.GetRequiredService<SubKeysViewDependencies>()));
        services.AddTransient(sp => new UsageView(sp.GetRequiredService<UsageViewDependencies>()));
        services.AddTransient(sp => new LogsView(null, sp.GetRequiredService<LogsViewDependencies>()));
        services.AddTransient(sp => new SettingsView(sp.GetRequiredService<SettingsViewDependencies>()));
        services.AddTransient(sp => new SubKeyGenerateWindow(sp.GetRequiredService<SubKeyWindowDependencies>()));
        services.AddTransient<Func<UsageLogFilterRequest?, LogsView>>(sp =>
            initialFilter => new LogsView(initialFilter, sp.GetRequiredService<LogsViewDependencies>()));
        services.AddTransient<Func<SubKey, SubKeyEditWindow>>(sp =>
            subKey => new SubKeyEditWindow(subKey, sp.GetRequiredService<SubKeyWindowDependencies>()));
        services.AddTransient<Func<string, SubKeyResultWindow>>(_ =>
            fullKey => new SubKeyResultWindow(fullKey));
        services.AddTransient<Func<Provider?, Action<Provider>, ProviderEditWindow>>(sp =>
            (provider, onSave) => new ProviderEditWindow(provider, onSave, sp.GetRequiredService<ProviderEditorDependencies>()));
        services.AddTransient<Func<Provider, ProviderModelsEditWindow>>(sp =>
            provider => new ProviderModelsEditWindow(provider, sp.GetRequiredService<ProviderEditorDependencies>()));

        return services;
    }

    private static ProvidersViewDependencies CreateProvidersViewDependencies(IServiceProvider sp)
    {
        var settingsService = sp.GetRequiredService<SettingsService>();
        var usageLogRepo = sp.GetRequiredService<UsageLogRepository>();
        var providerRepo = sp.GetRequiredService<ProviderRepository>();
        var modelRepo = sp.GetRequiredService<ProviderModelRepository>();
        var cooldownService = sp.GetRequiredService<ProviderCooldownService>();
        var subKeyRepo = sp.GetRequiredService<SubKeyRepository>();
        var lockState = sp.GetRequiredService<ILockStateService>();

        return new ProvidersViewDependencies
        {
            IsLocked = () => lockState.IsLocked,
            AddLockStateChanged = handler => lockState.LockStateChanged += handler,
            RemoveLockStateChanged = handler => lockState.LockStateChanged -= handler,
            LoadSettings = settingsService.Load,
            SaveSettings = settingsService.Save,
            GetTodayCostByProvider = usageLogRepo.GetTodayCostByProvider,
            GetRecentUsageLogs = () => usageLogRepo.GetForRange(DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddMinutes(1)),
            GetAllProviders = providerRepo.GetAll,
            GetModelCountByProviderId = providerId => modelRepo.GetByProviderId(providerId).Count,
            GetCooldownState = providerId => (cooldownService.IsInCooldown(providerId), cooldownService.GetRemainingCooldown(providerId)),
            GetTodayStats = usageLogRepo.GetTodayStats,
            SaveProvider = providerRepo.Save,
            GetAllSubKeys = subKeyRepo.GetAll,
            DeleteModelsByProviderId = modelRepo.DeleteByProviderId,
            DeleteProvider = providerRepo.Delete,
            CreateProviderEditWindow = (provider, onSave) => sp.GetRequiredService<Func<Provider?, Action<Provider>, ProviderEditWindow>>()(provider, onSave)
        };
    }

    private static SubKeysViewDependencies CreateSubKeysViewDependencies(IServiceProvider sp)
    {
        var providerRepo = sp.GetRequiredService<ProviderRepository>();
        var usageLogRepo = sp.GetRequiredService<UsageLogRepository>();
        var subKeyRepo = sp.GetRequiredService<SubKeyRepository>();
        var proxyMemoryBankRepo = sp.GetRequiredService<ProxyMemoryBankRepository>();
        var lockState = sp.GetRequiredService<ILockStateService>();

        return new SubKeysViewDependencies
        {
            ResolveProviderName = providerId => providerRepo.GetById(providerId)?.Name ?? providerId,
            IsLocked = () => lockState.IsLocked,
            AddLockStateChanged = handler => lockState.LockStateChanged += handler,
            RemoveLockStateChanged = handler => lockState.LockStateChanged -= handler,
            AddUsageAdded = handler => usageLogRepo.UsageAdded += handler,
            RemoveUsageAdded = handler => usageLogRepo.UsageAdded -= handler,
            GetAllSubKeys = subKeyRepo.GetAll,
            GetStatsBySubKeyForCurrentMonth = usageLogRepo.GetStatsBySubKeyForCurrentMonth,
            GetStatsBySubKeyAndProviderForCurrentMonth = usageLogRepo.GetStatsBySubKeyAndProviderForCurrentMonth,
            GetAllProviders = providerRepo.GetAll,
            GenerateNewKey = (name, monthlyQuota, dailyTokenQuota, monthlyTokenQuota, allowedProviders) =>
                subKeyRepo.GenerateNewKey(name, monthlyQuota, dailyTokenQuota, monthlyTokenQuota, allowedProviders, out _),
            SaveSubKey = subKeyRepo.Save,
            DeleteSubKey = subKeyRepo.Delete,
            DeleteProxyMemory = proxyMemoryBankRepo.DeleteAll,
            CreateSubKeyGenerateWindow = () => sp.GetRequiredService<SubKeyGenerateWindow>(),
            CreateSubKeyEditWindow = subKey => sp.GetRequiredService<Func<SubKey, SubKeyEditWindow>>()(subKey),
            CreateSubKeyResultWindow = fullKey => sp.GetRequiredService<Func<string, SubKeyResultWindow>>()(fullKey)
        };
    }

    private static UsageViewDependencies CreateUsageViewDependencies(IServiceProvider sp)
    {
        var usageLogRepo = sp.GetRequiredService<UsageLogRepository>();
        var providerRepo = sp.GetRequiredService<ProviderRepository>();
        var subKeyRepo = sp.GetRequiredService<SubKeyRepository>();

        return new UsageViewDependencies
        {
            AddUsageAdded = handler => usageLogRepo.UsageAdded += handler,
            RemoveUsageAdded = handler => usageLogRepo.UsageAdded -= handler,
            GetUsageLogsForRange = usageLogRepo.GetForRange,
            GetUsageStatsForRange = usageLogRepo.GetStatsForRange,
            GetProviderCatalog = () => providerRepo.GetAll().ToDictionary(provider => provider.Id, StringComparer.OrdinalIgnoreCase),
            GetSubKeyCatalog = () => subKeyRepo.GetAll().ToDictionary(subKey => subKey.Id, StringComparer.OrdinalIgnoreCase)
        };
    }

    private static LogsViewDependencies CreateLogsViewDependencies(IServiceProvider sp)
    {
        var subKeyRepo = sp.GetRequiredService<SubKeyRepository>();
        var providerRepo = sp.GetRequiredService<ProviderRepository>();
        var requestLogRepo = sp.GetRequiredService<RequestLogRepository>();
        var routingLogRepo = sp.GetRequiredService<RoutingLogRepository>();
        var compressionLogRepo = sp.GetRequiredService<CompressionLogRepository>();
        var settingsService = sp.GetRequiredService<SettingsService>();

        return new LogsViewDependencies
        {
            ResolveSubKeyName = subKeyId => subKeyRepo.GetById(subKeyId)?.Name ?? subKeyId,
            ResolveProviderName = providerId => providerRepo.GetById(providerId)?.Name ?? providerId,
            AddRequestAdded = handler => requestLogRepo.RequestAdded += handler,
            RemoveRequestAdded = handler => requestLogRepo.RequestAdded -= handler,
            AddRoutingAdded = handler => routingLogRepo.RoutingAdded += handler,
            RemoveRoutingAdded = handler => routingLogRepo.RoutingAdded -= handler,
            AddCompressionAdded = handler => compressionLogRepo.CompressionAdded += handler,
            RemoveCompressionAdded = handler => compressionLogRepo.CompressionAdded -= handler,
            GetRequestLogsPaged = requestLogRepo.GetPaged,
            AreRoutingLogsEnabled = () => settingsService.Load().EnableRoutingLogs,
            GetRoutingLogsPaged = routingLogRepo.GetPaged,
            GetCompressionLogsPaged = compressionLogRepo.GetPaged,
            ClearRequestLogs = requestLogRepo.Clear,
            ClearRoutingLogs = routingLogRepo.Clear,
            ClearCompressionLogs = compressionLogRepo.Clear
        };
    }

    private static ProviderEditorDependencies CreateProviderEditorDependencies(IServiceProvider sp)
    {
        var settingsService = sp.GetRequiredService<SettingsService>();
        var providerRepo = sp.GetRequiredService<ProviderRepository>();
        var modelRepo = sp.GetRequiredService<ProviderModelRepository>();

        return new ProviderEditorDependencies
        {
            ShouldSkipSslCertificateValidation = () => settingsService.Load().SkipSslCertificateValidation,
            DecryptApiKey = providerRepo.DecryptApiKey,
            GetModelsByProviderId = modelRepo.GetByProviderId,
            SaveModel = modelRepo.Save,
            DeleteModelsByProviderId = modelRepo.DeleteByProviderId,
            DeleteProvider = providerRepo.Delete,
            NormalizeModelsRaw = modelRepo.NormalizeModelsRaw,
            SaveProvider = providerRepo.Save,
            EnsureCatalogFromModelsRaw = (provider, pruneMissing) => modelRepo.EnsureCatalogFromModelsRaw(provider, pruneMissing),
            GetProviderCount = () => providerRepo.GetAll().Count,
            DeleteModel = modelRepo.Delete,
            CreateProviderModelsEditWindow = provider => sp.GetRequiredService<Func<Provider, ProviderModelsEditWindow>>()(provider)
        };
    }

    private static SubKeyWindowDependencies CreateSubKeyWindowDependencies(IServiceProvider sp)
    {
        var providerRepo = sp.GetRequiredService<ProviderRepository>();
        var subKeyRepo = sp.GetRequiredService<SubKeyRepository>();

        return new SubKeyWindowDependencies
        {
            GetAllProviders = providerRepo.GetAll,
            GetSubKeyById = subKeyRepo.GetById,
            GenerateSubKey = (name, monthlyQuota, dailyTokenQuota, monthlyTokenQuota, allowedProviders) =>
            {
                var key = subKeyRepo.GenerateNewKey(name, monthlyQuota, dailyTokenQuota, monthlyTokenQuota, allowedProviders, out var entity);
                return (key, entity);
            },
            SaveSubKey = subKeyRepo.Save
        };
    }

    private static SettingsViewDependencies CreateSettingsViewDependencies(IServiceProvider sp)
    {
        var settingsService = sp.GetRequiredService<SettingsService>();
        var compressionSettingsRepo = sp.GetRequiredService<CompressionSettingsRepository>();
        var proxyService = sp.GetRequiredService<ProxyService>();
        var cooldownService = sp.GetRequiredService<ProviderCooldownService>();
        var smartCache = sp.GetRequiredService<ResponseCacheService>();
        var backupService = sp.GetRequiredService<BackupService>();
        var usageLogRepo = sp.GetRequiredService<UsageLogRepository>();
        var proxyMemoryBankService = sp.GetRequiredService<ProxyMemoryBankService>();
        var proxyMemoryBankRepo = sp.GetRequiredService<ProxyMemoryBankRepository>();
        var providerRepo = sp.GetRequiredService<ProviderRepository>();
        var modelRepo = sp.GetRequiredService<ProviderModelRepository>();
        var memoryBankSidecarStatsRepo = sp.GetRequiredService<MemoryBankSidecarStatsRepository>();
        var lockState = sp.GetRequiredService<ILockStateService>();

        return new SettingsViewDependencies
        {
            LoadSettings = settingsService.Load,
            SaveSettings = settingsService.Save,
            GetCompressionSettings = compressionSettingsRepo.Get,
            SaveCompressionSettings = compressionSettingsRepo.Save,
            GetDefaultBackupFolder = BackupService.GetDefaultBackupFolder,
            AddLockStateChanged = handler => lockState.LockStateChanged += handler,
            RemoveLockStateChanged = handler => lockState.LockStateChanged -= handler,
            IsLocked = () => lockState.IsLocked,
            IsProxyRunning = () => proxyService.IsRunning,
            StopProxyAsync = proxyService.StopAsync,
            StartProxy = proxyService.Start,
            ConfigureCooldown = cooldownService.Configure,
            ConfigureSmartCache = smartCache.Configure,
            RefreshAutoBackup = backupService.RefreshAutoBackup,
            CreateEncryptedBackup = folder => backupService.CreateBackup(folder, encrypted: true),
            RestoreFromBackup = path =>
            {
                var success = backupService.RestoreFromBackup(path, out var errorMessage);
                return (success, errorMessage);
            },
            ClearUsageLogs = usageLogRepo.Clear,
            IsMultiSubKeyDeployment = proxyMemoryBankService.IsMultiSubKeyDeployment,
            NeedsMultiUserRiskAcknowledgement = proxyMemoryBankService.NeedsMultiUserRiskAcknowledgement,
            DeleteAllGlobalMemoryBank = proxyMemoryBankRepo.DeleteAllGlobal,
            GetAllProviders = providerRepo.GetAll,
            GetAllModels = modelRepo.GetAll,
            GetModelsByProviderId = modelRepo.GetByProviderId,
            GetModelById = modelRepo.GetById,
            GetMemoryBankSidecarTotals = memoryBankSidecarStatsRepo.GetTotals,
            RefreshProviderCatalogNowAsync = () => sp.GetRequiredService<ProviderCatalogRefreshService>().RefreshNowAsync()
        };
    }

}
