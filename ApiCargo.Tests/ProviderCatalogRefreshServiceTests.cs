using ApiCargo.Models;
using ApiCargo.Services;

namespace ApiCargo.Tests;

public class ProviderCatalogRefreshServiceTests
{
    [Fact]
    public async Task RefreshOnceAsync_DoesNothingWhenAutoRefreshDisabled()
    {
        var fetchCalls = 0;
        var savedProviders = new List<Provider>();
        var ensuredProviders = new List<Provider>();

        var service = new ProviderCatalogRefreshService(
            getProviders: () =>
            [
                new Provider
                {
                    Id = "p1",
                    Name = "OpenAI",
                    ApiBase = "https://api.openai.com/v1",
                    ApiKeyEncrypted = "enc",
                    IsEnabled = true
                }
            ],
            saveProvider: savedProviders.Add,
            ensureCatalog: (provider, _, _) => ensuredProviders.Add(provider),
            decryptApiKey: _ => "sk-test",
            loadSettings: () => new AppSettings { AutoRefreshProviderModels = false },
            fetchModelsAsync: (_, _, _) =>
            {
                fetchCalls++;
                return Task.FromResult<IReadOnlyList<string>>(["gpt-5"]);
            });

        await service.RefreshOnceAsync();

        Assert.Equal(0, fetchCalls);
        Assert.Empty(savedProviders);
        Assert.Empty(ensuredProviders);
    }

    [Fact]
    public async Task RefreshOnceAsync_UpdatesProviderAndCatalogWhenModelsFetched()
    {
        var sourceProvider = new Provider
        {
            Id = "p1",
            Name = "OpenAI",
            ApiBase = "https://api.openai.com/v1",
            ApiKeyEncrypted = "enc",
            ModelsRaw = "gpt-4o",
            IsEnabled = true
        };
        Provider? savedProvider = null;
        Provider? ensuredProvider = null;
        bool? pruneMissing = null;

        var service = new ProviderCatalogRefreshService(
            getProviders: () => [sourceProvider],
            saveProvider: provider => savedProvider = provider,
            ensureCatalog: (provider, prune, _) =>
            {
                ensuredProvider = provider;
                pruneMissing = prune;
            },
            decryptApiKey: _ => "sk-test",
            loadSettings: () => new AppSettings { AutoRefreshProviderModels = true },
            fetchModelsAsync: (_, _, _) => Task.FromResult<IReadOnlyList<string>>(["gpt-5", "gpt-5-mini"]));

        await service.RefreshOnceAsync();

        Assert.NotNull(savedProvider);
        Assert.Equal("gpt-5, gpt-5-mini", savedProvider!.ModelsRaw);
        Assert.NotNull(ensuredProvider);
        Assert.Equal(sourceProvider.Id, ensuredProvider!.Id);
        Assert.True(pruneMissing);
    }

    [Fact]
    public async Task RefreshOnceAsync_SkipsProviderWithoutDecryptedKey()
    {
        var fetchCalls = 0;
        var service = new ProviderCatalogRefreshService(
            getProviders: () =>
            [
                new Provider
                {
                    Id = "p1",
                    Name = "NoKey",
                    ApiBase = "https://example.com/v1",
                    ApiKeyEncrypted = "",
                    IsEnabled = true
                }
            ],
            saveProvider: _ => throw new InvalidOperationException("should not save"),
            ensureCatalog: (_, _, _) => throw new InvalidOperationException("should not ensure"),
            decryptApiKey: _ => "",
            loadSettings: () => new AppSettings { AutoRefreshProviderModels = true },
            fetchModelsAsync: (_, _, _) =>
            {
                fetchCalls++;
                return Task.FromResult<IReadOnlyList<string>>(["model-a"]);
            });

        await service.RefreshOnceAsync();

        Assert.Equal(0, fetchCalls);
    }

    [Fact]
    public async Task RefreshNowAsync_IgnoresAutoRefreshSwitch()
    {
        var fetchCalls = 0;
        var service = new ProviderCatalogRefreshService(
            getProviders: () =>
            [
                new Provider
                {
                    Id = "p1",
                    Name = "OpenAI",
                    ApiBase = "https://api.openai.com/v1",
                    ApiKeyEncrypted = "enc",
                    IsEnabled = true
                }
            ],
            saveProvider: _ => { },
            ensureCatalog: (_, _, _) => { },
            decryptApiKey: _ => "sk-test",
            loadSettings: () => new AppSettings { AutoRefreshProviderModels = false },
            fetchModelsAsync: (_, _, _) =>
            {
                fetchCalls++;
                return Task.FromResult<IReadOnlyList<string>>(["gpt-5"]);
            });

        await service.RefreshNowAsync();

        Assert.Equal(1, fetchCalls);
    }
}
