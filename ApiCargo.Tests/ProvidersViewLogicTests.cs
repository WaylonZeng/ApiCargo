using ApiCargo.Models;
using ApiCargo.Resources;
using ApiCargo.Views;

namespace ApiCargo.Tests;

public class ProvidersViewLogicTests
{
    [Fact]
    public void BuildProviderHealth_ReturnsErrorForUnstableFailureTrend()
    {
        var provider = new Provider { Id = "provider-1", Name = "Provider One", IsEnabled = true };
        var logs = new List<UsageLog>
        {
            new() { ProviderId = provider.Id, Status = "error", DurationMs = 1000 },
            new() { ProviderId = provider.Id, Status = "timeout", DurationMs = 2000 },
            new() { ProviderId = provider.Id, Status = "error", DurationMs = 3000 },
            new() { ProviderId = provider.Id, Status = "success", DurationMs = 4000 }
        };

        var snapshot = ProvidersViewLogic.BuildProviderHealth(
            provider,
            modelCount: 4,
            logs,
            isInCooldown: false,
            remainingCooldownSeconds: 0);

        Assert.Equal(LocalizedStrings.Instance.ProviderHealthUnstable, snapshot.Label);
        Assert.Equal("ErrorBrush", snapshot.BrushKey);
        Assert.True(snapshot.Error);
        Assert.False(snapshot.Warning);
        Assert.False(snapshot.Healthy);
    }

    [Fact]
    public void BuildProviderHealth_ReturnsCooldownWarningWhenCoolingDown()
    {
        var provider = new Provider { Id = "provider-2", Name = "Provider Two", IsEnabled = true };

        var snapshot = ProvidersViewLogic.BuildProviderHealth(
            provider,
            modelCount: 2,
            [],
            isInCooldown: true,
            remainingCooldownSeconds: 2.2);

        Assert.Equal(LocalizedStrings.Instance.ProviderHealthCoolingDown, snapshot.Label);
        Assert.Equal("WarningBrush", snapshot.BrushKey);
        Assert.True(snapshot.Warning);
        Assert.False(snapshot.Error);
        Assert.False(snapshot.Healthy);
        Assert.Contains("3", snapshot.Summary);
    }

    [Fact]
    public void ReorderProviders_MovesSelectedProviderUpAndReassignsPriority()
    {
        var providers = new List<Provider>
        {
            new() { Id = "a", Name = "A", Priority = 0 },
            new() { Id = "b", Name = "B", Priority = 1 },
            new() { Id = "c", Name = "C", Priority = 2 }
        };

        var reordered = ProvidersViewLogic.ReorderProviders(providers, "c", moveDown: false);

        Assert.Equal(["a", "c", "b"], reordered.Select(provider => provider.Id).ToArray());
        Assert.Equal([0, 1, 2], reordered.Select(provider => provider.Priority).ToArray());
    }
}
