using MDownPad.Core.Editing;

namespace MDownPad.Core.Tests.Editing;

public class LineFormattingTests
{
    [Theory]
    [InlineData(MarkdownFormat.Quote, "a\nb", 0, 3, "> a\n> b", 0, 7)]
    [InlineData(MarkdownFormat.Quote, "> a\n> b", 0, 7, "a\nb", 0, 3)]
    [InlineData(MarkdownFormat.Quote, "a\n\nb", 0, 4, "> a\n>\n> b", 0, 9)]
    [InlineData(MarkdownFormat.BulletedList, "a\nb", 3, 0, "a\n- b", 5, 0)]
    [InlineData(MarkdownFormat.BulletedList, "  a", 0, 0, "  - a", 5, 0)]
    [InlineData(MarkdownFormat.NumberedList, "a\n\nb\nc", 0, 6, "1. a\n\n2. b\n3. c", 0, 15)]
    [InlineData(MarkdownFormat.NumberedList, "- a\n- b", 0, 7, "1. a\n2. b", 0, 9)]
    [InlineData(MarkdownFormat.NumberedList, "1. a\n2) b", 0, 9, "a\nb", 0, 3)]
    [InlineData(MarkdownFormat.Heading2, "Title", 0, 0, "## Title", 8, 0)]
    [InlineData(MarkdownFormat.Heading3, "# Title", 2, 0, "### Title", 9, 0)]
    [InlineData(MarkdownFormat.Heading2, "## Title", 3, 0, "Title", 5, 0)]
    [InlineData(MarkdownFormat.Heading1, "a\n", 2, 0, "a\n# ", 4, 0)]
    public void Apply_Lines(MarkdownFormat format, string text, int start, int length,
        string expected, int expectedStart, int expectedLength)
    {
        Assert.Equal((expected, expectedStart, expectedLength), InlineFormattingTests.Run(format, text, start, length));
    }

    [Fact]
    public void Quote_CrLfLineBreaksAreKept()
    {
        Assert.Equal(("> a\r\n> b", 0, 8), InlineFormattingTests.Run(MarkdownFormat.Quote, "a\r\nb", 0, 4, "\r\n"));
    }
}
