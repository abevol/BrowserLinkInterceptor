using BrowserLinkInterceptor.Services;
using Xunit;

namespace BrowserLinkInterceptor.Tests;

public class CommandLineParserTests
{
    [Fact]
    public void Parse_ReturnsFocusOnly_WhenArgsEmptyOrNull()
    {
        var empty = CommandLineParser.Parse([]);
        Assert.Null(empty.InterceptedUrl);
        Assert.True(empty.FocusOnly);

        var nullArgs = CommandLineParser.Parse(null);
        Assert.Null(nullArgs.InterceptedUrl);
        Assert.True(nullArgs.FocusOnly);
    }

    [Fact]
    public void Parse_ExtractsVerbatimUrl_AfterUrlFlag()
    {
        const string expected = "https://example.com/oauth/authorize?client_id=abc&redirect_uri=http%3A%2F%2F127.0.0.1%3A8080&state=123#section=top";
        var parsed = CommandLineParser.Parse(["--url", expected]);

        Assert.Equal(expected, parsed.InterceptedUrl);
        Assert.False(parsed.FocusOnly);
    }

    [Fact]
    public void Parse_ExtractsVerbatimUrl_WithInlineEqualsFlag()
    {
        const string expected = "https://example.com/path?a=1&b=测试 中文";
        var parsed = CommandLineParser.Parse([$"--url={expected}"]);

        Assert.Equal(expected, parsed.InterceptedUrl);
        Assert.False(parsed.FocusOnly);
    }

    [Fact]
    public void Parse_ExtractsBareUrl_WhenPassedPositionally()
    {
        const string expected = "http://localhost:5000/callback?code=xyz&scope=read%20write";
        var parsed = CommandLineParser.Parse([expected]);

        Assert.Equal(expected, parsed.InterceptedUrl);
        Assert.False(parsed.FocusOnly);
    }

    [Fact]
    public void Parse_ReturnsFocusOnly_WhenOnlyUnknownFlagsOrMissingValue()
    {
        var missingValue = CommandLineParser.Parse(["--url"]);
        Assert.Null(missingValue.InterceptedUrl);
        Assert.True(missingValue.FocusOnly);

        var onlyFlag = CommandLineParser.Parse(["--focus"]);
        Assert.Null(onlyFlag.InterceptedUrl);
        Assert.True(onlyFlag.FocusOnly);
    }
}
