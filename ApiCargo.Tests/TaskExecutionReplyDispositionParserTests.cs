using ApiCargo.Services;

namespace ApiCargo.Tests;

public class TaskExecutionReplyDispositionParserTests
{
    [Fact]
    public void Parse_ReturnsNulls_WhenReplyIsBlank()
    {
        var result = TaskExecutionReplyDispositionParser.Parse(" \r\n ");

        Assert.Null(result.Status);
        Assert.Null(result.ProgressPercent);
    }

    [Fact]
    public void Parse_UsesLastMatchingStatusAndProgress()
    {
        var reply = """
            状态判定: running
            进度判定: 10%
            some other line
            状态判定：done
            进度判定：75
            """;

        var result = TaskExecutionReplyDispositionParser.Parse(reply);

        Assert.Equal("done", result.Status);
        Assert.Equal(75, result.ProgressPercent);
    }

    [Fact]
    public void Parse_ClampsProgressTo100()
    {
        var reply = "进度判定: 150%";

        var result = TaskExecutionReplyDispositionParser.Parse(reply);

        Assert.Equal(100, result.ProgressPercent);
    }

    [Fact]
    public void Parse_NormalizesStatusCase_AndHandlesCrlf()
    {
        var reply = "line one\r\n状态判定: BLOCKED\r\nline two";

        var result = TaskExecutionReplyDispositionParser.Parse(reply);

        Assert.Equal("blocked", result.Status);
        Assert.Null(result.ProgressPercent);
    }

    [Fact]
    public void Parse_IgnoresNonMatchingLines()
    {
        var reply = """
            状态判定: almost-done
            进度判定: many
            状态判定: running now
            """;

        var result = TaskExecutionReplyDispositionParser.Parse(reply);

        Assert.Null(result.Status);
        Assert.Null(result.ProgressPercent);
    }
}
