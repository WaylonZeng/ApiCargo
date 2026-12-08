using ApiCargo.Models;
using ApiCargo.Views;

namespace ApiCargo.Tests;

public class ProviderEditorLogicTests
{
    [Fact]
    public void BuildTemporaryProvider_UsesProvidedPriorityAndDefaults()
    {
        var provider = ProviderEditWindowLogic.BuildTemporaryProvider(
            name: "Test Provider",
            apiBase: "https://example.com/v1",
            encryptedApiKey: "encrypted",
            priority: 3);

        Assert.Equal("Test Provider", provider.Name);
        Assert.Equal("https://example.com/v1", provider.ApiBase);
        Assert.Equal("encrypted", provider.ApiKeyEncrypted);
        Assert.Equal(3, provider.Priority);
        Assert.Equal(1, provider.Weight);
        Assert.Equal(50, provider.SpeedScore);
    }

    [Fact]
    public void GetRemovedModelIds_ReturnsIdsMissingFromCurrentCollection()
    {
        var original = new List<ProviderModel>
        {
            new() { Id = "a", ModelName = "one" },
            new() { Id = "b", ModelName = "two" }
        };
        var current = new List<ProviderModel>
        {
            new() { Id = "b", ModelName = "two" }
        };

        var removedIds = ProviderModelsEditWindowLogic.GetRemovedModelIds(original, current);

        Assert.Equal(["a"], removedIds);
    }
}
