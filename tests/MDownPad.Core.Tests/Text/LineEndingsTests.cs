using MDownPad.Core.Text;

namespace MDownPad.Core.Tests.Text;

public class LineEndingsTests
{
    [Fact]
    public void Detect_NoNewLines_ReturnsNone()
    {
        Assert.Equal(LineEndingStyle.None, LineEndings.Detect("a"));
    }

    [Fact]
    public void Detect_OnlyLf_ReturnsLf()
    {
        Assert.Equal(LineEndingStyle.Lf, LineEndings.Detect("a\nb"));
    }

    [Fact]
    public void Detect_OnlyCrLf_ReturnsCrLf()
    {
        Assert.Equal(LineEndingStyle.CrLf, LineEndings.Detect("a\r\nb\r\n"));
    }

    [Fact]
    public void Detect_CrLfAndLf_ReturnsMixed()
    {
        Assert.Equal(LineEndingStyle.Mixed, LineEndings.Detect("a\r\nb\nc"));
    }

    [Fact]
    public void Detect_LoneCarriageReturn_IsIgnored()
    {
        Assert.Equal(LineEndingStyle.None, LineEndings.Detect("a\rb"));
    }

    [Fact]
    public void DominantNewLine_MajorityCrLf_ReturnsCrLf()
    {
        Assert.Equal("\r\n", LineEndings.DominantNewLine("a\r\nb\r\nc\n", "\n"));
    }

    [Fact]
    public void DominantNewLine_NoNewLines_ReturnsPlatformDefault()
    {
        Assert.Equal("\r\n", LineEndings.DominantNewLine("x", "\r\n"));
    }

    [Fact]
    public void DominantNewLine_Tie_ReturnsPlatformDefault()
    {
        Assert.Equal("\n", LineEndings.DominantNewLine("a\r\nb\n", "\n"));
        Assert.Equal("\r\n", LineEndings.DominantNewLine("a\r\nb\n", "\r\n"));
    }

    [Theory]
    [InlineData(LineEndingStyle.None, "")]
    [InlineData(LineEndingStyle.Lf, "LF")]
    [InlineData(LineEndingStyle.CrLf, "CRLF")]
    [InlineData(LineEndingStyle.Mixed, "Mixed")]
    public void DisplayName_ReturnsExpectedLabel(LineEndingStyle style, string expected)
    {
        Assert.Equal(expected, LineEndings.DisplayName(style));
    }
}
