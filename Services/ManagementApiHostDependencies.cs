namespace ApiCargo.Services;

public sealed class ManagementApiHostDependencies
{
    public required ProviderRepository ProviderRepo { get; init; }
    public required ProviderModelRepository ModelRepo { get; init; }
    public required SubKeyRepository SubKeyRepo { get; init; }
    public required SettingsService SettingsService { get; init; }
    public required UsageLogRepository UsageLogRepo { get; init; }
    public required CompressionSettingsRepository CompressionSettingsRepo { get; init; }
    public required ProviderHealthService ProviderHealthService { get; init; }
    public required CircuitBreakerService CircuitBreakerService { get; init; }
    public required TokenRateLimitService TokenRateLimitService { get; init; }
    public required RequestLogRepository RequestLogRepo { get; init; }
    public required RoutingLogRepository RoutingLogRepo { get; init; }
    public required Action<bool, int> ConfigureSmartCache { get; init; }
    public required Action<bool, int, int, int> ConfigureTokenRateLimit { get; init; }
}
