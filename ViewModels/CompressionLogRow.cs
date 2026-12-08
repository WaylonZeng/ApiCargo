using ApiCargo.Models;
using ApiCargo.Resources;

namespace ApiCargo.ViewModels;

public class CompressionLogRow
{
    private readonly Func<string, string> _resolveSubKeyName;
    private readonly Func<string, string> _resolveProviderName;

    public CompressionLog Log { get; }

    public string CreatedAtDisplay => Log.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
    public string SubKeyName => _resolveSubKeyName(Log.SubKeyId);
    public string ProviderName => _resolveProviderName(Log.ProviderId);
    public string RequestedModel => string.IsNullOrWhiteSpace(Log.RequestedModel) ? "-" : Log.RequestedModel;
    public string ActualModel => string.IsNullOrWhiteSpace(Log.ActualModel) ? "-" : Log.ActualModel;
    public string DecisionDisplay => FormatDecision(Log.Decision);
    public string WasCompressedDisplay => Log.WasCompressed ? LocalizedStrings.Instance.Yes : LocalizedStrings.Instance.No;
    public string OriginalEstimatedDisplay => FormatInt(Log.OriginalEstimatedTokens);
    public string CompressedEstimatedDisplay => FormatNullableInt(Log.CompressedEstimatedTokens);
    public string ActualPromptDisplay => FormatNullableInt(Log.ActualPromptTokens);
    public string ActualCompletionDisplay => FormatNullableInt(Log.ActualCompletionTokens);
    public string ActualTotalDisplay => FormatNullableInt(Log.ActualTotalTokens);
    public string EstimatedSavedDisplay => FormatNullableInt(Log.EstimatedSavedTokens);
    public string ActualSavedDisplay => FormatNullableInt(Log.ActualSavedTokens);
    public string EstimationDriftDisplay => FormatSignedInt(Log.EstimationDriftTokens);
    public string ReferencesUsedDisplay => Log.ReferencesUsed.ToString("N0");
    public string DurationDisplay => Log.DurationMs > 0 ? Log.DurationMs.ToString("N0") : "-";
    public string StatusDisplay => Log.Success ? LocalizedStrings.Instance.ResultSuccess : $"{LocalizedStrings.Instance.ResultFailure} ({Log.Status})";
    public string StreamingDisplay => Log.IsStreaming ? LocalizedStrings.Instance.Yes : LocalizedStrings.Instance.No;
    public string EstimatedSavedRateDisplay => FormatRate(Log.EstimatedSavedTokens, Log.OriginalEstimatedTokens);
    public string ActualSavedRateDisplay => FormatRate(Log.ActualSavedTokens, Log.OriginalEstimatedTokens);

    public CompressionLogRow(
        CompressionLog log,
        Func<string, string> resolveSubKeyName,
        Func<string, string> resolveProviderName)
    {
        Log = log;
        _resolveSubKeyName = resolveSubKeyName;
        _resolveProviderName = resolveProviderName;
    }

    private static string FormatDecision(string decision)
    {
        return decision switch
        {
            "Applied" => LocalizedStrings.Instance.IsEnglish ? "Applied" : "已应用",
            "FallbackToOriginal" => LocalizedStrings.Instance.IsEnglish ? "Fallback to original" : "压缩后回退原文",
            "PreparedButFailed" => LocalizedStrings.Instance.IsEnglish ? "Prepared but failed" : "已生成压缩稿但请求失败",
            "NoRepeatedBlocks" => LocalizedStrings.Instance.IsEnglish ? "No repeated blocks" : "没有可压缩重复块",
            "TooFewReplacements" => LocalizedStrings.Instance.IsEnglish ? "Too few replacements" : "替换收益不足",
            "MinSavingsNotMet" => LocalizedStrings.Instance.IsEnglish ? "Min savings not met" : "未达到最小节省阈值",
            "NoBenefit" => LocalizedStrings.Instance.IsEnglish ? "No benefit" : "压缩无收益",
            "NoMessages" => LocalizedStrings.Instance.IsEnglish ? "No messages" : "请求里没有 messages",
            "NoTextTargets" => LocalizedStrings.Instance.IsEnglish ? "No text targets" : "没有可压缩文本",
            "InvalidJson" => LocalizedStrings.Instance.IsEnglish ? "Invalid JSON" : "请求 JSON 无效",
            "BelowThreshold" => LocalizedStrings.Instance.IsEnglish ? "Below threshold" : "低于阈值",
            "Disabled" => LocalizedStrings.Instance.IsEnglish ? "Disabled" : "功能关闭",
            "Error" => LocalizedStrings.Instance.IsEnglish ? "Compression error" : "压缩异常",
            "no-available-provider" => LocalizedStrings.Instance.IsEnglish ? "No provider available" : "无可用服务商",
            "no-provider" => LocalizedStrings.Instance.IsEnglish ? "No provider" : "无可用服务商",
            _ when decision.StartsWith("exception-", StringComparison.OrdinalIgnoreCase)
                => LocalizedStrings.Instance.IsEnglish ? $"Exception {decision["exception-".Length..]}" : $"异常 {decision["exception-".Length..]}",
            _ when decision.StartsWith("http-", StringComparison.OrdinalIgnoreCase)
                => LocalizedStrings.Instance.IsEnglish ? $"HTTP {decision["http-".Length..]}" : $"HTTP {decision["http-".Length..]}",
            _ => string.IsNullOrWhiteSpace(decision) ? "-" : decision
        };
    }

    private static string FormatInt(int value) => value.ToString("N0");

    private static string FormatNullableInt(int? value) => value.HasValue ? value.Value.ToString("N0") : "-";

    private static string FormatSignedInt(int? value)
    {
        if (!value.HasValue)
            return "-";
        return value.Value >= 0 ? $"+{value.Value:N0}" : value.Value.ToString("N0");
    }

    private static string FormatRate(int? value, int total)
    {
        if (!value.HasValue || total <= 0)
            return "-";
        return $"{(value.Value * 100.0 / total):F1}%";
    }
}
