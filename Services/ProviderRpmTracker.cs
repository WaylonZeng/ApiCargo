using System.Collections.Concurrent;

namespace ApiCargo.Services;

/// <summary>
/// 各 Provider 最近 60 秒内的请求次数（用于 RateLimitAware 策略）
/// </summary>
public class ProviderRpmTracker
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(60);
    private readonly ConcurrentDictionary<string, List<DateTime>> _timestamps = new();

    public void Record(string providerId)
    {
        if (string.IsNullOrEmpty(providerId)) return;
        var now = DateTime.UtcNow;
        _timestamps.AddOrUpdate(providerId,
            _ => [now],
            (_, list) =>
            {
                lock (list)
                {
                    list.Add(now);
                    var cutoff = now - Window;
                    list.RemoveAll(t => t < cutoff);
                }
                return list;
            });
    }

    public int GetCountInLastMinute(string providerId)
    {
        if (string.IsNullOrEmpty(providerId)) return 0;
        if (!_timestamps.TryGetValue(providerId, out var list)) return 0;
        lock (list)
        {
            var cutoff = DateTime.UtcNow - Window;
            list.RemoveAll(t => t < cutoff);
            return list.Count;
        }
    }
}
