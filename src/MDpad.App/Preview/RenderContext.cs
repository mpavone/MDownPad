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

    /// <summary>The context for the children of a container block (one level deeper).</summary>
    public RenderContext Nested() => this with { Depth = Depth + 1 };
}
