using MDownPad.Core.Markdown;

namespace MDownPad.Core.Tests.Markdown;

public sealed class PlainTextExtractorTests
{
    private static string X(string src) => PlainTextExtractor.Extract(ParsedDocument.Parse(src));

    [Fact]
    public void Extract_HeadingsAndParagraphs() =>
        Assert.Equal("Title\n\nSome bold text\n\nNext", X("# Title\n\nSome **bold** text\n\nNext"));

    [Fact]
    public void Extract_UnorderedList() => Assert.Equal("• a\n• b", X("- a\n- b"));

    [Fact]
    public void Extract_OrderedList() => Assert.Equal("1. a\n2. b", X("1. a\n2. b"));

    [Fact]
    public void Extract_TaskList() => Assert.Equal("[ ] todo\n[x] done", X("- [ ] todo\n- [x] done"));

    [Fact]
    public void Extract_Table() => Assert.Equal("a\tb\n1\t2", X("| a | b |\n|---|---|\n| 1 | 2 |"));

    [Fact]
    public void Extract_InlineMath_KeepsSource() => Assert.Equal("a $x^2$ b", X("a $x^2$ b"));

    [Fact]
    public void Extract_MathBlock_KeepsSource() => Assert.Equal("$$\nE=mc^2\n$$", X("$$\nE=mc^2\n$$"));

    [Fact]
    public void Extract_UnmatchedBracket_IsKept() => Assert.Equal("a [b", X("a [b"));

    [Fact]
    public void Extract_CodeBlockVerbatim() => Assert.Equal("  x = 1\ny", X("```\n  x = 1\ny\n```"));

    [Fact]
    public void Extract_LinkAndImage() => Assert.Equal("see site and alt", X("see [site](http://x.test) and ![alt](a.png)"));

    [Fact]
    public void Extract_OmitsFrontMatter() => Assert.Equal("Hi", X("---\ntitle: x\n---\n\nHi"));
}
