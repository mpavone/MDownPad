using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using MDownPad.Core.Editing;
using MDownPad.Core.Text;

namespace MDownPad.App.Views;

/// <summary>The formatting toolbar: Markdown syntax applied to the shown editor.</summary>
public partial class MainWindow
{
    private void InitializeFormatting()
    {
        FormatUndoButton.Click += (_, _) => WithShownEditor(editor => editor.Undo());
        FormatRedoButton.Click += (_, _) => WithShownEditor(editor => editor.Redo());
        foreach (var button in FormatToolbar.GetLogicalDescendants().OfType<Button>())
        {
            if (button.Tag is MarkdownFormat)
            {
                button.Click += OnFormatButtonClick;
            }
        }
    }

    private void OnFormatButtonClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: MarkdownFormat format })
        {
            ApplyFormat(format);
        }
    }

    /// <summary>
    /// Applies <paramref name="format"/> to the shown editor's text and selection as one undo step, then gives the
    /// editor the focus back. Does nothing while no editor is shown (Preview mode, no tab).
    /// </summary>
    internal void ApplyFormat(MarkdownFormat format)
    {
        WithShownEditor(editor =>
        {
            var document = editor.Document;
            var text = document.Text;
            var edit = MarkdownFormatter.Apply(format, text, editor.SelectionStart, editor.SelectionLength,
                LineEndings.DominantNewLine(text, "\n"));
            document.Replace(edit.Offset, edit.Length, edit.Replacement);
            editor.Select(edit.SelectionStart, edit.SelectionLength);
        });
    }

    private void WithShownEditor(Action<AvaloniaEdit.TextEditor> action)
    {
        if (ShownEditor is { } editor)
        {
            action(editor);
            editor.Focus();
        }
    }
}
