using ApiCargo.Models;
using ApiCargo.ViewModels;
using ApiCargo.Views;
using Microsoft.Extensions.DependencyInjection;

namespace ApiCargo;

internal sealed class MainWindowDependencies
{
    public required Func<AppSettings> LoadSettings { get; init; }
    public required Action<AppSettings> SaveSettings { get; init; }
    public required Action<int> StartProxy { get; init; }
    public required Func<bool> IsProxyRunning { get; init; }
    public required Action<Action<bool>> AddProxyStateChanged { get; init; }
    public required Action<Action<bool>> RemoveProxyStateChanged { get; init; }
    public required Func<bool> IsLocked { get; init; }
    public required Action<bool> SetLocked { get; init; }
    public required Action<EventHandler> AddLockStateChanged { get; init; }
    public required Action<EventHandler> RemoveLockStateChanged { get; init; }
    public required MainWindowNavigationService Navigation { get; init; }
    public required Func<CloseChoiceWindow> CreateCloseChoiceWindow { get; init; }
    public required Func<UnlockWindow> CreateUnlockWindow { get; init; }

    // Compatibility fallback for direct construction; when App.RootServiceProvider is set, matches DI registration.
    internal static MainWindowDependencies CreateRuntime()
    {
        if (App.RootServiceProvider is { } sp)
            return sp.GetRequiredService<MainWindowDependencies>();

        return new()
        {
            LoadSettings = () => App.SettingsService.Load(),
            SaveSettings = settings => App.SettingsService.Save(settings),
            StartProxy = port => App.ProxyService.Start(port),
            IsProxyRunning = () => App.ProxyService.IsRunning,
            AddProxyStateChanged = handler => App.ProxyService.OnStateChanged += handler,
            RemoveProxyStateChanged = handler => App.ProxyService.OnStateChanged -= handler,
            IsLocked = () => App.IsLocked,
            SetLocked = locked => App.SetLocked(locked),
            AddLockStateChanged = handler => App.LockStateChanged += handler,
            RemoveLockStateChanged = handler => App.LockStateChanged -= handler,
            Navigation = new MainWindowNavigationService(
                createProvidersView: () => new ProvidersView(),
                createSubKeysView: () => new SubKeysView(),
                createUsageView: () => new UsageView(),
                createLogsView: filter => new LogsView(filter),
                createSettingsView: () => new SettingsView()),
            CreateCloseChoiceWindow = static () => new CloseChoiceWindow(),
            CreateUnlockWindow = static () => new UnlockWindow()
        };
    }
}
