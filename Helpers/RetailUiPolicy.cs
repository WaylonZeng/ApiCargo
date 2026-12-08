using System.IO;
using System.Windows;

namespace ApiCargo.Helpers;

public static class RetailUiPolicy
{
    private static bool? _advancedDiagnosticsEnabled;

    public static bool AdvancedDiagnosticsEnabled => _advancedDiagnosticsEnabled ??= ComputeAdvancedDiagnosticsEnabled();

    public static Visibility AdvancedOnlyVisibility
        => AdvancedDiagnosticsEnabled ? Visibility.Visible : Visibility.Collapsed;

    public static string MarkerFilePath
        => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ApiCargo",
            "advanced-ui.flag");

    private static bool ComputeAdvancedDiagnosticsEnabled()
    {
        var env = Environment.GetEnvironmentVariable("APICARGO_ADVANCED_UI");
        if (IsTruthy(env))
            return true;

        try
        {
            return File.Exists(MarkerFilePath);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsTruthy(string? raw)
        => string.Equals(raw, "1", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(raw, "yes", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(raw, "on", StringComparison.OrdinalIgnoreCase);
}
