using System.Globalization;
using Avalonia.Controls;
using Markdig.Extensions.TaskLists;
using Markdig.Syntax;

namespace MDownPad.App.Preview.BlockRenderers;

/// <summary>
/// Bullet, ordered and task lists: one <c>md-list-item</c> row per item with a marker column (bullet by nesting
/// depth, number honoring the start number, or a disabled check box for task items) and a content column.
/// </summary>
internal static class ListRenderer
{
    private static readonly string[] BulletMarkers = ["•", "◦", "▪"];

    public static Control Render(ListBlock list, RenderContext ctx, MarkdownRenderer renderer)
    {
        var panel = new StackPanel();
        panel.Classes.Add("md-list");
        var nested = ctx.Nested();
        var bullet = BulletMarkers[ListDepth(list) % BulletMarkers.Length];
        var delimiter = list.OrderedDelimiter == '\0' ? '.' : list.OrderedDelimiter;
        var number = list.IsOrdered ? StartNumber(list) : 0;

        foreach (var child in list)
        {
            var content = new StackPanel();
            content.Classes.Add("md-list-item-content");
            Grid.SetColumn(content, 1);
            foreach (var block in MarkdownRenderer.ChildrenOf(child))
            {
                content.Children.Add(renderer.RenderBlock(block, nested));
            }

            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            row.Classes.Add("md-list-item");
            row.Children.Add(TaskOf(child) is { } task
                ? CreateCheckBox(task)
                : CreateMarker(list.IsOrdered ? number.ToString(CultureInfo.InvariantCulture) + delimiter : bullet));
            row.Children.Add(content);
            panel.Children.Add(row);
            number++;
        }

        return panel;
    }

    /// <summary>How many lists enclose <paramref name="list"/> (0 for a list that is not nested in another).</summary>
    private static int ListDepth(ListBlock list)
    {
        var depth = 0;
        for (var parent = list.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is ListBlock)
            {
                depth++;
            }
        }

        return depth;
    }

    private static long StartNumber(ListBlock list) =>
        long.TryParse(list.OrderedStart, NumberStyles.None, CultureInfo.InvariantCulture, out var start) ? start : 1;

    /// <summary>The task marker of a task-list item (the first inline of its first paragraph), or null.</summary>
    private static TaskList? TaskOf(Block item) =>
        item is ListItemBlock { Count: > 0 } listItem && listItem[0] is ParagraphBlock { Inline.FirstChild: TaskList task }
            ? task
            : null;

    private static TextBlock CreateMarker(string text)
    {
        var marker = new TextBlock { Text = text };
        marker.Classes.Add("md-list-marker");
        return marker;
    }

    private static CheckBox CreateCheckBox(TaskList task)
    {
        // Display-only in v1: the source is the single place to change a task's state.
        var checkBox = new CheckBox { IsChecked = task.Checked, IsEnabled = false };
        checkBox.Classes.Add("md-task");
        return checkBox;
    }
}
