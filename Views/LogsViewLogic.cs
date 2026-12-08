using ApiCargo.ViewModels;

namespace ApiCargo.Views;

internal static class LogsViewLogic
{
    internal static IEnumerable<UsageLogRow> FilterUsageRows(
        IEnumerable<UsageLogRow> rows,
        string? providerFilterId,
        string? subKeyFilterId,
        string? keyword)
    {
        var filtered = rows;

        if (!string.IsNullOrWhiteSpace(providerFilterId))
            filtered = filtered.Where(row => string.Equals(row.ProviderId, providerFilterId, StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrWhiteSpace(subKeyFilterId))
            filtered = filtered.Where(row => string.Equals(row.SubKeyId, subKeyFilterId, StringComparison.OrdinalIgnoreCase));

        var trimmedKeyword = (keyword ?? string.Empty).Trim();
        if (!string.IsNullOrWhiteSpace(trimmedKeyword))
        {
            filtered = filtered.Where(row =>
                row.ProviderName.Contains(trimmedKeyword, StringComparison.OrdinalIgnoreCase)
                || row.SubKeyName.Contains(trimmedKeyword, StringComparison.OrdinalIgnoreCase)
                || row.Model.Contains(trimmedKeyword, StringComparison.OrdinalIgnoreCase)
                || row.Status.Contains(trimmedKeyword, StringComparison.OrdinalIgnoreCase)
                || row.CacheScopeDisplay.Contains(trimmedKeyword, StringComparison.OrdinalIgnoreCase)
                || row.CacheSourceDisplay.Contains(trimmedKeyword, StringComparison.OrdinalIgnoreCase));
        }

        return filtered;
    }

    internal static IEnumerable<RoutingCandidateScoreRow> SortCandidates(
        IEnumerable<RoutingCandidateScoreRow> candidates,
        string sortKey)
    {
        return sortKey switch
        {
            "score" => candidates.OrderByDescending(c => c.Score).ThenBy(c => c.Rank),
            "task_fit" => candidates.OrderByDescending(c => c.TaskFit).ThenByDescending(c => c.Score).ThenBy(c => c.Rank),
            "quality" => candidates.OrderByDescending(c => c.Quality).ThenByDescending(c => c.Score).ThenBy(c => c.Rank),
            "reliability" => candidates.OrderByDescending(c => c.Reliability).ThenByDescending(c => c.Score).ThenBy(c => c.Rank),
            "delivery" => candidates.OrderByDescending(c => c.Delivery).ThenByDescending(c => c.Score).ThenBy(c => c.Rank),
            "cost" => candidates.OrderByDescending(c => c.CostEfficiency).ThenByDescending(c => c.Score).ThenBy(c => c.Rank),
            "context" => candidates.OrderByDescending(c => c.ContextFit).ThenByDescending(c => c.Score).ThenBy(c => c.Rank),
            "load" => candidates.OrderByDescending(c => c.LoadScore).ThenByDescending(c => c.Score).ThenBy(c => c.Rank),
            "rpm" => candidates.OrderByDescending(c => c.RpmScore).ThenByDescending(c => c.Score).ThenBy(c => c.Rank),
            "success_rate" => candidates.OrderByDescending(c => c.SuccessRate).ThenByDescending(c => c.Score).ThenBy(c => c.Rank),
            "latency" => candidates.OrderBy(c => c.EwmaLatencyMs).ThenByDescending(c => c.Score).ThenBy(c => c.Rank),
            _ => candidates.OrderBy(c => c.Rank)
        };
    }
}
