using MDownPad.Core.Editing;

namespace MDownPad.Core.Tests.Editing;

public class InlineFormattingTests
{
    internal static (string Text, int SelStart, int SelLength) Run(
        MarkdownFormat format, string text, int start, int length, string newLine = "\n")
    {
        var edit = MarkdownFormatter.Apply(format, text, start, length, newLine);
        var result = text[..edit.Offset] + edit.Replacement + text[(edit.Offset + edit.Length)..];
        return (result, edit.SelectionStart, edit.SelectionLength);
    }

    [Theory]
    [InlineData(MarkdownFormat.Bold, "a b c", 2, 1, "a **b** c", 4, 1)]
    [InlineData(MarkdownFormat.Bold, "a **b** c", 4, 1, "a b c", 2, 1)]
    [InlineData(MarkdownFormat.Bold, "a **b** c", 2, 5, "a b c", 2, 1)]
    [InlineData(MarkdownFormat.Bold, "ab", 1, 0, "a**bold text**b", 3, 9)]
    [InlineData(MarkdownFormat.Bold, "a b c", 1, 3, "a **b** c", 4, 1)]
    [InlineData(MarkdownFormat.Italic, "", 0, 0, "*italic text*", 1, 11)]
    [InlineData(MarkdownFormat.Italic, "**b**", 2, 1, "***b***", 3, 1)]
    [InlineData(MarkdownFormat.Italic, "***b***", 3, 1, "**b**", 2, 1)]
    [InlineData(MarkdownFormat.Bold, "***b***", 3, 1, "*b*", 1, 1)]
    [InlineData(MarkdownFormat.Strikethrough, "x", 0, 1, "~~x~~", 2, 1)]
    [InlineData(MarkdownFormat.Strikethrough, "~~x~~", 2, 1, "x", 0, 1)]
    [InlineData(MarkdownFormat.InlineCode, "", 0, 0, "`code`", 1, 4)]
    [InlineData(MarkdownFormat.Link, "see site", 4, 4, "see [site](url)", 11, 3)]
    [InlineData(MarkdownFormat.Link, "", 0, 0, "[link text](url)", 1, 9)]
    [InlineData(MarkdownFormat.Image, "a", 0, 1, "![a](url)", 5, 3)]
    [InlineData(MarkdownFormat.Image, "", 0, 0, "![alt text](url)", 2, 8)]
    public void Apply_Inline(MarkdownFormat format, string text, int start, int length,
        string expected, int expectedStart, int expectedLength)
    {
        Assert.Equal((expected, expectedStart, expectedLength), Run(format, text, start, length));
    }

    [Theory]
    [InlineData(MarkdownFormat.Bold, "- one\n- two", 0, 11, "- **one**\n- **two**", 2, 17)]
    [InlineData(MarkdownFormat.Bold, "# Title", 0, 7, "# **Title**", 4, 5)]
    [InlineData(MarkdownFormat.Bold, "para one\n\npara two", 0, 18, "**para one**\n\n**para two**", 0, 26)]
    [InlineData(MarkdownFormat.Italic, "> a\n> b", 0, 7, "> *a*\n> *b*", 2, 9)]
    [InlineData(MarkdownFormat.Bold, "- **one**\n- **two**", 0, 19, "- one\n- two", 2, 9)]
    [InlineData(MarkdownFormat.Bold, "**a**\nb", 0, 7, "**a**\n**b**", 0, 11)]
    [InlineData(MarkdownFormat.Strikethrough, "a\r\nb", 0, 4, "~~a~~\r\n~~b~~", 0, 12)]
    public void Inline_OverSeveralLinesOrPrefixes_WrapsEachLinesText(MarkdownFormat format, string text, int start,
        int length, string expected, int expectedStart, int expectedLength)
    {
        Assert.Equal((expected, expectedStart, expectedLength), Run(format, text, start, length));
    }

    [Theory]
    [InlineData(MarkdownFormat.Bold, "**Note:** see the **docs**", "**Note: see the docs**", 2, 18)]
    [InlineData(MarkdownFormat.Italic, "*a* and *b*", "*a and b*", 1, 7)]
    [InlineData(MarkdownFormat.Strikethrough, "~~a~~ and ~~b~~", "~~a and b~~", 2, 7)]
    [InlineData(MarkdownFormat.InlineCode, "`a` and `b`", "`a and b`", 1, 7)]
    public void Inline_SelectionWithSeparatelyFormattedParts_FormatsTheWhole(MarkdownFormat format, string text,
        string expected, int expectedStart, int expectedLength)
    {
        Assert.Equal((expected, expectedStart, expectedLength), Run(format, text, 0, text.Length));
    }

    [Fact]
    public void Bold_SelectionWithSurroundingSpaces_WrapsOnlyTheText()
    {
        Assert.Equal(("a **b** c", 4, 1), Run(MarkdownFormat.Bold, "a b c", 1, 3));
    }

    [Fact]
    public void Italic_OnBoldText_AddsOneAsterisk()
    {
        Assert.Equal(("***b***", 3, 1), Run(MarkdownFormat.Italic, "**b**", 2, 1));
    }

    [Fact]
    public void Italic_OnBoldItalic_RemovesOneAsterisk()
    {
        Assert.Equal(("**b**", 2, 1), Run(MarkdownFormat.Italic, "***b***", 3, 1));
    }
}
