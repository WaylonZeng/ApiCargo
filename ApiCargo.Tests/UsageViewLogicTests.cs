using ApiCargo.Models;
using ApiCargo.Views;

namespace ApiCargo.Tests;

public class UsageViewLogicTests
{
    [Fact]
    public void BuildProviderRows_UsesProviderCatalogAndFormatsShare()
    {
        var logs = new List<UsageLog>
        {
            new() { ProviderId = "provider-1", Model = "gpt-4.1", InputTokens = 10, OutputTokens = 20, Cost = 6m },
            new() { ProviderId = "provider-1", Model = "gpt-4.1-mini", InputTokens = 15, OutputTokens = 25, Cost = 4m }
        };
        var providers = new Dictionary<string, Provider>(StringComparer.OrdinalIgnoreCase)
        {
            ["provider-1"] = new() { Id = "provider-1", Name = "Provider One" }
        };

        var rows = UsageViewLogic.BuildProviderRows(logs, providers);

        var row = Assert.Single(rows);
        Assert.Equal("provider-1", row.TargetId);
        Assert.Equal("Provider One", row.Name);
        Assert.Equal(2, row.RequestCountValue);
        Assert.Equal(70, row.TokenValue);
        Assert.Equal(6m + 4m, row.CostValue);
        Assert.Equal("100.0%", row.ShareDisplay);
    }

    [Fact]
    public void BuildSubKeyRows_UsesFallbackWhenCatalogMissing()
    {
        var logs = new List<UsageLog>
        {
            new() { SubKeyId = "sub-1", InputTokens = 100, OutputTokens = 50, Cost = 3.5m }
        };

        var rows = UsageViewLogic.BuildSubKeyRows(logs, new Dictionary<string, SubKey>(StringComparer.OrdinalIgnoreCase));

        var row = Assert.Single(rows);
        Assert.Equal("sub-1", row.TargetId);
        Assert.Equal("Unknown SubKey", row.Name);
        Assert.Equal("sub-1", row.Subtitle);
        Assert.Equal(150, row.TokenValue);
    }
}
