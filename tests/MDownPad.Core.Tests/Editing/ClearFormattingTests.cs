using MDownPad.Core.Editing;

namespace MDownPad.Core.Tests.Editing;

public class ClearFormattingTests
{
    private static (string Text, int SelStart, int SelLength) ClearAll(string text) =>
        InlineFormattingTests.Run(MarkdownFormat.ClearFormatting, text, 0, text.Length);

    [Fact]
    public void Clear_RemovesInlineMarkers_KeepsLinks()
    {
        var (text, start, length) = ClearAll("**a** *b* ~~c~~ `d` __e__ [f](u) ![g](v)");

        Assert.Equal("a b c d e [f](u) ![g](v)", text);
        Assert.Equal((0, text.Length), (start, length));
    }

    [Fact]
    public void Clear_RemovesLinePrefixes()
    {
        Assert.Equal("T\nq\nx\ny", ClearAll("# T\n> q\n- x\n1. y").Text);
    }

    [Fact]
    public void Clear_NoSelection_ClearsCaretLineOnly()
    {
        Assert.Equal(("a b\n**c**", 0, 3), InlineFormattingTests.Run(MarkdownFormat.ClearFormatting, "**a** b\n**c**", 0, 0));
    }

    [Theory]
    [InlineData("[src](https://h.com/o/r/blob/main/pkg/__init__.py)")]
    [InlineData("![img](https://e.com/_assets_/a.png)")]
    [InlineData("[q](https://e.com/search?q=*foo*)")]
    [InlineData("<http://x.com/*a*>")]
    public void Clear_KeepsLinkDestinationsAndAutolinks(string text)
    {
        Assert.Equal(text, ClearAll(text).Text);
    }

    [Fact]
    public void Clear_BoldAroundLink_KeepsItsUrl()
    {
        Assert.Equal("see [a](https://e.com/_x_)", ClearAll("**see [a](https://e.com/_x_)**").Text);
    }

    [Theory]
    [InlineData("call `__init__` here", "call __init__ here")]
    [InlineData("def `f(*args, **kwargs)`", "def f(*args, **kwargs)")]
    [InlineData("$a*b*c$ **x**", "$a*b*c$ x")]
    public void Clear_KeepsCodeSpanAndMathContents(string text, string expected)
    {
        Assert.Equal(expected, ClearAll(text).Text);
    }

    [Fact]
    public void Clear_SkipsFencedCodeLines()
    {
        const string code = "```bash\n# install deps\n- name: x\nx = a*b*c;\n```\n";
        const string tilde = "~~~\n**kept**\n~~~\n";

        Assert.Equal(code + tilde + "T", ClearAll(code + tilde + "# T").Text);
    }

    [Fact]
    public void Clear_InsideAFenceOpenedBeforeTheSelection_ChangesNothing()
    {
        const string text = "```\n# a\n**b**\n```";

        Assert.Equal(text, InlineFormattingTests.Run(MarkdownFormat.ClearFormatting, text, 4, 9).Text);
    }

    [Fact]
    public void Clear_LeavesArithmeticAndIdentifiersAlone()
    {
        Assert.Equal("2 * 3 * 4 snake_case_name", ClearAll("2 * 3 * 4 snake_case_name").Text);
    }
}
