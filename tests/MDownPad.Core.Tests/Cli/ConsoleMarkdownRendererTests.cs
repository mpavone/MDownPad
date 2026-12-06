using MDownPad.Core.Cli;
using MDownPad.Core.Markdown;

namespace MDownPad.Core.Tests.Cli;

public sealed class ConsoleMarkdownRendererTests
{
    private static string Plain(string src, int width = 40) =>
        ConsoleMarkdownRenderer.Render(ParsedDocument.Parse(src), width, color: false);

    private static string Color(string src, int width = 40) =>
        ConsoleMarkdownRenderer.Render(ParsedDocument.Parse(src), width, color: true);

    [Fact]
    public void Headings_OneAndTwoAreUnderlined() =>
        Assert.Equal("Title\n═════\n\nPart\n────\n\nSmall\n", Plain("# Title\n\n## Part\n\n### Small"));

    [Fact]
    public void Paragraphs_AreWrappedAndSeparatedByABlankLine() =>
        Assert.Equal("one two\nthree\n\nnext\n", Plain("one two three\n\nnext", 8));

    [Fact]
    public void SoftLineBreak_BecomesASpace_HardOneIsKept() =>
        Assert.Equal("a b\nc\n", Plain("a\nb  \nc"));

    [Fact]
    public void Emphasis_IsPlainText_WithoutColor() =>
        Assert.Equal("some bold and italic and gone\n", Plain("some **bold** and *italic* and ~~gone~~"));

    [Fact]
    public void InlineCode_KeepsItsBackticks_WithoutColor() =>
        Assert.Equal("run `make` now\n", Plain("run `make` now"));

    [Fact]
    public void Link_ShowsItsAddress_UnlessTheTextIsTheAddress() =>
        Assert.Equal("see site (http://x.test) or http://y.test\n", Plain("see [site](http://x.test) or <http://y.test>", 60));

    [Fact]
    public void Image_ShowsItsAltText() =>
        Assert.Equal("[image: logo]\n", Plain("![logo](a.png)"));

    [Fact]
    public void Lists_BulletsNumbersAndNesting() =>
        Assert.Equal(
            "• a\n  ◦ b\n• c\n\n3. x\n4. y\n",
            Plain("- a\n  - b\n- c\n\n3. x\n4. y"));

    [Fact]
    public void ListItem_WrapsUnderItsOwnText() =>
        Assert.Equal("• aaaa\n  bbbbb\n", Plain("- aaaa bbbbb", 10));

    [Fact]
    public void TaskList_UsesCheckBoxes() =>
        Assert.Equal("☐ todo\n☑ done\n", Plain("- [ ] todo\n- [x] done"));

    [Fact]
    public void CodeBlock_IsIndented_AndNeverWrapped() =>
        Assert.Equal("    let a = 1; let b = 2;\n      x\n", Plain("```js\nlet a = 1; let b = 2;\n  x\n```", 10));

    [Fact]
    public void Quote_HasABar() =>
        Assert.Equal("│ quoted text\n│\n│ more\n", Plain("> quoted text\n>\n> more"));

    [Fact]
    public void ThematicBreak_SpansTheWidth() =>
        Assert.Equal("a\n\n──────────\n\nb\n", Plain("a\n\n---\n\nb", 10));

    [Fact]
    public void Table_IsDrawnWithBoxCharacters_AndAligned() =>
        Assert.Equal(
            "┌──────┬─────┐\n" +
            "│ Name │ Qty │\n" +
            "├──────┼─────┤\n" +
            "│ pear │   2 │\n" +
            "│ fig  │  10 │\n" +
            "└──────┴─────┘\n",
            Plain("| Name | Qty |\n|---|---:|\n| pear | 2 |\n| fig | 10 |"));

    [Fact]
    public void Table_TooWide_WrapsItsCells()
    {
        var text = Plain("| a | b |\n|---|---|\n| one two three | x |", 14);

        Assert.Equal(
            "┌───────┬───┐\n" +
            "│ a     │ b │\n" +
            "├───────┼───┤\n" +
            "│ one   │ x │\n" +
            "│ two   │   │\n" +
            "│ three │   │\n" +
            "└───────┴───┘\n",
            text);
    }

    [Fact]
    public void FrontMatterAndReferenceDefinitions_AreHidden() =>
        Assert.Equal("Body x (http://r.test)\n", Plain("---\ntitle: t\n---\nBody [x][r]\n\n[r]: http://r.test"));

    [Fact]
    public void Footnotes_AreListedAtTheEnd() =>
        Assert.Equal("Text[1]\n\n[1] Note.\n", Plain("Text[^n]\n\n[^n]: Note."));

    [Fact]
    public void DefinitionList_IndentsTheDefinition() =>
        Assert.Equal("Term\n    Meaning\n", Plain("Term\n:   Meaning"));

    [Fact]
    public void HtmlBlock_IsShownAsWritten() =>
        Assert.Equal("<div>x</div>\n", Plain("<div>x</div>"));

    [Fact]
    public void EmptyDocument_PrintsNothing() => Assert.Equal(string.Empty, Plain(""));

    [Fact]
    public void ParseFallback_ShowsTheWarningAndTheSource()
    {
        var deep = new string('>', 500) + " x";
        var text = Plain(deep, 80);

        Assert.StartsWith(ParsedDocument.NestedTooDeeplyWarning + "\n\n", text);
        Assert.Contains(deep, text);
    }

    [Fact]
    public void Color_BoldAndItalicUseTerminalStyles() =>
        Assert.Equal("a \e[0;1mb\e[0m \e[0;3mc\e[0m\n", Color("a **b** *c*"));

    [Fact]
    public void Color_NestedEmphasisRestoresTheOuterStyle() =>
        Assert.Equal("\e[0;1ma \e[0;1;3mb\e[0;1m c\e[0m\n", Color("**a *b* c**"));

    [Fact]
    public void Color_InlineCodeLosesItsBackticks() =>
        Assert.Equal("run \e[0;33mmake\e[0m\n", Color("run `make`"));

    [Fact]
    public void Math_InlineShownAsSource() =>
        Assert.Equal("a $x$ b\n", Plain("a $x$ b\n"));

    [Fact]
    public void Math_InlineIsColoredLikeInlineCode() =>
        Assert.Equal("a \e[0;33m$x$\e[0m b\n", Color("a $x$ b\n"));

    [Fact]
    public void MathBlock_ShownIndented() =>
        Assert.Equal("    E=mc^2\n", Plain("$$\nE=mc^2\n$$\n"));

    [Fact]
    public void MathBlock_ColoredLikeInlineCode() =>
        Assert.Equal("    \e[0;33mE=mc^2\e[0m\n", Color("$$\nE=mc^2\n$$\n"));

    [Fact]
    public void Color_HeadingIsBoldAndColored() =>
        Assert.Equal("\e[0;1;96mT\e[0m\n\e[0;96m═\e[0m\n", Color("# T"));

    [Fact]
    public void Color_NoEscapeIsLeftOpenAtALineEnd()
    {
        var text = Color("**bold text that is long enough to wrap twice over**\n\n> *quoted*", 12);

        foreach (var line in text.Split('\n'))
        {
            var last = line.LastIndexOf('\e');
            Assert.True(last < 0 || line[last..] == "\e[0m", $"open style at the end of: {line}");
        }
    }
}
