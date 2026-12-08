using System.Collections.Concurrent;

namespace ApiCargo.Services;

/// <summary>
/// 轻量级内存熔断器，按 provider 和 provider/model 维度跟踪失败并在短时间内主动摘除异常节点。
/// </summary>
public sealed class CircuitBreakerService
{
    private readonly ConcurrentDictionary<string, CircuitState> _providerStates = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, CircuitState> _modelStates = new(StringComparer.OrdinalIgnoreCase);
    private int _failureThreshold = 3;
    private int _openSeconds = 30;
    private int _halfOpenProbeLimit = 1;

    public event Action<string, string?>? OnCircuitOpened;

    public void Configure(int failureThreshold = 3, int openSeconds = 30, int halfOpenProbeLimit = 1)
    {
        _failureThreshold = Math.Max(1, failureThreshold);
        _openSeconds = Math.Max(5, openSeconds);
        _halfOpenProbeLimit = Math.Max(1, halfOpenProbeLimit);
    }

    public bool IsOpen(string providerId, string? modelName = null)
    {
        if (string.IsNullOrWhiteSpace(providerId))
            return false;

        if (IsScopeOpen(_providerStates, providerId))
            return true;

        if (!string.IsNullOrWhiteSpace(modelName))
            return IsScopeOpen(_modelStates, RequestContextAnalyzer.BuildScopedModelKey(providerId, modelName));

        return false;
    }

    public CircuitStateSnapshot GetState(string providerId, string? modelName = null)
    {
        if (string.IsNullOrWhiteSpace(providerId))
            return new CircuitStateSnapshot("closed", 0, null, "provider");

        if (!string.IsNullOrWhiteSpace(modelName) &&
            TryGetSnapshot(_modelStates, RequestContextAnalyzer.BuildScopedModelKey(providerId, modelName), "model", out var modelSnapshot))
            return modelSnapshot;

        return TryGetSnapshot(_providerStates, providerId, "provider", out var providerSnapshot)
            ? providerSnapshot
            : new CircuitStateSnapshot("closed", 0, null, "provider");
    }

    public IReadOnlyList<CircuitScopeSnapshot> GetAllSnapshots()
    {
        var snapshots = new List<CircuitScopeSnapshot>();
        snapshots.AddRange(ReadSnapshots(_providerStates, "provider"));
        snapshots.AddRange(ReadSnapshots(_modelStates, "model"));
        return snapshots
            .OrderByDescending(snapshot => snapshot.Status == "open")
            .ThenByDescending(snapshot => snapshot.RemainingOpenSeconds)
            .ThenBy(snapshot => snapshot.ProviderId)
            .ThenBy(snapshot => snapshot.ModelName)
            .ToList();
    }

    public void RecordSuccess(string providerId, string? modelName = null)
    {
        if (string.IsNullOrWhiteSpace(providerId))
            return;

        ResetScope(_providerStates, providerId);
        if (!string.IsNullOrWhiteSpace(modelName))
            ResetScope(_modelStates, RequestContextAnalyzer.BuildScopedModelKey(providerId, modelName));
    }

    public void RecordFailure(string providerId, string? modelName = null, string? reason = null, int? statusCode = null)
    {
        if (string.IsNullOrWhiteSpace(providerId))
            return;

        TripScope(_providerStates, providerId, providerId, null, reason, statusCode);
        if (!string.IsNullOrWhiteSpace(modelName))
            TripScope(_modelStates, RequestContextAnalyzer.BuildScopedModelKey(providerId, modelName), providerId, modelName, reason, statusCode);
    }

    private bool IsScopeOpen(ConcurrentDictionary<string, CircuitState> states, string key)
    {
        if (!states.TryGetValue(key, out var state))
            return false;

        lock (state.Sync)
        {
            var now = DateTime.UtcNow;
            if (state.Status == CircuitStatus.Open)
            {
                if (state.OpenUntilUtc.HasValue && state.OpenUntilUtc.Value > now)
                    return true;

                state.Status = CircuitStatus.HalfOpen;
                state.ProbeInFlight = 0;
            }

            if (state.Status == CircuitStatus.HalfOpen)
            {
                if (state.ProbeInFlight >= _halfOpenProbeLimit)
                    return true;

                state.ProbeInFlight++;
                return false;
            }

            return false;
        }
    }

    private void ResetScope(ConcurrentDictionary<string, CircuitState> states, string key)
    {
        var state = states.GetOrAdd(key, static _ => new CircuitState());
        lock (state.Sync)
        {
            state.ConsecutiveFailures = 0;
            state.Status = CircuitStatus.Closed;
            state.OpenUntilUtc = null;
            state.ProbeInFlight = 0;
            state.LastReason = null;
            state.LastStatusCode = null;
        }
    }

    private void TripScope(
        ConcurrentDictionary<string, CircuitState> states,
        string key,
        string providerId,
        string? modelName,
        string? reason,
        int? statusCode)
    {
        var now = DateTime.UtcNow;
        var state = states.GetOrAdd(key, static _ => new CircuitState());
        var opened = false;
        lock (state.Sync)
        {
            state.LastReason = reason;
            state.LastStatusCode = statusCode;

            if (state.Status == CircuitStatus.HalfOpen)
            {
                state.Status = CircuitStatus.Open;
                state.ConsecutiveFailures = _failureThreshold;
                state.OpenUntilUtc = now.AddSeconds(_openSeconds);
                state.ProbeInFlight = 0;
                opened = true;
            }
            else
            {
                state.ConsecutiveFailures++;
                if (state.ConsecutiveFailures >= _failureThreshold)
                {
                    state.Status = CircuitStatus.Open;
                    state.OpenUntilUtc = now.AddSeconds(_openSeconds);
                    state.ProbeInFlight = 0;
                    opened = true;
                }
            }
        }

        if (opened)
        {
            try { OnCircuitOpened?.Invoke(providerId, modelName); } catch { }
        }
    }

    private static bool TryGetSnapshot(
        ConcurrentDictionary<string, CircuitState> states,
        string key,
        string scope,
        out CircuitStateSnapshot snapshot)
    {
        if (!states.TryGetValue(key, out var state))
        {
            snapshot = default;
            return false;
        }

        lock (state.Sync)
        {
            var remainingSeconds = state.OpenUntilUtc.HasValue
                ? Math.Max(0, (int)Math.Ceiling((state.OpenUntilUtc.Value - DateTime.UtcNow).TotalSeconds))
                : 0;
            snapshot = new CircuitStateSnapshot(
                state.Status switch
                {
                    CircuitStatus.Open => "open",
                    CircuitStatus.HalfOpen => "half-open",
                    _ => "closed"
                },
                remainingSeconds,
                state.LastReason,
                scope);
            return true;
        }
    }

    private static IReadOnlyList<CircuitScopeSnapshot> ReadSnapshots(
        ConcurrentDictionary<string, CircuitState> states,
        string scope)
    {
        var result = new List<CircuitScopeSnapshot>();
        foreach (var pair in states)
        {
            lock (pair.Value.Sync)
            {
                var remainingSeconds = pair.Value.OpenUntilUtc.HasValue
                    ? Math.Max(0, (int)Math.Ceiling((pair.Value.OpenUntilUtc.Value - DateTime.UtcNow).TotalSeconds))
                    : 0;
                var status = pair.Value.Status switch
                {
                    CircuitStatus.Open => "open",
                    CircuitStatus.HalfOpen => "half-open",
                    _ => "closed"
                };

                if (scope == "provider")
                {
                    result.Add(new CircuitScopeSnapshot(
                        pair.Key,
                        null,
                        status,
                        remainingSeconds,
                        pair.Value.LastReason,
                        pair.Value.LastStatusCode,
                        scope));
                    continue;
                }

                var separator = pair.Key.IndexOf("::", StringComparison.Ordinal);
                var providerId = separator > 0 ? pair.Key[..separator] : pair.Key;
                var modelName = separator > 0 && separator + 2 < pair.Key.Length ? pair.Key[(separator + 2)..] : null;
                result.Add(new CircuitScopeSnapshot(
                    providerId,
                    modelName,
                    status,
                    remainingSeconds,
                    pair.Value.LastReason,
                    pair.Value.LastStatusCode,
                    scope));
            }
        }

        return result;
    }

    public readonly record struct CircuitStateSnapshot(string Status, int RemainingOpenSeconds, string? LastReason, string Scope);
    public readonly record struct CircuitScopeSnapshot(string ProviderId, string? ModelName, string Status, int RemainingOpenSeconds, string? LastReason, int? LastStatusCode, string Scope);

    private enum CircuitStatus
    {
        Closed,
        Open,
        HalfOpen
    }

    private sealed class CircuitState
    {
        public object Sync { get; } = new();
        public CircuitStatus Status { get; set; }
        public int ConsecutiveFailures { get; set; }
        public DateTime? OpenUntilUtc { get; set; }
        public int ProbeInFlight { get; set; }
        public string? LastReason { get; set; }
        public int? LastStatusCode { get; set; }
    }
}
