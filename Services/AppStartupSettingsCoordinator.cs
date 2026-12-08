using ApiCargo.Configuration;
using ApiCargo.Models;

namespace ApiCargo.Services;

public static class AppStartupSettingsCoordinator
{
    public static bool EnsureManagementApiToken(
        AppSettings settings,
        Func<string> generateToken,
        Action<AppSettings> saveSettings)
    {
        if (!string.IsNullOrWhiteSpace(settings.ManagementApiToken))
        {
            return false;
        }

        settings.ManagementApiToken = generateToken();
        saveSettings(settings);
        return true;
    }

    public static ManagementApiOptions CreateManagementApiOptions(AppSettings settings)
    {
        return new ManagementApiOptions
        {
            Port = settings.ManagementApiPort,
            Enabled = settings.ManagementApiEnabled
        };
    }
}
