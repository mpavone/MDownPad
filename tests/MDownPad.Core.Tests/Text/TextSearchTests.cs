using System.Diagnostics;
using MDownPad.Core.Text;

namespace MDownPad.Core.Tests.Text;

public class TextSearchTests
{
    private static readonly SearchOptions Plain = new(false, false, false);
    private static readonly SearchOptions Rx = new(false, false, true);

    [Fact]
    public void FindNext_DefaultIsCaseInsensitive()
    {
        Assert.Equal(new TextMatch(4, 3), TextSearch.FindNext("one CAT two", "cat", 0, Plain));
    }

    [Fact]
    public void FindNext_MatchCase_SkipsDifferentCase()
    {
        var o = Plain with { MatchCase = true };
        Assert.Equal(new TextMatch(8, 3), TextSearch.FindNext("one CAT cat", "cat", 0, o));
    }

    [Fact]
    public void FindNext_WholeWord_SkipsInsideWord()
    {
        var o = Plain with { WholeWord = true };
        Assert.Equal(new TextMatch(7, 3), TextSearch.FindNext("concat cat", "cat", 0, o));
    }

    [Fact]
    public void FindNext_PlainMode_EscapesRegexCharacters()
    {
        Assert.Equal(new TextMatch(1, 3), TextSearch.FindNext("a.*b", ".*b", 0, Plain));
        Assert.Null(TextSearch.FindNext("aXb", "a.b", 0, Plain));
    }

    [Fact]
    public void FindNext_Regex_MatchesDigits()
    {
        Assert.Equal(new TextMatch(3, 3), TextSearch.FindNext("ab 123 x", @"\d+", 0, Rx));
    }

    [Fact]
    public void TryValidate_InvalidRegex_ReturnsFalseWithMessage()
    {
        Assert.False(TextSearch.TryValidate("(", Rx, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void TryValidate_ValidOrPlain_ReturnsTrue()
    {
        Assert.True(TextSearch.TryValidate("(", Plain, out var e1));
        Assert.Null(e1);
        Assert.True(TextSearch.TryValidate(@"\d+", Rx, out var e2));
        Assert.Null(e2);
    }

    [Fact]
    public void FindNext_Forward_WrapsAround()
    {
        Assert.Equal(new TextMatch(0, 1), TextSearch.FindNext("a b", "a", 2, Plain));
    }

    [Fact]
    public void FindNext_Backward_FindsPreviousAndWraps()
    {
        const string text = "a b a b";
        Assert.Equal(new TextMatch(0, 1), TextSearch.FindNext(text, "a", 4, Plain, backward: true));
        Assert.Equal(new TextMatch(4, 1), TextSearch.FindNext(text, "a", 0, Plain, backward: true));
    }

    [Fact]
    public void FindNext_ClampsFrom()
    {
        Assert.Equal(new TextMatch(0, 1), TextSearch.FindNext("a", "a", 99, Plain));
        Assert.Equal(new TextMatch(0, 1), TextSearch.FindNext("a", "a", -5, Plain));
    }

    [Fact]
    public void FindAll_ReturnsEveryMatch()
    {
        var all = TextSearch.FindAll("aXaxA", "a", Plain);
        Assert.Equal([new TextMatch(0, 1), new TextMatch(2, 1), new TextMatch(4, 1)], all);
    }

    [Fact]
    public void EmptyQuery_YieldsNothing()
    {
        Assert.Null(TextSearch.FindNext("abc", "", 0, Plain));
        Assert.Empty(TextSearch.FindAll("abc", "", Plain));
    }

    [Fact]
    public void InvalidRegex_YieldsNothing()
    {
        Assert.Null(TextSearch.FindNext("abc", "(", 0, Rx));
        Assert.Empty(TextSearch.FindAll("abc", "(", Rx));
    }

    [Fact]
    public void ExpandReplacement_Regex_ExpandsGroups()
    {
        Assert.Equal("b-a", TextSearch.ExpandReplacement("a-b x", new TextMatch(0, 3), @"(\w)-(\w)", "$2-$1", Rx));
    }

    [Fact]
    public void ExpandReplacement_Plain_IsLiteral()
    {
        Assert.Equal("$1", TextSearch.ExpandReplacement("abc", new TextMatch(0, 1), "a", "$1", Plain));
    }

    [Fact]
    public void ZeroLengthRegex_FindNextAdvances_FindAllSkips()
    {
        Assert.Equal(new TextMatch(1, 2), TextSearch.FindNext("baab", "a*", 0, Rx));
        Assert.Equal([new TextMatch(1, 2)], TextSearch.FindAll("baab", "a*", Rx));
        Assert.Null(TextSearch.FindNext("bbb", "^", 0, Rx));
    }

    [Fact]
    public void CatastrophicPattern_ReturnsWithinTwoSeconds()
    {
        var text = new string('a', 30) + "b";
        var sw = Stopwatch.StartNew();
        Assert.Null(TextSearch.FindNext(text, "(a+)+$", 0, Rx));
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2));
        Assert.Empty(TextSearch.FindAll(text, "(a+)+$", Rx));
    }

    [Fact]
    public void ExpandReplacement_Lookbehind_ExpandsGroup()
    {
        Assert.Equal("[42]", TextSearch.ExpandReplacement("cost $42", new TextMatch(6, 2), @"(?<=\$)(\d+)", "[$1]", Rx));
    }

    [Fact]
    public void ExpandReplacement_Lookahead_ExpandsGroup()
    {
        Assert.Equal("10em", TextSearch.ExpandReplacement("10px", new TextMatch(0, 2), @"(\d+)(?=px)", "$1em", Rx));
    }

    [Fact]
    public void ExpandReplacement_WordBoundary_Works()
    {
        Assert.Equal("X", TextSearch.ExpandReplacement("a cat b", new TextMatch(2, 3), @"\bcat\b", "X", Rx));
    }

    [Fact]
    public void ExpandReplacement_MismatchedMatch_ReturnsNull()
    {
        Assert.Null(TextSearch.ExpandReplacement("abc", new TextMatch(1, 1), @"x", "y", Rx));
        Assert.Null(TextSearch.ExpandReplacement("abc", new TextMatch(0, 2), @"a", "y", Rx));
    }

    [Fact]
    public void ExpandReplacement_PlainMode_NeverNull()
    {
        Assert.Equal("y", TextSearch.ExpandReplacement("abc", new TextMatch(2, 1), "zzz", "y", Plain));
    }

    [Fact]
    public void FindNext_Forward_FromAtMatchStart_ReturnsThatMatch()
    {
        Assert.Equal(new TextMatch(2, 1), TextSearch.FindNext("a b", "b", 2, Plain));
    }

    [Fact]
    public void FindNext_Backward_FromAtMatchEnd_ReturnsThatMatch()
    {
        Assert.Equal(new TextMatch(2, 1), TextSearch.FindNext("a b c", "b", 3, Plain, backward: true));
    }

    [Fact]
    public void FindNext_WholeWordRegex_Works()
    {
        var o = new SearchOptions(false, true, true);
        Assert.Equal(new TextMatch(5, 2), TextSearch.FindNext("ab12 34", @"\d+", 0, o));
    }
}
