using ApiCargo.Models;
using ApiCargo.ViewModels;

namespace ApiCargo.Tests;

public class SubKeyRowTests
{
    [Fact]
    public void AllowedProvidersInlineDisplay_UsesInjectedProviderNameResolver()
    {
        var row = new SubKeyRow(
            new SubKey
            {
                Id = "sub-1",
                Name = "Sub Key",
                KeyPrefix = "sk-test",
                AllowedProvidersRaw = "provider-a, provider-b"
            },
            resolveProviderName: providerId => $"name:{providerId}");

        Assert.Equal("name:provider-a, name:provider-b", row.AllowedProvidersInlineDisplay);
        Assert.Equal("name:provider-a\nname:provider-b", row.AllowedProvidersDisplay);
    }
}
