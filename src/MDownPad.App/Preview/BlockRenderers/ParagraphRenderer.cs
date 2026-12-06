using Avalonia.Controls;
using Avalonia.Media;
using Markdig.Syntax;

namespace MDownPad.App.Preview.BlockRenderers;

internal static class ParagraphRenderer
{
    public static Control Render(ParagraphBlock block, RenderContext ctx)
    {
        var text = new MarkdownTextBlock { TextWrapping = TextWrapping.Wrap };
        text.Classes.Add("md-paragraph");
        InlineBuilder.Build(block.Inline, text, ctx);
        return text;
    }
}
