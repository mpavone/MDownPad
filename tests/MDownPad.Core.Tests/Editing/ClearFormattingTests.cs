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

    [Fact]
    public void Clear_LeavesArithmeticAndIdentifiersAlone()
    {
        Assert.Equal("2 * 3 * 4 snake_case_name", ClearAll("2 * 3 * 4 snake_case_name").Text);
    }
}
