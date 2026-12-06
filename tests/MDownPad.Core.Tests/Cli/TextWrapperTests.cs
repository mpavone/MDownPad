using MDownPad.Core.Cli;

namespace MDownPad.Core.Tests.Cli;

public sealed class TextWrapperTests
{
    private const string Bold = "\e[0;1m";
    private const string Reset = "\e[0m";

    [Fact]
    public void VisibleWidth_IgnoresEscapes_AndCountsSurrogatePairsOnce() =>
        Assert.Equal(4, TextWrapper.VisibleWidth(Bold + "ab" + Reset + "c\U0001F600"));

    [Fact]
    public void Wrap_BreaksBetweenWords() =>
        Assert.Equal(["one two", "three"], TextWrapper.Wrap("one two three", 8));

    [Fact]
    public void Wrap_CollapsesSpacesAtTheBreak() =>
        Assert.Equal(["aaa", "bbb"], TextWrapper.Wrap("aaa    bbb", 4));

    [Fact]
    public void Wrap_SplitsAWordLongerThanTheLine() =>
        Assert.Equal(["abcd", "efgh", "ij"], TextWrapper.Wrap("abcdefghij", 4));

    [Fact]
    public void Wrap_KeepsHardLineBreaks() =>
        Assert.Equal(["a", "b c"], TextWrapper.Wrap("a\nb c", 20));

    [Fact]
    public void Wrap_EmptyText_IsOneEmptyLine() =>
        Assert.Equal([""], TextWrapper.Wrap("", 10));

    [Fact]
    public void Wrap_StyleSpanningABreak_IsClosedAndReopened() =>
        Assert.Equal(
            ["x " + Bold + "aa" + Reset, Bold + "bb" + Reset + " y"],
            TextWrapper.Wrap("x " + Bold + "aa bb" + Reset + " y", 4));

    [Theory]
    [InlineData(Alignment.Left, "ab   ")]
    [InlineData(Alignment.Right, "   ab")]
    [InlineData(Alignment.Center, " ab  ")]
    public void Pad_FillsToTheWidth(Alignment alignment, string expected) =>
        Assert.Equal(expected, TextWrapper.Pad("ab", 5, alignment));

    [Fact]
    public void Pad_CountsOnlyVisibleCharacters() =>
        Assert.Equal(Bold + "ab" + Reset + " ", TextWrapper.Pad(Bold + "ab" + Reset, 3, Alignment.Left));
}
