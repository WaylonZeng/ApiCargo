using ApiCargo.ViewModels;

namespace ApiCargo.Tests;

public class MainWindowNavigationServiceTests
{
    [Fact]
    public void NavigateTo_UsesFactoriesAndCachesSettingsView()
    {
        var providersA = new object();
        var providersB = new object();
        var settings = new object();
        var providersCalls = 0;
        var settingsCalls = 0;

        var navigation = new MainWindowNavigationService(
            createProvidersView: () => ++providersCalls == 1 ? providersA : providersB,
            createSubKeysView: () => new object(),
            createUsageView: () => new object(),
            createLogsView: _ => new object(),
            createSettingsView: () =>
            {
                settingsCalls++;
                return settings;
            });

        Assert.Same(providersA, navigation.NavigateTo("Providers"));
        Assert.Same(settings, navigation.NavigateTo("Settings"));
        Assert.Same(settings, navigation.NavigateTo("Settings"));
        Assert.Same(providersB, navigation.NavigateTo("UnknownPage"));
        Assert.Equal("Providers", navigation.CurrentPage);
        Assert.Equal(2, providersCalls);
        Assert.Equal(1, settingsCalls);
    }

    [Fact]
    public void NavigateToLogs_UsesParameterizedLogsFactory()
    {
        var expectedFilter = new UsageLogFilterRequest
        {
            ProviderId = "provider-a",
            SearchText = "cache"
        };

        UsageLogFilterRequest? actualFilter = null;
        var expectedView = new object();
        var navigation = new MainWindowNavigationService(
            createProvidersView: () => new object(),
            createSubKeysView: () => new object(),
            createUsageView: () => new object(),
            createLogsView: filter =>
            {
                actualFilter = filter;
                return expectedView;
            },
            createSettingsView: () => new object());

        var actualView = navigation.NavigateToLogs(expectedFilter);

        Assert.Same(expectedView, actualView);
        Assert.Same(expectedFilter, actualFilter);
        Assert.Equal("Logs", navigation.CurrentPage);
    }
}
