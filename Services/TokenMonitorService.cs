using System.Collections.Concurrent;
using ApiCargo.Helpers;

namespace ApiCargo.Services;

public class TokenMonitorService
{
    private readonly ConcurrentQueue<TokenLogEntry> _logQueue = new();
    private readonly List<TokenLogEntry> _recentLogs = new();
    private readonly object _lock = new();

    private long _totalRequests;
    private long _totalInputTokens;
    private long _totalOutputTokens;
    private long _totalSavedTokens;

    public bool EnableDetailedLogging { get; set; } = true;
    public int TokenThreshold { get; set; } = 50000;

    public void LogRequest(string requestBody, string providerId, string? model = null, int? compressedTokens = null)
    {
        var tokens = EstimateTokens(requestBody);
        var entry = new TokenLogEntry
        {
            Timestamp = DateTime.Now,
            Type = "REQUEST",
            ProviderId = providerId,
            Model = model ?? "unknown",
            Tokens = tokens,
            CompressedTokens = compressedTokens,
            BodyPreview = GetPreview(requestBody, 200),
            ContentLength = requestBody?.Length ?? 0
        };

        EnqueueLog(entry);

        if (!EnableDetailedLogging)
            return;

        var message = $"[TokenMonitor] Request: Provider={providerId}, Model={model}, Tokens={tokens}";
        if (compressedTokens.HasValue)
            message += $", Compressed={compressedTokens.Value}, Saved={tokens - compressedTokens.Value}";
        DiagnosticLog.Write("TokenMonitor", message);

        if (tokens > TokenThreshold)
            DiagnosticLog.Write("TokenMonitor", $"[TokenMonitor] Warning: tokens {tokens} exceed threshold {TokenThreshold}");
    }

    public void LogResponse(string responseBody, string providerId, string? model = null, bool isError = false)
    {
        var tokens = TokenizerHelper.EstimateTokens(responseBody);
        var entry = new TokenLogEntry
        {
            Timestamp = DateTime.Now,
            Type = isError ? "ERROR" : "RESPONSE",
            ProviderId = providerId,
            Model = model ?? "unknown",
            Tokens = tokens,
            BodyPreview = GetPreview(responseBody, 200),
            ContentLength = responseBody?.Length ?? 0
        };

        EnqueueLog(entry);

        if (EnableDetailedLogging && !isError)
            DiagnosticLog.Write("TokenMonitor", $"[TokenMonitor] Response: Provider={providerId}, Tokens={tokens}");
    }

    public void LogError(string errorMessage, string providerId, int? statusCode = null)
    {
        var entry = new TokenLogEntry
        {
            Timestamp = DateTime.Now,
            Type = "ERROR",
            ProviderId = providerId,
            Tokens = 0,
            BodyPreview = errorMessage?[..Math.Min(errorMessage.Length, 200)],
            ErrorMessage = errorMessage,
            StatusCode = statusCode
        };

        EnqueueLog(entry);
        DiagnosticLog.Write("TokenMonitor", $"[TokenMonitor] Error: Provider={providerId}, Status={statusCode}, Msg={errorMessage}");
    }

    public void LogComplete(
        string requestBody,
        string? responseBody,
        string providerId,
        string? model,
        long durationMs,
        bool isSuccess,
        int? savedTokens = null,
        int? inputTokensOverride = null,
        int? outputTokensOverride = null)
    {
        var inputTokens = inputTokensOverride ?? EstimateTokens(requestBody);
        var outputTokens = outputTokensOverride ?? TokenizerHelper.EstimateTokens(responseBody);

        Interlocked.Increment(ref _totalRequests);
        Interlocked.Add(ref _totalInputTokens, inputTokens);
        Interlocked.Add(ref _totalOutputTokens, outputTokens);
        if (savedTokens.HasValue)
            Interlocked.Add(ref _totalSavedTokens, savedTokens.Value);

        var entry = new TokenLogEntry
        {
            Timestamp = DateTime.Now,
            Type = isSuccess ? "COMPLETE" : "FAILED",
            ProviderId = providerId,
            Model = model ?? "unknown",
            InputTokens = inputTokens,
            OutputTokens = outputTokens,
            Tokens = inputTokens + outputTokens,
            SavedTokens = savedTokens,
            DurationMs = durationMs,
            BodyPreview = GetPreview(requestBody, 100),
            ContentLength = requestBody?.Length ?? 0
        };

        EnqueueLog(entry);

        DiagnosticLog.Write(
            "TokenMonitor",
            $"[TokenMonitor] Complete: Provider={providerId}, Input={inputTokens}, Output={outputTokens}, Total={inputTokens + outputTokens}, Duration={durationMs}ms, Success={isSuccess}" +
            (savedTokens.HasValue ? $", Saved={savedTokens.Value}" : ""));
    }

    public TokenStats GetStats()
    {
        return new TokenStats
        {
            TotalRequests = Interlocked.Read(ref _totalRequests),
            TotalInputTokens = Interlocked.Read(ref _totalInputTokens),
            TotalOutputTokens = Interlocked.Read(ref _totalOutputTokens),
            TotalSavedTokens = Interlocked.Read(ref _totalSavedTokens),
            AverageInputTokens = _totalRequests > 0 ? (long)(_totalInputTokens / (double)_totalRequests) : 0,
            RecentLogs = GetRecentLogs(10)
        };
    }

    public List<TokenLogEntry> GetRecentLogs(int count = 50)
    {
        lock (_lock)
        {
            return _recentLogs.TakeLast(count).ToList();
        }
    }

    public void ClearLogs()
    {
        lock (_lock)
        {
            _recentLogs.Clear();
        }

        while (_logQueue.TryDequeue(out _))
        {
        }
    }

    public static int EstimateTokens(string? text)
    {
        return TokenizerHelper.EstimateRequestTokens(text);
    }

    private void EnqueueLog(TokenLogEntry entry)
    {
        lock (_lock)
        {
            _recentLogs.Add(entry);
            if (_recentLogs.Count > 1000)
                _recentLogs.RemoveAt(0);
        }

        _logQueue.Enqueue(entry);
    }

    private static string? GetPreview(string? text, int maxLength)
    {
        if (string.IsNullOrEmpty(text)) return null;
        return text.Length <= maxLength ? text : text[..maxLength] + "...";
    }
}

public class TokenLogEntry
{
    public DateTime Timestamp { get; set; }
    public string Type { get; set; } = "";
    public string ProviderId { get; set; } = "";
    public string Model { get; set; } = "";
    public int Tokens { get; set; }
    public int? InputTokens { get; set; }
    public int? OutputTokens { get; set; }
    public int? CompressedTokens { get; set; }
    public int? SavedTokens { get; set; }
    public long? DurationMs { get; set; }
    public string? BodyPreview { get; set; }
    public int ContentLength { get; set; }
    public string? ErrorMessage { get; set; }
    public int? StatusCode { get; set; }
}

public class TokenStats
{
    public long TotalRequests { get; set; }
    public long TotalInputTokens { get; set; }
    public long TotalOutputTokens { get; set; }
    public long TotalSavedTokens { get; set; }
    public long AverageInputTokens { get; set; }
    public List<TokenLogEntry> RecentLogs { get; set; } = new();
}
