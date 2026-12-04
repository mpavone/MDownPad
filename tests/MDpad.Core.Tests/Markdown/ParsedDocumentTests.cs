using Markdig.Extensions.DefinitionLists;
using Markdig.Extensions.Footnotes;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Extensions.Yaml;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MDpad.Core.Markdown;

namespace MDpad.Core.Tests.Markdown;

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
    public void Parse_MathNotEnabled()
    {
        var doc = ParsedDocument.Parse("$x$");
        var literal = doc.Ast.Descendants<LiteralInline>().Single();
        Assert.Contains("$x$", literal.Content.ToString());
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

    private static void AssertParsesSafely(string source)
    {
        var doc = ParsedDocument.Parse(source);
        Assert.Equal(source, doc.Source);
        if (doc.ParseWarning is not null)
        {
            Assert.Equal("This document is nested too deeply to render; showing its source.", doc.ParseWarning);
            Assert.IsType<FencedCodeBlock>(Assert.Single(doc.Ast));
            var info = Assert.Single(doc.Blocks);
            Assert.Equal(0, info.StartLine);
            Assert.Equal(source.Count(c => c == '\n'), info.EndLine);
            Assert.Equal(source, PlainTextExtractor.Extract(doc));
        }
    }

    [Fact]
    public void Parse_UnclosedFence_DoesNotThrow()
    {
        var doc = ParsedDocument.Parse("```cs\nvar x = 1;\nmore");
        var code = Assert.IsType<FencedCodeBlock>(Assert.Single(doc.Ast));
        Assert.Contains("more", code.Lines.ToString());
        Assert.Equal((0, 2), (doc.Blocks[0].StartLine, doc.Blocks[0].EndLine));
    }
}
