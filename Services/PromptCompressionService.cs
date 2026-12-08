using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ApiCargo.Helpers;
using ApiCargo.Models;

namespace ApiCargo.Services;

public class PromptCompressionService
{
    private static readonly Regex ParagraphSplitRegex = new(@"(\r?\n\s*\r?\n+)", RegexOptions.Compiled);
    private const int MinCompressLength = 200;
    private const int MaxReferences = 50;

    private readonly CompressionSettingsRepository? _settingsRepo;

    public PromptCompressionService(CompressionSettingsRepository? settingsRepo = null)
    {
        _settingsRepo = settingsRepo;
    }

    public CompressionResult Compress(string requestBody)
    {
        var originalTokens = TokenizerHelper.EstimateRequestTokens(requestBody);
        if (string.IsNullOrWhiteSpace(requestBody) || requestBody.Length < MinCompressLength)
            return NoCompression(requestBody, originalTokens, "TooShort");

        var settings = GetSettings();
        if (!settings.Enabled || originalTokens < settings.Threshold)
            return NoCompression(requestBody, originalTokens, settings.Enabled ? "BelowThreshold" : "Disabled");

        try
        {
            if (JsonNode.Parse(requestBody) is not JsonObject root)
                return NoCompression(requestBody, originalTokens, "InvalidJson");
            if (root["messages"] is not JsonArray messages || messages.Count == 0)
                return NoCompression(requestBody, originalTokens, "NoMessages");

            var targets = CollectTextTargets(messages);
            if (targets.Count == 0)
                return NoCompression(requestBody, originalTokens, "NoTextTargets");

            var candidates = BuildCandidates(targets, settings);
            if (candidates.Count == 0)
                return NoCompression(requestBody, originalTokens, "NoRepeatedBlocks");

            var candidateLookup = candidates.ToDictionary(candidate => candidate.Content, StringComparer.Ordinal);
            var replacements = ApplyReferences(targets, candidateLookup);
            if (replacements < 2)
                return NoCompression(requestBody, originalTokens, "TooFewReplacements");

            var definitions = BuildReferenceDefinitions(candidates);
            if (string.IsNullOrWhiteSpace(definitions))
                return NoCompression(requestBody, originalTokens, "NoDefinitions");

            InjectReferenceDefinitions(messages, definitions);

            var compressedBody = root.ToJsonString();
            var compressedTokens = TokenizerHelper.EstimateRequestTokens(compressedBody);
            var savedTokens = Math.Max(0, originalTokens - compressedTokens);

            if (compressedTokens >= originalTokens || savedTokens < settings.MinSavings || string.Equals(compressedBody, requestBody, StringComparison.Ordinal))
                return NoCompression(requestBody, originalTokens, savedTokens < settings.MinSavings ? "MinSavingsNotMet" : "NoBenefit");

            DiagnosticLog.Write(
                "PromptCompression",
                $"Prompt compressed: {originalTokens} -> {compressedTokens}, saved {savedTokens}, refs {candidates.Count}, replacements {replacements}");

            return new CompressionResult
            {
                CompressedBody = compressedBody,
                OriginalTokens = originalTokens,
                CompressedTokens = compressedTokens,
                SavedTokens = savedTokens,
                ReferencesUsed = candidates.Count,
                ReferenceMap = candidates.ToDictionary(candidate => candidate.Id, candidate => candidate.Content),
                WasCompressed = true,
                Decision = "Applied"
            };
        }
        catch (Exception ex)
        {
            DiagnosticLog.Write("PromptCompression", "Compression failed, fallback to original body", ex);
            return NoCompression(requestBody, originalTokens, "Error");
        }
    }

    public string Decompress(string responseBody)
    {
        return responseBody;
    }

    public void ClearReferences()
    {
        DiagnosticLog.Write("PromptCompression", "Compression service is stateless; no references to clear");
    }

    private CompressionSettings GetSettings()
    {
        var raw = _settingsRepo?.Get() ?? new CompressionSettings();
        return raw.ClampToSafeBounds();
    }

    private static CompressionResult NoCompression(string requestBody, int originalTokens, string decision)
    {
        return new CompressionResult
        {
            CompressedBody = requestBody,
            OriginalTokens = originalTokens,
            CompressedTokens = originalTokens,
            SavedTokens = 0,
            ReferencesUsed = 0,
            WasCompressed = false,
            Decision = decision
        };
    }

    private static List<TextTarget> CollectTextTargets(JsonArray messages)
    {
        var targets = new List<TextTarget>();
        foreach (var node in messages)
        {
            if (node is not JsonObject message)
                continue;

            if (message["content"] is JsonValue contentValue && contentValue.TryGetValue<string>(out var content) && !string.IsNullOrWhiteSpace(content))
            {
                targets.Add(new TextTarget(message, "content", content));
                continue;
            }

            if (message["content"] is not JsonArray parts)
                continue;

            foreach (var partNode in parts)
            {
                if (partNode is not JsonObject part)
                    continue;
                if (part["text"] is JsonValue textValue && textValue.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text))
                    targets.Add(new TextTarget(part, "text", text));
            }
        }

        return targets;
    }

    private static List<ReferenceCandidate> BuildCandidates(IEnumerable<TextTarget> targets, CompressionSettings settings)
    {
        var stats = new Dictionary<string, BlockStats>(StringComparer.Ordinal);

        foreach (var target in targets)
        {
            foreach (var block in EnumerateCompressibleBlocks(target.Text, settings.MinBlockSize))
            {
                if (stats.TryGetValue(block, out var stat))
                {
                    stat.Count++;
                    continue;
                }

                stats[block] = new BlockStats
                {
                    Content = block,
                    Tokens = TokenizerHelper.EstimateTokens(block),
                    Count = 1
                };
            }
        }

        var ordered = stats.Values
            .Where(stat => stat.Count >= 2)
            .OrderByDescending(stat => stat.Tokens * stat.Count)
            .Take(MaxReferences)
            .ToList();

        var candidates = new List<ReferenceCandidate>();
        var nextId = 1;

        foreach (var stat in ordered)
        {
            var id = nextId.ToString();
            var marker = BuildMarker(id, settings.UseShortRef);
            var markerTokens = TokenizerHelper.EstimateTokens(marker);
            var definitionTokens = TokenizerHelper.EstimateTokens(BuildReferenceDefinition(marker, stat.Content));
            var estimatedNetSavings = (stat.Tokens - markerTokens) * stat.Count - definitionTokens;
            if (estimatedNetSavings <= 0)
                continue;

            candidates.Add(new ReferenceCandidate
            {
                Id = id,
                Marker = marker,
                Content = stat.Content,
                Occurrences = stat.Count,
                EstimatedNetSavings = estimatedNetSavings
            });

            nextId++;
        }

        return candidates;
    }

    private static IEnumerable<string> EnumerateCompressibleBlocks(string text, int minBlockTokens)
    {
        var parts = ParagraphSplitRegex.Split(text);
        for (var i = 0; i < parts.Length; i += 2)
        {
            var block = parts[i];
            if (string.IsNullOrWhiteSpace(block))
                continue;
            if (TokenizerHelper.EstimateTokens(block) < minBlockTokens)
                continue;
            yield return block;
        }
    }

    private static int ApplyReferences(IEnumerable<TextTarget> targets, IReadOnlyDictionary<string, ReferenceCandidate> candidates)
    {
        var replacements = 0;

        foreach (var target in targets)
        {
            var parts = ParagraphSplitRegex.Split(target.Text);
            var changed = false;

            for (var i = 0; i < parts.Length; i += 2)
            {
                if (!candidates.TryGetValue(parts[i], out var candidate))
                    continue;

                parts[i] = candidate.Marker;
                candidate.ReplaceCount++;
                replacements++;
                changed = true;
            }

            if (changed)
                target.Container[target.PropertyName] = string.Concat(parts);
        }

        return replacements;
    }

    private static string BuildReferenceDefinitions(IEnumerable<ReferenceCandidate> candidates)
    {
        var builder = new StringBuilder();
        builder.AppendLine("Reference dictionary for repeated prompt blocks. Replace each marker with its exact text before answering. Do not mention the markers.");

        foreach (var candidate in candidates.OrderBy(candidate => int.Parse(candidate.Id)))
        {
            builder.AppendLine();
            builder.AppendLine(BuildReferenceDefinition(candidate.Marker, candidate.Content));
        }

        return builder.ToString().TrimEnd();
    }

    private static string BuildReferenceDefinition(string marker, string content)
    {
        var builder = new StringBuilder();
        builder.Append("<reference marker=\"").Append(marker).AppendLine("\">");
        builder.AppendLine(content);
        builder.Append("</reference>");
        return builder.ToString();
    }

    private static void InjectReferenceDefinitions(JsonArray messages, string definitions)
    {
        if (messages.Count > 0 && messages[0] is JsonObject firstMessage && IsSystemMessage(firstMessage))
        {
            if (firstMessage["content"] is JsonValue contentValue && contentValue.TryGetValue<string>(out var content))
            {
                firstMessage["content"] = string.IsNullOrWhiteSpace(content)
                    ? definitions
                    : $"{content}\n\n{definitions}";
                return;
            }

            if (firstMessage["content"] is JsonArray contentArray)
            {
                contentArray.Add(new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = definitions
                });
                return;
            }
        }

        messages.Insert(0, new JsonObject
        {
            ["role"] = "system",
            ["content"] = definitions
        });
    }

    private static bool IsSystemMessage(JsonObject message)
    {
        if (message["role"] is JsonValue roleValue && roleValue.TryGetValue<string>(out var role))
            return string.Equals(role, "system", StringComparison.OrdinalIgnoreCase);
        return false;
    }

    private static string BuildMarker(string id, bool useShortRef)
    {
        return useShortRef ? $"{{{id}}}" : $"[ref:R{id}]";
    }

    private sealed class TextTarget
    {
        public TextTarget(JsonObject container, string propertyName, string text)
        {
            Container = container;
            PropertyName = propertyName;
            Text = text;
        }

        public JsonObject Container { get; }
        public string PropertyName { get; }
        public string Text { get; }
    }

    private sealed class BlockStats
    {
        public string Content { get; init; } = "";
        public int Tokens { get; init; }
        public int Count { get; set; }
    }

    private sealed class ReferenceCandidate
    {
        public string Id { get; init; } = "";
        public string Marker { get; init; } = "";
        public string Content { get; init; } = "";
        public int Occurrences { get; init; }
        public int EstimatedNetSavings { get; init; }
        public int ReplaceCount { get; set; }
    }
}

public class CompressionResult
{
    public string CompressedBody { get; set; } = "";
    public int OriginalTokens { get; set; }
    public int CompressedTokens { get; set; }
    public int SavedTokens { get; set; }
    public int ReferencesUsed { get; set; }
    public Dictionary<string, string> ReferenceMap { get; set; } = new();
    public bool WasCompressed { get; set; }
    public string Decision { get; set; } = "Skipped";
}
