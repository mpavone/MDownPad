using Avalonia.Controls;
using Avalonia.Media;
using Markdig.Extensions.DefinitionLists;
using Markdig.Extensions.Footnotes;
using Markdig.Extensions.Tables;
using Markdig.Extensions.Yaml;
using Markdig.Syntax;
using MDpad.App.Preview.BlockRenderers;

namespace MDpad.App.Preview;

/// <summary>
/// Builds the Avalonia control for one Markdig block. Never throws for a bad block: a block whose rendering
/// fails becomes an <c>md-error</c> box showing its source. Every returned control has class <c>md-block</c>
/// and its <c>Tag</c> set to the block's type. The block itself is never stored: it references its whole syntax
/// tree, which a reused control would otherwise keep alive after every later parse.
/// </summary>
public sealed class MarkdownRenderer
{
    public const string ErrorMessage = "Could not render this block";

    /// <summary>Container nesting deeper than this renders as plain source text.</summary>
    public const int MaxDepth = 32;

    /// <summary>Monospace font with per-platform fallbacks (no font is bundled for code).</summary>
    public static FontFamily MonospaceFont { get; } =
        new("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, Liberation Mono, Noto Sans Mono, monospace");

    /// <summary>Test hook: when set, it is asked first for every block; returning null falls back to normal dispatch.</summary>
    internal Func<Block, RenderContext, Control?>? BlockRendererOverride { get; init; }

    public Control RenderBlock(Block block, RenderContext ctx)
    {
        Control control;
        try
        {
            control = BlockRendererOverride?.Invoke(block, ctx) ?? Dispatch(block, ctx);
        }
        // Deliberately catches everything: the preview must never crash because of one block.
        catch (Exception)
        {
            control = CreateErrorBox(block, ctx);
        }

        control.Classes.Add("md-block");
        control.Tag = block.GetType();
        return control;
    }

    private Control Dispatch(Block block, RenderContext ctx) => ctx.Depth > MaxDepth
        ? CreatePlainText(GetSourceText(block, ctx))
        : block switch
        {
            HeadingBlock heading => HeadingRenderer.Render(heading, ctx),
            ParagraphBlock paragraph => ParagraphRenderer.Render(paragraph, ctx),
            // Before CodeBlock: front matter derives from it.
            YamlFrontMatterBlock frontMatter => FrontMatterRenderer.Render(frontMatter),
            // Before CodeBlock: math derives from it. Shown as code until math is rendered.
            Markdig.Extensions.Mathematics.MathBlock math => CodeBlockRenderer.Render(math, AvaloniaEditTokenizer.Instance),
            CodeBlock code => CodeBlockRenderer.Render(code, AvaloniaEditTokenizer.Instance),
            QuoteBlock quote => QuoteRenderer.Render(quote, ctx, this),
            ListBlock list => ListRenderer.Render(list, ctx, this),
            Table table => TableRenderer.Render(table, ctx),
            FootnoteGroup footnotes => FootnoteRenderer.Render(footnotes, ctx, this),
            DefinitionList definitions => DefinitionListRenderer.Render(definitions, ctx, this),
            // Link reference definitions show nothing, but still get a control so indices match the document's blocks.
            LinkReferenceDefinitionGroup or LinkReferenceDefinition => new Panel { Height = 0, Margin = default },
            ThematicBreakBlock => ThematicBreakRenderer.Render(),
            HtmlBlock html => HtmlBlockRenderer.Render(html),
            _ => CreatePlainText(GetSourceText(block, ctx)),
        };

    /// <summary>A container's child blocks, or the block itself when it is a leaf.</summary>
    internal static IEnumerable<Block> ChildrenOf(Block block) => block is ContainerBlock container ? container : [block];

    /// <summary>A plain, selectable paragraph showing <paramref name="text"/> verbatim.</summary>
    internal static Control CreatePlainText(string text)
    {
        var textBlock = new MarkdownTextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        textBlock.Classes.Add("md-paragraph");
        return textBlock;
    }

    /// <summary>Selectable monospace text (code, HTML and source boxes).</summary>
    internal static SelectableTextBlock CreateMonospaceText(string text) =>
        new() { Text = text, FontFamily = MonospaceFont };

    /// <summary>The block's source text: from the document source when known, else from the block's own lines.</summary>
    internal static string GetSourceText(Block block, RenderContext ctx)
    {
        if (ctx.Source is { } source && block.Span.Start >= 0 && block.Span.End >= block.Span.Start
            && block.Span.End < source.Length)
        {
            return source.Substring(block.Span.Start, block.Span.Length);
        }

        return block is LeafBlock { Lines.Count: > 0 } leaf ? leaf.Lines.ToString() : string.Empty;
    }

    private static Control CreateErrorBox(Block block, RenderContext ctx)
    {
        var panel = new StackPanel();
        var message = new TextBlock { Text = ErrorMessage };
        message.Classes.Add("md-error-message");
        panel.Children.Add(message);

        var sourceText = GetSourceText(block, ctx);
        if (sourceText.Length > 0)
        {
            panel.Children.Add(CreateMonospaceText(sourceText));
        }

        var border = new Border { Child = panel };
        border.Classes.Add("md-error");
        return border;
    }
}
