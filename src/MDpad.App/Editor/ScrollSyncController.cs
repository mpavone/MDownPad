using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.Rendering;
using MDpad.App.Preview;
using MDpad.Core.Markdown;
using MDpad.Core.Settings;

namespace MDpad.App.Editor;

/// <summary>
/// Keeps the preview in step with the editor in Split mode (spec §5.6). <see cref="ScrollSyncMode.EditorToPreview"/>:
/// an editor scroll or caret move scrolls the preview to the block of the editor's top line (of the caret's line when
/// the caret moved). <see cref="ScrollSyncMode.Both"/>: a user scroll of the preview also scrolls the editor to the
/// source line of the preview's top position. The modes are read at every event, so a change applies at once.
/// Syncs are coalesced to at most one per rendered frame. A scroll made by the sync does not sync back: the preview
/// does not report its programmatic scrolls, and the editor's are ignored while the controller applies them.
/// </summary>
public sealed class ScrollSyncController : IDisposable
{
    private readonly TextEditor _editor;
    private readonly TextView _textView;
    private readonly PreviewPanel _preview;
    private readonly Func<ScrollSyncMode> _mode;
    private readonly Func<ViewMode> _viewMode;

    /// <summary>Maps the latest parsed document; null until <see cref="OnParsed"/>.</summary>
    private SourceMap? _map;

    private bool _editorScrolled;
    private bool _caretMoved;
    private bool _previewScrolled;

    /// <summary>Which side spoke last in the pending frame (it wins when both did).</summary>
    private bool _previewLast;

    /// <summary>Whether the last editor-driven sync followed the caret; a re-sync after parsing does the same.</summary>
    private bool _followCaret;

    private bool _flushPosted;
    private bool _applyingEditorScroll;
    private bool _disposed;

    /// <summary>The preview position last applied by a sync, to skip scrolls that would not move it.</summary>
    private (int BlockIndex, double Fraction)? _lastPreviewTarget;

    public ScrollSyncController(TextEditor editor, PreviewPanel preview, Func<ScrollSyncMode> mode, Func<ViewMode> viewMode)
    {
        _editor = editor;
        _textView = editor.TextArea.TextView;
        _preview = preview;
        _mode = mode;
        _viewMode = viewMode;

        _textView.ScrollOffsetChanged += OnEditorScrolled;
        _editor.TextArea.Caret.PositionChanged += OnCaretMoved;
        _preview.UserScrolled += OnPreviewScrolled;
    }

    private bool IsActive => _map is not null && _viewMode() == ViewMode.Split && _mode() != ScrollSyncMode.Off;

    /// <summary>Takes the source map of a newly parsed document (shown by the preview) and re-syncs the preview.</summary>
    public void OnParsed(ParsedDocument doc)
    {
        _map = new SourceMap(doc.Blocks);
        RequestSync();
    }

    /// <summary>Syncs the preview to the editor at the next frame (when sync is active then), e.g. after the view or
    /// the sync mode changed.</summary>
    public void RequestSync()
    {
        if (_followCaret)
        {
            _caretMoved = true;
        }
        else
        {
            _editorScrolled = true;
        }

        _previewLast = false;
        ScheduleFlush();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _textView.ScrollOffsetChanged -= OnEditorScrolled;
        _editor.TextArea.Caret.PositionChanged -= OnCaretMoved;
        _preview.UserScrolled -= OnPreviewScrolled;
    }

    private void OnEditorScrolled(object? sender, EventArgs e)
    {
        if (_applyingEditorScroll || !IsActive)
        {
            return;
        }

        _editorScrolled = true;
        _previewLast = false;
        ScheduleFlush();
    }

    private void OnCaretMoved(object? sender, EventArgs e)
    {
        if (!IsActive)
        {
            return;
        }

        _caretMoved = true;
        _previewLast = false;
        ScheduleFlush();
    }

    private void OnPreviewScrolled(object? sender, EventArgs e)
    {
        // The preview is no longer where the last sync put it.
        _lastPreviewTarget = null;
        if (!IsActive || _mode() != ScrollSyncMode.Both)
        {
            return;
        }

        _previewScrolled = true;
        _previewLast = true;
        ScheduleFlush();
    }

    private void ScheduleFlush()
    {
        if (_flushPosted)
        {
            return;
        }

        _flushPosted = true;
        Dispatcher.UIThread.Post(Flush, DispatcherPriority.Render);
    }

    private void Flush()
    {
        _flushPosted = false;
        var editorScrolled = _editorScrolled;
        var caretMoved = _caretMoved;
        var previewScrolled = _previewScrolled;
        _editorScrolled = _caretMoved = _previewScrolled = false;
        if (_disposed || !IsActive || _map is not { } map)
        {
            return;
        }

        if (previewScrolled && _previewLast)
        {
            if (_mode() == ScrollSyncMode.Both)
            {
                SyncEditorToPreview(map);
            }
        }
        else if (editorScrolled || caretMoved)
        {
            _followCaret = caretMoved;
            SyncPreviewToEditor(map, caretMoved ? _editor.TextArea.Caret.Line - 1 : EditorTopLine());
        }
    }

    private void SyncPreviewToEditor(SourceMap map, double line)
    {
        var target = map.FromLine(line);
        if (target.BlockIndex < 0 || _lastPreviewTarget is { } last
            && last.BlockIndex == target.BlockIndex && Math.Abs(last.Fraction - target.Fraction) < 1e-6)
        {
            return;
        }

        _lastPreviewTarget = target;
        _preview.ScrollToPosition(target.BlockIndex, target.Fraction);
    }

    private void SyncEditorToPreview(SourceMap map)
    {
        var position = _preview.GetTopPosition();
        _lastPreviewTarget = position;
        var line = map.ToLine(position.BlockIndex, position.Fraction);
        var lineCount = _editor.Document.LineCount;
        var number = Math.Clamp((int)Math.Floor(line) + 1, 1, lineCount);
        var fraction = Math.Clamp(line - (number - 1), 0, 1);
        var top = _textView.GetVisualTopByDocumentLine(number);
        // Rounded up: an offset rounded down to the pixel would show the end of the line above at the top.
        var y = Math.Ceiling(top + fraction * LineHeight(number, top));
        // The editor's scroll viewer (its template part) hosts the text area; it is not exposed by the editor.
        if (_editor.TextArea.FindAncestorOfType<ScrollViewer>() is not { } scroller || Math.Abs(scroller.Offset.Y - y) < 0.5)
        {
            return;
        }

        _applyingEditorScroll = true;
        try
        {
            // TextEditor.ScrollToVerticalOffset does not move the view in AvaloniaEdit 12; the scroll viewer does.
            scroller.Offset = scroller.Offset.WithY(y);
        }
        finally
        {
            _applyingEditorScroll = false;
        }
    }

    /// <summary>The fractional 0-based source line at the top of the editor's viewport (wrapped lines included).</summary>
    private double EditorTopLine()
    {
        var y = _textView.ScrollOffset.Y;
        var line = _textView.GetDocumentLineByVisualTop(y);
        var top = _textView.GetVisualTopByDocumentLine(line.LineNumber);
        var height = LineHeight(line.LineNumber, top);
        var fraction = height > 0 ? Math.Clamp((y - top) / height, 0, 1) : 0;
        return line.LineNumber - 1 + fraction;
    }

    /// <summary>The visual height of document line <paramref name="number"/> (1-based) whose top is at
    /// <paramref name="top"/>, from the editor's height tree (no visual line is built).</summary>
    private double LineHeight(int number, double top)
    {
        var bottom = number < _editor.Document.LineCount
            ? _textView.GetVisualTopByDocumentLine(number + 1)
            : _textView.DocumentHeight;
        return Math.Max(0, bottom - top);
    }
}
