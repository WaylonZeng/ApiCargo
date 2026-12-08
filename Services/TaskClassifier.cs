using System.Text.Json;
using System.Text.Json.Nodes;
using ApiCargo.Helpers;
using ApiCargo.Models;

namespace ApiCargo.Services;

public class TaskClassifier
{
    private const int LongContextThreshold = 32_768;

    public TaskProfile Classify(string requestBody, string? contentType = null)
    {
        var profile = new TaskProfile
        {
            Type = TaskType.Chat,
            EstimatedTokens = 4096,
            RequestedOutputTokens = 1024,
            Complexity = Complexity.Simple,
            RequiresVision = false,
            IsStreaming = false
        };

        if (string.IsNullOrWhiteSpace(requestBody))
            return profile;

        var lower = requestBody.ToLowerInvariant();

        profile.RequestedModel = TryParseRequestedModel(requestBody);

        if (lower.Contains("\"stream\"") && (lower.Contains(":true") || lower.Contains(": true")))
            profile.IsStreaming = true;

        profile.EstimatedTokens = EstimateTokens(requestBody);
        profile.RequestedOutputTokens = TokenizerHelper.EstimateRequestedOutputTokens(requestBody);
        var hasVisionInput = HasVisionLikeInput(requestBody, contentType);

        if (profile.RequiredContextTokens > LongContextThreshold)
        {
            profile.Type = TaskType.LongContext;
        }

        if (hasVisionInput)
        {
            profile.RequiresVision = true;
            if (profile.Type == TaskType.Chat &&
                (lower.Contains("analyze") || lower.Contains("look at") || lower.Contains("describe") ||
                 lower.Contains("图片") || lower.Contains("图像") || lower.Contains("video")))
            {
                profile.Type = TaskType.Vision;
                return profile;
            }
        }

        if (profile.Type == TaskType.LongContext)
            return profile;

        var codingKeywords = new[] { "code", "function", "bug", "error", "debug", "implement", "refactor", "代码", "函数", "错误", "调试" };
        if (ContainsAny(lower, codingKeywords))
        {
            var matchCount = codingKeywords.Count(k => lower.Contains(k, StringComparison.OrdinalIgnoreCase));
            if (matchCount >= 2)
            {
                profile.Type = lower.Contains("debug") || lower.Contains("bug") || lower.Contains("错误") || lower.Contains("调试")
                    ? TaskType.Debugging
                    : TaskType.Coding;
                profile.Complexity = EstimateComplexity(requestBody);
                return profile;
            }
        }

        var reasoningKeywords = new[] { "think", "reason", "step by step", "prove", "推导", "推理", "证明", "chain of thought" };
        if (ContainsAny(lower, reasoningKeywords))
        {
            var matchCount = reasoningKeywords.Count(k => lower.Contains(k, StringComparison.OrdinalIgnoreCase));
            if (matchCount >= 2)
            {
                profile.Type = TaskType.Reasoning;
                profile.Complexity = EstimateComplexity(requestBody);
                return profile;
            }
        }

        var analysisKeywords = new[] { "analyze", "analysis", "compare", "summarize", "总结", "分析", "对比" };
        if (ContainsAny(lower, analysisKeywords))
        {
            var matchCount = analysisKeywords.Count(k => lower.Contains(k, StringComparison.OrdinalIgnoreCase));
            if (matchCount >= 2)
            {
                profile.Type = TaskType.Analysis;
                profile.Complexity = EstimateComplexity(requestBody);
                return profile;
            }
        }

        if (ContainsAny(lower, "translate", "翻译", "rewrite", "改写", "creative", "创意", "write", "撰写"))
            profile.Complexity = EstimateComplexity(requestBody);

        return profile;
    }

    /// <summary>
    /// 在分类完成后填充场景相关能力提示与硬约束，并与会话分析侧的偏好标签合并（若有）。
    /// </summary>
    public static void ApplyScenarioRoutingMetadata(
        TaskProfile profile,
        string? requestBody,
        string? contentType,
        IReadOnlyList<string>? mergePreferredCapabilityHints)
    {
        profile.ScenarioCapabilityHints.Clear();
        profile.RequiredScenarioCapabilities.Clear();

        if (profile.RequiresVision)
        {
            TaskProfile.AddNormalizedCapability(profile.RequiredScenarioCapabilities, ModelCapabilityHelper.Vision);
            TaskProfile.AddNormalizedCapability(profile.ScenarioCapabilityHints, ModelCapabilityHelper.Vision);
            TaskProfile.AddNormalizedCapability(profile.ScenarioCapabilityHints, ModelCapabilityHelper.Analysis);
        }

        if (!string.IsNullOrWhiteSpace(requestBody) && RequestBodyImpliesToolCalling(requestBody))
        {
            TaskProfile.AddNormalizedCapability(profile.RequiredScenarioCapabilities, ModelCapabilityHelper.ToolCalls);
            TaskProfile.AddNormalizedCapability(profile.ScenarioCapabilityHints, ModelCapabilityHelper.ToolCalls);
        }

        switch (profile.Type)
        {
            case TaskType.Coding:
                TaskProfile.AddNormalizedCapability(profile.ScenarioCapabilityHints, ModelCapabilityHelper.Coding);
                TaskProfile.AddNormalizedCapability(profile.ScenarioCapabilityHints, ModelCapabilityHelper.Reasoning);
                TaskProfile.AddNormalizedCapability(profile.ScenarioCapabilityHints, ModelCapabilityHelper.Analysis);
                break;
            case TaskType.Debugging:
                TaskProfile.AddNormalizedCapability(profile.ScenarioCapabilityHints, ModelCapabilityHelper.Coding);
                TaskProfile.AddNormalizedCapability(profile.ScenarioCapabilityHints, ModelCapabilityHelper.Reasoning);
                break;
            case TaskType.Reasoning:
                TaskProfile.AddNormalizedCapability(profile.ScenarioCapabilityHints, ModelCapabilityHelper.Reasoning);
                TaskProfile.AddNormalizedCapability(profile.ScenarioCapabilityHints, ModelCapabilityHelper.Analysis);
                break;
            case TaskType.Analysis:
                TaskProfile.AddNormalizedCapability(profile.ScenarioCapabilityHints, ModelCapabilityHelper.Analysis);
                TaskProfile.AddNormalizedCapability(profile.ScenarioCapabilityHints, ModelCapabilityHelper.Reasoning);
                break;
            case TaskType.Vision:
                TaskProfile.AddNormalizedCapability(profile.ScenarioCapabilityHints, ModelCapabilityHelper.Vision);
                TaskProfile.AddNormalizedCapability(profile.ScenarioCapabilityHints, ModelCapabilityHelper.Analysis);
                break;
            case TaskType.LongContext:
                TaskProfile.AddNormalizedCapability(profile.ScenarioCapabilityHints, ModelCapabilityHelper.LongContext);
                TaskProfile.AddNormalizedCapability(profile.ScenarioCapabilityHints, ModelCapabilityHelper.Chat);
                break;
            default:
                TaskProfile.AddNormalizedCapability(profile.ScenarioCapabilityHints, ModelCapabilityHelper.Chat);
                break;
        }

        if (mergePreferredCapabilityHints != null)
        {
            foreach (var raw in mergePreferredCapabilityHints)
                TaskProfile.AddNormalizedCapability(profile.ScenarioCapabilityHints, raw);
        }
    }

    private static bool RequestBodyImpliesToolCalling(string requestBody)
    {
        try
        {
            if (JsonNode.Parse(requestBody) is not JsonObject root)
                return false;

            if (root["tools"] is JsonArray tools && tools.Count > 0)
                return true;

            if (root["tool_choice"] is JsonValue tv)
            {
                var s = tv.GetValue<string>()?.Trim();
                if (!string.IsNullOrEmpty(s) && !string.Equals(s, "none", StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            if (root["tool_choice"] is JsonObject)
                return true;

            if (root["functions"] is JsonArray fn && fn.Count > 0)
                return true;

            if (root["function_call"] != null)
                return true;
        }
        catch
        {
            // ignore
        }

        var lower = requestBody.ToLowerInvariant();
        return lower.Contains("\"tool_calls\"", StringComparison.Ordinal) && lower.Contains("[", StringComparison.Ordinal);
    }

    private static string? TryParseRequestedModel(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("model", out var model))
            {
                var value = model.GetString()?.Trim();
                return string.IsNullOrEmpty(value) ? null : value;
            }
        }
        catch
        {
        }

        return null;
    }

    private static int EstimateTokens(string json)
    {
        var estimated = TokenizerHelper.EstimateRequestTokens(json);
        if (estimated > 0)
            return Math.Min(estimated, 128_000);
        return Math.Min(TokenizerHelper.EstimateTokens(json), 128_000);
    }

    private static Complexity EstimateComplexity(string body)
    {
        if (string.IsNullOrEmpty(body)) return Complexity.Simple;
        var lower = body.ToLowerInvariant();
        var len = body.Length;

        var lengthScore = len switch { > 10000 => 3, > 3000 => 2, _ => 1 };

        var logicKeywords = new[] { "if", "then", "because", "therefore", "prove", "推导", "证明", "逻辑", "推理" };
        var logicCount = logicKeywords.Sum(k => lower.Split(k, StringSplitOptions.None).Length - 1);
        var logicScore = logicCount switch { >= 5 => 3, >= 2 => 2, _ => 1 };

        var mathSymbols = body.Count(c => "+-*/=<>[]{}".Contains(c));
        var codeIndicators = new[] { "function", "class", "def ", "var ", "const", "算法", "公式" };
        var codeScore = (mathSymbols > 10 || codeIndicators.Any(k => lower.Contains(k))) ? 2 : 1;

        var totalScore = (lengthScore * 0.3) + (logicScore * 0.4) + (codeScore * 0.3);

        return totalScore switch { >= 2.5 => Complexity.Complex, >= 1.8 => Complexity.Medium, _ => Complexity.Simple };
    }

    private static bool ContainsAny(string lower, params string[] keywords)
    {
        foreach (var keyword in keywords)
            if (lower.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    private static bool HasVisionLikeInput(string requestBody, string? contentType)
    {
        if (contentType?.Contains("multipart", StringComparison.OrdinalIgnoreCase) == true)
            return true;

        try
        {
            if (JsonNode.Parse(requestBody) is JsonObject root &&
                root["messages"] is JsonArray messages)
            {
                foreach (var message in messages.OfType<JsonObject>())
                {
                    if (ContainsVisionContent(message["content"]))
                        return true;
                }
            }
        }
        catch
        {
            // Fall back to a narrower string check for malformed payloads.
        }

        var lower = requestBody.ToLowerInvariant();
        return lower.Contains("\"image_url\"") ||
               lower.Contains("\"input_image\"") ||
               lower.Contains("\"type\":\"image\"") ||
               lower.Contains("data:image/");
    }

    private static bool ContainsVisionContent(JsonNode? contentNode)
    {
        if (contentNode == null)
            return false;

        var lower = contentNode.ToJsonString().ToLowerInvariant();
        return lower.Contains("image_url", StringComparison.Ordinal) ||
               lower.Contains("input_image", StringComparison.Ordinal) ||
               lower.Contains("data:image/", StringComparison.Ordinal) ||
               lower.Contains("\"type\":\"image\"", StringComparison.Ordinal);
    }
}
