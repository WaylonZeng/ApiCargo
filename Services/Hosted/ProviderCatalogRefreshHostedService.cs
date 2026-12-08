using ApiCargo.Helpers;
using Microsoft.Extensions.Hosting;

namespace ApiCargo.Services.Hosted;

public class ProviderCatalogRefreshHostedService : IHostedService, IDisposable
{
    private readonly ProviderCatalogRefreshService _refreshService;
    private readonly SettingsService _settingsService;
    private CancellationTokenSource? _cts;
    private Task? _backgroundTask;

    public ProviderCatalogRefreshHostedService(
        ProviderCatalogRefreshService refreshService,
        SettingsService settingsService)
    {
        _refreshService = refreshService;
        _settingsService = settingsService;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _backgroundTask = Task.Run(() => RunAsync(_cts.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_cts != null)
        {
            _cts.Cancel();
        }

        if (_backgroundTask != null)
        {
            await Task.WhenAny(_backgroundTask, Task.Delay(TimeSpan.FromSeconds(5), cancellationToken));
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var settings = _settingsService.Load();
            if (!settings.AutoRefreshProviderModels)
                return;

            var startupDelaySeconds = Math.Clamp(settings.ProviderModelRefreshStartupDelaySeconds, 0, 300);
            if (startupDelaySeconds > 0)
            {
                await Task.Delay(TimeSpan.FromSeconds(startupDelaySeconds), cancellationToken);
            }

            try
            {
                await _refreshService.RefreshOnceAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                DiagnosticLog.Write("ModelCatalogRefresh", $"Background refresh failed: {ex.Message}");
            }

            var intervalHours = Math.Clamp(settings.ProviderModelRefreshIntervalHours, 1, 24 * 30);
            await Task.Delay(TimeSpan.FromHours(intervalHours), cancellationToken);
        }
    }
}
