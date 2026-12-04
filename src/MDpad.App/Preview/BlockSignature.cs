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
        AppendBlock(builder, block);
        return builder.ToString();
    }

    private static void AppendBlock(StringBuilder builder, Block block)
    {
        Append(builder, block);
        if (block is ContainerBlock container)
        {
            foreach (var child in container)
            {
                AppendBlock(builder, child);
            }
        }
        else if (block is LeafBlock { Inline: { } inlines })
        {
            AppendInlines(builder, inlines);
        }
    }

    private static void AppendInlines(StringBuilder builder, ContainerInline container)
    {
        for (var inline = container.FirstChild; inline is not null; inline = inline.NextSibling)
        {
            Append(builder, inline);
            if (inline is ContainerInline child)
            {
                AppendInlines(builder, child);
            }
        }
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
