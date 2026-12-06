using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using MDownPad.Core.Markdown;

namespace MDownPad.App.Preview;

/// <summary>
/// A selectable text block whose inline links are clickable: a left click that does not select text activates
/// the link under the pointer. Link ranges are character offsets into the block's text layout.
/// </summary>
public sealed class MarkdownTextBlock : SelectableTextBlock
{
    private static Cursor? _handCursor;
    private readonly List<(int Start, int Length, LinkTarget Target)> _links = [];

    public MarkdownTextBlock()
    {
        // A background makes the whole block hit-testable, not only the glyphs, so clicks always arrive.
        Background = Brushes.Transparent;
    }

    /// <summary>Uses the SelectableTextBlock theme (selection brushes, context menu).</summary>
    protected override Type StyleKeyOverride => typeof(SelectableTextBlock);

    public IReadOnlyList<(int Start, int Length, LinkTarget Target)> Links => _links;

    /// <summary>Receives activated links; set by <see cref="InlineBuilder"/> from the render context.</summary>
    public Action<LinkTarget>? LinkActivated { get; set; }

    internal void AddLink(int start, int length, LinkTarget target)
    {
        if (length > 0)
        {
            _links.Add((start, length, target));
        }
    }

    /// <summary>Activates the link covering <paramref name="charIndex"/>; returns false when there is none.</summary>
    internal bool ActivateLinkAt(int charIndex)
    {
        var target = LinkAt(charIndex);
        if (target is null)
        {
            return false;
        }

        LinkActivated?.Invoke(target);
        return true;
    }

    /// <summary>The link under a point in this control's coordinates, or null.</summary>
    internal LinkTarget? GetLinkAt(Point point) => CharIndexAt(point) is { } index ? LinkAt(index) : null;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_links.Count > 0)
        {
            Cursor = GetLinkAt(e.GetPosition(this)) is null ? null : _handCursor ??= new Cursor(StandardCursorType.Hand);
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        Cursor = null;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_links.Count == 0 || e.InitialPressMouseButton != MouseButton.Left || SelectionStart != SelectionEnd)
        {
            return;
        }

        if (CharIndexAt(e.GetPosition(this)) is { } index && ActivateLinkAt(index))
        {
            e.Handled = true;
        }
    }

    private LinkTarget? LinkAt(int charIndex)
    {
        foreach (var (start, length, target) in _links)
        {
            if (charIndex >= start && charIndex < start + length)
            {
                return target;
            }
        }

        return null;
    }

    /// <summary>The character under <paramref name="point"/>, or null when the point is not on text.</summary>
    private int? CharIndexAt(Point point)
    {
        var hit = TextLayout.HitTestPoint(new Point(point.X - Padding.Left, point.Y - Padding.Top));
        return hit.IsInside ? hit.CharacterHit.FirstCharacterIndex : null;
    }
}
