using ApiCargo.ViewModels;

namespace ApiCargo;

internal sealed class MainWindowNavigationService
{
    private readonly Func<object> _createProvidersView;
    private readonly Func<object> _createSubKeysView;
    private readonly Func<object> _createUsageView;
    private readonly Func<UsageLogFilterRequest?, object> _createLogsView;
    private readonly Func<object> _createSettingsView;
    private object? _cachedSettingsView;

    public MainWindowNavigationService(
        Func<object> createProvidersView,
        Func<object> createSubKeysView,
        Func<object> createUsageView,
        Func<UsageLogFilterRequest?, object> createLogsView,
        Func<object> createSettingsView)
    {
        _createProvidersView = createProvidersView;
        _createSubKeysView = createSubKeysView;
        _createUsageView = createUsageView;
        _createLogsView = createLogsView;
        _createSettingsView = createSettingsView;
    }

    public string CurrentPage { get; private set; } = "Providers";

    public object NavigateTo(string page)
    {
        CurrentPage = page switch
        {
            "Providers" => "Providers",
            "SubKeys" => "SubKeys",
            "Usage" => "Usage",
            "Logs" => "Logs",
            "Settings" => "Settings",
            _ => "Providers"
        };

        return CurrentPage switch
        {
            "Providers" => _createProvidersView(),
            "SubKeys" => _createSubKeysView(),
            "Usage" => _createUsageView(),
            "Logs" => _createLogsView(null),
            "Settings" => _cachedSettingsView ??= _createSettingsView(),
            _ => _createProvidersView()
        };
    }

    public object NavigateToLogs(UsageLogFilterRequest filter)
    {
        CurrentPage = "Logs";
        return _createLogsView(filter);
    }
}
