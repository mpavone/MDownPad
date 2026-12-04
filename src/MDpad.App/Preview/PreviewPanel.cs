using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Markdig.Syntax;
using MDpad.App.Services;
using MDpad.Core.Markdown;

namespace MDpad.App.Preview;

/// <summary>
/// The rendered document: a <see cref="ScrollViewer"/> around a stack of one slot per top-level block.
/// <see cref="Update"/> rebuilds only the blocks whose source changed and keeps the content the user is looking at
/// in place. Large changes are rendered progressively: every block gets its slot at once (as a placeholder of
/// estimated height, so indices and scroll positions work immediately), the blocks in view are rendered
/// synchronously, and the rest are rendered in small background chunks while the panel is visible.
/// Ctrl+A (Cmd+A on macOS) copies the plain text of the whole document.
/// </summary>
public sealed class PreviewPanel : UserControl
{
    /// <summary>More newly rendered blocks than this in one <see cref="Update"/> are rendered progressively.</summary>
    internal const int ProgressiveThreshold = 150;

    /// <summary>Target duration of one background chunk (rendering plus layout of its blocks).</summary>
    private static readonly TimeSpan ChunkBudget = TimeSpan.FromMilliseconds(20);

    private const int MaxChunkBlocks = 100;

    /// <summary>Viewport height assumed before the panel has been laid out.</summary>
    private const double DefaultViewportHeight = 1000;

    private readonly ScrollViewer _scroller;
    private readonly StackPanel _blocks;

    /// <summary>Parallel to <c>_blocks.Children</c>.</summary>
    private List<RenderedBlock> _rendered = [];

    private ParsedDocument? _document;
    private string? _documentPath;
    private Action<LinkTarget>? _onLinkActivated;

    /// <summary>The context placeholders are rendered with (the latest document's source and callback).</summary>
    private RenderContext? _renderContext;

    /// <summary>Number of placeholders (blocks not rendered yet).</summary>
    private int _pendingCount;

    /// <summary>Bumped by every <see cref="Update"/> and <see cref="ReleaseAll"/>; queued chunks of older ones do nothing.</summary>
    private int _generation;

    /// <summary>The generation a background chunk is queued for (-1 when none is).</summary>
    private int _chunkQueuedFor = -1;

    /// <summary>Background chunks render placeholders from here on (everything before it is rendered).</summary>
    private int _cursor;

    /// <summary>How many blocks the next chunk renders; adapted to <see cref="ChunkBudget"/>.</summary>
    private int _chunkSize = 4;

    private bool _viewportCheckQueued;

    /// <summary>Above zero while the panel itself moves the scroll offset or changes its content.</summary>
    private int _programmaticScroll;

    /// <summary>Where to put the content once the panel can be laid out (it is hidden or not yet in a window).</summary>
    private Anchor? _pendingAnchor;

    /// <summary>A <see cref="ScrollToPosition"/> request waiting for the panel to be laid out; wins over the anchor.</summary>
    private (int BlockIndex, double Fraction)? _pendingPosition;

    public PreviewPanel()
    {
        _blocks = new StackPanel();
        _blocks.Classes.Add("md-preview-blocks");
        _scroller = new ScrollViewer
        {
            Content = _blocks,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        _scroller.ScrollChanged += OnScrollChanged;
        _blocks.LayoutUpdated += OnLayoutUpdated;
        Content = _scroller;
        Focusable = true;
        Clipboard = new ClipboardService(() => TopLevel.GetTopLevel(this));

        // Tunnel: a focused SelectableTextBlock would otherwise take Ctrl+A for its own select-all.
        AddHandler(KeyDownEvent, OnKeyDownTunnel, RoutingStrategies.Tunnel);
    }

    /// <summary>Raised when the scroll offset changes for any reason other than <see cref="ScrollToPosition"/>,
    /// <see cref="Update"/> or progressive rendering.</summary>
    public event EventHandler? UserScrolled;

    /// <summary>Raised when progressive rendering has rendered the last placeholder.</summary>
    internal event EventHandler? RenderCompleted;

    /// <summary>Receives the document text on Ctrl+A.</summary>
    public IClipboardService Clipboard { get; set; }

    /// <summary>True when every block of the current document has been rendered (no placeholder is left).</summary>
    internal bool IsRenderComplete => _pendingCount == 0;

    internal MarkdownRenderer Renderer { get; init; } = new();

    /// <summary>The decoded images the rendered blocks show (replaceable for tests).</summary>
    internal DecodedImageCache ImageCache { get; init; } = new();

    private bool CanLayout => VisualRoot is not null && IsEffectivelyVisible;

    /// <summary>
    /// Empties the panel, stops progressive rendering and disposes every decoded image it holds. Call it when the
    /// panel is thrown away (the owning tab closes; Tasks 19/22). The panel stays usable: the next
    /// <see cref="Update"/> renders from scratch.
    /// </summary>
    internal void ReleaseAll()
    {
        _generation++;
        _blocks.Children.Clear();
        foreach (var block in _rendered)
        {
            block.Images.Release();
        }

        _rendered = [];
        _document = null;
        _documentPath = null;
        _onLinkActivated = null;
        _renderContext = null;
        _pendingCount = 0;
        _pendingAnchor = null;
        _pendingPosition = null;
        ImageCache.Clear();
    }

    /// <summary>
    /// Shows <paramref name="doc"/>. A block already shown keeps its control (matched in order) when both its key
    /// (type + source hash) and its <see cref="BlockSignature"/> (what it takes from the rest of the document:
    /// heading ids, resolved links, footnote numbers) are unchanged; every other block is rendered. Everything is
    /// rebuilt when the document path changes (relative links and images depend on it) or the link callback
    /// changes (rendered links hold it). More than <see cref="ProgressiveThreshold"/> new blocks are rendered
    /// progressively (see the class summary); a newer Update supersedes that work. Never throws: a block that
    /// fails to render shows an error box.
    /// </summary>
    public void Update(ParsedDocument doc, RenderContext ctx)
    {
        _programmaticScroll++;
        try
        {
            UpdateCore(doc, ctx);
        }
        finally
        {
            _programmaticScroll--;
        }
    }

    /// <summary>The block at the top of the viewport and how far (0–1) into it the viewport starts.</summary>
    public (int BlockIndex, double Fraction) GetTopPosition()
    {
        EnsureLayout();
        var children = _blocks.Children;
        if (children.Count == 0)
        {
            return (0, 0);
        }

        var y = _scroller.Offset.Y - _blocks.Margin.Top;
        var index = FirstBlockEndingBelow(y);
        var bounds = children[index].Bounds;
        var fraction = bounds.Height > 0 ? Math.Clamp((y - bounds.Top) / bounds.Height, 0, 1) : 0;
        return (index, fraction);
    }

    /// <summary>
    /// Scrolls so the viewport starts <paramref name="fraction"/> of the way into a block (rendering it first when
    /// it is still a placeholder). Does not raise <see cref="UserScrolled"/>. While the panel is hidden or not laid
    /// out yet, the request is applied as soon as it is.
    /// </summary>
    public void ScrollToPosition(int blockIndex, double fraction)
    {
        if (_blocks.Children.Count == 0)
        {
            return;
        }

        _pendingAnchor = null;
        _pendingPosition = (blockIndex, fraction);
        RestorePendingScroll(forceLayout: true);
    }

    /// <summary>
    /// Scrolls to the heading or footnote (<c>fn:N</c>, <c>fnref:N</c>) with this anchor id, rendering it first
    /// when it is still a placeholder. Returns false when there is none, or when the panel cannot scroll now (it
    /// is hidden or not in a window: the offset would be lost at the next layout). The scroll counts as a user
    /// scroll (the user followed a link).
    /// </summary>
    public bool ScrollToAnchor(string id)
    {
        if (!CanLayout)
        {
            return false;
        }

        for (var i = 0; i < _rendered.Count; i++)
        {
            var block = _rendered[i];
            if (block.Pending is { } pending)
            {
                if (!AnchorIds.Contains(pending, id))
                {
                    continue;
                }

                RenderAround(i);
            }

            if (FindAnchor(block.Slot, id) is not { } target)
            {
                continue;
            }

            EnsureLayout();
            var y = target.TranslatePoint(default, _blocks)?.Y ?? block.Slot.Bounds.Top;
            _pendingAnchor = null;
            _pendingPosition = null;
            _scroller.Offset = _scroller.Offset.WithY(_blocks.Margin.Top + y);
            return true;
        }

        return false;
    }

    /// <summary>The plain text of the whole current document (what Ctrl+A copies).</summary>
    public string GetPlainText() => _document is null ? string.Empty : PlainTextExtractor.Extract(_document);

    private void UpdateCore(ParsedDocument doc, RenderContext ctx)
    {
        var rebuild = _document is null || !string.Equals(_documentPath, ctx.DocumentPath, StringComparison.Ordinal)
                      || !ReferenceEquals(_onLinkActivated, ctx.OnLinkActivated);

        var reusable = new Dictionary<string, Queue<RenderedBlock>>(StringComparer.Ordinal);
        if (!rebuild)
        {
            foreach (var block in _rendered)
            {
                if (block.Key is not null)
                {
                    if (!reusable.TryGetValue(block.Key, out var queue))
                    {
                        reusable.Add(block.Key, queue = new Queue<RenderedBlock>());
                    }

                    queue.Enqueue(block);
                }
            }
        }

        var next = new List<RenderedBlock>(doc.Ast.Count);
        var fresh = new List<int>();
        for (var i = 0; i < doc.Ast.Count; i++)
        {
            var key = i < doc.Blocks.Count ? doc.Blocks[i].Key + "\n" + BlockSignature.Compute(doc.Ast[i]) : null;
            if (key is not null && reusable.TryGetValue(key, out var queue) && queue.TryDequeue(out var reused))
            {
                // A placeholder renders from the latest AST, whose spans match the latest source.
                if (reused.Pending is not null)
                {
                    reused.Pending = doc.Ast[i];
                }

                next.Add(reused);
                continue;
            }

            fresh.Add(i);
            next.Add(new RenderedBlock(key, new Decorator(), ImageCache.CreateLease()) { Pending = doc.Ast[i] });
        }

        var kept = next.Select(b => b.Slot).ToHashSet<Control>();
        // A position request still waiting for layout is kept as is. An anchor still waiting for layout (the
        // panel was hidden) stays valid while its block is kept.
        var anchor = _pendingPosition is not null
            ? null
            : CaptureAnchor(kept) ?? (_pendingAnchor is { } pending && kept.Contains(pending.Control) ? pending : null);
        ReplaceChildren(next);

        // Released only now, so an image shown by both an old and a new control is not decoded again.
        foreach (var discarded in _rendered.Where(b => !kept.Contains(b.Slot)))
        {
            discarded.Images.Release();
        }

        _rendered = next;
        _document = doc;
        _documentPath = ctx.DocumentPath;
        _onLinkActivated = ctx.OnLinkActivated;
        _renderContext = ctx with { Source = doc.Source };
        _generation++;
        _cursor = 0;
        _pendingCount = next.Count(b => b.Pending is not null);

        if (fresh.Count <= ProgressiveThreshold)
        {
            foreach (var index in fresh)
            {
                Render(index);
            }
        }
        else
        {
            foreach (var index in fresh)
            {
                next[index].Slot.Height = EstimateHeight(next[index].Pending!, doc.Source);
            }
        }

        _pendingAnchor = anchor;
        RestorePendingScroll(forceLayout: true);
        if (_pendingCount > 0)
        {
            RenderViewport();
        }
    }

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

            // Lays out only the new blocks; blocks above the viewport change height, so keep the view in place.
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
    /// A rough height for a placeholder: its source lines, wrapped at the current width, at a typical line height.
    /// Only used until the block is rendered; the view is kept in place when the real height differs.
    /// </summary>
    private double EstimateHeight(Block block, string source)
    {
        const double lineHeight = 20, blockSpacing = 12, charWidth = 7.5;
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

    private void ReplaceChildren(List<RenderedBlock> next)
    {
        // Only the changed middle range is touched: re-adding thousands of unchanged controls would restyle them all.
        var children = _blocks.Children;
        var prefix = 0;
        while (prefix < children.Count && prefix < next.Count && ReferenceEquals(children[prefix], next[prefix].Slot))
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < children.Count - prefix && suffix < next.Count - prefix
               && ReferenceEquals(children[^(suffix + 1)], next[^(suffix + 1)].Slot))
        {
            suffix++;
        }

        children.RemoveRange(prefix, children.Count - prefix - suffix);
        children.InsertRange(prefix, next.Skip(prefix).Take(next.Count - prefix - suffix).Select(b => b.Slot));
    }

    /// <summary>
    /// What to keep in place across a change: the top visible block when it is kept (any block when
    /// <paramref name="kept"/> is null), else the nearest kept block before it (so the content replacing an edited
    /// block starts where the old one did), else the nearest kept block after it. Null at the very top of the
    /// document (new content above stays visible) or before layout.
    /// </summary>
    private Anchor? CaptureAnchor(HashSet<Control>? kept)
    {
        var children = _blocks.Children;
        if (children.Count == 0 || _scroller.Offset.Y <= 0 || !_blocks.IsArrangeValid)
        {
            return null;
        }

        var y = _scroller.Offset.Y - _blocks.Margin.Top;
        var top = FirstBlockEndingBelow(y);
        if (kept is null)
        {
            return new Anchor(children[top], y - children[top].Bounds.Top);
        }

        var candidates = Enumerable.Range(0, top + 1).Reverse().Concat(Enumerable.Range(top + 1, children.Count - top - 1));
        foreach (var index in candidates)
        {
            if (kept.Contains(children[index]))
            {
                return new Anchor(children[index], y - children[index].Bounds.Top);
            }
        }

        return null;
    }

    /// <summary>Lays out and puts <paramref name="anchor"/> back where it was (nothing to do without one).</summary>
    private void RestoreAnchor(Anchor? anchor)
    {
        EnsureLayout();
        if (anchor is { } a && a.Control.Parent == _blocks)
        {
            SetOffsetQuietly(_blocks.Margin.Top + a.Control.Bounds.Top + a.Offset);
        }
    }

    /// <summary>Applies a pending position request, else a pending anchor, once the panel is visible and laid out.</summary>
    private void RestorePendingScroll(bool forceLayout = false)
    {
        if ((_pendingPosition is null && _pendingAnchor is null) || !CanLayout)
        {
            return;
        }

        if (forceLayout)
        {
            EnsureLayout();
        }

        var children = _blocks.Children;
        if (!_blocks.IsArrangeValid || children.Count == 0)
        {
            return;
        }

        if (_pendingPosition is { } position)
        {
            _pendingPosition = null;
            _pendingAnchor = null;
            var index = Math.Clamp(position.BlockIndex, 0, children.Count - 1);
            if (_rendered[index].Pending is not null)
            {
                RenderAround(index);
            }

            var bounds = children[index].Bounds;
            SetOffsetQuietly(_blocks.Margin.Top + bounds.Top + Math.Clamp(position.Fraction, 0, 1) * bounds.Height);
        }
        else if (_pendingAnchor is { } anchor && anchor.Control.Parent == _blocks)
        {
            _pendingAnchor = null;
            SetOffsetQuietly(_blocks.Margin.Top + anchor.Control.Bounds.Top + anchor.Offset);
        }
    }

    private void SetOffsetQuietly(double y)
    {
        _programmaticScroll++;
        try
        {
            _scroller.Offset = _scroller.Offset.WithY(Math.Max(0, y));
            // ScrollChanged is raised by the layout pass that applies the new offset: run it now, while suppressed.
            UpdateLayout();
        }
        finally
        {
            _programmaticScroll--;
        }
    }

    /// <summary>
    /// Runs any pending layout now. Unconditional: a slot whose content changed is queued for layout while the
    /// stack itself still reports a valid layout. A pass with nothing queued is cheap.
    /// </summary>
    private void EnsureLayout() => UpdateLayout();

    /// <summary>Index of the first block whose bottom is below <paramref name="y"/> (the last block if none).</summary>
    private int FirstBlockEndingBelow(double y)
    {
        var children = _blocks.Children;
        int low = 0, high = Math.Max(0, children.Count - 1);
        while (low < high)
        {
            var mid = (low + high) / 2;
            if (children[mid].Bounds.Bottom > y)
            {
                high = mid;
            }
            else
            {
                low = mid + 1;
            }
        }

        return low;
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (_programmaticScroll == 0 && e.OffsetDelta.Y != 0)
        {
            UserScrolled?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnKeyDownTunnel(object? sender, KeyEventArgs e)
    {
        if (!IsSelectAll(e))
        {
            return;
        }

        e.Handled = true;
        _ = CopyAllAsync();
    }

    private bool IsSelectAll(KeyEventArgs e)
    {
        if (Application.Current?.PlatformSettings?.HotkeyConfiguration.SelectAll is { Count: > 0 } gestures)
        {
            return gestures.Any(g => g.Matches(e));
        }

        var command = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        return e.Key == Key.A && e.KeyModifiers == command;
    }

    private async Task CopyAllAsync()
    {
        try
        {
            await Clipboard.SetTextAsync(GetPlainText());
        }
        // Deliberately catches everything: a clipboard the platform refuses must not crash the app; the failure is
        // traced for diagnosis.
        catch (Exception e)
        {
            Trace.TraceWarning($"MDpad: could not copy the preview text to the clipboard: {e}");
        }
    }

    private static Control? FindAnchor(Control control, string id)
    {
        if (PreviewProperties.GetAnchorId(control) == id)
        {
            return control;
        }

        // Footnote reference markers live inside the text, as embedded controls.
        if (control is TextBlock { Inlines: { } inlines } && FindAnchor(inlines, id) is { } inInlines)
        {
            return inInlines;
        }

        foreach (var child in control.GetLogicalChildren())
        {
            if (child is Control childControl && FindAnchor(childControl, id) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static Control? FindAnchor(InlineCollection inlines, string id)
    {
        foreach (var inline in inlines)
        {
            var found = inline switch
            {
                InlineUIContainer { Child: { } child } => FindAnchor(child, id),
                Span span => FindAnchor(span.Inlines, id),
                _ => null,
            };
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// A top-level block's control inside its slot. The slot is what moves when blocks above it change size: it
    /// is re-arranged at its new place while the block inside keeps the same relative bounds and is not arranged
    /// again (a text block re-creates its text layout on every arrange, which made one edit near the top of a large
    /// document cost a second). Until the block is rendered, the slot is an empty placeholder of estimated height.
    /// </summary>
    private sealed class RenderedBlock(string? key, Decorator slot, DecodedImageCache.Lease images)
    {
        /// <summary>The block's <see cref="BlockInfo.Key"/> plus its <see cref="BlockSignature"/>; null when unknown.</summary>
        public string? Key { get; } = key;

        public Decorator Slot { get; } = slot;

        public DecodedImageCache.Lease Images { get; } = images;

        /// <summary>The block still to render into <see cref="Slot"/>; null once it is rendered.</summary>
        public Block? Pending { get; set; }
    }

    /// <summary>A block and the scroll offset relative to its top.</summary>
    private readonly record struct Anchor(Control Control, double Offset);
}
