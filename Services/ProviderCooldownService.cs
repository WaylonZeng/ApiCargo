using System.Collections.Concurrent;

namespace ApiCargo.Services;

/// <summary>
/// Provider 冷却：429/401/404/408 或失败率过高后，短时间内不再选用该 Provider
/// </summary>
public class ProviderCooldownService
{
    private readonly ConcurrentDictionary<string, CooldownState> _state = new();
    private int _cooldownSeconds = 5;
    private int _allowedFailsPerMinute = 1;

    public event Action<string>? OnCooldownTriggered;

    public void Configure(int cooldownSeconds, int allowedFailsPerMinute)
    {
        _cooldownSeconds = Math.Max(1, cooldownSeconds);
        _allowedFailsPerMinute = Math.Max(1, allowedFailsPerMinute);
    }

    public void RecordFailure(string providerId)
    {
        if (string.IsNullOrEmpty(providerId)) return;
        var now = DateTime.UtcNow;
        _state.AddOrUpdate(providerId,
            _ =>
            {
                var s = new CooldownState();
                var trigger = false;
                lock (s.Sync)
                {
                    s.FailTimes.Add(now);
                    if (s.FailTimes.Count >= _allowedFailsPerMinute)
                    {
                        s.CooldownUntil = now.AddSeconds(_cooldownSeconds);
                        s.FailTimes.Clear();
                        trigger = true;
                    }
                }
                if (trigger) try { OnCooldownTriggered?.Invoke(providerId); } catch { }
                return s;
            },
            (_, s) =>
            {
                var trigger = false;
                lock (s.Sync)
                {
                    s.FailTimes.Add(now);
                    var cutoff = now.AddMinutes(-1);
                    s.FailTimes.RemoveAll(t => t < cutoff);
                    if (s.FailTimes.Count >= _allowedFailsPerMinute)
                    {
                        s.CooldownUntil = now.AddSeconds(_cooldownSeconds);
                        s.FailTimes.Clear();
                        trigger = true;
                    }
                }
                if (trigger) try { OnCooldownTriggered?.Invoke(providerId); } catch { /* 避免告警异常影响主流程 */ }
                return s;
            });
    }

    public void RecordSuccess(string providerId)
    {
        if (string.IsNullOrEmpty(providerId)) return;
        _state.AddOrUpdate(providerId,
            _ => new CooldownState(),
            (_, s) =>
            {
                lock (s.Sync) s.FailTimes.Clear();
                return s;
            });
    }

    public bool IsInCooldown(string providerId)
    {
        if (string.IsNullOrEmpty(providerId)) return false;
        if (!_state.TryGetValue(providerId, out var s)) return false;
        if (s.CooldownUntil == null) return false;
        if (DateTime.UtcNow >= s.CooldownUntil.Value)
        {
            lock (s.Sync) s.CooldownUntil = null;
            return false;
        }
        return true;
    }

    /// <summary>返回剩余冷却时间（秒），不在冷却中返回 0</summary>
    public double GetRemainingCooldown(string providerId)
    {
        if (string.IsNullOrEmpty(providerId)) return 0;
        if (!_state.TryGetValue(providerId, out var s)) return 0;
        if (s.CooldownUntil == null) return 0;
        var remaining = (s.CooldownUntil.Value - DateTime.UtcNow).TotalSeconds;
        return remaining > 0 ? remaining : 0;
    }

    private class CooldownState
    {
        public readonly object Sync = new();
        public List<DateTime> FailTimes { get; set; } = [];
        public DateTime? CooldownUntil { get; set; }
    }
}
