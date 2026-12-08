using ApiCargo.Models;

namespace ApiCargo;

internal static class MainWindowLogic
{
    internal static bool ShouldShowLockButton(AppSettings settings)
        => settings.LockFeatureEnabled && !string.IsNullOrEmpty(settings.LockPasswordHash);

    internal static string? GetCloseBehavior(AppSettings settings)
        => settings.CloseWindowDontAskAgain ? settings.CloseWindowAction : null;
}
