using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media;
using MDownPad.App.Preview;
using MDownPad.Core.Markdown;

namespace MDownPad.App.Tests.Preview;

public class RendererTextTests
{
    private static readonly string DocDir = Path.Combine(Path.GetTempPath(), "mdownpad-render-docs");
    private static readonly string DocPath = Path.Combine(DocDir, "doc.md");

    private readonly List<LinkTarget> _activated = [];

    private Control Render(string markdown, MarkdownRenderer? renderer = null)
    {
        var doc = ParsedDocument.Parse(markdown);
        var ctx = new RenderContext(DocPath, _activated.Add) { Source = markdown };
        return (renderer ?? new MarkdownRenderer()).RenderBlock(doc.Ast[0], ctx);
    }

    private static IEnumerable<T> Descendants<T>(Control root) =>
        new[] { root }.Concat(root.GetLogicalDescendants()).OfType<T>();

    private static string TextOf(TextBlock block) =>
        block.Inlines is { Count: > 0 } inlines
            ? string.Concat(inlines.Select(i => i switch
            {
                Run run => run.Text,
                LineBreak => "\n",
                _ => string.Empty,
            }))
            : block.Text ?? string.Empty;

    private static Run RunWithText(MarkdownTextBlock block, string text) =>
        Assert.Single(block.Inlines!.OfType<Run>(), r => r.Text == text);

    [AvaloniaFact]
    public void Heading1_HasClassAndText()
    {
        var control = Render("# Hello *world*");

        Assert.Contains("md-block", control.Classes);
        Assert.Contains("md-h1", control.Classes);
        Assert.Equal(typeof(Markdig.Syntax.HeadingBlock), control.Tag);
        var text = Assert.Single(Descendants<MarkdownTextBlock>(control));
        Assert.Equal("Hello world", TextOf(text));
        Assert.Equal(FontStyle.Italic, RunWithText(text, "world").FontStyle);
    }

    [AvaloniaFact]
    public void Heading1_IsBoldAndLargerThanParagraph()
    {
        var heading = Render("# Big");
        var paragraph = Assert.IsType<MarkdownTextBlock>(Render("small"));
        var window = new Window { Content = new StackPanel { Children = { heading, paragraph } } };
        try
        {
            window.Show();

            var headingText = Assert.Single(Descendants<MarkdownTextBlock>(heading));
            Assert.Equal(FontWeight.Bold, headingText.FontWeight);
            Assert.True(headingText.FontSize > paragraph.FontSize, $"{headingText.FontSize} <= {paragraph.FontSize}");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void UnknownInline_EmitsItsSourceText()
    {
        // No pipeline inline is left without dedicated rendering, so the paragraph gets a custom inline type.
        const string markdown = "Claim{{x}} here.";
        var doc = ParsedDocument.Parse(markdown);
        var paragraph = Assert.IsType<Markdig.Syntax.ParagraphBlock>(doc.Ast[0]);
        paragraph.Inline!.Clear();
        paragraph.Inline.AppendChild(new Markdig.Syntax.Inlines.LiteralInline("Claim"));
        paragraph.Inline.AppendChild(new UnknownInline { Span = new Markdig.Syntax.SourceSpan(5, 9) });
        paragraph.Inline.AppendChild(new Markdig.Syntax.Inlines.LiteralInline(" here."));

        var control = new MarkdownRenderer().RenderBlock(paragraph, new RenderContext(DocPath, _activated.Add) { Source = markdown });

        Assert.Equal(markdown, TextOf(Assert.IsType<MarkdownTextBlock>(control)));
    }

    private sealed class UnknownInline : Markdig.Syntax.Inlines.LeafInline;

    [AvaloniaFact]
    public void Heading_HasAnchorId()
    {
        var control = Render("## My Heading");

        Assert.Contains("md-h2", control.Classes);
        Assert.Equal("my-heading", PreviewProperties.GetAnchorId(control));
    }

    [AvaloniaFact]
    public void Heading3_HasLevelClassAndAnchorId()
    {
        var control = Render("### Third");

        Assert.Contains("md-h3", control.Classes);
        Assert.Equal("third", PreviewProperties.GetAnchorId(control));
    }

    [AvaloniaFact]
    public void Paragraph_EmphasisStrongStrikeCode_ProduceStyledRuns()
    {
        var control = Render("a *i* **b** ~~s~~ `c` <span>h</span> &amp;");

        Assert.Contains("md-paragraph", control.Classes);
        var text = Assert.IsType<MarkdownTextBlock>(control);
        Assert.Equal("a i b s c <span>h</span> &", TextOf(text));
        Assert.Equal(FontStyle.Italic, RunWithText(text, "i").FontStyle);
        Assert.Equal(FontWeight.Bold, RunWithText(text, "b").FontWeight);
        var strike = RunWithText(text, "s").TextDecorations;
        Assert.NotNull(strike);
        Assert.Contains(strike, d => d.Location == TextDecorationLocation.Strikethrough);
        var code = RunWithText(text, "c");
        Assert.Contains("md-code-inline", code.Classes);
        Assert.Equal(MarkdownRenderer.MonospaceFont, code.FontFamily);
    }

    [AvaloniaFact]
    public void Paragraph_HardLineBreak_ProducesLineBreak()
    {
        var text = Assert.IsType<MarkdownTextBlock>(Render("one  \ntwo\nthree"));

        Assert.Single(text.Inlines!.OfType<LineBreak>());
        Assert.Equal("one\ntwo three", TextOf(text));
    }

    [AvaloniaFact]
    public void Link_Click_InvokesOnLinkActivatedWithResolvedTarget()
    {
        var text = Assert.IsType<MarkdownTextBlock>(
            Render("see [other](other.md#sec) and <https://example.com/x>"));
        var plain = TextOf(text);

        Assert.Equal(2, text.Links.Count);
        Assert.True(text.ActivateLinkAt(plain.IndexOf("other", StringComparison.Ordinal) + 2));
        Assert.True(text.ActivateLinkAt(plain.IndexOf("example", StringComparison.Ordinal)));
        Assert.False(text.ActivateLinkAt(0));

        Assert.Equal(
            new LinkTarget[]
            {
                new LinkTarget.MarkdownFile(Path.Combine(DocDir, "other.md"), "sec"),
                new LinkTarget.External(new Uri("https://example.com/x")),
            },
            _activated);
        var linkRun = RunWithText(text, "other");
        Assert.Contains("md-link", linkRun.Classes);
        Assert.Contains(linkRun.TextDecorations!, d => d.Location == TextDecorationLocation.Underline);
    }

    [AvaloniaFact]
    public void Link_Unsupported_RendersAsPlainTextWithoutActivation()
    {
        var text = Assert.IsType<MarkdownTextBlock>(Render("[bad](javascript:alert(1)) [*em*](ftp://x)"));

        Assert.Empty(text.Links);
        Assert.False(text.ActivateLinkAt(1));
        Assert.Empty(_activated);
        Assert.DoesNotContain(text.Inlines!.OfType<Run>(), r => r.Classes.Contains("md-link"));
        Assert.Equal(FontStyle.Italic, RunWithText(text, "em").FontStyle);
    }

    [AvaloniaFact]
    public void Link_HitTestAfterLineBreak_FindsLinkUnderPoint()
    {
        var text = Assert.IsType<MarkdownTextBlock>(Render("first line  \nsecond [target](#anchor) end"));
        var window = new Window { Content = text, Width = 600, Height = 200 };
        try
        {
            window.Show();
            var link = Assert.Single(text.Links);
            Point CenterOf(int charIndex)
            {
                var rect = text.TextLayout.HitTestTextPosition(charIndex);
                var next = text.TextLayout.HitTestTextPosition(charIndex + 1);
                return new Point((rect.X + next.X) / 2 + text.Padding.Left, rect.Center.Y + text.Padding.Top);
            }

            var expected = new LinkTarget.Anchor("anchor");
            Assert.Equal(expected, text.GetLinkAt(CenterOf(link.Start)));
            Assert.Equal(expected, text.GetLinkAt(CenterOf(link.Start + link.Length - 1)));
            Assert.Null(text.GetLinkAt(CenterOf(link.Start - 1)));
            Assert.Null(text.GetLinkAt(CenterOf(link.Start + link.Length)));
            Assert.Null(text.GetLinkAt(CenterOf(0)));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Link_PointerClick_Activates_DragSelection_DoesNot()
    {
        var text = Assert.IsType<MarkdownTextBlock>(Render("go [there](#target) now"));
        var window = new Window { Content = text, Width = 600, Height = 200 };
        try
        {
            window.Show();
            var link = Assert.Single(text.Links);
            var rect = text.TextLayout.HitTestTextPosition(link.Start + 1);
            var inLink = text.TranslatePoint(
                new Point(rect.X + text.Padding.Left + 1, rect.Center.Y + text.Padding.Top), window)!.Value;

            window.MouseDown(inLink, MouseButton.Left);
            window.MouseUp(inLink, MouseButton.Left);
            Assert.Equal([new LinkTarget.Anchor("target")], _activated);

            var lineStart = new Point(text.Padding.Left + 1, rect.Center.Y + text.Padding.Top);
            window.MouseDown(text.TranslatePoint(lineStart, window)!.Value, MouseButton.Left);
            window.MouseMove(inLink, RawInputModifiers.LeftMouseButton);
            window.MouseUp(inLink, MouseButton.Left);
            Assert.NotEqual(text.SelectionStart, text.SelectionEnd);
            Assert.Single(_activated);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void FencedCode_VerbatimMonospaceWithLanguageLabel()
    {
        var control = Render("```csharp\n  var x = 1;\n\ty  *not em*\n```");

        Assert.Contains("md-code", control.Classes);
        var label = Assert.Single(Descendants<TextBlock>(control), t => t.Classes.Contains("md-code-lang"));
        Assert.Equal("csharp", label.Text);
        var scroller = Assert.Single(Descendants<ScrollViewer>(control));
        Assert.Equal(Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, scroller.HorizontalScrollBarVisibility);
        var code = Assert.IsType<SelectableTextBlock>(scroller.Content);
        Assert.Equal("  var x = 1;\n\ty  *not em*", string.Concat(code.Inlines!.OfType<Run>().Select(r => r.Text)));
        Assert.Equal(MarkdownRenderer.MonospaceFont, code.FontFamily);
        Assert.DoesNotContain(Descendants<TextBlock>(control), t => t.Classes.Contains("md-mermaid-caption"));
    }

    [AvaloniaFact]
    public void IndentedCode_HasNoLanguageLabel()
    {
        var control = Render("    indented\n    code");

        Assert.Contains("md-code", control.Classes);
        Assert.DoesNotContain(Descendants<TextBlock>(control), t => t.Classes.Contains("md-code-lang"));
        Assert.Contains(Descendants<SelectableTextBlock>(control), t => t.Text == "indented\ncode");
    }

    [AvaloniaFact]
    public void MermaidFence_HasCaption()
    {
        var control = Render("```mermaid\ngraph TD; A-->B;\n```");

        Assert.Contains("md-code", control.Classes);
        var caption = Assert.Single(Descendants<TextBlock>(control), t => t.Classes.Contains("md-mermaid-caption"));
        Assert.Equal("Mermaid diagram — open in browser to view", caption.Text);
        Assert.Contains(Descendants<SelectableTextBlock>(control), t => t.Text == "graph TD; A-->B;");
    }

    [AvaloniaFact]
    public void Quote_HasClassAndNestedParagraph()
    {
        var control = Render("> hello **there**");

        Assert.Contains("md-quote", control.Classes);
        var paragraph = Assert.Single(Descendants<MarkdownTextBlock>(control));
        Assert.Contains("md-paragraph", paragraph.Classes);
        Assert.Contains("md-block", paragraph.Classes);
        Assert.Equal("hello there", TextOf(paragraph));
    }

    [AvaloniaFact]
    public void ThematicBreak_HasClass()
    {
        Assert.Contains("md-hr", Render("---").Classes);
    }

    [AvaloniaFact]
    public void HtmlBlock_ShownAsLiteral()
    {
        var control = Render("<div class=\"x\">\n<b>hi</b>\n</div>");

        Assert.Contains("md-html", control.Classes);
        var text = Assert.Single(Descendants<SelectableTextBlock>(control));
        Assert.Equal("<div class=\"x\">\n<b>hi</b>\n</div>", text.Text);
        Assert.Equal(MarkdownRenderer.MonospaceFont, text.FontFamily);
    }

    [AvaloniaFact]
    public void EveryBlock_HasMdBlockClassAndBlockTypeTag()
    {
        var doc = ParsedDocument.Parse("# h\n\npara\n\n```\ncode\n```\n\n> q\n\n---\n\n<div>\n</div>\n");
        var renderer = new MarkdownRenderer();
        var ctx = new RenderContext(DocPath, _activated.Add);

        foreach (var block in doc.Ast)
        {
            var control = renderer.RenderBlock(block, ctx);
            Assert.Contains("md-block", control.Classes);
            Assert.Equal(block.GetType(), control.Tag);
        }
    }

    [AvaloniaFact]
    public void RendererException_ShowsErrorBoxWithSource()
    {
        var renderer = new MarkdownRenderer { BlockRendererOverride = (_, _) => throw new InvalidOperationException("boom") };
        var doc = ParsedDocument.Parse("Intro\n\nSome *source*\ntext\n");

        var control = renderer.RenderBlock(doc.Ast[1], new RenderContext(DocPath, _activated.Add) { Source = doc.Source });

        Assert.Contains("md-error", control.Classes);
        Assert.Contains("md-block", control.Classes);
        Assert.Equal(doc.Ast[1].GetType(), control.Tag);
        var texts = Descendants<TextBlock>(control).Select(t => t.Text).ToList();
        Assert.Contains("Could not render this block", texts);
        Assert.Contains("Some *source*\ntext", texts);
    }

    [AvaloniaFact]
    public void RendererException_WithoutSource_StillShowsErrorBox()
    {
        var renderer = new MarkdownRenderer { BlockRendererOverride = (_, _) => throw new InvalidOperationException("boom") };
        var doc = ParsedDocument.Parse("```\ncode line\n```");

        var control = renderer.RenderBlock(doc.Ast[0], new RenderContext(DocPath, _activated.Add));

        Assert.Contains("md-error", control.Classes);
        Assert.Contains("code line", Descendants<TextBlock>(control).Select(t => t.Text));
    }

    [AvaloniaFact]
    public void NestedBlockException_OnlyNestedBlockBecomesErrorBox()
    {
        var renderer = new MarkdownRenderer
        {
            BlockRendererOverride = (block, _) =>
                block is Markdig.Syntax.ParagraphBlock ? throw new InvalidOperationException("boom") : null,
        };

        var control = Render("> broken", renderer);

        Assert.Contains("md-quote", control.Classes);
        Assert.Single(Descendants<Control>(control), c => c.Classes.Contains("md-error"));
    }

    [AvaloniaFact]
    public void Styles_AreLoadedFromApp()
    {
        var text = Assert.IsType<MarkdownTextBlock>(Render("x `code` [l](#a)"));
        var window = new Window { Content = text };
        try
        {
            window.Show();

            Assert.True(Application.Current!.TryGetResource("MdLinkBrush", window.ActualThemeVariant, out var link));
            Assert.Same(link, RunWithText(text, "l").Foreground);
            Assert.True(Application.Current.TryGetResource("MdMutedBackgroundBrush", window.ActualThemeVariant, out var muted));
            Assert.Same(muted, RunWithText(text, "code").Background);
        }
        finally
        {
            window.Close();
        }
    }
}
