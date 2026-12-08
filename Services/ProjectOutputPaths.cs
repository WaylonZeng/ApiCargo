using System.IO;
using System.Text;

namespace ApiCargo.Services;

/// <summary>
/// 项目在本地可验证的产物目录（与数据库分开，便于导出收进 artifacts）。
/// </summary>
public static class ProjectOutputPaths
{
    public static string GetProjectOutputRoot(string projectId)
    {
        var baseDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ApiCargo",
            "project-outputs",
            SanitizePathSegment(projectId));
        return baseDir;
    }

    public static string SanitizePathSegment(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "unknown";

        var sb = new StringBuilder();
        foreach (var ch in value.Trim())
        {
            if (char.IsLetterOrDigit(ch) || ch is '-' or '_')
                sb.Append(ch);
            else
                sb.Append('_');
        }

        return sb.Length > 0 ? sb.ToString() : "unknown";
    }
}
