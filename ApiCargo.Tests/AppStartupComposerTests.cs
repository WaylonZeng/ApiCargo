using System.Runtime.CompilerServices;
using System.Reflection;
using System.Windows;
using ApiCargo.Models;
using ApiCargo.Services;
using ApiCargo.Services.Hosted;
using ApiCargo.ViewModels;
using ApiCargo.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ApiCargo.Tests;

public class AppStartupComposerTests
{
    [Fact]
    public void ComposeRoot_ReturnsStartupContextAndRootProvider()
    {
        using var root = AppStartupComposer.ComposeRoot();

        Assert.NotNull(root.Host);
        Assert.NotNull(root.Services);
        Assert.NotNull(root.StartupContext);
        Assert.Same(root.Host.Services, root.Services);
        Assert.Same(root.StartupContext, root.Services.GetRequiredService<AppStartupContext>());
    }

    [Fact]
    public void ComposeRoot_RootHostRegistersLockStateAndHostedAdapters()
    {
        using var root = AppStartupComposer.ComposeRoot();

        Assert.NotNull(root.Services.GetRequiredService<ILockStateService>());
        var hostedServices = root.Services.GetServices<IHostedService>().ToList();
        Assert.Contains(hostedServices, service => service is ManagementApiHostedService);
        Assert.Contains(hostedServices, service => service is ProviderCatalogRefreshHostedService);
    }

    [Fact]
    public void ComposeRoot_RootProviderCanResolveMainWindowOnStaThread()
    {
        using var root = AppStartupComposer.ComposeRoot();

        MainWindow? mainWindow = null;
        Exception? resolutionException = null;

        var thread = new Thread(() =>
        {
            try
            {
                EnsureThemeResourcesLoaded();
                mainWindow = root.Services.GetRequiredService<MainWindow>();
            }
            catch (Exception ex)
            {
                resolutionException = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Null(resolutionException);
        Assert.NotNull(mainWindow);
    }

    [Fact]
    public void AddAppServices_RegistersCoreCompositionRootServicesInStartupOrder()
    {
        var services = new ServiceCollection();
        var result = AppServiceRegistration.AddAppServices(services);

        Assert.Same(services, result);
        AssertSingleton<DatabaseService>(services);
        AssertSingleton<ProviderRepository>(services);
        AssertSingleton<ProviderModelRepository>(services);
        AssertSingleton<SettingsService>(services);
        AssertSingleton<ProxyService>(services);
        AssertSingleton<ManagementApiHost>(services);
        AssertSingleton<AppStartupContext>(services);
        AssertRegisteredBefore<DatabaseService, ProviderRepository>(services);
        AssertRegisteredBefore<ProviderRepository, SettingsService>(services);
        AssertRegisteredBefore<SettingsService, ProxyService>(services);
        AssertRegisteredBefore<ManagementApiHost, AppStartupContext>(services);
    }

    [Fact]
    public void AddAppServices_RegistersManagementApiHostRuntimeConfigurators()
    {
        var services = new ServiceCollection();
        AppServiceRegistration.AddAppServices(services);
        using var provider = services.BuildServiceProvider();

        var dependencies = provider.GetRequiredService<ManagementApiHostDependencies>();
        var smartCache = provider.GetRequiredService<ResponseCacheService>();
        var tokenRateLimit = provider.GetRequiredService<TokenRateLimitService>();

        dependencies.ConfigureSmartCache(true, 17);
        dependencies.ConfigureTokenRateLimit(true, 3, 30, 300);

        Assert.True(smartCache.Enabled);
        Assert.Equal(17, smartCache.TtlMinutes);
        var snapshot = tokenRateLimit.GetSnapshot("scope-a");
        Assert.True(snapshot.Enabled);
        Assert.Equal(3, snapshot.RequestLimit);
        Assert.Equal(30, snapshot.InputTokenLimit);
        Assert.Equal(300, snapshot.TotalTokenLimit);
    }

    [Fact]
    public void AddAppServices_ResolvesUiDependenciesAndFactoriesOnStaThread()
    {
        var services = new ServiceCollection();
        AppServiceRegistration.AddAppServices(services);
        using var provider = services.BuildServiceProvider();

        Exception? resolutionException = null;

        var thread = new Thread(() =>
        {
            try
            {
                EnsureThemeResourcesLoaded();

                Assert.NotNull(provider.GetRequiredService<MainWindowDependencies>());
                var providersDependencies = provider.GetRequiredService<ProvidersViewDependencies>();
                var subKeysDependencies = provider.GetRequiredService<SubKeysViewDependencies>();
                Assert.NotNull(provider.GetRequiredService<UsageViewDependencies>());
                Assert.NotNull(provider.GetRequiredService<LogsViewDependencies>());
                var providerEditorDependencies = provider.GetRequiredService<ProviderEditorDependencies>();
                Assert.NotNull(provider.GetRequiredService<SubKeyWindowDependencies>());
                Assert.NotNull(provider.GetRequiredService<SettingsViewDependencies>());

                Assert.NotNull(provider.GetRequiredService<ProvidersView>());
                Assert.NotNull(provider.GetRequiredService<SubKeysView>());
                Assert.NotNull(provider.GetRequiredService<UsageView>());
                Assert.NotNull(provider.GetRequiredService<LogsView>());
                Assert.NotNull(provider.GetRequiredService<SettingsView>());

                var logsFactory = provider.GetRequiredService<Func<UsageLogFilterRequest?, LogsView>>();
                var subKeyEditFactory = provider.GetRequiredService<Func<SubKey, SubKeyEditWindow>>();
                var subKeyResultFactory = provider.GetRequiredService<Func<string, SubKeyResultWindow>>();
                var providerEditFactory = provider.GetRequiredService<Func<Provider?, Action<Provider>, ProviderEditWindow>>();
                var providerModelsFactory = provider.GetRequiredService<Func<Provider, ProviderModelsEditWindow>>();

                Assert.NotNull(logsFactory(new UsageLogFilterRequest()));
                Assert.NotNull(subKeyEditFactory(new SubKey { Id = "subkey-1", Name = "Key A", KeyPrefix = "sk-a" }));
                Assert.NotNull(subKeyResultFactory("sk-test-secret"));
                Assert.NotNull(providerEditFactory(new Provider { Id = "provider-1", Name = "Provider A", ApiBase = "https://example.com" }, _ => { }));
                Assert.NotNull(providerModelsFactory(new Provider { Id = "provider-2", Name = "Provider B", ApiBase = "https://example.com" }));
                Assert.NotNull(providersDependencies.CreateProviderEditWindow(null, _ => { }));
                Assert.NotNull(subKeysDependencies.CreateSubKeyGenerateWindow());
                Assert.NotNull(subKeysDependencies.CreateSubKeyEditWindow(new SubKey { Id = "subkey-2", Name = "Key B", KeyPrefix = "sk-b" }));
                Assert.NotNull(subKeysDependencies.CreateSubKeyResultWindow("sk-another-secret"));
                Assert.NotNull(providerEditorDependencies.CreateProviderModelsEditWindow(new Provider { Id = "provider-3", Name = "Provider C", ApiBase = "https://example.com" }));
            }
            catch (Exception ex)
            {
                resolutionException = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Null(resolutionException);
    }

    private static T Stub<T>() where T : class
    {
        return (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    }

    private static void EnsureThemeResourcesLoaded()
    {
        var app = Application.Current as App ?? new App();
        var loadTheme = typeof(App).GetMethod("LoadTheme", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(loadTheme);
        loadTheme!.Invoke(app, null);
    }

    private static void AssertSingleton<T>(IServiceCollection services)
    {
        var descriptor = Assert.Single(services.Where(d => d.ServiceType == typeof(T)));
        Assert.Equal(ServiceLifetime.Singleton, descriptor.Lifetime);
    }

    private static void AssertRegisteredBefore<TEarlier, TLater>(IServiceCollection services)
    {
        var earlierIndex = IndexOf<TEarlier>(services);
        var laterIndex = IndexOf<TLater>(services);
        Assert.True(
            earlierIndex < laterIndex,
            $"{typeof(TEarlier).Name} should be registered before {typeof(TLater).Name}.");
    }

    private static int IndexOf<T>(IServiceCollection services)
    {
        var index = services
            .Select((descriptor, position) => new { descriptor.ServiceType, position })
            .FirstOrDefault(item => item.ServiceType == typeof(T))
            ?.position;
        Assert.NotNull(index);
        return index!.Value;
    }
}
