using System.Text.RegularExpressions;

namespace ApiCargo.Services;

/// <summary>
/// Parses structured sandbox directives from a main agent's model reply.
/// Supported formats:
///   【写入文件：path】 followed by a fenced code block
///   【创建目录：path】
///   【删除文件：path】
///   【读取文件：path】
///   【列出目录：path】
///   【执行命令】followed by a fenced code block
///   【Git：args】
/// </summary>
public static class SandboxDirectiveParser
{
    private static readonly Regex DirectiveHeaderPattern = new(
        @"【(写入文件|寫入文件|寫入檔案|创建目录|創建目錄|建立目錄|删除文件|刪除文件|刪除檔案|读取文件|讀取文件|讀取檔案|列出目录|列出目錄|执行命令|執行命令|Git|git)[：:]?\s*(.*?)】",
        RegexOptions.Compiled);

    private static readonly Regex FencedCodeBlockPattern = new(
        @"```[^\n]*\n([\s\S]*?)```",
        RegexOptions.Compiled);

    public static IReadOnlyList<SandboxDirective> Parse(string replyText)
    {
        if (string.IsNullOrWhiteSpace(replyText))
            return Array.Empty<SandboxDirective>();

        var directives = new List<SandboxDirective>();
        var headerMatches = DirectiveHeaderPattern.Matches(replyText);

        for (int i = 0; i < headerMatches.Count; i++)
        {
            var match = headerMatches[i];
            var verb = match.Groups[1].Value.Trim();
            var pathArg = match.Groups[2].Value.Trim();

            var regionStart = match.Index + match.Length;
            var regionEnd = i + 1 < headerMatches.Count
                ? headerMatches[i + 1].Index
                : replyText.Length;
            var region = replyText[regionStart..regionEnd];

            var codeMatch = FencedCodeBlockPattern.Match(region);
            var codeContent = codeMatch.Success ? codeMatch.Groups[1].Value : "";

            var directive = verb switch
            {
                "写入文件" or "寫入文件" or "寫入檔案" => new SandboxDirective(SandboxDirectiveType.WriteFile, NormalizePath(pathArg), codeContent.TrimEnd()),
                "创建目录" or "創建目錄" or "建立目錄" => new SandboxDirective(SandboxDirectiveType.CreateDirectory, NormalizePath(pathArg), ""),
                "删除文件" or "刪除文件" or "刪除檔案" => new SandboxDirective(SandboxDirectiveType.DeleteFile, NormalizePath(pathArg), ""),
                "读取文件" or "讀取文件" or "讀取檔案" => new SandboxDirective(SandboxDirectiveType.ReadFile, NormalizePath(pathArg), ""),
                "列出目录" or "列出目錄" => new SandboxDirective(SandboxDirectiveType.ListDirectory, NormalizePath(pathArg.Length > 0 ? pathArg : "."), ""),
                "执行命令" or "執行命令" => new SandboxDirective(SandboxDirectiveType.Shell, "", codeContent.Trim()),
                "Git" or "git" => new SandboxDirective(SandboxDirectiveType.Git, "", pathArg.Length > 0 ? pathArg : codeContent.Trim()),
                _ => null
            };

            if (directive != null)
                directives.Add(directive);
        }

        return directives;
    }

    private static string NormalizePath(string p)
    {
        return p.Replace('\\', '/').Trim().TrimStart('/');
    }
}
