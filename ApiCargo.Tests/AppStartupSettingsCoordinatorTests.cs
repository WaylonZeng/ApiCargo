using ApiCargo.Models;
using ApiCargo.Configuration;
using ApiCargo.Services;

namespace ApiCargo.Tests;

public class AppStartupSettingsCoordinatorTests
{
    [Fact]
    public void EnsureManagementApiToken_GeneratesAndPersistsWhenMissing()
    {
        var settings = new AppSettings
        {
            ManagementApiToken = ""
        };
        var saved = new List<AppSettings>();

        var result = InvokeEnsureManagementApiToken(
            settings,
            () => "ac_generated_token",
            saved.Add);

        Assert.True(result);
        Assert.Equal("ac_generated_token", settings.ManagementApiToken);
        Assert.Single(saved);
        Assert.Same(settings, saved[0]);
    }

    [Fact]
    public void EnsureManagementApiToken_DoesNothingWhenTokenAlreadyExists()
    {
        var settings = new AppSettings
        {
            ManagementApiToken = "ac_existing_token"
        };
        var saved = new List<AppSettings>();

        var result = InvokeEnsureManagementApiToken(
            settings,
            () => throw new InvalidOperationException("generator should not be called"),
            saved.Add);

        Assert.False(result);
        Assert.Equal("ac_existing_token", settings.ManagementApiToken);
        Assert.Empty(saved);
    }

    [Fact]
    public void CreateManagementApiOptions_MapsSettingsValues()
    {
        var settings = new AppSettings
        {
            ManagementApiPort = 9123,
            ManagementApiEnabled = false
        };

        var result = InvokeCreateManagementApiOptions(settings);

        Assert.Equal(9123, result.Port);
        Assert.False(result.Enabled);
    }

    private static bool InvokeEnsureManagementApiToken(
        AppSettings settings,
        Func<string> generateToken,
        Action<AppSettings> saveSettings)
    {
        return AppStartupSettingsCoordinator.EnsureManagementApiToken(
            settings,
            generateToken,
            saveSettings);
    }

    private static ManagementApiOptions InvokeCreateManagementApiOptions(AppSettings settings)
    {
        return AppStartupSettingsCoordinator.CreateManagementApiOptions(settings);
    }
}
