using System.Globalization;
using System.Text;
using Markdig.Extensions.Footnotes;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace MDpad.App.Preview;

/// <summary>
/// What a top-level block's rendering takes from the rest of the document: heading ids (duplicate suffixes),
/// resolved link and image targets (reference definitions), and footnote numbers. Two blocks with the same source
/// render the same only when their signatures are equal too.
/// </summary>
internal static class BlockSignature
{
    private const char Separator = '\u001f';

    /// <summary>The signature of <paramref name="block"/>; empty when nothing in it depends on other blocks.</summary>
    public static string Compute(Block block)
    {
        var builder = new StringBuilder();
        Visit(block, item =>
        {
            Append(builder, item);
            return false;
        });
        return builder.ToString();
    }

    /// <summary>
    /// Visits <paramref name="block"/>, its descendant blocks and their inlines in document order, stopping as soon
    /// as <paramref name="visit"/> returns true. Returns whether it stopped early.
    /// </summary>
    public static bool Visit(Block block, Func<MarkdownObject, bool> visit)
    {
        if (visit(block))
        {
            return true;
        }

        if (block is ContainerBlock container)
        {
            foreach (var child in container)
            {
                if (Visit(child, visit))
                {
                    return true;
                }
            }
        }
        else if (block is LeafBlock { Inline: { } inlines })
        {
            return VisitInlines(inlines, visit);
        }

        return false;
    }

    private static bool VisitInlines(ContainerInline container, Func<MarkdownObject, bool> visit)
    {
        for (var inline = container.FirstChild; inline is not null; inline = inline.NextSibling)
        {
            if (visit(inline) || (inline is ContainerInline child && VisitInlines(child, visit)))
            {
                return true;
            }
        }

        return false;
    }

    private static void Append(StringBuilder builder, MarkdownObject item)
    {
        switch (item)
        {
            case HeadingBlock heading:
                builder.Append('H').Append(heading.TryGetAttributes()?.Id).Append(Separator);
                break;
            case FootnoteLink link:
                builder.Append('F').Append(Number(link.Footnote?.Order)).Append(link.IsBackLink ? 'b' : 'r')
                    .Append(Number(link.Index)).Append(Separator);
                break;
            case LinkInline link:
                builder.Append(link.IsImage ? 'I' : 'L').Append(link.Url).Append(Separator).Append(link.Title)
                    .Append(Separator);
                break;
            case Footnote footnote:
                builder.Append('N').Append(Number(footnote.Order)).Append(Separator);
                break;
        }
    }

    private static string Number(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "-";
}
