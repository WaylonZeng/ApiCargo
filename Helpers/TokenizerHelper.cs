using System.Text.Json;
using Microsoft.ML.Tokenizers;

namespace ApiCargo.Helpers;

public static class TokenizerHelper
{
    private static readonly Tokenizer _tokenizer = TiktokenTokenizer.CreateForModel("gpt-4");
    private static readonly HashSet<string> IgnoredRequestProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "model",
        "role",
        "type",
        "id",
        "name",
        "url",
        "mime_type",
        "content_type",
        "tool_call_id",
        "finish_reason"
    };

    public static int CountTokens(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        return _tokenizer.CountTokens(text);
    }

    public static int EstimateTokens(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        try
        {
            return CountTokens(text);
        }
        catch
        {
            return FallbackEstimateTokens(text);
        }
    }

    public static int EstimateRequestTokens(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload)) return 0;

        try
        {
            using var doc = JsonDocument.Parse(payload);
            var estimated = EstimateKnownRequestTokens(doc.RootElement);
            if (estimated > 0)
                return estimated;
        }
        catch
        {
        }

        return EstimateTokens(payload);
    }

    public static int EstimateRequestedOutputTokens(string? payload, int defaultValue = 1024)
    {
        if (string.IsNullOrWhiteSpace(payload))
            return defaultValue;

        try
        {
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            foreach (var key in new[] { "max_completion_tokens", "max_output_tokens", "max_tokens", "max_new_tokens" })
            {
                if (!root.TryGetProperty(key, out var element))
                    continue;

                if (element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out var numeric))
                    return Math.Max(1, numeric);

                if (element.ValueKind == JsonValueKind.String && int.TryParse(element.GetString(), out numeric))
                    return Math.Max(1, numeric);
            }
        }
        catch
        {
        }

        return defaultValue;
    }

    private static int EstimateKnownRequestTokens(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
            return 0;

        if (root.TryGetProperty("messages", out var messages) && messages.ValueKind == JsonValueKind.Array)
        {
            var total = 2;
            foreach (var message in messages.EnumerateArray())
            {
                total += 4;
                total += EstimateMessageTokens(message);
            }

            if (root.TryGetProperty("tools", out var tools))
                total += EstimateStructuredPromptTokens(tools, "tools");
            if (root.TryGetProperty("instructions", out var instructions))
                total += EstimateStructuredPromptTokens(instructions, "instructions");
            if (root.TryGetProperty("response_format", out var responseFormat))
                total += EstimateStructuredPromptTokens(responseFormat, "response_format");

            return total;
        }

        if (root.TryGetProperty("input", out var input))
        {
            var total = EstimateStructuredPromptTokens(input, "input");
            if (root.TryGetProperty("instructions", out var instructions))
                total += EstimateStructuredPromptTokens(instructions, "instructions");
            if (root.TryGetProperty("system", out var system))
                total += EstimateStructuredPromptTokens(system, "system");
            return total;
        }

        return EstimateStructuredPromptTokens(root, null);
    }

    private static int EstimateMessageTokens(JsonElement message)
    {
        if (message.ValueKind != JsonValueKind.Object)
            return EstimateStructuredPromptTokens(message, null);

        var total = 0;
        if (message.TryGetProperty("content", out var content))
            total += EstimateStructuredPromptTokens(content, "content");
        if (message.TryGetProperty("tool_calls", out var toolCalls))
            total += EstimateStructuredPromptTokens(toolCalls, "tool_calls");
        if (message.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String)
            total += EstimateTokens(name.GetString());
        return total;
    }

    private static int EstimateStructuredPromptTokens(JsonElement element, string? propertyName)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
            {
                if (propertyName != null && IgnoredRequestProperties.Contains(propertyName))
                    return 0;

                var value = element.GetString();
                if (propertyName != null
                    && propertyName.Contains("url", StringComparison.OrdinalIgnoreCase)
                    && value?.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase) == true)
                {
                    return 0;
                }

                return EstimateTokens(value);
            }
            case JsonValueKind.Array:
            {
                var total = 0;
                foreach (var item in element.EnumerateArray())
                    total += EstimateStructuredPromptTokens(item, propertyName);
                return total;
            }
            case JsonValueKind.Object:
            {
                var total = 0;
                foreach (var property in element.EnumerateObject())
                {
                    if (string.Equals(property.Name, "image_url", StringComparison.OrdinalIgnoreCase))
                        continue;
                    total += EstimateStructuredPromptTokens(property.Value, property.Name);
                }

                return total;
            }
            default:
                return 0;
        }
    }

    private static int FallbackEstimateTokens(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        var chineseChars = text.Count(c => c >= 0x4e00 && c <= 0x9fff);
        var otherChars = Math.Max(0, text.Length - chineseChars);
        return Math.Max(1, (chineseChars / 2) + (otherChars / 4));
    }
}
