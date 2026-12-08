using System.Collections.Concurrent;

namespace ApiCargo.Services;

/// <summary>
/// 当前各 Provider 的并发请求数（用于 LeastBusy 策略）
/// </summary>
public class ProviderLoadTracker
{
    private readonly ConcurrentDictionary<string, int> _counts = new();

    public void Increment(string providerId)
    {
        if (string.IsNullOrEmpty(providerId)) return;
        _counts.AddOrUpdate(providerId, 1, (_, c) => c + 1);
    }

    public void Decrement(string providerId)
    {
        if (string.IsNullOrEmpty(providerId)) return;
        _counts.AddOrUpdate(providerId, 0, (_, c) => Math.Max(0, c - 1));
    }

    public int GetCurrentLoad(string providerId)
    {
        return string.IsNullOrEmpty(providerId) ? 0 : _counts.GetValueOrDefault(providerId, 0);
    }
}
