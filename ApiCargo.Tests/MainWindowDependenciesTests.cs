using ApiCargo.Services;
using ApiCargo.Views;
using Microsoft.Extensions.DependencyInjection;

namespace ApiCargo.Tests;

public class MainWindowDependenciesTests
{
    [Fact]
    public void CreateRuntime_UsesRootServiceProviderWhenSet()
    {
        var services = new ServiceCollection();
        AppServiceRegistration.AddAppServices(services);
        using var provider = services.BuildServiceProvider();
        var previous = App.RootServiceProvider;
        try
        {
            App.SetRootServiceProvider(provider);
            var fromCreateRuntime = MainWindowDependencies.CreateRuntime();
            var fromDi = provider.GetRequiredService<MainWindowDependencies>();
            Assert.NotNull(fromCreateRuntime);
            Assert.NotNull(fromDi);
            Assert.NotSame(fromCreateRuntime, fromDi);
        }
        finally
        {
            App.SetRootServiceProvider(previous);
        }
    }

    [Fact]
    public void ViewDependenciesCreateRuntime_UseRootServiceProviderWhenSet()
    {
        var services = new ServiceCollection();
        AppServiceRegistration.AddAppServices(services);
        using var provider = services.BuildServiceProvider();
        var previous = App.RootServiceProvider;
        try
        {
            App.SetRootServiceProvider(provider);
            Assert.NotNull(ProvidersViewDependencies.CreateRuntime());
            Assert.NotNull(SubKeysViewDependencies.CreateRuntime());
            Assert.NotNull(UsageViewDependencies.CreateRuntime());
            Assert.NotNull(LogsViewDependencies.CreateRuntime());
            Assert.NotNull(SettingsViewDependencies.CreateRuntime());
            Assert.NotNull(SubKeyWindowDependencies.CreateRuntime());
            Assert.NotNull(ProviderEditorDependencies.CreateRuntime());
        }
        finally
        {
            App.SetRootServiceProvider(previous);
        }
    }
}
