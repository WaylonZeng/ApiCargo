using System.Collections.Concurrent;

namespace ApiCargo.Services;

/// <summary>
/// 子 Key 级 token 限流服务，按 1 分钟滑动窗口跟踪请求数、输入 token 预占和实际总 token 消耗。
/// </summary>
public class TokenRateLimitService
{
    private readonly ConcurrentDictionary<string, ScopeWindow> _windows = new(StringComparer.OrdinalIgnoreCase);
    private TimeSpan _window = TimeSpan.FromMinutes(1);
    private bool _enabled;
    private int _requestsPerMinute;
    private int _inputTokensPerMinute;
    private int _totalTokensPerMinute;

    public void Configure(bool enabled, int requestsPerMinute, int inputTokensPerMinute, int totalTokensPerMinute)
    {
        _enabled = enabled;
        _requestsPerMinute = Math.Max(0, requestsPerMinute);
        _inputTokensPerMinute = Math.Max(0, inputTokensPerMinute);
        _totalTokensPerMinute = Math.Max(0, totalTokensPerMinute);
    }

    public TokenRateLimitSnapshot GetSnapshot(string scopeKey)
    {
        if (!_windows.TryGetValue(scopeKey, out var window))
        {
            return new TokenRateLimitSnapshot(scopeKey, 0, 0, 0, _enabled, _requestsPerMinute, _inputTokensPerMinute, _totalTokensPerMinute, 0);
        }

        lock (window.SyncRoot)
        {
            Prune(window, DateTime.UtcNow);
            return BuildSnapshot(scopeKey, window, 0);
        }
    }

    public IReadOnlyList<TokenRateLimitSnapshot> GetActiveSnapshots(int take = 100)
    {
        var now = DateTime.UtcNow;
        var snapshots = new List<TokenRateLimitSnapshot>();
        foreach (var pair in _windows)
        {
            lock (pair.Value.SyncRoot)
            {
                Prune(pair.Value, now);
                if (pair.Value.Entries.Count == 0)
                    continue;
                snapshots.Add(BuildSnapshot(pair.Key, pair.Value, 0));
            }
        }

        return snapshots
            .OrderByDescending(snapshot => snapshot.RequestsInWindow)
            .ThenByDescending(snapshot => snapshot.EffectiveTotalTokensInWindow)
            .Take(Math.Max(1, take))
            .ToList();
    }

    public bool TryAcquire(string scopeKey, int estimatedInputTokens, out TokenRateLimitLease lease, out TokenRateLimitDecision decision)
    {
        estimatedInputTokens = Math.Max(0, estimatedInputTokens);
        lease = TokenRateLimitLease.None;

        if (!_enabled || (_requestsPerMinute <= 0 && _inputTokensPerMinute <= 0 && _totalTokensPerMinute <= 0))
        {
            decision = TokenRateLimitDecision.AllowDisabled(scopeKey, _requestsPerMinute, _inputTokensPerMinute, _totalTokensPerMinute);
            return true;
        }

        var window = _windows.GetOrAdd(scopeKey, _ => new ScopeWindow());
        lock (window.SyncRoot)
        {
            var now = DateTime.UtcNow;
            Prune(window, now);
            var requestCount = window.Entries.Count;
            var reservedInputTokens = window.Entries.Sum(entry => entry.ReservedInputTokens);
            var effectiveTotalTokens = window.Entries.Sum(entry => entry.ActualTotalTokens ?? entry.ReservedInputTokens);

            var reason = "";
            if (_requestsPerMinute > 0 && requestCount + 1 > _requestsPerMinute)
                reason = "requests-per-minute";
            else if (_inputTokensPerMinute > 0 && reservedInputTokens + estimatedInputTokens > _inputTokensPerMinute)
                reason = "input-tokens-per-minute";
            else if (_totalTokensPerMinute > 0 && effectiveTotalTokens + estimatedInputTokens > _totalTokensPerMinute)
                reason = "total-tokens-per-minute";

            if (!string.IsNullOrEmpty(reason))
            {
                var retryAfterSeconds = ComputeRetryAfterSeconds(window, now);
                decision = new TokenRateLimitDecision(
                    false,
                    reason,
                    scopeKey,
                    retryAfterSeconds,
                    requestCount,
                    reservedInputTokens,
                    effectiveTotalTokens,
                    _requestsPerMinute,
                    _inputTokensPerMinute,
                    _totalTokensPerMinute,
                    _enabled);
                return false;
            }

            var id = Guid.NewGuid();
            window.Entries.Add(new WindowEntry
            {
                Id = id,
                TimestampUtc = now,
                ReservedInputTokens = estimatedInputTokens
            });

            lease = new TokenRateLimitLease(scopeKey, id, estimatedInputTokens);
            decision = new TokenRateLimitDecision(
                true,
                "allowed",
                scopeKey,
                0,
                requestCount + 1,
                reservedInputTokens + estimatedInputTokens,
                effectiveTotalTokens + estimatedInputTokens,
                _requestsPerMinute,
                _inputTokensPerMinute,
                _totalTokensPerMinute,
                _enabled);
            return true;
        }
    }

    public void Complete(TokenRateLimitLease lease, int actualTotalTokens)
    {
        if (!lease.IsValid || !_windows.TryGetValue(lease.ScopeKey, out var window))
            return;

        lock (window.SyncRoot)
        {
            Prune(window, DateTime.UtcNow);
            var entry = window.Entries.FirstOrDefault(item => item.Id == lease.EntryId);
            if (entry == null)
                return;

            entry.ActualTotalTokens = Math.Max(0, actualTotalTokens);
        }
    }

    public void Release(TokenRateLimitLease lease)
    {
        if (!lease.IsValid || !_windows.TryGetValue(lease.ScopeKey, out var window))
            return;

        lock (window.SyncRoot)
        {
            var index = window.Entries.FindIndex(item => item.Id == lease.EntryId);
            if (index >= 0)
                window.Entries.RemoveAt(index);
        }
    }

    private TokenRateLimitSnapshot BuildSnapshot(string scopeKey, ScopeWindow window, int retryAfterSeconds)
    {
        var requests = window.Entries.Count;
        var reservedInputTokens = window.Entries.Sum(entry => entry.ReservedInputTokens);
        var effectiveTotalTokens = window.Entries.Sum(entry => entry.ActualTotalTokens ?? entry.ReservedInputTokens);
        return new TokenRateLimitSnapshot(
            scopeKey,
            requests,
            reservedInputTokens,
            effectiveTotalTokens,
            _enabled,
            _requestsPerMinute,
            _inputTokensPerMinute,
            _totalTokensPerMinute,
            retryAfterSeconds);
    }

    private static int ComputeRetryAfterSeconds(ScopeWindow window, DateTime now)
    {
        if (window.Entries.Count == 0)
            return 1;

        var oldest = window.Entries.Min(entry => entry.TimestampUtc);
        var elapsed = now - oldest;
        var remaining = TimeSpan.FromMinutes(1) - elapsed;
        return Math.Max(1, (int)Math.Ceiling(remaining.TotalSeconds));
    }

    private void Prune(ScopeWindow window, DateTime now)
    {
        var cutoff = now - _window;
        window.Entries.RemoveAll(entry => entry.TimestampUtc < cutoff);
    }

    private sealed class ScopeWindow
    {
        public object SyncRoot { get; } = new();
        public List<WindowEntry> Entries { get; } = new();
    }

    private sealed class WindowEntry
    {
        public Guid Id { get; init; }
        public DateTime TimestampUtc { get; init; }
        public int ReservedInputTokens { get; init; }
        public int? ActualTotalTokens { get; set; }
    }
}

public readonly record struct TokenRateLimitLease(string ScopeKey, Guid EntryId, int ReservedInputTokens)
{
    public static TokenRateLimitLease None => new("", Guid.Empty, 0);
    public bool IsValid => !string.IsNullOrWhiteSpace(ScopeKey) && EntryId != Guid.Empty;
}

public readonly record struct TokenRateLimitDecision(
    bool Allowed,
    string Reason,
    string ScopeKey,
    int RetryAfterSeconds,
    int RequestsInWindow,
    int ReservedInputTokensInWindow,
    int EffectiveTotalTokensInWindow,
    int RequestLimit,
    int InputTokenLimit,
    int TotalTokenLimit,
    bool Enabled)
{
    public static TokenRateLimitDecision AllowDisabled(string scopeKey, int requestLimit, int inputTokenLimit, int totalTokenLimit)
        => new(true, "disabled", scopeKey, 0, 0, 0, 0, requestLimit, inputTokenLimit, totalTokenLimit, false);
}

public readonly record struct TokenRateLimitSnapshot(
    string ScopeKey,
    int RequestsInWindow,
    int ReservedInputTokensInWindow,
    int EffectiveTotalTokensInWindow,
    bool Enabled,
    int RequestLimit,
    int InputTokenLimit,
    int TotalTokenLimit,
    int RetryAfterSeconds);
