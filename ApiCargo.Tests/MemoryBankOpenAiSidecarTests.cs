using System.Net.Security;
using ApiCargo.Models;
using ApiCargo.Services;

namespace ApiCargo.Tests;

public class MemoryBankOpenAiSidecarTests
{
    [Fact]
    public async Task EmbedAsync_UsesInjectedApiKeyResolver()
    {
        var original = MemoryBankOpenAiSidecar.ApiKeyResolver;
        try
        {
            var calls = 0;
            MemoryBankOpenAiSidecar.ApiKeyResolver = _ =>
            {
                calls++;
                return "";
            };

            var result = await MemoryBankOpenAiSidecar.EmbedAsync(
                new Provider { ApiBase = "https://example.com" },
                "embed-model",
                "hello",
                TimeSpan.FromSeconds(1),
                CancellationToken.None);

            Assert.Equal(1, calls);
            Assert.Null(result.Vector);
            Assert.Equal(0, result.PromptTokens);
        }
        finally
        {
            MemoryBankOpenAiSidecar.ApiKeyResolver = original;
        }
    }

    [Fact]
    public async Task ChatTextAsync_UsesInjectedApiKeyResolver()
    {
        var original = MemoryBankOpenAiSidecar.ApiKeyResolver;
        try
        {
            var calls = 0;
            MemoryBankOpenAiSidecar.ApiKeyResolver = _ =>
            {
                calls++;
                return "";
            };

            var result = await MemoryBankOpenAiSidecar.ChatTextAsync(
                new Provider { ApiBase = "https://example.com" },
                "chat-model",
                [("user", "hello")],
                128,
                TimeSpan.FromSeconds(1),
                CancellationToken.None);

            Assert.Equal(1, calls);
            Assert.Null(result.Text);
            Assert.Equal(0, result.PromptTokens);
            Assert.Equal(0, result.CompletionTokens);
        }
        finally
        {
            MemoryBankOpenAiSidecar.ApiKeyResolver = original;
        }
    }

    [Fact]
    public void CreateHttpClientHandler_UsesInjectedSslSetting()
    {
        var handler = MemoryBankOpenAiSidecar.CreateHttpClientHandler(() => true);

        var callback = handler.ServerCertificateCustomValidationCallback;
        Assert.NotNull(callback);
        var allowed = callback(
            null!,
            null,
            null,
            SslPolicyErrors.RemoteCertificateChainErrors);

        Assert.True(allowed);
    }

    [Fact]
    public void Configure_UpdatesResolvers()
    {
        var originalSettingsLoader = MemoryBankOpenAiSidecar.SettingsLoader;
        var originalApiKeyResolver = MemoryBankOpenAiSidecar.ApiKeyResolver;
        try
        {
            MemoryBankOpenAiSidecar.Configure(
                () => new AppSettings { SkipSslCertificateValidation = true },
                _ => "api-key");

            Assert.True(MemoryBankOpenAiSidecar.SettingsLoader().SkipSslCertificateValidation);
            Assert.Equal("api-key", MemoryBankOpenAiSidecar.ApiKeyResolver(new Provider()));
        }
        finally
        {
            MemoryBankOpenAiSidecar.SettingsLoader = originalSettingsLoader;
            MemoryBankOpenAiSidecar.ApiKeyResolver = originalApiKeyResolver;
        }
    }
}
