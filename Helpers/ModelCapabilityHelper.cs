using System.Security.Cryptography;
using System.Text;
using ApiCargo.Models;

namespace ApiCargo.Helpers;

public static class ModelCapabilityHelper
{
    public const string Coding = "coding";
    public const string Reasoning = "reasoning";
    public const string Vision = "vision";
    public const string LongContext = "long-context";
    public const string Analysis = "analysis";
    public const string Chat = "chat";
    public const string ToolCalls = "tool-calls";
    public const string ComputerUse = "computer-use";
    public const string BrowserLoop = "browser-loop";
    public const string ShellLoop = "shell-loop";

    private static readonly HashSet<string> FrontAgentCapabilities = new(StringComparer.OrdinalIgnoreCase)
    {
        ToolCalls,
        Vision,
        ComputerUse,
        BrowserLoop,
        ShellLoop
    };

    private static readonly string[] PureCoderMarkers =
    [
        "coder",
        "codestral",
        "kimi-for-coding",
        "kimi-coding",
        "k2p5",
        "grok-code",
        "code-fast",
        "code-preview",
        "deepseek-coder",
        "qwen-coder",
        "qwen3-coder",
        "seed-2.0-code",
        "codegeex"
    ];

    private static readonly string[] GeneralToolMarkers =
    [
        "gpt-",
        "claude",
        "gemini",
        "grok",
        "qwen",
        "deepseek-chat",
        "glm",
        "moonshot",
        "kimi",
        "hunyuan",
        "doubao",
        "abab",
        "sensechat",
        "yi-",
        "llama",
        "mistral",
        "mixtral",
        "command-r",
        "chatglm"
    ];

    private static readonly string[] VisionMarkers =
    [
        "vision",
        "4o",
        "gemini",
        "claude-3",
        "claude-sonnet",
        "grok-vision",
        "yi-vision"
    ];

    private static readonly string[] LegacyVisionFamilyMarkers =
    [
        "qwen3.5-plus",
        "qwen3-max",
        "qwen-max",
        "qwen-plus",
        "glm-5",
        "glm-4.7",
        "glm-4v",
        "minimax-m2.5",
        "kimi-k2.5",
        "moonshot-v1",
        "doubao-seed-2.0-pro",
        "doubao-pro"
    ];

    private static readonly string[] LegacyNonVisionMarkers =
    [
        "deepseek-chat",
        "deepseek-v3",
        "deepseek-v3.2",
        "deepseek-reasoner",
        "deepseek-r1",
        "ernie-5.0-thinking"
    ];

    private static readonly string[] ComputerUseMarkers =
    [
        "computer-use",
        "computer_use",
        "desktop-use",
        "desktop_agent",
        "gui-agent",
        "operator",
        "ui-tars"
    ];

    private static readonly string[] BrowserLoopMarkers =
    [
        "browser-use",
        "browser_use",
        "browser-agent",
        "web-agent",
        "web_browser",
        "snapshot-act"
    ];

    public static List<string> ParseAndInferCapabilities(
        string? raw,
        string? modelName = null,
        int contextWindow = 0,
        string? providerCapabilitiesRaw = null,
        string? providerName = null,
        string? apiBase = null)
    {
        var caps = ParseRawCapabilities(raw);
        var providerCaps = ParseRawCapabilities(providerCapabilitiesRaw);

        var lowerName = (modelName ?? string.Empty).Trim().ToLowerInvariant();
        var lowerProvider = (providerName ?? string.Empty).Trim().ToLowerInvariant();
        var lowerApiBase = (apiBase ?? string.Empty).Trim().ToLowerInvariant();
        var isPureCoder = IsLikelyPureCoderModel(lowerName);

        foreach (var inherited in providerCaps)
        {
            if (CanInheritProviderCapability(inherited, isPureCoder))
            {
                caps.Add(inherited);
            }
        }

        if (!string.IsNullOrWhiteSpace(lowerName))
        {
            if (IsLikelyVisionCapableModel(lowerName, lowerProvider, lowerApiBase, isPureCoder, caps))
            {
                caps.Add(Vision);
            }

            if (MatchesAny(lowerName, ComputerUseMarkers))
            {
                caps.Add(ComputerUse);
                caps.Add(ToolCalls);
                caps.Add(BrowserLoop);
                caps.Add(Vision);
            }

            if (MatchesAny(lowerName, BrowserLoopMarkers))
            {
                caps.Add(BrowserLoop);
                caps.Add(ToolCalls);
            }

            if (isPureCoder)
            {
                caps.Add(Coding);
                caps.Add(Reasoning);
                caps.Add(Analysis);
            }

            if (!isPureCoder &&
                (MatchesAny(lowerName, GeneralToolMarkers) || caps.Contains(Chat) || caps.Contains(Reasoning) || caps.Contains(Analysis)))
            {
                caps.Add(ToolCalls);
            }
        }

        if ((lowerProvider.Contains("anthropic", StringComparison.Ordinal) || lowerApiBase.Contains("anthropic", StringComparison.Ordinal)) &&
            caps.Contains(Chat) &&
            !isPureCoder)
        {
            caps.Add(ToolCalls);
        }

        if (contextWindow >= 128_000)
        {
            caps.Add(LongContext);
        }

        if (caps.Contains(ComputerUse))
        {
            caps.Add(ToolCalls);
            caps.Add(BrowserLoop);
        }

        if (!isPureCoder && caps.Contains(ToolCalls))
        {
            caps.Add(ShellLoop);
        }

        if (caps.Contains(ToolCalls) && caps.Contains(Vision))
        {
            caps.Add(BrowserLoop);
        }

        if (caps.Count == 0)
        {
            caps.Add(Chat);
        }

        return caps
            .Select(NormalizeCapability)
            .Where(static value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(static value => value, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static string BuildDefaultCapabilitiesRaw(string modelName, int contextWindow, string? providerCapabilitiesRaw = null)
        => string.Join(",", ParseAndInferCapabilities(string.Empty, modelName, contextWindow, providerCapabilitiesRaw));

    public static string NormalizeForStorage(
        string? raw,
        string? modelName = null,
        int contextWindow = 0,
        string? providerCapabilitiesRaw = null,
        string? providerName = null,
        string? apiBase = null)
        => string.Join(",", ParseAndInferCapabilities(raw, modelName, contextWindow, providerCapabilitiesRaw, providerName, apiBase));

    public static bool SupportsAll(
        ProviderModel model,
        Provider provider,
        IReadOnlyCollection<string> requiredCapabilities,
        string? stickyProviderId = null,
        string? stickyModelName = null)
    {
        if (requiredCapabilities.Count == 0)
        {
            return true;
        }

        var effective = GetEffectiveCapabilities(model, provider);
        return requiredCapabilities.All(capability => effective.Contains(NormalizeCapability(capability), StringComparer.OrdinalIgnoreCase));
    }

    public static bool SupportsAnyPreferred(ProviderModel model, Provider provider, IReadOnlyCollection<string> preferredCapabilities)
        => CountMatchingCapabilities(model, provider, preferredCapabilities) > 0;

    public static int CountMatchingCapabilities(ProviderModel model, Provider provider, IEnumerable<string> capabilities)
    {
        var wanted = capabilities
            .Select(NormalizeCapability)
            .Where(static value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (wanted.Length == 0)
        {
            return 0;
        }

        var effective = GetEffectiveCapabilities(model, provider);
        return wanted.Count(capability => effective.Contains(capability, StringComparer.OrdinalIgnoreCase));
    }

    public static bool HasCapability(ProviderModel model, Provider provider, string capability)
        => GetEffectiveCapabilities(model, provider).Contains(NormalizeCapability(capability), StringComparer.OrdinalIgnoreCase);

    public static bool IsStickyMatch(ProviderModel model, Provider provider, string? stickyProviderId, string? stickyModelName)
    {
        if (string.IsNullOrWhiteSpace(stickyProviderId) || string.IsNullOrWhiteSpace(stickyModelName))
        {
            return false;
        }

        return string.Equals(provider.Id, stickyProviderId, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(model.ModelName, stickyModelName, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsLikelyPureCoderModel(string? modelName)
        => MatchesAny((modelName ?? string.Empty).Trim().ToLowerInvariant(), PureCoderMarkers);

    public static bool HasExplicitModelCapability(ProviderModel model, string capability)
        => ParseRawCapabilities(model.CapabilitiesRaw).Contains(NormalizeCapability(capability));

    public static bool IsPureCoderWithoutExplicitAgentSupport(ProviderModel model, Provider provider)
    {
        if (!IsLikelyPureCoderModel(model.ModelName))
        {
            return false;
        }

        var explicitCaps = ParseRawCapabilities(model.CapabilitiesRaw);
        if (explicitCaps.Contains(ToolCalls) ||
            explicitCaps.Contains(BrowserLoop) ||
            explicitCaps.Contains(ShellLoop) ||
            explicitCaps.Contains(ComputerUse) ||
            explicitCaps.Contains(Vision))
        {
            return false;
        }

        var effective = GetEffectiveCapabilities(model, provider);
        return !effective.Any(capability => string.Equals(capability, BrowserLoop, StringComparison.OrdinalIgnoreCase)) &&
               !effective.Any(capability => string.Equals(capability, ShellLoop, StringComparison.OrdinalIgnoreCase)) &&
               !effective.Any(capability => string.Equals(capability, ComputerUse, StringComparison.OrdinalIgnoreCase));
    }

    public static IReadOnlyList<string> GetEffectiveCapabilities(ProviderModel model, Provider provider)
        => ParseAndInferCapabilities(
            model.CapabilitiesRaw,
            model.ModelName,
            model.ContextWindow,
            provider.CapabilitiesRaw,
            provider.Name,
            provider.ApiBase);

    public static string CreateStableFingerprint(params string?[] parts)
    {
        var payload = string.Join(" | ", parts.Where(part => !string.IsNullOrWhiteSpace(part)).Select(part => part!.Trim()));
        if (string.IsNullOrWhiteSpace(payload))
        {
            return string.Empty;
        }

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(bytes)[..16];
    }

    private static HashSet<string> ParseRawCapabilities(string? raw)
    {
        var caps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AddRawCapabilities(caps, raw);
        return caps;
    }

    private static bool CanInheritProviderCapability(string capability, bool isPureCoder)
        => !isPureCoder || !FrontAgentCapabilities.Contains(capability);

    private static void AddRawCapabilities(HashSet<string> caps, string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        foreach (var token in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var normalized = NormalizeCapability(token);
            if (!string.IsNullOrWhiteSpace(normalized))
            {
                caps.Add(normalized);
            }
        }
    }

    /// <summary>将用户输入或标签字符串规范化为内部能力键（供路由场景匹配、去重）。</summary>
    public static string NormalizeCapabilityKey(string? value)
    {
        var lower = (value ?? string.Empty).Trim().ToLowerInvariant();
        return lower switch
        {
            "" => string.Empty,
            "toolcalls" or "tool-call" or "tool_use" or "tool-use" or "tools" or "functions" or "function-calling" or "function-call" => ToolCalls,
            "computer" or "desktop-agent" or "desktop" or "gui-agent" or "computer_use" => ComputerUse,
            "browser" or "browserloop" or "browser_loop" or "browser-use" or "browser_use" or "web-browser" or "browser-agent" => BrowserLoop,
            "shell" or "shellloop" or "shell_loop" or "terminal" or "terminal-agent" or "exec-loop" or "command-line" => ShellLoop,
            _ => lower
        };
    }

    private static string NormalizeCapability(string? value) => NormalizeCapabilityKey(value);

    private static bool MatchesAny(string input, IEnumerable<string> markers)
        => markers.Any(marker => input.Contains(marker, StringComparison.OrdinalIgnoreCase));

    private static bool MatchesAnyCanonical(string input, IEnumerable<string> markers)
    {
        var normalizedInput = NormalizeMarker(input);
        if (string.IsNullOrEmpty(normalizedInput))
        {
            return false;
        }

        return markers
            .Select(NormalizeMarker)
            .Where(static marker => !string.IsNullOrEmpty(marker))
            .Any(marker => normalizedInput.Contains(marker, StringComparison.Ordinal));
    }

    private static string NormalizeMarker(string value)
        => new(value
            .Where(char.IsLetterOrDigit)
            .Select(char.ToLowerInvariant)
            .ToArray());

    private static bool IsLikelyVisionCapableModel(
        string lowerName,
        string lowerProvider,
        string lowerApiBase,
        bool isPureCoder,
        IReadOnlyCollection<string> existingCapabilities)
    {
        if (existingCapabilities.Contains(Vision, StringComparer.OrdinalIgnoreCase) ||
            existingCapabilities.Contains(BrowserLoop, StringComparer.OrdinalIgnoreCase) ||
            existingCapabilities.Contains(ComputerUse, StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        if (MatchesAny(lowerName, VisionMarkers))
        {
            return true;
        }

        if (isPureCoder ||
            MatchesAny(lowerName, LegacyNonVisionMarkers) ||
            MatchesAnyCanonical(lowerName, LegacyNonVisionMarkers))
        {
            return false;
        }

        if (MatchesAny(lowerName, LegacyVisionFamilyMarkers) ||
            MatchesAnyCanonical(lowerName, LegacyVisionFamilyMarkers))
        {
            return true;
        }

        if ((lowerProvider.Contains("dashscope", StringComparison.Ordinal) ||
             lowerProvider.Contains("bailian", StringComparison.Ordinal) ||
             lowerApiBase.Contains("dashscope", StringComparison.Ordinal) ||
             lowerApiBase.Contains("aliyuncs.com", StringComparison.Ordinal)) &&
            (MatchesAny(lowerName, new[]
            {
                "qwen3.5-plus", "qwen3-max", "qwen-max", "qwen-plus", "glm-5", "glm-4.7", "minimax-m2.5", "kimi-k2.5"
            }) || MatchesAnyCanonical(lowerName, new[]
            {
                "qwen3.5-plus", "qwen3-max", "qwen-max", "qwen-plus", "glm-5", "glm-4.7", "minimax-m2.5", "kimi-k2.5"
            })))
        {
            return true;
        }

        if ((lowerProvider.Contains("zhipu", StringComparison.Ordinal) ||
             lowerApiBase.Contains("bigmodel", StringComparison.Ordinal) ||
             lowerApiBase.Contains("zhipu", StringComparison.Ordinal)) &&
            (MatchesAny(lowerName, new[] { "glm-5", "glm-4.7", "glm-4v" }) ||
             MatchesAnyCanonical(lowerName, new[] { "glm-5", "glm-4.7", "glm-4v" })))
        {
            return true;
        }

        if ((lowerProvider.Contains("moonshot", StringComparison.Ordinal) ||
             lowerProvider.Contains("kimi", StringComparison.Ordinal) ||
             lowerApiBase.Contains("moonshot", StringComparison.Ordinal) ||
             lowerApiBase.Contains("kimi.com", StringComparison.Ordinal)) &&
            (MatchesAny(lowerName, new[] { "kimi-k2.5", "moonshot-v1" }) ||
             MatchesAnyCanonical(lowerName, new[] { "kimi-k2.5", "moonshot-v1" })))
        {
            return true;
        }

        if ((lowerProvider.Contains("minimax", StringComparison.Ordinal) ||
             lowerApiBase.Contains("minimax", StringComparison.Ordinal)) &&
            (MatchesAny(lowerName, new[] { "minimax-m2.5", "minimax-m2" }) ||
             MatchesAnyCanonical(lowerName, new[] { "minimax-m2.5", "minimax-m2" })))
        {
            return true;
        }

        if ((lowerProvider.Contains("doubao", StringComparison.Ordinal) ||
             lowerApiBase.Contains("volces", StringComparison.Ordinal) ||
             lowerApiBase.Contains("doubao", StringComparison.Ordinal)) &&
            (MatchesAny(lowerName, new[] { "doubao-seed-2.0-pro", "doubao-pro", "doubao-seed-1.8" }) ||
             MatchesAnyCanonical(lowerName, new[] { "doubao-seed-2.0-pro", "doubao-pro", "doubao-seed-1.8" })))
        {
            return true;
        }

        return false;
    }
}
