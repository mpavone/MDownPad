using System.Globalization;
using Markdig.Extensions.Footnotes;
using Markdig.Renderers.Html;
using Markdig.Syntax;

namespace MDownPad.App.Preview;

/// <summary>
/// The anchor ids the renderer puts on a block's controls (<see cref="PreviewProperties.AnchorIdProperty"/>), read
/// from the Markdown AST, so a block can be found before it is rendered.
/// </summary>
internal static class AnchorIds
{
    /// <summary>Whether the rendered <paramref name="block"/> carries the anchor <paramref name="id"/>.</summary>
    public static bool Contains(Block block, string id) => BlockSignature.Visit(block, item => item switch
    {
        HeadingBlock heading => heading.TryGetAttributes()?.Id == id,
        Footnote footnote => id == "fn:" + footnote.Order.ToString(CultureInfo.InvariantCulture),
        FootnoteLink { IsBackLink: false } link => id == "fnref:" + link.Index.ToString(CultureInfo.InvariantCulture),
        _ => false,
    });
}
