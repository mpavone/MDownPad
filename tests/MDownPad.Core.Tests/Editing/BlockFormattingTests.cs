using MDownPad.Core.Editing;

namespace MDownPad.Core.Tests.Editing;

public class BlockFormattingTests
{
    private const string Table =
        "| Column 1 | Column 2 | Column 3 |\n" +
        "| -------- | -------- | -------- |\n" +
        "|          |          |          |\n" +
        "|          |          |          |";

    [Theory]
    [InlineData("a\nb", 0, "a\n\n---\n\nb", 6)]
    [InlineData("a", 1, "a\n\n---\n", 6)]
    [InlineData("", 0, "---\n", 3)]
    [InlineData("a\n\nb", 2, "a\n\n---\n\nb", 6)]
    public void Rule_IsSeparatedByOneBlankLine(string text, int caret, string expected, int expectedCaret)
    {
        Assert.Equal((expected, expectedCaret, 0), InlineFormattingTests.Run(MarkdownFormat.HorizontalRule, text, caret, 0));
    }

    [Fact]
    public void CodeBlock_NoSelection_CaretInside()
    {
        Assert.Equal(("a\n\n```\n\n```\n", 7, 0), InlineFormattingTests.Run(MarkdownFormat.CodeBlock, "a", 1, 0));
    }

    [Fact]
    public void CodeBlock_WrapsSelectedLines()
    {
        Assert.Equal(("```\nx\ny\n```", 0, 11), InlineFormattingTests.Run(MarkdownFormat.CodeBlock, "x\ny", 0, 3));
    }

    [Fact]
    public void Table_AtEnd_SelectsFirstHeader()
    {
        Assert.Equal(("a\n\n" + Table + "\n", 5, 8), InlineFormattingTests.Run(MarkdownFormat.Table, "a", 1, 0));
    }

    [Fact]
    public void Table_InCrLfDocument_UsesCrLf()
    {
        var (text, _, _) = InlineFormattingTests.Run(MarkdownFormat.Table, "a\r\nb", 0, 0, "\r\n");

        Assert.Equal("a\r\n\r\n" + Table.Replace("\n", "\r\n") + "\r\n\r\nb", text);
        Assert.DoesNotContain("\n", text.Replace("\r\n", ""));
    }
}
