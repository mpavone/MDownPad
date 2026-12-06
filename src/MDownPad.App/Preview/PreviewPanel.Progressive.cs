using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Markdig.Syntax;

namespace MDownPad.App.Preview;

/// <summary>
/// Progressive rendering of <see cref="PreviewPanel"/>: placeholders of estimated height, the synchronous
/// rendering of the blocks in view (or around a scroll target), and the background chunks that render the rest
/// while the panel is visible. A newer <see cref="Update"/> or <see cref="ReleaseAll"/> supersedes queued chunks.
/// </summary>
public sealed partial class PreviewPanel
{
    /// <summary>More newly rendered blocks than this in one <see cref="Update"/> are rendered progressively.</summary>
    internal const int ProgressiveThreshold = 150;

    /// <summary>Target duration of one background chunk (rendering plus layout of its blocks).</summary>
    private static readonly TimeSpan ChunkBudget = TimeSpan.FromMilliseconds(20);

    private const int MaxChunkBlocks = 100;

    /// <summary>Viewport height assumed before the panel has been laid out.</summary>
    private const double DefaultViewportHeight = 1000;

    /// <summary>Bumped by every <see cref="Update"/> and <see cref="ReleaseAll"/>; queued chunks of older ones do nothing.</summary>
    private int _generation;

    /// <summary>The generation a background chunk is queued for (-1 when none is).</summary>
    private int _chunkQueuedFor = -1;

    /// <summary>Background chunks render placeholders from here on (everything before it is rendered).</summary>
    private int _cursor;

    /// <summary>How many blocks the next chunk renders; adapted to <see cref="ChunkBudget"/>.</summary>
    private int _chunkSize = 4;

    private bool _viewportCheckQueued;

    /// <summary>Renders the placeholder at <paramref name="index"/> into its slot.</summary>
    private void Render(int index)
    {
        var block = _rendered[index];
        if (block.Pending is not { } ast || _renderContext is null)
        {
            return;
        }

        block.Pending = null;
        _pendingCount--;
        block.Slot.ClearValue(Layoutable.HeightProperty);
        block.Slot.Child = Renderer.RenderBlock(ast, _renderContext with { Images = block.Images });
    }

    /// <summary>
    /// Renders the placeholders in and around the viewport (one viewport height above and below), keeping the top
    /// visible content in place, then queues the rest.
    /// </summary>
    private void RenderViewport()
    {
        if (_pendingCount == 0 || !CanLayout)
        {
            QueueChunk();
            return;
        }

        _programmaticScroll++;
        try
        {
            // Rendered heights differ from the estimates, which can bring more placeholders into view: repeat.
            for (var pass = 0; pass < 4; pass++)
            {
                EnsureLayout();
                var viewport = ViewportHeight();
                var top = _scroller.Offset.Y - _blocks.Margin.Top;
                var anchor = CaptureAnchor(null);
                var renderedAny = false;
                for (var i = FirstBlockEndingBelow(top - viewport); i < _rendered.Count; i++)
                {
                    if (_rendered[i].Slot.Bounds.Top > top + 2 * viewport)
                    {
                        break;
                    }

                    if (_rendered[i].Pending is not null)
                    {
                        Render(i);
                        renderedAny = true;
                    }
                }

                if (!renderedAny)
                {
                    break;
                }

                RestoreAnchor(anchor);
            }
        }
        finally
        {
            _programmaticScroll--;
        }

        OnPlaceholdersRendered();
    }

    /// <summary>Renders the block at <paramref name="index"/> and its neighbours (a viewport around it).</summary>
    private void RenderAround(int index)
    {
        _programmaticScroll++;
        try
        {
            Render(index);
            if (!CanLayout)
            {
                return;
            }

            EnsureLayout();
            var viewport = ViewportHeight();
            var top = _rendered[index].Slot.Bounds.Top;
            for (var i = index + 1; i < _rendered.Count && _rendered[i].Slot.Bounds.Top < top + 2 * viewport; i++)
            {
                Render(i);
            }

            for (var i = index - 1; i >= 0 && _rendered[i].Slot.Bounds.Bottom > top - viewport; i--)
            {
                Render(i);
            }

            EnsureLayout();
        }
        finally
        {
            _programmaticScroll--;
        }

        OnPlaceholdersRendered();
    }

    private void QueueChunk()
    {
        if (_pendingCount == 0 || _chunkQueuedFor == _generation)
        {
            return;
        }

        var generation = _generation;
        _chunkQueuedFor = generation;
        // Background: below input and rendering, so the UI stays responsive between chunks.
        Dispatcher.UIThread.Post(() => RunChunk(generation), DispatcherPriority.Background);
    }

    private void RunChunk(int generation)
    {
        if (generation != _generation)
        {
            return; // superseded by a newer Update or ReleaseAll, which queued its own work
        }

        _chunkQueuedFor = -1;
        if (_pendingCount == 0)
        {
            return;
        }

        // Paused while nobody can see the panel; resumed by the next layout pass after it becomes visible.
        if (!CanLayout)
        {
            return;
        }

        var watch = Stopwatch.StartNew();
        var count = 0;
        _programmaticScroll++;
        try
        {
            // Kept although the previous frame's layout has usually run already: the anchor needs current bounds,
            // and whether a slot is still queued for layout cannot be told from the stack (see EnsureLayout).
            EnsureLayout();
            var anchor = CaptureAnchor(null);
            while (count < _chunkSize && _cursor < _rendered.Count)
            {
                if (_rendered[_cursor].Pending is not null)
                {
                    Render(_cursor);
                    count++;
                }

                _cursor++;
            }

            // The layout pass measures the new blocks and re-positions the slots after them (each untouched block
            // keeps its measure and, inside its slot, its arrange). Blocks above the viewport change height, so the
            // view is put back in place.
            RestoreAnchor(anchor);
        }
        finally
        {
            _programmaticScroll--;
        }

        if (count > 0)
        {
            var perBlock = watch.Elapsed.TotalMilliseconds / count;
            _chunkSize = Math.Clamp((int)(ChunkBudget.TotalMilliseconds / Math.Max(perBlock, 0.01)), 1, MaxChunkBlocks);
        }

        OnPlaceholdersRendered();
    }

    /// <summary>Queues the next chunk, or reports completion.</summary>
    private void OnPlaceholdersRendered()
    {
        if (_pendingCount > 0)
        {
            QueueChunk();
        }
        else
        {
            RenderCompleted?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        RestorePendingScroll();

        // Scrolling, resizing or showing the panel can bring placeholders into view: render them soon (not inside
        // the layout pass). Normal priority runs before the background chunks.
        if (_pendingCount > 0 && !_viewportCheckQueued && CanLayout && PlaceholderInView())
        {
            _viewportCheckQueued = true;
            Dispatcher.UIThread.Post(() =>
            {
                _viewportCheckQueued = false;
                RenderViewport();
            }, DispatcherPriority.Normal);
        }
        else if (_pendingCount > 0 && _chunkQueuedFor != _generation && CanLayout)
        {
            QueueChunk();
        }
    }

    private bool PlaceholderInView()
    {
        var viewport = ViewportHeight();
        var top = _scroller.Offset.Y - _blocks.Margin.Top;
        for (var i = FirstBlockEndingBelow(top); i < _rendered.Count; i++)
        {
            if (_rendered[i].Slot.Bounds.Top > top + viewport)
            {
                return false;
            }

            if (_rendered[i].Pending is not null)
            {
                return true;
            }
        }

        return false;
    }

    private double ViewportHeight() => _scroller.Viewport.Height > 0 ? _scroller.Viewport.Height : DefaultViewportHeight;

    /// <summary>
    /// A rough height for a placeholder: its source lines, wrapped at the current width, at a typical line height
    /// (both scaled with <see cref="FontScale"/>). Only used until the block is rendered; the view is kept in place
    /// when the real height differs.
    /// </summary>
    private double EstimateHeight(Block block, string source)
    {
        const double blockSpacing = 12;
        double lineHeight = 20 * FontScale, charWidth = 7.5 * FontScale;
        var width = _blocks.Bounds.Width > 0 ? _blocks.Bounds.Width : 600;
        var charsPerLine = Math.Max(20, (int)(width / charWidth));
        var start = Math.Clamp(block.Span.Start, 0, source.Length);
        var end = Math.Clamp(block.Span.End + 1, start, source.Length);
        int lines = 0, lineLength = 0;
        for (var i = start; i < end; i++)
        {
            if (source[i] == '\n')
            {
                lines += Math.Max(1, (lineLength + charsPerLine - 1) / charsPerLine);
                lineLength = 0;
            }
            else
            {
                lineLength++;
            }
        }

        lines += Math.Max(1, (lineLength + charsPerLine - 1) / charsPerLine);
        return lines * lineHeight + blockSpacing;
    }
}
