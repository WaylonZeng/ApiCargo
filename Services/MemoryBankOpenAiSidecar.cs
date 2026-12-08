using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ApiCargo.Models;

namespace ApiCargo.Services;

internal readonly record struct MemoryBankEmbedResult(float[]? Vector, int PromptTokens);

internal readonly record struct MemoryBankChatResult(string? Text, int PromptTokens, int CompletionTokens);

/// <summary>
/// OpenAI 兼容 embeddings / chat 辅助调用（记忆库向量检索与可选调度员）。
/// </summary>
internal static class MemoryBankOpenAiSidecar
{
    internal static Func<AppSettings> SettingsLoader { get; set; } = () => throw new InvalidOperationException("MemoryBankOpenAiSidecar is not configured.");
    internal static Func<Provider, string> ApiKeyResolver { get; set; } = _ => throw new InvalidOperationException("MemoryBankOpenAiSidecar is not configured.");

    internal static void Configure(Func<AppSettings> settingsLoader, Func<Provider, string> apiKeyResolver)
    {
        SettingsLoader = settingsLoader ?? throw new ArgumentNullException(nameof(settingsLoader));
        ApiKeyResolver = apiKeyResolver ?? throw new ArgumentNullException(nameof(apiKeyResolver));
    }

    private static readonly Lazy<HttpClient> LazyHttp = new(() =>
    {
        var h = CreateHttpClientHandler(() => SettingsLoader().SkipSslCertificateValidation);
        return new HttpClient(h) { Timeout = TimeSpan.FromMinutes(2) };
    });

    internal static HttpClient Http => LazyHttp.Value;

    internal static HttpClientHandler CreateHttpClientHandler(Func<bool> shouldSkipSslValidation)
    {
        var h = new HttpClientHandler();
        h.ServerCertificateCustomValidationCallback = (_, __, ___, ssl) =>
            shouldSkipSslValidation() || ssl == System.Net.Security.SslPolicyErrors.None;
        return h;
    }

    internal static async Task<MemoryBankEmbedResult> EmbedAsync(
        Provider provider,
        string model,
        string input,
        TimeSpan timeout,
        CancellationToken ct)
    {
        var apiKey = ApiKeyResolver(provider);
        if (string.IsNullOrWhiteSpace(apiKey))
            return new MemoryBankEmbedResult(null, 0);

        var text = input.Length > 12_000 ? input[..12_000] : input;
        var baseUrl = provider.ApiBase.TrimEnd('/') + "/";
        var url = baseUrl + "v1/embeddings";
        var payload = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["model"] = model.Trim(),
            ["input"] = text
        });

        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        HttpResponseMessage resp;
        try
        {
            resp = await Http.SendAsync(req, HttpCompletionOption.ResponseContentRead, cts.Token).ConfigureAwait(false);
        }
        catch
        {
            return new MemoryBankEmbedResult(null, 0);
        }

        if (!resp.IsSuccessStatusCode)
            return new MemoryBankEmbedResult(null, 0);

        var json = await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array || data.GetArrayLength() == 0)
                return new MemoryBankEmbedResult(null, 0);
            var emb = data[0].GetProperty("embedding");
            if (emb.ValueKind != JsonValueKind.Array)
                return new MemoryBankEmbedResult(null, 0);
            var arr = new float[emb.GetArrayLength()];
            var i = 0;
            foreach (var x in emb.EnumerateArray())
                arr[i++] = x.ValueKind == JsonValueKind.Number ? (float)x.GetDouble() : 0f;
            TryReadEmbeddingUsage(root, out var promptTokens);
            return new MemoryBankEmbedResult(arr, promptTokens);
        }
        catch
        {
            return new MemoryBankEmbedResult(null, 0);
        }
    }

    internal static async Task<MemoryBankChatResult> ChatTextAsync(
        Provider provider,
        string model,
        IReadOnlyList<(string role, string content)> messages,
        int maxTokens,
        TimeSpan timeout,
        CancellationToken ct)
    {
        var apiKey = ApiKeyResolver(provider);
        if (string.IsNullOrWhiteSpace(apiKey))
            return new MemoryBankChatResult(null, 0, 0);

        var baseUrl = provider.ApiBase.TrimEnd('/') + "/";
        var url = baseUrl + "v1/chat/completions";
        var msgArr = messages.Select(m => new Dictionary<string, string>
        {
            ["role"] = m.role,
            ["content"] = m.content
        }).ToArray();
        var payload = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["model"] = model.Trim(),
            ["messages"] = msgArr,
            ["temperature"] = 0.2,
            ["max_tokens"] = Math.Clamp(maxTokens, 64, 4096)
        });

        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        HttpResponseMessage resp;
        try
        {
            resp = await Http.SendAsync(req, HttpCompletionOption.ResponseContentRead, cts.Token).ConfigureAwait(false);
        }
        catch
        {
            return new MemoryBankChatResult(null, 0, 0);
        }

        if (!resp.IsSuccessStatusCode)
            return new MemoryBankChatResult(null, 0, 0);

        var json = await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0)
                return new MemoryBankChatResult(null, 0, 0);
            var ch0 = choices[0];
            if (!ch0.TryGetProperty("message", out var msg))
                return new MemoryBankChatResult(null, 0, 0);
            if (!msg.TryGetProperty("content", out var content))
                return new MemoryBankChatResult(null, 0, 0);
            TryReadChatUsage(root, out var pt, out var ctok);
            return new MemoryBankChatResult(content.GetString(), pt, ctok);
        }
        catch
        {
            return new MemoryBankChatResult(null, 0, 0);
        }
    }

    private static void TryReadEmbeddingUsage(JsonElement root, out int promptTokens)
    {
        promptTokens = 0;
        if (!root.TryGetProperty("usage", out var u) || u.ValueKind != JsonValueKind.Object)
            return;
        if (u.TryGetProperty("prompt_tokens", out var p) && p.ValueKind == JsonValueKind.Number)
            promptTokens = p.GetInt32();
        else if (u.TryGetProperty("total_tokens", out var t) && t.ValueKind == JsonValueKind.Number)
            promptTokens = t.GetInt32();
    }

    private static void TryReadChatUsage(JsonElement root, out int promptTokens, out int completionTokens)
    {
        promptTokens = completionTokens = 0;
        if (!root.TryGetProperty("usage", out var u) || u.ValueKind != JsonValueKind.Object)
            return;
        if (u.TryGetProperty("prompt_tokens", out var p) && p.ValueKind == JsonValueKind.Number)
            promptTokens = p.GetInt32();
        if (u.TryGetProperty("completion_tokens", out var c) && c.ValueKind == JsonValueKind.Number)
            completionTokens = c.GetInt32();
    }

    internal static float CosineSimilarity(float[]? a, float[]? b)
    {
        if (a == null || b == null || a.Length == 0 || a.Length != b.Length)
            return 0f;
        double dot = 0, na = 0, nb = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            na += a[i] * a[i];
            nb += b[i] * b[i];
        }
        if (na <= 0 || nb <= 0)
            return 0f;
        return (float)(dot / (Math.Sqrt(na) * Math.Sqrt(nb)));
    }

    internal static byte[]? FloatsToBlob(float[] v)
    {
        if (v.Length == 0) return null;
        var bytes = new byte[v.Length * 4];
        Buffer.BlockCopy(v, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    internal static float[]? BlobToFloats(byte[]? blob)
    {
        if (blob == null || blob.Length < 4 || blob.Length % 4 != 0)
            return null;
        var n = blob.Length / 4;
        var v = new float[n];
        Buffer.BlockCopy(blob, 0, v, 0, blob.Length);
        return v;
    }
}
