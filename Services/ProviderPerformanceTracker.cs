using System.Collections.Concurrent;

namespace ApiCargo.Services;

/// <summary>
/// 实时性能追踪：同时维护 Provider 聚合指标与 Model 粒度指标。
/// </summary>
public class ProviderPerformanceTracker
{
    private readonly ConcurrentDictionary<string, PerformanceStats> _stats = new();
    private const double Alpha = 0.2;

    public void RecordResult(string providerId, string? modelName, bool success, double latencyMs)
    {
        if (string.IsNullOrWhiteSpace(providerId))
            return;

        UpdateStats(BuildProviderKey(providerId), success, latencyMs);
        if (!string.IsNullOrWhiteSpace(modelName))
            UpdateStats(BuildModelKey(providerId, modelName), success, latencyMs);
    }

    public double GetEwmaLatency(string providerId, string? modelName = null)
    {
        return GetScopedPerformanceSnapshot(providerId, modelName).Snapshot.EwmaLatencyMs;
    }

    public double GetSuccessRate(string providerId, string? modelName = null)
    {
        return GetScopedPerformanceSnapshot(providerId, modelName).Snapshot.SuccessRate;
    }

    public long GetRequestCount(string providerId, string? modelName = null)
    {
        return GetScopedPerformanceSnapshot(providerId, modelName).Snapshot.RequestCount;
    }

    public PerformanceSnapshot GetPerformanceSnapshot(string providerId, string? modelName = null)
        => GetScopedPerformanceSnapshot(providerId, modelName).Snapshot;

    public ScopedPerformanceSnapshot GetScopedPerformanceSnapshot(string providerId, string? modelName = null)
    {
        if (!string.IsNullOrWhiteSpace(modelName) && _stats.TryGetValue(BuildModelKey(providerId, modelName), out var modelStats))
            return new ScopedPerformanceSnapshot(modelStats.ToSnapshot(), "model");

        if (_stats.TryGetValue(BuildProviderKey(providerId), out var providerStats))
            return new ScopedPerformanceSnapshot(providerStats.ToSnapshot(), "provider");

        return new ScopedPerformanceSnapshot(new PerformanceSnapshot(1000, 0.95, 0), "default");
    }

    private void UpdateStats(string key, bool success, double latencyMs)
    {
        _stats.AddOrUpdate(
            key,
            _ => PerformanceStats.Create(success, latencyMs),
            (_, existing) => existing.WithResult(success, latencyMs));
    }

    private static string BuildProviderKey(string providerId) => providerId.Trim();

    private static string BuildModelKey(string providerId, string modelName) => $"{providerId.Trim()}::{modelName.Trim()}";

    public readonly record struct PerformanceSnapshot(double EwmaLatencyMs, double SuccessRate, long RequestCount);
    public readonly record struct ScopedPerformanceSnapshot(PerformanceSnapshot Snapshot, string Scope);

    private sealed class PerformanceStats
    {
        public double EwmaLatency { get; init; }
        public long RequestCount { get; init; }
        public long SuccessCount { get; init; }

        public static PerformanceStats Create(bool success, double latencyMs) => new()
        {
            EwmaLatency = latencyMs,
            RequestCount = 1,
            SuccessCount = success ? 1 : 0
        };

        public PerformanceStats WithResult(bool success, double latencyMs) => new()
        {
            EwmaLatency = RequestCount == 0 ? latencyMs : (Alpha * latencyMs) + ((1 - Alpha) * EwmaLatency),
            RequestCount = RequestCount + 1,
            SuccessCount = SuccessCount + (success ? 1 : 0)
        };

        public PerformanceSnapshot ToSnapshot()
        {
            var successRate = RequestCount > 0 ? (double)SuccessCount / RequestCount : 0.95;
            return new PerformanceSnapshot(EwmaLatency, successRate, RequestCount);
        }
    }
}
