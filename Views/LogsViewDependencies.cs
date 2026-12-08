using ApiCargo.Models;
using Microsoft.Extensions.DependencyInjection;

namespace ApiCargo.Views;

internal sealed class LogsViewDependencies
{
    public required Func<string, string> ResolveSubKeyName { get; init; }
    public required Func<string, string> ResolveProviderName { get; init; }
    public required Action<EventHandler> AddRequestAdded { get; init; }
    public required Action<EventHandler> RemoveRequestAdded { get; init; }
    public required Action<EventHandler> AddRoutingAdded { get; init; }
    public required Action<EventHandler> RemoveRoutingAdded { get; init; }
    public required Action<EventHandler> AddCompressionAdded { get; init; }
    public required Action<EventHandler> RemoveCompressionAdded { get; init; }
    public required Func<int, int, IReadOnlyList<RequestLog>> GetRequestLogsPaged { get; init; }
    public required Func<bool> AreRoutingLogsEnabled { get; init; }
    public required Func<int, int, IReadOnlyList<RoutingLog>> GetRoutingLogsPaged { get; init; }
    public required Func<int, int, IReadOnlyList<CompressionLog>> GetCompressionLogsPaged { get; init; }
    public required Action ClearRequestLogs { get; init; }
    public required Action ClearRoutingLogs { get; init; }
    public required Action ClearCompressionLogs { get; init; }

    internal static LogsViewDependencies CreateRuntime()
    {
        if (App.RootServiceProvider is { } sp)
            return sp.GetRequiredService<LogsViewDependencies>();

        return new()
        {
            ResolveSubKeyName = subKeyId => App.SubKeyRepo.GetById(subKeyId)?.Name ?? subKeyId,
            ResolveProviderName = providerId => App.ProviderRepo.GetById(providerId)?.Name ?? providerId,
            AddRequestAdded = handler => App.RequestLogRepo.RequestAdded += handler,
            RemoveRequestAdded = handler => App.RequestLogRepo.RequestAdded -= handler,
            AddRoutingAdded = handler => App.RoutingLogRepo.RoutingAdded += handler,
            RemoveRoutingAdded = handler => App.RoutingLogRepo.RoutingAdded -= handler,
            AddCompressionAdded = handler => App.CompressionLogRepo.CompressionAdded += handler,
            RemoveCompressionAdded = handler => App.CompressionLogRepo.CompressionAdded -= handler,
            GetRequestLogsPaged = (skip, take) => App.RequestLogRepo.GetPaged(skip, take),
            AreRoutingLogsEnabled = () => App.SettingsService.Load().EnableRoutingLogs,
            GetRoutingLogsPaged = (skip, take) => App.RoutingLogRepo.GetPaged(skip, take),
            GetCompressionLogsPaged = (skip, take) => App.CompressionLogRepo.GetPaged(skip, take),
            ClearRequestLogs = () => App.RequestLogRepo.Clear(),
            ClearRoutingLogs = () => App.RoutingLogRepo.Clear(),
            ClearCompressionLogs = () => App.CompressionLogRepo.Clear()
        };
    }
}
