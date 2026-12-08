using System.Text.RegularExpressions;

namespace ApiCargo.Services;

/// <summary>
/// 从模型回复末尾解析「状态判定」「进度判定」行（与 BuildExecutionInstruction 约定一致）。
/// </summary>
public static class TaskExecutionReplyDispositionParser
{
    private static readonly Regex StatusLine = new(
        @"^\s*状态判定\s*[:：]\s*(done|running|blocked)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex ProgressLine = new(
        @"^\s*进度判定\s*[:：]\s*(\d{1,3})\s*%?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public sealed record ParsedModelDisposition(string? Status, int? ProgressPercent);

    /// <summary>
    /// 从最后一行向上扫描，取各自最后一次出现的匹配。
    /// </summary>
    public static ParsedModelDisposition Parse(string? replyText)
    {
        if (string.IsNullOrWhiteSpace(replyText))
            return new ParsedModelDisposition(null, null);

        var lines = replyText.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        string? status = null;
        int? progress = null;

        for (var i = lines.Length - 1; i >= 0; i--)
        {
            var line = lines[i].Trim();
            if (status == null)
            {
                var sm = StatusLine.Match(line);
                if (sm.Success)
                    status = sm.Groups[1].Value.Trim().ToLowerInvariant();
            }

            if (progress == null)
            {
                var pm = ProgressLine.Match(line);
                if (pm.Success && int.TryParse(pm.Groups[1].Value, out var p))
                    progress = Math.Clamp(p, 0, 100);
            }

            if (status != null && progress != null)
                break;
        }

        return new ParsedModelDisposition(status, progress);
    }
}

/// <summary>
/// 供落盘 JSON 携带的判定应用结果。
/// </summary>
public sealed record ModelDispositionExport(
    TaskExecutionReplyDispositionParser.ParsedModelDisposition Parsed,
    bool Applied,
    string ApplyReason);
