using System.Text.Json;
using ApiCargo.Models;
using ApiCargo.Resources;

namespace ApiCargo.ViewModels;

public class RoutingLogRow
{
    private readonly Func<string, string> _resolveSubKeyName;
    private readonly Func<string, string> _resolveProviderName;

    public RoutingLog Log { get; }
    public string CreatedAtDisplay => Log.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
    public string SubKeyName => _resolveSubKeyName(Log.SubKeyId);
    public string ClassifiedType => string.IsNullOrWhiteSpace(Log.ClassifiedType) ? "-" : Log.ClassifiedType;
    public string SelectedProviderName => _resolveProviderName(Log.SelectedProviderId);
    public string ResultDisplay => Log.Success ? LocalizedStrings.Instance.ResultSuccess : LocalizedStrings.Instance.ResultFailure;
    public int LatencyMs => Log.LatencyMs ?? 0;
    public string Strategy { get; private set; } = "-";
    public string RequestedModel { get; private set; } = "-";
    public string RequestedModelMode { get; private set; } = "-";
    public string TaskType { get; private set; } = "-";
    public string Complexity { get; private set; } = "-";
    public string EstimatedTokens { get; private set; } = "-";
    public string PromptCompressed { get; private set; } = "-";
    public string IsStreaming { get; private set; } = "-";
    public string SessionMode { get; private set; } = "-";
    public string StickyPolicy { get; private set; } = "none";
    public bool CapabilityLockActive { get; private set; }
    public string RequiredCapabilities { get; private set; } = "-";
    public string SelectedModel { get; private set; } = "-";
    public string ActualModel { get; private set; } = "-";
    public IReadOnlyList<RoutingCandidateScoreRow> Candidates { get; private set; } = Array.Empty<RoutingCandidateScoreRow>();
    public int CandidateCount => Candidates.Count;
    public string SelectedScore => GetSelectedCandidate() is { } candidate ? candidate.Score.ToString("F3") : "-";

    public string? CandidateScopeNote
    {
        get
        {
            if (Candidates.Count == 0)
                return null;

            var notes = new List<string>();

            if (Candidates.All(c => c.LegacyDerived))
            {
                notes.Add(LocalizedStrings.Instance.IsEnglish
                    ? "These candidates are legacy fallback models generated from provider defaults and model names."
                    : "这些候选来自 Provider 默认配置和模型名推断生成的兼容回退模型。");
            }

            if (Candidates.Any(c => string.Equals(c.PerformanceScope, "provider", StringComparison.OrdinalIgnoreCase)))
            {
                notes.Add(LocalizedStrings.Instance.IsEnglish
                    ? "* success rate uses provider-level rollups, not model-specific stats yet."
                    : "* 成功率目前使用 Provider 级汇总，还不是单模型独立统计。");
            }

            if (Candidates.Any(c => string.Equals(c.PerformanceScope, "default", StringComparison.OrdinalIgnoreCase)))
            {
                notes.Add(LocalizedStrings.Instance.IsEnglish
                    ? "~ success rate uses the default baseline because no runtime sample exists yet."
                    : "~ 成功率目前使用默认基线，因为还没有足够的运行样本。");
            }

            if (!string.IsNullOrWhiteSpace(RequestedModel) &&
                RequestedModel != "-" &&
                Candidates.Any(c => c.RequestedModelBonus > 0))
            {
                notes.Add(LocalizedStrings.Instance.IsEnglish
                    ? $"Client-requested model '{RequestedModel}' is influencing candidate ordering ({RequestedModelMode})."
                    : $"客户端指定模型“{RequestedModel}”正在影响候选排序，当前模式为 {RequestedModelMode}。");
            }

            if (CapabilityLockActive && !string.IsNullOrWhiteSpace(RequiredCapabilities) && RequiredCapabilities != "-")
            {
                notes.Add(LocalizedStrings.Instance.IsEnglish
                    ? $"This request is capability-locked to: {RequiredCapabilities}."
                    : $"这次请求触发了能力锁，当前要求能力为：{RequiredCapabilities}。");
            }

            if (!string.IsNullOrWhiteSpace(StickyPolicy) &&
                !string.Equals(StickyPolicy, "none", StringComparison.OrdinalIgnoreCase))
            {
                notes.Add(LocalizedStrings.Instance.IsEnglish
                    ? $"Session stickiness is active: {StickyPolicy}."
                    : $"当前会话粘性规则已生效：{StickyPolicy}。");
            }

            return notes.Count == 0 ? null : string.Join(" ", notes);
        }
    }

    public RoutingLogRow(
        RoutingLog log,
        Func<string, string> resolveSubKeyName,
        Func<string, string> resolveProviderName)
    {
        Log = log;
        _resolveSubKeyName = resolveSubKeyName;
        _resolveProviderName = resolveProviderName;
        ParseRequestSummary(log.RequestSummary);
        ParseCandidates(log.CandidatesJson);
    }

    private void ParseRequestSummary(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return;

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            TaskType = ReadString(root, "type", "-");
            Complexity = ReadString(root, "complexity", "-");
            RequestedModel = ReadString(root, "requestedModel", "-");
            RequestedModelMode = ReadString(root, "requestedModelMode", "-");
            Strategy = ReadString(root, "strategy", "-");
            EstimatedTokens = ReadInt(root, "estimatedTokens")?.ToString("N0") ?? "-";
            PromptCompressed = ReadBool(root, "compressed") is { } compressed ? ToOnOffText(compressed) : "-";
            IsStreaming = ReadBool(root, "isStreaming") is { } streaming ? ToOnOffText(streaming) : "-";
            SessionMode = ReadString(root, "sessionMode", "-");
            StickyPolicy = ReadString(root, "stickyPolicy", "none");
            CapabilityLockActive = ReadBool(root, "capabilityLock") == true;
            RequiredCapabilities = ReadStringArray(root, "requiredCapabilities");
        }
        catch
        {
            // Ignore malformed diagnostic payloads; the list should still remain usable.
        }
    }

    private void ParseCandidates(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return;

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            SelectedModel = ReadString(root, "selectedModel", "-");
            ActualModel = ReadString(root, "actualModel", "-");
            if (!root.TryGetProperty("candidates", out var candidatesElement) || candidatesElement.ValueKind != JsonValueKind.Array)
                return;

            Candidates = candidatesElement.EnumerateArray()
                .Select(candidate => new RoutingCandidateScoreRow
                {
                    Rank = ReadInt(candidate, "Rank") ?? 0,
                    ProviderId = ReadString(candidate, "ProviderId", ""),
                    ProviderName = ReadString(candidate, "ProviderName", ""),
                    ModelId = ReadString(candidate, "ModelId", ""),
                    ModelName = ReadString(candidate, "ModelName", ""),
                    LegacyDerived = ReadBool(candidate, "LegacyDerived") == true,
                    Score = ReadDouble(candidate, "Score") ?? 0,
                    TaskFit = ReadDouble(candidate, "TaskFit") ?? 0,
                    Quality = ReadDouble(candidate, "Quality") ?? 0,
                    Reliability = ReadDouble(candidate, "Reliability") ?? 0,
                    Delivery = ReadDouble(candidate, "Delivery") ?? 0,
                    CostEfficiency = ReadDouble(candidate, "CostEfficiency") ?? 0,
                    ContextFit = ReadDouble(candidate, "ContextFit") ?? 0,
                    LoadScore = ReadDouble(candidate, "LoadScore") ?? 0,
                    RpmScore = ReadDouble(candidate, "RpmScore") ?? 0,
                    RequestedModelBonus = ReadDouble(candidate, "RequestedModelBonus") ?? 0,
                    PerformanceScope = ReadString(candidate, "PerformanceScope", "default"),
                    EwmaLatencyMs = ReadDouble(candidate, "EwmaLatencyMs") ?? 0,
                    SuccessRate = ReadDouble(candidate, "SuccessRate") ?? 0,
                    MatchCount = ReadInt(candidate, "MatchCount") ?? 0,
                    ModelMatch = ReadInt(candidate, "ModelMatch") ?? 0,
                    RpmHeadroom = ReadInt(candidate, "RpmHeadroom") ?? 0,
                    RequestCount = ReadLong(candidate, "RequestCount") ?? 0,
                    Selected = ReadBool(candidate, "selected") == true
                })
                .OrderBy(c => c.Rank)
                .ToList();
        }
        catch
        {
            Candidates = Array.Empty<RoutingCandidateScoreRow>();
        }
    }

    private RoutingCandidateScoreRow? GetSelectedCandidate()
        => Candidates.FirstOrDefault(c => c.Selected) ?? Candidates.FirstOrDefault();

    private static string ReadString(JsonElement element, string propertyName, string fallback)
    {
        if (!TryGetPropertyCaseInsensitive(element, propertyName, out var value))
            return fallback;

        var text = value.GetString();
        return string.IsNullOrWhiteSpace(text) ? fallback : text;
    }

    private static string ReadStringArray(JsonElement element, string propertyName)
    {
        if (!TryGetPropertyCaseInsensitive(element, propertyName, out var value) || value.ValueKind != JsonValueKind.Array)
            return "-";

        var items = value.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => item.GetString())
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .ToList();

        return items.Count == 0 ? "-" : string.Join(", ", items);
    }

    private static int? ReadInt(JsonElement element, string propertyName)
    {
        if (!TryGetPropertyCaseInsensitive(element, propertyName, out var value))
            return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
            return number;
        return int.TryParse(value.ToString(), out number) ? number : null;
    }

    private static long? ReadLong(JsonElement element, string propertyName)
    {
        if (!TryGetPropertyCaseInsensitive(element, propertyName, out var value))
            return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number))
            return number;
        return long.TryParse(value.ToString(), out number) ? number : null;
    }

    private static double? ReadDouble(JsonElement element, string propertyName)
    {
        if (!TryGetPropertyCaseInsensitive(element, propertyName, out var value))
            return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number))
            return number;
        return double.TryParse(value.ToString(), out number) ? number : null;
    }

    private static bool? ReadBool(JsonElement element, string propertyName)
    {
        if (!TryGetPropertyCaseInsensitive(element, propertyName, out var value))
            return null;
        if (value.ValueKind == JsonValueKind.True) return true;
        if (value.ValueKind == JsonValueKind.False) return false;
        return bool.TryParse(value.ToString(), out var parsed) ? parsed : null;
    }

    private static bool TryGetPropertyCaseInsensitive(JsonElement element, string propertyName, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string ToOnOffText(bool enabled)
        => enabled ? LocalizedStrings.Instance.Yes : LocalizedStrings.Instance.No;
}

public sealed class RoutingCandidateScoreRow
{
    public int Rank { get; init; }
    public string ProviderId { get; init; } = string.Empty;
    public string ProviderName { get; init; } = string.Empty;
    public string ModelId { get; init; } = string.Empty;
    public string ModelName { get; init; } = string.Empty;
    public bool LegacyDerived { get; init; }
    public double Score { get; init; }
    public double TaskFit { get; init; }
    public double Quality { get; init; }
    public double Reliability { get; init; }
    public double Delivery { get; init; }
    public double CostEfficiency { get; init; }
    public double ContextFit { get; init; }
    public double LoadScore { get; init; }
    public double RpmScore { get; init; }
    public double RequestedModelBonus { get; init; }
    public string PerformanceScope { get; init; } = "default";
    public double EwmaLatencyMs { get; init; }
    public double SuccessRate { get; init; }
    public int MatchCount { get; init; }
    public int ModelMatch { get; init; }
    public int RpmHeadroom { get; init; }
    public long RequestCount { get; init; }
    public bool Selected { get; init; }
    public string SelectedMarker => Selected ? "*" : "";

    public string SuccessRateDisplay => PerformanceScope switch
    {
        "provider" => $"{SuccessRate:P0}*",
        "default" => $"{SuccessRate:P0}~",
        _ => SuccessRate.ToString("P0")
    };

    public string LatencyDisplay => PerformanceScope switch
    {
        "provider" => $"{EwmaLatencyMs:F0}*",
        "default" => $"{EwmaLatencyMs:F0}~",
        _ => EwmaLatencyMs.ToString("F0")
    };
}
