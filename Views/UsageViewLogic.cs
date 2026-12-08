using System.Globalization;
using ApiCargo.Models;
using ApiCargo.Resources;
using ApiCargo.ViewModels;

namespace ApiCargo.Views;

internal static class UsageViewLogic
{
    internal static List<UsageBreakdownRow> BuildProviderRows(
        IReadOnlyList<UsageLog> logs,
        IReadOnlyDictionary<string, Provider> providers)
    {
        var totalCost = logs.Sum(log => log.Cost);
        var totalRequests = logs.Count;

        return logs
            .GroupBy(log => log.ProviderId)
            .Select(group =>
            {
                providers.TryGetValue(group.Key, out var provider);
                var models = group.Select(item => item.Model).Where(model => !string.IsNullOrWhiteSpace(model)).Distinct().Take(2).ToList();
                var subtitle = models.Count > 0 ? string.Join(", ", models) : group.Key;
                var requestCount = group.Count();
                var tokenTotal = group.Sum(item => item.InputTokens + item.OutputTokens);
                var groupCost = group.Sum(item => item.Cost);
                return new
                {
                    Id = group.Key,
                    Name = provider?.Name ?? LocalizedStrings.Instance.UnknownProvider,
                    Subtitle = subtitle,
                    RequestCount = requestCount,
                    TokenTotal = tokenTotal,
                    Cost = groupCost,
                    Share = totalCost > 0 ? (double)(groupCost / totalCost) : (totalRequests > 0 ? requestCount / (double)totalRequests : 0d)
                };
            })
            .Select(item => new UsageBreakdownRow
            {
                TargetId = item.Id,
                Name = item.Name,
                Subtitle = item.Subtitle,
                RequestCountValue = item.RequestCount,
                TokenValue = item.TokenTotal,
                CostValue = item.Cost,
                ShareValue = item.Share,
                ShareDisplay = FormatPercent(item.Share),
                RequestCountDisplay = item.RequestCount.ToString("N0", CultureInfo.InvariantCulture),
                TokenDisplay = FormatTokenCount(item.TokenTotal),
                CostDisplay = FormatCurrency(item.Cost)
            })
            .ToList();
    }

    internal static List<UsageBreakdownRow> BuildSubKeyRows(
        IReadOnlyList<UsageLog> logs,
        IReadOnlyDictionary<string, SubKey> subKeys)
    {
        var totalCost = logs.Sum(log => log.Cost);
        var totalRequests = logs.Count;

        return logs
            .GroupBy(log => log.SubKeyId)
            .Select(group =>
            {
                subKeys.TryGetValue(group.Key, out var subKey);
                var requestCount = group.Count();
                var tokenTotal = group.Sum(item => item.InputTokens + item.OutputTokens);
                var groupCost = group.Sum(item => item.Cost);
                return new
                {
                    Id = group.Key,
                    Name = subKey?.Name ?? "Unknown SubKey",
                    Subtitle = subKey?.KeyPrefix ?? group.Key,
                    RequestCount = requestCount,
                    TokenTotal = tokenTotal,
                    Cost = groupCost,
                    Share = totalCost > 0 ? (double)(groupCost / totalCost) : (totalRequests > 0 ? requestCount / (double)totalRequests : 0d)
                };
            })
            .Select(item => new UsageBreakdownRow
            {
                TargetId = item.Id,
                Name = item.Name,
                Subtitle = item.Subtitle,
                RequestCountValue = item.RequestCount,
                TokenValue = item.TokenTotal,
                CostValue = item.Cost,
                ShareValue = item.Share,
                ShareDisplay = FormatPercent(item.Share),
                RequestCountDisplay = item.RequestCount.ToString("N0", CultureInfo.InvariantCulture),
                TokenDisplay = FormatTokenCount(item.TokenTotal),
                CostDisplay = FormatCurrency(item.Cost)
            })
            .ToList();
    }

    private static string FormatTokenCount(long tokens)
    {
        if (tokens >= 1_000_000) return (tokens / 1_000_000.0).ToString("F2", CultureInfo.InvariantCulture) + "M";
        if (tokens >= 1_000) return (tokens / 1_000.0).ToString("F1", CultureInfo.InvariantCulture) + "K";
        return tokens.ToString("N0", CultureInfo.InvariantCulture);
    }

    private static string FormatPercent(double value) => (value * 100).ToString("F1", CultureInfo.InvariantCulture) + "%";

    private static string FormatCurrency(decimal value) => "$" + value.ToString("F4", CultureInfo.InvariantCulture);
}
