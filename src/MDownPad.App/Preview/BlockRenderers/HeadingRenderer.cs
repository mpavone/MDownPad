using Avalonia.Controls;
using Avalonia.Media;
using Markdig.Renderers.Html;
using Markdig.Syntax;

namespace MDownPad.App.Preview.BlockRenderers;

/// <summary>Headings: a <c>Border.md-hN</c> (the bottom rule for h1/h2 comes from the styles) around the text.</summary>
internal static class HeadingRenderer
{
    public static Control Render(HeadingBlock block, RenderContext ctx)
    {
        var level = Math.Clamp(block.Level, 1, 6);
        var text = new MarkdownTextBlock { TextWrapping = TextWrapping.Wrap };
        InlineBuilder.Build(block.Inline, text, ctx);

        var border = new Border { Child = text };
        border.Classes.Add("md-h" + level);
        PreviewProperties.SetAnchorId(border, block.GetAttributes().Id);
        return border;
    }
}
