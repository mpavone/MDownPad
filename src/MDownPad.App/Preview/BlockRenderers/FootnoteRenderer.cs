using System.Globalization;
using Avalonia.Controls;
using Markdig.Extensions.Footnotes;
using Markdig.Syntax;

namespace MDownPad.App.Preview.BlockRenderers;

/// <summary>
/// The footnote section Markdig appends at the end of the document: a separator, then one numbered row per
/// footnote with anchor <c>fn:N</c>. The back-links (<c>↩</c>) are inlines of the footnote's last paragraph.
/// </summary>
internal static class FootnoteRenderer
{
    public static Control Render(FootnoteGroup group, RenderContext ctx, MarkdownRenderer renderer)
    {
        var panel = new StackPanel();
        panel.Classes.Add("md-footnotes");
        var separator = new Border();
        separator.Classes.Add("md-footnotes-separator");
        panel.Children.Add(separator);

        var nested = ctx.Nested();
        foreach (var block in group)
        {
            if (block is not Footnote footnote)
            {
                panel.Children.Add(renderer.RenderBlock(block, nested));
                continue;
            }

            var number = new TextBlock { Text = footnote.Order.ToString(CultureInfo.InvariantCulture) + "." };
            number.Classes.Add("md-footnote-number");

            var content = new StackPanel();
            content.Classes.Add("md-footnote-content");
            Grid.SetColumn(content, 1);
            foreach (var child in footnote)
            {
                content.Children.Add(renderer.RenderBlock(child, nested));
            }

            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Children = { number, content } };
            row.Classes.Add("md-footnote");
            PreviewProperties.SetAnchorId(row, "fn:" + footnote.Order.ToString(CultureInfo.InvariantCulture));
            panel.Children.Add(row);
        }

        return panel;
    }
}
