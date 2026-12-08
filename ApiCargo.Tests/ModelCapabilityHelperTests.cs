using ApiCargo.Helpers;
using ApiCargo.Models;

namespace ApiCargo.Tests;

public class ModelCapabilityHelperTests
{
    [Theory]
    [InlineData("tool-use", ModelCapabilityHelper.ToolCalls)]
    [InlineData("browser_use", ModelCapabilityHelper.BrowserLoop)]
    [InlineData("terminal", ModelCapabilityHelper.ShellLoop)]
    [InlineData("computer_use", ModelCapabilityHelper.ComputerUse)]
    [InlineData("  Reasoning  ", "reasoning")]
    public void NormalizeCapabilityKey_NormalizesKnownAliases(string input, string expected)
    {
        var result = ModelCapabilityHelper.NormalizeCapabilityKey(input);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void ParseAndInferCapabilities_PureCoderDoesNotInheritFrontAgentCapabilities()
    {
        var result = ModelCapabilityHelper.ParseAndInferCapabilities(
            raw: "",
            modelName: "qwen3-coder-plus",
            providerCapabilitiesRaw: "tool-calls,vision,chat");

        Assert.Contains(ModelCapabilityHelper.Coding, result);
        Assert.Contains(ModelCapabilityHelper.Reasoning, result);
        Assert.Contains(ModelCapabilityHelper.Analysis, result);
        Assert.Contains(ModelCapabilityHelper.Chat, result);
        Assert.DoesNotContain(ModelCapabilityHelper.ToolCalls, result);
        Assert.DoesNotContain(ModelCapabilityHelper.Vision, result);
    }

    [Fact]
    public void ParseAndInferCapabilities_AddsToolCallsAndShellLoop_ForAnthropicChatModel()
    {
        var result = ModelCapabilityHelper.ParseAndInferCapabilities(
            raw: "chat",
            modelName: "claude-3-7-sonnet",
            providerName: "Anthropic",
            apiBase: "https://api.anthropic.com");

        Assert.Contains(ModelCapabilityHelper.Chat, result);
        Assert.Contains(ModelCapabilityHelper.ToolCalls, result);
        Assert.Contains(ModelCapabilityHelper.ShellLoop, result);
        Assert.Contains(ModelCapabilityHelper.Vision, result);
        Assert.Contains(ModelCapabilityHelper.BrowserLoop, result);
    }

    [Fact]
    public void ParseAndInferCapabilities_AddsLongContext_WhenContextWindowLargeEnough()
    {
        var result = ModelCapabilityHelper.ParseAndInferCapabilities(
            raw: "",
            modelName: "generic-model",
            contextWindow: 128000);

        Assert.Contains(ModelCapabilityHelper.LongContext, result);
    }

    [Fact]
    public void CountMatchingCapabilities_UsesEffectiveCapabilitiesAndDeduplicatesRequestedValues()
    {
        var model = new ProviderModel
        {
            ModelName = "qwen3-coder-plus",
            CapabilitiesRaw = ""
        };
        var provider = new Provider
        {
            CapabilitiesRaw = "chat,tool-calls,vision"
        };

        var result = ModelCapabilityHelper.CountMatchingCapabilities(
            model,
            provider,
            ["coding", "Coding", "vision", "tool-use"]);

        Assert.Equal(1, result);
    }

    [Fact]
    public void IsStickyMatch_ReturnsTrue_OnlyForMatchingProviderAndModel()
    {
        var model = new ProviderModel { ModelName = "gpt-4o-mini" };
        var provider = new Provider { Id = "openai-main" };

        Assert.True(ModelCapabilityHelper.IsStickyMatch(model, provider, "OpenAI-Main", "GPT-4O-MINI"));
        Assert.False(ModelCapabilityHelper.IsStickyMatch(model, provider, "other", "GPT-4O-MINI"));
    }

    [Fact]
    public void CreateStableFingerprint_ReturnsStableUpperHexDigestPrefix()
    {
        var first = ModelCapabilityHelper.CreateStableFingerprint(" provider ", "model", null, " task ");
        var second = ModelCapabilityHelper.CreateStableFingerprint("provider", "model", "task");

        Assert.Equal(first, second);
        Assert.Equal(16, first.Length);
        Assert.Matches("^[0-9A-F]{16}$", first);
        Assert.Equal(string.Empty, ModelCapabilityHelper.CreateStableFingerprint(" ", null));
    }
}
