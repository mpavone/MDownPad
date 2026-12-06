using Avalonia.Controls;
using Markdig.Syntax;

namespace MDownPad.App.Preview.BlockRenderers;

/// <summary>HTML blocks are shown as their literal source (there is no HTML engine).</summary>
internal static class HtmlBlockRenderer
{
    public static Control Render(HtmlBlock block)
    {
        var text = MarkdownRenderer.CreateMonospaceText(block.Lines.ToString());
        text.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
        var border = new Border { Child = text };
        border.Classes.Add("md-html");
        return border;
    }
}
