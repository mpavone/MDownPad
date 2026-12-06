using Markdig.Extensions.DefinitionLists;
using Markdig.Extensions.Footnotes;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Extensions.Yaml;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MDownPad.Core.Markdown;

namespace MDownPad.Core.Tests.Markdown;

public sealed class ParsedDocumentTests
{
    [Fact]
    public void Parse_EnabledExtensions()
    {
        const string src = "---\ntitle: x\n---\n\n| a | b |\n|---|---|\n| 1 | 2 |\n\n- [ ] task\n\nText[^1]\n\n[^1]: note\n\nTerm\n: Def\n";
        var doc = ParsedDocument.Parse(src);

        Assert.Contains(doc.Ast.Descendants(), b => b is Table);
        Assert.Contains(doc.Ast.Descendants<LeafBlock>().SelectMany(l => l.Inline?.Descendants() ?? []), i => i is TaskList);
        Assert.Contains(doc.Ast, b => b is FootnoteGroup);
        Assert.Contains(doc.Ast, b => b is DefinitionList);
        Assert.Contains(doc.Ast, b => b is YamlFrontMatterBlock);
    }

    [Fact]
    public void Parse_MathEnabled()
    {
        var doc = ParsedDocument.Parse("$x$");
        var math = doc.Ast.Descendants<Markdig.Extensions.Mathematics.MathInline>().Single();
        Assert.Equal("x", math.Content.ToString());
    }

    [Fact]
    public void Parse_HeadingIds_GitHubStyle()
    {
        var doc = ParsedDocument.Parse("# Hello World");
        var heading = Assert.IsType<HeadingBlock>(doc.Ast[0]);
        Assert.Equal("hello-world", heading.GetAttributes().Id);
    }

    [Fact]
    public void Blocks_HaveCorrectLines()
    {
        var doc = ParsedDocument.Parse("# A\n\npara\nline2\n\n- x");
        Assert.Equal(new[] { (0, 0), (2, 3), (5, 5) }, doc.Blocks.Select(b => (b.StartLine, b.EndLine)).ToArray());
    }

    [Fact]
    public void Blocks_CorrespondOneToOneWithAst_IncludingSpecialGroups()
    {
        var doc = ParsedDocument.Parse("---\nt: 1\n---\n\n[ref]: http://x.test\n\nText[^1]\n\n[^1]: note\n");
        Assert.Equal(doc.Ast.Count, doc.Blocks.Count);
        Assert.All(doc.Blocks, b => Assert.InRange(b.EndLine, b.StartLine, int.MaxValue));
    }

    [Fact]
    public void Blocks_EditOneParagraph_OnlyThatKeyChanges()
    {
        var a = ParsedDocument.Parse("one\n\ntwo\n\nthree");
        var b = ParsedDocument.Parse("one\n\nTWO changed\n\nthree");
        Assert.Equal(a.Blocks[0].Key, b.Blocks[0].Key);
        Assert.NotEqual(a.Blocks[1].Key, b.Blocks[1].Key);
        Assert.Equal(a.Blocks[2].Key, b.Blocks[2].Key);
    }

    [Fact]
    public void Blocks_KeysAreDeterministic()
    {
        const string src = "---\nt: 1\n---\n\nText[^1]\n\n[^1]: note\n";
        Assert.Equal(
            ParsedDocument.Parse(src).Blocks.Select(b => b.Key),
            ParsedDocument.Parse(src).Blocks.Select(b => b.Key));
    }

    [Fact]
    public void Parse_DeepNestedQuotes_DoesNotThrow() =>
        AssertParsesSafely(new string('>', 500) + " deep");

    [Fact]
    public void Parse_DeepNestedList_DoesNotThrow() =>
        AssertParsesSafely(string.Concat(Enumerable.Range(0, 500).Select(i => new string(' ', i * 2) + "- item\n")));

    [Fact]
    public void Parse_NormalDocument_HasNoParseWarning() =>
        Assert.Null(ParsedDocument.Parse("# Hi\n\ntext").ParseWarning);

    // Both 500-level inputs exceed Markdig's depth limit, so both must take the fallback path.
    private static void AssertParsesSafely(string source)
    {
        var doc = ParsedDocument.Parse(source);
        Assert.Equal(source, doc.Source);
        Assert.Equal("This document is nested too deeply to render; showing its source.", doc.ParseWarning);
        Assert.IsType<FencedCodeBlock>(Assert.Single(doc.Ast));
        var info = Assert.Single(doc.Blocks);
        Assert.Equal(0, info.StartLine);
        Assert.Equal(source.Count(c => c == '\n'), info.EndLine);
        Assert.Equal(source, PlainTextExtractor.Extract(doc));
    }

    [Fact]
    public void Parse_PipelineThrowsAnyException_FallsBackToSourceWithWarning()
    {
        var builder = new Markdig.MarkdownPipelineBuilder();
        builder.DocumentProcessed += _ => throw new InvalidOperationException("boom");
        const string source = "# Title\n\ntext";

        var doc = ParsedDocument.Parse(source, builder.Build());

        Assert.Equal(source, doc.Source);
        Assert.Equal(ParsedDocument.ParseFailedWarning, doc.ParseWarning);
        var code = Assert.IsType<FencedCodeBlock>(Assert.Single(doc.Ast));
        Assert.Equal(source, code.Lines.ToString());
    }

    [Fact]
    public void Parse_FallbackWithBacktickRun_UsesLongerFence()
    {
        var source = new string('>', 500) + " deep\n`````\nafter";
        var doc = ParsedDocument.Parse(source);
        Assert.NotNull(doc.ParseWarning);
        var code = Assert.IsType<FencedCodeBlock>(Assert.Single(doc.Ast));
        Assert.Equal(source, code.Lines.ToString());
    }

    [Fact]
    public void Blocks_UnclosedFenceInsideList_EndsOnLastLine()
    {
        var doc = ParsedDocument.Parse("- item\n\n  ```\n  code\n  more");
        var info = Assert.Single(doc.Blocks);
        Assert.Equal((0, 4), (info.StartLine, info.EndLine));
    }

    [Fact]
    public void Blocks_UnclosedFenceInsideQuote_EndsOnLastLine()
    {
        var doc = ParsedDocument.Parse("> ```\n> code\n> more");
        var info = Assert.Single(doc.Blocks);
        Assert.Equal((0, 2), (info.StartLine, info.EndLine));
    }

    private static bool HasMath(string src) =>
        ParsedDocument.Parse(src).Ast.Descendants().OfType<Markdig.Syntax.LeafBlock>()
            .Where(b => b.Inline is not null)
            .SelectMany(b => b.Inline!.Descendants())
            .Any(i => i is Markdig.Extensions.Mathematics.MathInline);

    [Fact]
    public void DollarAmounts_AreNotMath() => Assert.False(HasMath("costs $5 and $10"));

    [Fact]
    public void InlineCodeWithDollar_IsNotMath() => Assert.False(HasMath("run `echo $HOME and $PATH` now"));

    [Fact]
    public void RealInlineMath_IsMath() => Assert.True(HasMath("a $x^2$ b"));

    [Fact]
    public void Parse_UnclosedFence_DoesNotThrow()
    {
        var doc = ParsedDocument.Parse("```cs\nvar x = 1;\nmore");
        var code = Assert.IsType<FencedCodeBlock>(Assert.Single(doc.Ast));
        Assert.Contains("more", code.Lines.ToString());
        Assert.Equal((0, 2), (doc.Blocks[0].StartLine, doc.Blocks[0].EndLine));
    }
}
