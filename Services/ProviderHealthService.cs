using ApiCargo.Models;

namespace ApiCargo.Services;

/// <summary>
/// 聚合性能、冷却与熔断状态，输出 provider 或 provider/model 的健康分快照。
/// </summary>
public sealed class ProviderHealthService(
    ProviderPerformanceTracker? performanceTracker = null,
    ProviderCooldownService? cooldownService = null,
    CircuitBreakerService? circuitBreakerService = null)
{
    private readonly ProviderPerformanceTracker _performanceTracker = performanceTracker ?? new ProviderPerformanceTracker();
    private readonly ProviderCooldownService? _cooldownService = cooldownService;
    private readonly CircuitBreakerService? _circuitBreakerService = circuitBreakerService;

    public ProviderHealthSnapshot GetSnapshot(string providerId, string? modelName = null)
    {
        var perfScoped = _performanceTracker.GetScopedPerformanceSnapshot(providerId, modelName);
        var perf = perfScoped.Snapshot;
        var latencyPenalty = Math.Clamp(perf.EwmaLatencyMs / 8000.0, 0, 1);
        var requestConfidence = Math.Clamp(perf.RequestCount / 20.0, 0, 1);
        var successComponent = Math.Clamp(perf.SuccessRate, 0, 1) * 65.0;
        var latencyComponent = (1.0 - latencyPenalty) * 25.0;
        var confidenceBonus = requestConfidence * 10.0;
        var score = successComponent + latencyComponent + confidenceBonus;

        var cooldownActive = _cooldownService?.IsInCooldown(providerId) == true;
        if (cooldownActive)
            score -= 25.0;

        var circuitSnapshot = _circuitBreakerService?.GetState(providerId, modelName);
        if (circuitSnapshot is { Status: "open" })
            score -= 40.0;
        else if (circuitSnapshot is { Status: "half-open" })
            score -= 15.0;

        score = Math.Clamp(score, 0, 100);
        var status = score switch
        {
            >= 80 => "healthy",
            >= 50 => "degraded",
            _ => "unhealthy"
        };

        return new ProviderHealthSnapshot(
            providerId,
            modelName,
            Math.Round(score, 2),
            status,
            Math.Round(perf.EwmaLatencyMs, 2),
            Math.Round(perf.SuccessRate, 4),
            perf.RequestCount,
            cooldownActive,
            circuitSnapshot?.Status ?? "closed",
            perfScoped.Scope);
    }

    public IReadOnlyList<ProviderHealthSnapshot> GetAllProviderSnapshots(IEnumerable<Provider> providers)
        => providers
            .Select(provider => GetSnapshot(provider.Id))
            .OrderByDescending(snapshot => snapshot.Score)
            .ToList();

    public readonly record struct ProviderHealthSnapshot(
        string ProviderId,
        string? ModelName,
        double Score,
        string Status,
        double EwmaLatencyMs,
        double SuccessRate,
        long RequestCount,
        bool CooldownActive,
        string CircuitState,
        string PerformanceScope);
}
