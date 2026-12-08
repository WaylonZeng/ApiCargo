using ApiCargo.Models;
using System;

namespace ApiCargo.ViewModels;

public class UsageLogRow
{
    private readonly Func<string, string> _resolveSubKeyName;
    private readonly Func<string, string> _resolveProviderName;

    public RequestLog Log { get; }

    public string SubKeyId => Log.SubKeyId;
    public string ProviderId => Log.ProviderId;
    public string CreatedAtDisplay => Log.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
    public string SubKeyName => _resolveSubKeyName(Log.SubKeyId);
    public string ProviderName => _resolveProviderName(Log.ProviderId);
    public string Model => Log.Model;
    public string Status => Log.Status;
    public bool IsCacheHit => string.Equals(Log.Status, "cache-hit", StringComparison.OrdinalIgnoreCase);
    public string CacheSourceDisplay => IsCacheHit
        ? (!string.IsNullOrWhiteSpace(Log.CacheSource) ? Log.CacheSource : $"{ProviderName} / {Model}")
        : "--";
    public string CacheScopeDisplay => IsCacheHit
        ? (!string.IsNullOrWhiteSpace(Log.CacheScope) ? Log.CacheScope : "--")
        : "--";
    public long DurationMs => Log.DurationMs;
    public string CostDisplay => Log.Cost.ToString("F4");

    public UsageLogRow(
        RequestLog log,
        Func<string, string> resolveSubKeyName,
        Func<string, string> resolveProviderName)
    {
        Log = log;
        _resolveSubKeyName = resolveSubKeyName;
        _resolveProviderName = resolveProviderName;
    }
}
