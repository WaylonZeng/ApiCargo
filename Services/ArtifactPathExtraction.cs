using System.IO;
using System.Text.RegularExpressions;

namespace ApiCargo.Services;

/// <summary>
/// 从文字中抽取可能指向真实文件的路径（与导出、产物追踪共用）。
/// </summary>
internal static class ArtifactPathExtraction
{
    internal static readonly Regex AbsolutePathRegex = new(@"[A-Za-z]:\\[^\r\n""<>|]+", RegexOptions.Compiled);
    internal static readonly Regex RelativePathRegex = new(
        @"(?<![A-Za-z]:)(?<!https?://)(?<!\w)(?:[A-Za-z0-9_. -]+[\\/])+[A-Za-z0-9_. -]+\.(?:cs|xaml|json|md|txt|html|js|ts|css|yml|yaml|ps1|py|csproj|sln)(?!\w)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    internal static void CollectCandidates(string? text, string? workspaceRoot, HashSet<string> results)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        foreach (Match match in AbsolutePathRegex.Matches(text))
        {
            var candidate = CleanPath(match.Value);
            if (!string.IsNullOrWhiteSpace(candidate))
                results.Add(candidate);
        }

        if (string.IsNullOrWhiteSpace(workspaceRoot))
            return;

        foreach (Match match in RelativePathRegex.Matches(text))
        {
            var candidate = CleanPath(match.Value);
            if (string.IsNullOrWhiteSpace(candidate))
                continue;

            var fullPath = Path.GetFullPath(Path.Combine(workspaceRoot, candidate.Replace('/', Path.DirectorySeparatorChar)));
            if (File.Exists(fullPath))
                results.Add(fullPath);
        }
    }

    internal static string CleanPath(string value)
    {
        return value
            .Trim()
            .Trim('"', '\'', ')', ']', '}', ',', ';', '.')
            .Replace('/', Path.DirectorySeparatorChar)
            .Replace("\\\\", "\\");
    }
}
