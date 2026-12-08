using ApiCargo.Services;

namespace ApiCargo.Tests;

public class SandboxDirectiveParserTests
{
    [Fact]
    public void Parse_ReturnsEmpty_WhenReplyIsBlank()
    {
        var result = SandboxDirectiveParser.Parse("   ");

        Assert.Empty(result);
    }

    [Fact]
    public void Parse_ParsesWriteDirective_WithNormalizedPathAndTrimmedContent()
    {
        var reply = """
            【写入文件：\src\demo\file.txt】
            ```text
            hello
            world
            
            ```
            """;

        var result = SandboxDirectiveParser.Parse(reply);

        var directive = Assert.Single(result);
        Assert.Equal(SandboxDirectiveType.WriteFile, directive.Type);
        Assert.Equal("src/demo/file.txt", directive.Path);
        Assert.Equal("hello\nworld", directive.Content.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    [Fact]
    public void Parse_UsesDotForListDirectory_WhenPathMissing()
    {
        var reply = "【列出目录】";

        var result = SandboxDirectiveParser.Parse(reply);

        var directive = Assert.Single(result);
        Assert.Equal(SandboxDirectiveType.ListDirectory, directive.Type);
        Assert.Equal(".", directive.Path);
        Assert.Equal(string.Empty, directive.Content);
    }

    [Fact]
    public void Parse_UsesHeaderArgsForGitDirective_WhenProvided()
    {
        var reply = """
            【Git：status --short】
            ```bash
            ignored from code block
            ```
            """;

        var result = SandboxDirectiveParser.Parse(reply);

        var directive = Assert.Single(result);
        Assert.Equal(SandboxDirectiveType.Git, directive.Type);
        Assert.Equal(string.Empty, directive.Path);
        Assert.Equal("status --short", directive.Content);
    }

    [Fact]
    public void Parse_UsesCodeBlockForGitDirective_WhenHeaderArgsMissing()
    {
        var reply = """
            【git】
            ```bash
            diff --stat
            ```
            """;

        var result = SandboxDirectiveParser.Parse(reply);

        var directive = Assert.Single(result);
        Assert.Equal(SandboxDirectiveType.Git, directive.Type);
        Assert.Equal("diff --stat", directive.Content);
    }

    [Fact]
    public void Parse_PreservesDirectiveOrder_AcrossMultipleDirectiveTypes()
    {
        var reply = """
            【创建目录：/workspace/output】
            【执行命令】
            ```powershell
            dotnet test
            ```
            【删除文件：old.txt】
            """;

        var result = SandboxDirectiveParser.Parse(reply);

        Assert.Collection(
            result,
            item =>
            {
                Assert.Equal(SandboxDirectiveType.CreateDirectory, item.Type);
                Assert.Equal("workspace/output", item.Path);
            },
            item =>
            {
                Assert.Equal(SandboxDirectiveType.Shell, item.Type);
                Assert.Equal("dotnet test", item.Content);
            },
            item =>
            {
                Assert.Equal(SandboxDirectiveType.DeleteFile, item.Type);
                Assert.Equal("old.txt", item.Path);
            });
    }
}
