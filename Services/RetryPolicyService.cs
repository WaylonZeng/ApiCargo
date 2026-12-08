using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.IO;
using System.Text.RegularExpressions;

namespace ApiCargo.Services;

/// <summary>
/// 统一重试策略服务，负责把响应和异常映射成可解释的 retry 决策，并产出指数退避延迟。
/// </summary>
public sealed class RetryPolicyService
{
    private int _maxAttempts = 3;
    private int _baseDelayMs = 200;
    private int _maxDelayMs = 1500;
    private int _jitterMs = 80;

    public void Configure(int maxAttempts = 3, int baseDelayMs = 200, int maxDelayMs = 1500, int jitterMs = 80)
    {
        _maxAttempts = Math.Max(1, maxAttempts);
        _baseDelayMs = Math.Max(0, baseDelayMs);
        _maxDelayMs = Math.Max(_baseDelayMs, maxDelayMs);
        _jitterMs = Math.Max(0, jitterMs);
    }

    public async Task<RetryDecision> EvaluateResponseAsync(HttpResponseMessage? response, int attemptNumber)
    {
        if (response == null)
            return RetryDecision.Stop();

        var retryAfterSeconds = TryGetRetryAfterSeconds(response);
        var contextWindowResult = await TryExtractContextWindowLimitAsync(response);
        if (contextWindowResult.IsContextWindowError)
            return BuildDecision(attemptNumber, "context-window", 0, contextWindowResult.ContextWindowLimit);

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return BuildDecision(attemptNumber, "upstream-auth", 0);

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
            return BuildDecision(attemptNumber, "rate-limit", ComputeDelayMs(attemptNumber, retryAfterSeconds), null, retryAfterSeconds);

        if (response.StatusCode is HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout)
            return BuildDecision(attemptNumber, "service-unavailable", ComputeDelayMs(attemptNumber, retryAfterSeconds), null, retryAfterSeconds);

        if (response.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.BadGateway or HttpStatusCode.InternalServerError)
            return BuildDecision(attemptNumber, "transient-upstream", ComputeDelayMs(attemptNumber), null, retryAfterSeconds);

        if (response.StatusCode == HttpStatusCode.NotFound)
            return BuildDecision(attemptNumber, "upstream-model-or-endpoint-not-found", 0);

        if (response.Content == null ||
            response.StatusCode is not HttpStatusCode.BadRequest and not HttpStatusCode.UnprocessableEntity)
        {
            return RetryDecision.Stop();
        }

        var responseBody = await ReadHttpContentAsTextSafeAsync(response.Content);
        if (string.IsNullOrWhiteSpace(responseBody))
            return RetryDecision.Stop();

        var normalized = CompactWhitespaceForLog(responseBody).ToLowerInvariant();
        if (normalized.Contains("does not exist", StringComparison.Ordinal) ||
            normalized.Contains("do not have access", StringComparison.Ordinal) ||
            normalized.Contains("not available for this request", StringComparison.Ordinal) ||
            normalized.Contains("invalidendpointormodel.notfound", StringComparison.Ordinal) ||
            normalized.Contains("model or endpoint", StringComparison.Ordinal) ||
            normalized.Contains("reasoning_content is missing", StringComparison.Ordinal))
        {
            return BuildDecision(attemptNumber, "upstream-model-or-compatibility", 0);
        }

        return RetryDecision.Stop();
    }

    public RetryDecision EvaluateException(Exception ex, int attemptNumber, bool autoFailoverEnabled, bool timeoutRetryEnabled)
    {
        if (!autoFailoverEnabled)
            return RetryDecision.Stop();

        if (!(IsTransientOrRetryableException(ex) || timeoutRetryEnabled))
            return RetryDecision.Stop();

        return BuildDecision(attemptNumber, "transient-exception", ComputeDelayMs(attemptNumber));
    }

    private RetryDecision BuildDecision(int attemptNumber, string reason, int delayMs, int? contextWindowLimit = null, int? retryAfterSeconds = null)
    {
        var allowed = attemptNumber < _maxAttempts;
        return new RetryDecision(allowed, reason, allowed ? delayMs : 0, retryAfterSeconds ?? 0, contextWindowLimit);
    }

    private int ComputeDelayMs(int attemptNumber, int? retryAfterSeconds = null)
    {
        if (retryAfterSeconds.HasValue && retryAfterSeconds.Value > 0)
            return Math.Min(_maxDelayMs, retryAfterSeconds.Value * 1000);

        if (_baseDelayMs <= 0)
            return 0;

        var exponent = Math.Max(0, attemptNumber - 1);
        var rawDelay = _baseDelayMs * Math.Pow(2, exponent);
        var bounded = (int)Math.Min(_maxDelayMs, rawDelay);
        if (_jitterMs <= 0)
            return bounded;

        return Math.Min(_maxDelayMs, bounded + Random.Shared.Next(0, _jitterMs + 1));
    }

    private static int? TryGetRetryAfterSeconds(HttpResponseMessage response)
    {
        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter == null)
            return null;

        if (retryAfter.Delta.HasValue)
            return Math.Max(1, (int)Math.Ceiling(retryAfter.Delta.Value.TotalSeconds));

        if (retryAfter.Date.HasValue)
        {
            var seconds = (int)Math.Ceiling((retryAfter.Date.Value - DateTimeOffset.UtcNow).TotalSeconds);
            return Math.Max(1, seconds);
        }

        return null;
    }

    private static async Task<(bool IsContextWindowError, int? ContextWindowLimit)> TryExtractContextWindowLimitAsync(HttpResponseMessage response)
    {
        if (response.Content == null)
            return (false, null);

        var text = await ReadHttpContentAsTextSafeAsync(response.Content);
        if (string.IsNullOrWhiteSpace(text))
            return (false, null);

        var normalized = CompactWhitespaceForLog(text).ToLowerInvariant();
        if (!normalized.Contains("context", StringComparison.OrdinalIgnoreCase) &&
            !normalized.Contains("maximum context length", StringComparison.OrdinalIgnoreCase) &&
            !normalized.Contains("context_length_exceeded", StringComparison.OrdinalIgnoreCase))
        {
            return (false, null);
        }

        var match = Regex.Match(normalized, @"(?:maximum context length|limit is|supports up to|context window(?: is)?)(?:[^0-9]{0,20})(\d{4,7})");
        if (match.Success && int.TryParse(match.Groups[1].Value, out var parsed))
            return (true, parsed);

        return (true, null);
    }

    private static async Task<string?> ReadHttpContentAsTextSafeAsync(HttpContent? content)
    {
        if (content == null)
            return null;

        try
        {
            return await content.ReadAsStringAsync();
        }
        catch
        {
            return null;
        }
    }

    private static string CompactWhitespaceForLog(string? value)
        => string.IsNullOrWhiteSpace(value) ? string.Empty : Regex.Replace(value, @"\s+", " ").Trim();

    private static bool IsTransientOrRetryableException(Exception ex)
    {
        if (ex is OperationCanceledException or TaskCanceledException or HttpRequestException or IOException or SocketException)
            return true;

        var msg = ex.Message;
        if (msg.Contains("ssl", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("connection", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("timeout", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("handshake", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("network", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("canceled", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return ex.InnerException != null && IsTransientOrRetryableException(ex.InnerException);
    }
}

public readonly record struct RetryDecision(
    bool ShouldContinue,
    string Reason,
    int DelayMs,
    int RetryAfterSeconds,
    int? ContextWindowLimit)
{
    public static RetryDecision Stop() => new(false, string.Empty, 0, 0, null);
}
