using MDpad.Core.Markdown;

namespace MDpad.App.Preview;

/// <summary>
/// What block renderers need to know: the document path (for resolving relative links), the callback for
/// activated links, and the container nesting depth.
/// </summary>
public sealed record RenderContext(string? DocumentPath, Action<LinkTarget> OnLinkActivated, int Depth = 0)
{
    /// <summary>
    /// The full Markdown source the blocks were parsed from, used to show a block's source when it cannot be
    /// rendered (Markdig drops paragraph source lines after inline parsing). Optional.
    /// </summary>
    public string? Source { get; init; }

    /// <summary>
    /// Where the block being rendered gets its decoded images from (the preview panel's cache, one lease per
    /// top-level block). Without it, images are decoded afresh. Optional.
    /// </summary>
    internal DecodedImageCache.Lease? Images { get; init; }

    /// <summary>The context for the children of a container block (one level deeper).</summary>
    public RenderContext Nested() => this with { Depth = Depth + 1 };
}
