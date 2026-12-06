using Avalonia.Controls;
using Markdig.Syntax;

namespace MDownPad.App.Preview.BlockRenderers;

/// <summary>Block quotes: a bordered box (left bar, muted background) holding the child blocks one level deeper.</summary>
internal static class QuoteRenderer
{
    public static Control Render(QuoteBlock block, RenderContext ctx, MarkdownRenderer renderer)
    {
        var nested = ctx.Nested();
        var panel = new StackPanel();
        foreach (var child in block)
        {
            panel.Children.Add(renderer.RenderBlock(child, nested));
        }

        var border = new Border { Child = panel };
        border.Classes.Add("md-quote");
        return border;
    }
}
