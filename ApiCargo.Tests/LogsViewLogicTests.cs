using ApiCargo.Models;
using ApiCargo.ViewModels;
using ApiCargo.Views;

namespace ApiCargo.Tests;

public class LogsViewLogicTests
{
    [Fact]
    public void FilterUsageRows_AppliesProviderSubKeyAndKeywordFilters()
    {
        var rows = new List<UsageLogRow>
        {
            new(new RequestLog
            {
                ProviderId = "provider-1",
                SubKeyId = "sub-1",
                Model = "gpt-4.1",
                Status = "cache-hit",
                CacheScope = "tenant-a"
            }, _ => "SubKey One", _ => "Provider One"),
            new(new RequestLog
            {
                ProviderId = "provider-2",
                SubKeyId = "sub-2",
                Model = "claude",
                Status = "timeout",
                CacheScope = "tenant-b"
            }, _ => "SubKey Two", _ => "Provider Two")
        };

        var filtered = LogsViewLogic.FilterUsageRows(rows, "provider-1", "sub-1", "tenant-a");

        var row = Assert.Single(filtered);
        Assert.Equal("provider-1", row.ProviderId);
        Assert.Equal("sub-1", row.SubKeyId);
    }

    [Fact]
    public void SortCandidates_OrdersByRequestedMetric()
    {
        var candidates = new List<RoutingCandidateScoreRow>
        {
            new() { Rank = 2, ProviderName = "B", Score = 0.80, Quality = 0.90 },
            new() { Rank = 1, ProviderName = "A", Score = 0.95, Quality = 0.70 }
        };

        var sorted = LogsViewLogic.SortCandidates(candidates, "quality").ToList();

        Assert.Equal(["B", "A"], sorted.Select(candidate => candidate.ProviderName).ToArray());
    }
}
