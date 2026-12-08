using System.Collections.Concurrent;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace ApiCargo.Services;

/// <summary>
/// 请求响应内存缓存：相同请求体返回缓存，降低重复请求成本与延迟。有容量上限与过期清理，避免大流量下内存无限增长。
/// </summary>
public class ResponseCacheService
{
    private readonly ConcurrentDictionary<string, CacheEntry> _cache = new();
    private const int MaxEntries = 10000;
    private const double TargetFillRatio = 0.8;
    private const int DefaultTtlMinutes = 10;

    public (string Body, string? ContentType)? Get(
        string requestBody,
        string requestPath,
        string subKeyId,
        bool isStreaming,
        string providerId,
        string modelName)
    {
        if (!Enabled) return null;
        if (string.IsNullOrEmpty(requestBody)) return null;
        var key = ComputeKey(requestBody, requestPath, subKeyId, isStreaming, providerId, modelName);
        if (!_cache.TryGetValue(key, out var entry)) return null;
        if (DateTime.UtcNow >= entry.ExpiresAt)
        {
            _cache.TryRemove(key, out _);
            return null;
        }
        return (entry.Body, entry.ContentType);
    }

    public void Set(
        string requestBody,
        string requestPath,
        string subKeyId,
        bool isStreaming,
        string providerId,
        string modelName,
        string responseBody,
        string? contentType,
        int ttlMinutes)
    {
        if (!Enabled || string.IsNullOrEmpty(requestBody)) return;
        var effectiveTtl = ttlMinutes > 0 ? ttlMinutes : TtlMinutes;
        if (effectiveTtl <= 0) return;
        var key = ComputeKey(requestBody, requestPath, subKeyId, isStreaming, providerId, modelName);
        _cache[key] = new CacheEntry
        {
            Body = responseBody,
            ContentType = contentType,
            ExpiresAt = DateTime.UtcNow.AddMinutes(effectiveTtl)
        };
        if (_cache.Count > MaxEntries)
            TrimToCapacity();
    }

    private void TrimToCapacity()
    {
        var now = DateTime.UtcNow;
        foreach (var kv in _cache.ToArray())
        {
            if (now >= kv.Value.ExpiresAt)
                _cache.TryRemove(kv.Key, out _);
        }
        if (_cache.Count <= (int)(MaxEntries * TargetFillRatio)) return;
        var toRemove = _cache.OrderBy(x => x.Value.ExpiresAt)
            .Take(_cache.Count - (int)(MaxEntries * TargetFillRatio))
            .Select(x => x.Key)
            .ToList();
        foreach (var k in toRemove)
            _cache.TryRemove(k, out _);
    }

    public void Configure(bool enabled, int ttlMinutes)
    {
        Enabled = enabled;
        TtlMinutes = Math.Clamp(ttlMinutes, 1, 1440);
        if (!Enabled)
            _cache.Clear();
    }

    public bool Enabled { get; private set; }
    public int TtlMinutes { get; private set; } = DefaultTtlMinutes;

    public static string BuildScopeDisplay(string requestPath, bool isStreaming)
    {
        var normalizedPath = NormalizePath(requestPath);
        var streamMode = isStreaming ? "stream" : "non-stream";
        return $"{normalizedPath} | {streamMode} | subkey + provider + model + exact body";
    }

    private static string ComputeKey(
        string body,
        string requestPath,
        string subKeyId,
        bool isStreaming,
        string providerId,
        string modelName)
    {
        var normalizedPath = NormalizePath(requestPath);
        var normalizedSubKey = NormalizeKeyPart(subKeyId, "anonymous");
        var normalizedProvider = NormalizeKeyPart(providerId, "unknown-provider");
        var normalizedModel = NormalizeKeyPart(modelName, "default-model");
        var payload = $"{normalizedPath}\n{normalizedSubKey}\n{(isStreaming ? 1 : 0)}\n{normalizedProvider}\n{normalizedModel}\n{body}";
        var bytes = Encoding.UTF8.GetBytes(payload);
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash);
    }

    private static string NormalizePath(string? requestPath)
        => string.IsNullOrWhiteSpace(requestPath) ? "/" : requestPath.Trim();

    private static string NormalizeKeyPart(string? value, string fallback)
        => string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();

    private class CacheEntry
    {
        public string Body { get; set; } = "";
        public string? ContentType { get; set; }
        public DateTime ExpiresAt { get; set; }
    }
}
