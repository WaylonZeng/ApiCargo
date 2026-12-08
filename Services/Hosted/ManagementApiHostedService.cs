using Microsoft.Extensions.Hosting;

namespace ApiCargo.Services.Hosted;

public sealed class ManagementApiHostedService : IHostedService
{
    private readonly Func<Task> _startAsync;
    private readonly Func<Task> _stopAsync;

    public ManagementApiHostedService(ManagementApiHost host)
        : this(host.StartAsync, host.StopAsync)
    {
    }

    internal ManagementApiHostedService(Func<Task> startAsync, Func<Task> stopAsync)
    {
        _startAsync = startAsync;
        _stopAsync = stopAsync;
    }

    public Task StartAsync(CancellationToken cancellationToken) => _startAsync();

    public Task StopAsync(CancellationToken cancellationToken) => _stopAsync();
}
