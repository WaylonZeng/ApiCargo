using ApiCargo.Services;

namespace ApiCargo.Tests;

public class LogSanitizerTests
{
    [Fact]
    public void Sanitize_RedactsSensitiveKeyValuePairs()
    {
        var input = "api_key: sk-secret authorization=BearerToken token=my-token secret: hidden";

        var result = LogSanitizer.Sanitize(input);

        Assert.DoesNotContain("sk-secret", result, StringComparison.Ordinal);
        Assert.DoesNotContain("BearerToken", result, StringComparison.Ordinal);
        Assert.DoesNotContain("my-token", result, StringComparison.Ordinal);
        Assert.DoesNotContain("hidden", result, StringComparison.Ordinal);
        Assert.Contains("api_key=***REDACTED***", result, StringComparison.Ordinal);
        Assert.Contains("authorization=***REDACTED***", result, StringComparison.Ordinal);
        Assert.Contains("token=***REDACTED***", result, StringComparison.Ordinal);
        Assert.Contains("secret=***REDACTED***", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Sanitize_RedactsBase64LikeValues_OnlyWhenLongerThanFortyCharacters()
    {
        var forty = new string('A', 40);
        var fortyOne = new string('B', 41);

        var result = LogSanitizer.Sanitize($"{forty} {fortyOne}");

        Assert.Contains(forty, result, StringComparison.Ordinal);
        Assert.DoesNotContain(fortyOne, result, StringComparison.Ordinal);
        Assert.Contains("***BASE64_REDACTED***", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Sanitize_ReturnsEmptyString_ForNullInput()
    {
        Assert.Equal(string.Empty, LogSanitizer.Sanitize(null));
    }

    [Fact]
    public void SanitizeObject_SerializesAndSanitizesPayload()
    {
        var payload = new
        {
            api_key = "sk-secret",
            note = "safe"
        };

        var result = LogSanitizer.SanitizeObject(payload);

        Assert.Contains("\"note\":\"safe\"", result, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-secret", result, StringComparison.Ordinal);
        Assert.Contains("api_key=***REDACTED***", result, StringComparison.Ordinal);
    }

    [Fact]
    public void SanitizeObject_ReturnsFailureMarker_WhenSerializationFails()
    {
        var node = new SelfReferencingNode();
        node.Next = node;

        var result = LogSanitizer.SanitizeObject(node);

        Assert.Equal("***SERIALIZE_FAILED***", result);
    }

    private sealed class SelfReferencingNode
    {
        public SelfReferencingNode? Next { get; set; }
    }
}
