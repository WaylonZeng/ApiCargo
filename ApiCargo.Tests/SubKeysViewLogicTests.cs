using ApiCargo.Models;
using ApiCargo.Views;

namespace ApiCargo.Tests;

public class SubKeysViewLogicTests
{
    [Fact]
    public void BuildSnapshot_UsesProvidedDataAndClearsResetMonthUsage()
    {
        var currentMonth = "2026-03";
        var provider = new Provider { Id = "provider-1", Name = "Provider One", IsEnabled = true };
        var activeHealthy = new SubKey
        {
            Id = "sub-healthy",
            Name = "Healthy",
            KeyPrefix = "sk-1",
            AllowedProvidersRaw = "provider-1",
            IsActive = true,
            MonthlyQuota = 100,
            MonthlyUsage = 10,
            UsageMonth = currentMonth,
            CreatedAt = new DateTime(2026, 3, 2, 0, 0, 0, DateTimeKind.Utc)
        };
        var resetSubKey = new SubKey
        {
            Id = "sub-reset",
            Name = "Reset",
            KeyPrefix = "sk-2",
            AllowedProvidersRaw = "provider-1",
            IsActive = true,
            MonthlyQuota = 50,
            MonthlyUsage = 0,
            MonthlyTokenUsage = 0,
            DailyTokenUsage = 0,
            UsageMonth = currentMonth,
            CreatedAt = new DateTime(2026, 3, 3, 0, 0, 0, DateTimeKind.Utc)
        };
        var disabled = new SubKey
        {
            Id = "sub-disabled",
            Name = "Disabled",
            KeyPrefix = "sk-3",
            AllowedProvidersRaw = "provider-1",
            IsActive = false,
            CreatedAt = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc)
        };

        var snapshot = SubKeysViewLogic.BuildSnapshot(
            [activeHealthy, resetSubKey, disabled],
            new Dictionary<string, (long InputTokens, long OutputTokens, decimal Cost)>
            {
                ["sub-healthy"] = (11, 22, 10m),
                ["sub-reset"] = (33, 44, 9m)
            },
            new Dictionary<string, IReadOnlyList<(string ProviderId, long InputTokens, long OutputTokens, decimal Cost)>>
            {
                ["sub-healthy"] = [("provider-1", 11, 22, 10m)],
                ["sub-reset"] = [("provider-1", 33, 44, 9m)]
            },
            [provider],
            providerId => providerId == "provider-1" ? "Provider One" : providerId,
            currentMonth);

        Assert.Equal(3, snapshot.Total);
        Assert.Equal(2, snapshot.Active);
        Assert.Equal(10m, snapshot.MonthUsage);
        Assert.Equal(0, snapshot.OverQuota);
        Assert.Single(snapshot.Providers);
        Assert.Equal("sub-disabled", snapshot.Rows[0].Id);
        Assert.Equal("sub-reset", snapshot.Rows[1].Id);
        Assert.Equal("--", snapshot.Rows[1].TokenUsageDisplay);
        Assert.Equal("Provider One", snapshot.Rows[1].AllowedProvidersInlineDisplay);
        Assert.Equal("sub-healthy", snapshot.Rows[2].Id);
        Assert.Equal("11 / 22", snapshot.Rows[2].TokenUsageDisplay);
    }
}
