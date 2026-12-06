using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Markdig.Extensions.Tables;
using Markdig.Syntax;

namespace MDownPad.App.Preview.BlockRenderers;

/// <summary>
/// Pipe tables: a <see cref="Grid"/> with one column per header cell inside a horizontally scrollable box.
/// Header cells get <c>md-table-header</c>; text alignment comes from the delimiter row.
/// </summary>
internal static class TableRenderer
{
    public static Control Render(Table table, RenderContext ctx)
    {
        var rows = table.OfType<TableRow>().ToList();
        var columnCount = rows.Count > 0 ? rows[0].Count : 0;
        var grid = new Grid();
        for (var column = 0; column < columnCount; column++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        }

        for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            var row = rows[rowIndex];
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            // Cells beyond the header's column count are dropped, as GitHub does.
            for (var column = 0; column < Math.Min(row.Count, columnCount); column++)
            {
                if (row[column] is TableCell cell)
                {
                    var control = CreateCell(cell, row.IsHeader, AlignmentOf(table, column), ctx);
                    Grid.SetRow(control, rowIndex);
                    Grid.SetColumn(control, column);
                    grid.Children.Add(control);
                }
            }
        }

        var scrollViewer = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = grid,
        };
        scrollViewer.Classes.Add("md-table");
        return scrollViewer;
    }

    private static Border CreateCell(TableCell cell, bool isHeader, TextAlignment alignment, RenderContext ctx)
    {
        var text = new MarkdownTextBlock { TextWrapping = TextWrapping.Wrap, TextAlignment = alignment };
        // A pipe-table cell holds at most one paragraph.
        InlineBuilder.Build((cell.FirstOrDefault() as ParagraphBlock)?.Inline, text, ctx);

        var border = new Border { Child = text };
        border.Classes.Add("md-table-cell");
        if (isHeader)
        {
            border.Classes.Add("md-table-header");
        }

        return border;
    }

    private static TextAlignment AlignmentOf(Table table, int column) =>
        column < table.ColumnDefinitions.Count
            ? table.ColumnDefinitions[column].Alignment switch
            {
                TableColumnAlign.Center => TextAlignment.Center,
                TableColumnAlign.Right => TextAlignment.Right,
                _ => TextAlignment.Left,
            }
            : TextAlignment.Left;
}
