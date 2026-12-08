using ApiCargo.Models;
using ApiCargo.ViewModels;

namespace ApiCargo.Tests;

public class LogRowViewModelTests
{
    [Fact]
    public void UsageLogRow_UsesInjectedNameResolvers()
    {
        var row = new UsageLogRow(
            new RequestLog
            {
                SubKeyId = "sub-1",
                ProviderId = "provider-1",
                Model = "model-a",
                Status = "success"
            },
            subKeyId => $"sub:{subKeyId}",
            providerId => $"provider:{providerId}");

        Assert.Equal("sub:sub-1", row.SubKeyName);
        Assert.Equal("provider:provider-1", row.ProviderName);
    }

    [Fact]
    public void RoutingLogRow_UsesInjectedNameResolvers()
    {
        var row = new RoutingLogRow(
            new RoutingLog
            {
                SubKeyId = "sub-2",
                SelectedProviderId = "provider-2",
                Success = true
            },
            subKeyId => $"sub:{subKeyId}",
            providerId => $"provider:{providerId}");

        Assert.Equal("sub:sub-2", row.SubKeyName);
        Assert.Equal("provider:provider-2", row.SelectedProviderName);
    }

    [Fact]
    public void CompressionLogRow_UsesInjectedNameResolvers()
    {
        var row = new CompressionLogRow(
            new CompressionLog
            {
                SubKeyId = "sub-3",
                ProviderId = "provider-3",
                Decision = "Applied"
            },
            subKeyId => $"sub:{subKeyId}",
            providerId => $"provider:{providerId}");

        Assert.Equal("sub:sub-3", row.SubKeyName);
        Assert.Equal("provider:provider-3", row.ProviderName);
    }
}
