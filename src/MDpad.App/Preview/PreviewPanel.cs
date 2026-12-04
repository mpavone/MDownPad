using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using MDpad.App.Services;
using MDpad.Core.Markdown;

namespace MDpad.App.Preview;

/// <summary>
/// The rendered document: a <see cref="ScrollViewer"/> around a stack of one control per top-level block.
/// <see cref="Update"/> rebuilds only the blocks whose source changed and keeps the content the user is looking at
/// in place. Ctrl+A (Cmd+A on macOS) copies the plain text of the whole document.
/// </summary>
public sealed class PreviewPanel : UserControl
{
    private readonly ScrollViewer _scroller;
    private readonly StackPanel _blocks;

    /// <summary>Parallel to <c>_blocks.Children</c>.</summary>
    private List<RenderedBlock> _rendered = [];

    private ParsedDocument? _document;
    private string? _documentPath;
    private Action<LinkTarget>? _onLinkActivated;

    /// <summary>Above zero while the panel itself moves the scroll offset.</summary>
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
        _blocks.LayoutUpdated += (_, _) => RestorePendingScroll();
        Content = _scroller;
        Focusable = true;
        Clipboard = new ClipboardService(() => TopLevel.GetTopLevel(this));

        // Tunnel: a focused SelectableTextBlock would otherwise take Ctrl+A for its own select-all.
        AddHandler(KeyDownEvent, OnKeyDownTunnel, RoutingStrategies.Tunnel);
    }

    /// <summary>Raised when the scroll offset changes for any reason other than <see cref="ScrollToPosition"/> or <see cref="Update"/>.</summary>
    public event EventHandler? UserScrolled;

    /// <summary>Receives the document text on Ctrl+A.</summary>
    public IClipboardService Clipboard { get; set; }

    internal MarkdownRenderer Renderer { get; init; } = new();

    /// <summary>The decoded images the rendered blocks show (replaceable for tests).</summary>
    internal DecodedImageCache ImageCache { get; init; } = new();

    /// <summary>
    /// Empties the panel and disposes every decoded image it holds. Call it when the panel is thrown away (the
    /// owning tab closes; Tasks 19/22). The panel stays usable: the next <see cref="Update"/> renders from scratch.
    /// </summary>
    internal void ReleaseAll()
    {
        _blocks.Children.Clear();
        foreach (var block in _rendered)
        {
            block.Images.Release();
        }

        _rendered = [];
        _document = null;
        _documentPath = null;
        _onLinkActivated = null;
        _pendingAnchor = null;
        _pendingPosition = null;
        ImageCache.Clear();
    }

    /// <summary>
    /// Shows <paramref name="doc"/>. A block already shown keeps its control (matched in order) when both its key
    /// (type + source hash) and its <see cref="BlockSignature"/> (what it takes from the rest of the document:
    /// heading ids, resolved links, footnote numbers) are unchanged; every other block is rendered. Everything is
    /// rebuilt when the document path changes (relative links and images depend on it) or the link callback
    /// changes (rendered links hold it). Never throws: a block that fails to render shows an error box.
    /// </summary>
    public void Update(ParsedDocument doc, RenderContext ctx)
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

        var docCtx = ctx with { Source = doc.Source };
        var next = new List<RenderedBlock>(doc.Ast.Count);
        for (var i = 0; i < doc.Ast.Count; i++)
        {
            var key = i < doc.Blocks.Count ? doc.Blocks[i].Key + "\n" + BlockSignature.Compute(doc.Ast[i]) : null;
            if (key is not null && reusable.TryGetValue(key, out var queue) && queue.TryDequeue(out var reused))
            {
                next.Add(reused);
                continue;
            }

            var images = ImageCache.CreateLease();
            var slot = new Decorator { Child = Renderer.RenderBlock(doc.Ast[i], docCtx with { Images = images }) };
            next.Add(new RenderedBlock(key, slot, images));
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

        _pendingAnchor = anchor;
        RestorePendingScroll(forceLayout: true);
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
    /// Scrolls so the viewport starts <paramref name="fraction"/> of the way into a block. Does not raise
    /// <see cref="UserScrolled"/>. While the panel is hidden or not laid out yet, the request is applied as soon as
    /// it is.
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
    /// Scrolls to the heading or footnote (<c>fn:N</c>, <c>fnref:N</c>) with this anchor id. Returns false when
    /// there is none. The scroll counts as a user scroll (the user followed a link).
    /// </summary>
    public bool ScrollToAnchor(string id)
    {
        foreach (var block in _blocks.Children)
        {
            if (FindAnchor(block, id) is not { } target)
            {
                continue;
            }

            EnsureLayout();
            var y = target.TranslatePoint(default, _blocks)?.Y ?? block.Bounds.Top;
            _pendingAnchor = null;
            _pendingPosition = null;
            _scroller.Offset = _scroller.Offset.WithY(_blocks.Margin.Top + y);
            return true;
        }

        return false;
    }

    /// <summary>The plain text of the whole current document (what Ctrl+A copies).</summary>
    public string GetPlainText() => _document is null ? string.Empty : PlainTextExtractor.Extract(_document);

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
    /// What to keep in place across an update: the top visible block when it is kept, else the nearest kept block
    /// before it (so the content replacing an edited block starts where the old one did), else the nearest kept
    /// block after it. Null at the very top of the document (new content above stays visible) or before layout.
    /// </summary>
    private Anchor? CaptureAnchor(HashSet<Control> kept)
    {
        var children = _blocks.Children;
        if (children.Count == 0 || _scroller.Offset.Y <= 0 || !_blocks.IsArrangeValid)
        {
            return null;
        }

        var y = _scroller.Offset.Y - _blocks.Margin.Top;
        var top = FirstBlockEndingBelow(y);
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

    /// <summary>Applies a pending position request, else a pending anchor, once the panel is visible and laid out.</summary>
    private void RestorePendingScroll(bool forceLayout = false)
    {
        if ((_pendingPosition is null && _pendingAnchor is null) || VisualRoot is null || !IsEffectivelyVisible)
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
            var bounds = children[Math.Clamp(position.BlockIndex, 0, children.Count - 1)].Bounds;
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
            _scroller.UpdateLayout();
        }
        finally
        {
            _programmaticScroll--;
        }
    }

    private void EnsureLayout()
    {
        if (!_blocks.IsMeasureValid || !_blocks.IsArrangeValid)
        {
            _scroller.UpdateLayout();
        }
    }

    /// <summary>Index of the first block whose bottom is below <paramref name="y"/> (the last block if none).</summary>
    private int FirstBlockEndingBelow(double y)
    {
        var children = _blocks.Children;
        int low = 0, high = children.Count - 1;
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
    /// document cost a second).
    /// </summary>
    /// <param name="Key">The block's <see cref="BlockInfo.Key"/> plus its <see cref="BlockSignature"/>; null when unknown.</param>
    private sealed record RenderedBlock(string? Key, Decorator Slot, DecodedImageCache.Lease Images);

    /// <summary>A block and the scroll offset relative to its top.</summary>
    private readonly record struct Anchor(Control Control, double Offset);
}
