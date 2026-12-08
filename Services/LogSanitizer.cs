using System.Text.RegularExpressions;

namespace ApiCargo.Services;

/// <summary>
/// 日志脱敏：避免 API Key、Token 等敏感信息写入日志。
/// </summary>
public static class LogSanitizer
{
    private static readonly Regex ApiKeyPattern = new(
        @"(?i)(api[-_]?key|authorization|bearer|token|secret)""?\s*[:=]\s*""?[^\s&"",}]+",
        RegexOptions.Compiled);

    private static readonly Regex Base64Pattern = new(
        @"([a-zA-Z0-9+/]{40,}={0,2})",
        RegexOptions.Compiled);

    public static string Sanitize(string? input)
    {
        if (string.IsNullOrEmpty(input)) return input ?? "";

        var result = ApiKeyPattern.Replace(input, "$1=***REDACTED***");
        result = Base64Pattern.Replace(result, match =>
            match.Value.Length > 40 ? "***BASE64_REDACTED***" : match.Value);

        return result;
    }

    public static string SanitizeObject(object? obj)
    {
        if (obj == null) return "null";
        try
        {
            var json = System.Text.Json.JsonSerializer.Serialize(obj);
            return Sanitize(json);
        }
        catch
        {
            return "***SERIALIZE_FAILED***";
        }
    }
}
