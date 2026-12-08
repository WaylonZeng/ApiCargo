using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace ApiCargo.Helpers;

public static class ProviderProbeHelper
{
    public sealed class ProbeResult
    {
        public bool Success { get; init; }
        public long LatencyMs { get; init; }
        public HttpStatusCode StatusCode { get; init; }
        public string PathTried { get; init; } = "";
    }

    public static async Task<ProbeResult> ProbeAsync(HttpClient client, string baseUrl, string apiKey, string preferredModel)
    {
        var normalizedBase = (baseUrl ?? "").Trim().TrimEnd('/');

        if (IsDoubaoResponsesEndpoint(normalizedBase))
        {
            var responseProbe = await TryDoubaoResponsesAsync(client, normalizedBase, apiKey, preferredModel).ConfigureAwait(false);
            if (responseProbe is { } probe &&
                (probe.Success || probe.StatusCode is not (HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed)))
                return probe;
        }

        if (IsCodingEndpoint(normalizedBase))
        {
            var codingProbe = await ProbeJsonPostAsync(
                client,
                BuildUrl(normalizedBase, normalizedBase.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) ? "chat/completions" : "v1/chat/completions"),
                apiKey,
                "{\"model\":\"qwen3.5-plus\",\"messages\":[{\"role\":\"user\",\"content\":\"hi\"}],\"max_tokens\":10}").ConfigureAwait(false);

            if (codingProbe.Success ||
                codingProbe.StatusCode == HttpStatusCode.BadRequest ||
                codingProbe.StatusCode == HttpStatusCode.MethodNotAllowed)
            {
                return new ProbeResult
                {
                    Success = true,
                    LatencyMs = codingProbe.LatencyMs,
                    StatusCode = codingProbe.StatusCode,
                    PathTried = codingProbe.PathTried
                };
            }
        }

        foreach (var probeUrl in BuildModelProbeUrls(normalizedBase))
        {
            var getProbe = await ProbeGetAsync(client, probeUrl, apiKey).ConfigureAwait(false);
            if (getProbe.Success)
                return getProbe;
            if (getProbe.StatusCode != HttpStatusCode.NotFound &&
                getProbe.StatusCode != HttpStatusCode.MethodNotAllowed)
            {
                return getProbe;
            }
        }

        var messagesProbe = await ProbeMessagesFamilyAsync(client, normalizedBase, apiKey).ConfigureAwait(false);
        if (messagesProbe is { } msgProbe)
            return msgProbe;

        return new ProbeResult
        {
            Success = false,
            LatencyMs = 0,
            StatusCode = HttpStatusCode.NotFound,
            PathTried = normalizedBase
        };
    }

    private static async Task<ProbeResult?> TryDoubaoResponsesAsync(HttpClient client, string baseUrl, string apiKey, string preferredModel)
    {
        try
        {
            return await ProbeJsonPostAsync(
                client,
                BuildUrl(baseUrl, "responses"),
                apiKey,
                "{\"model\":\"" + Sanitize(preferredModel) + "\",\"input\":[{\"role\":\"user\",\"content\":[{\"type\":\"input_text\",\"text\":\"hi\"}]}],\"max_output_tokens\":8}")
                .ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    private static async Task<ProbeResult?> ProbeMessagesFamilyAsync(HttpClient client, string baseUrl, string apiKey)
    {
        var body = "{\"model\":\"kimi-for-coding/k2p5\",\"messages\":[{\"role\":\"user\",\"content\":\"hi\"}],\"max_tokens\":10}";
        var paths = new List<(string Path, bool UseXApiKey)>
        {
            (baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) ? "messages" : "v1/messages", false),
            (baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) ? "messages" : "v1/messages", true),
        };

        if (baseUrl.Contains("/coding", StringComparison.OrdinalIgnoreCase))
            paths.Add(("anthropic/v1/messages", true));

        foreach (var path in paths)
        {
            var probe = await ProbeJsonPostAsync(client, BuildUrl(baseUrl, path.Path), apiKey, body, path.UseXApiKey).ConfigureAwait(false);
            if (probe.Success ||
                (probe.StatusCode != HttpStatusCode.NotFound && probe.StatusCode != HttpStatusCode.MethodNotAllowed))
                return probe;
        }

        var chatProbe = await ProbeJsonPostAsync(
            client,
            BuildUrl(baseUrl, baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) ? "chat/completions" : "v1/chat/completions"),
            apiKey,
            "{\"model\":\"kimi-for-coding\",\"messages\":[{\"role\":\"user\",\"content\":\"hi\"}],\"max_tokens\":10}")
            .ConfigureAwait(false);
        return chatProbe;
    }

    private static async Task<ProbeResult> ProbeGetAsync(HttpClient client, string url, string apiKey)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        return await SendAsync(client, req).ConfigureAwait(false);
    }

    private static async Task<ProbeResult> ProbeJsonPostAsync(HttpClient client, string url, string apiKey, string jsonBody, bool useXApiKey = false)
    {
        using var content = new StringContent(jsonBody, System.Text.Encoding.UTF8, "application/json");
        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = content };
        if (useXApiKey)
            req.Headers.TryAddWithoutValidation("X-API-Key", apiKey);
        else
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        return await SendAsync(client, req).ConfigureAwait(false);
    }

    private static async Task<ProbeResult> SendAsync(HttpClient client, HttpRequestMessage request)
    {
        var sw = Stopwatch.StartNew();
        using var resp = await client.SendAsync(request).ConfigureAwait(false);
        sw.Stop();
        return new ProbeResult
        {
            Success = resp.IsSuccessStatusCode,
            LatencyMs = sw.ElapsedMilliseconds,
            StatusCode = resp.StatusCode,
            PathTried = request.RequestUri?.ToString() ?? ""
        };
    }

    private static IReadOnlyList<string> BuildModelProbeUrls(string baseUrl)
    {
        var urls = new List<string>();

        void Add(string path)
        {
            var candidate = BuildUrl(baseUrl, path);
            if (!urls.Contains(candidate, StringComparer.OrdinalIgnoreCase))
                urls.Add(candidate);
        }

        if (baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) ||
            baseUrl.EndsWith("/api/v3", StringComparison.OrdinalIgnoreCase) ||
            baseUrl.EndsWith("/v4", StringComparison.OrdinalIgnoreCase))
        {
            Add("models");
        }
        else
        {
            Add("v1/models");
            Add("models");
        }

        return urls;
    }

    private static bool IsCodingEndpoint(string baseUrl)
        => baseUrl.Contains("coding", StringComparison.OrdinalIgnoreCase);

    private static bool IsDoubaoResponsesEndpoint(string baseUrl)
        => baseUrl.Contains("ark.cn-beijing.volces.com", StringComparison.OrdinalIgnoreCase)
           || baseUrl.EndsWith("/api/v3", StringComparison.OrdinalIgnoreCase);

    private static string BuildUrl(string baseUrl, string path)
        => baseUrl.TrimEnd('/') + "/" + path.TrimStart('/');

    private static string Sanitize(string value)
        => (value ?? "").Replace("\"", "").Trim();
}
