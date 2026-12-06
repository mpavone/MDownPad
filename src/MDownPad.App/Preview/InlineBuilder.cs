using System.Globalization;
using System.Text;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Markdig.Extensions.Footnotes;
using Markdig.Extensions.Mathematics;
using Markdig.Extensions.TaskLists;
using Markdig.Syntax.Inlines;
using MDownPad.App.Preview.BlockRenderers;
using MDownPad.Core.Markdown;
using MarkdigInline = Markdig.Syntax.Inlines.Inline;

namespace MDownPad.App.Preview;

/// <summary>Turns a Markdig inline tree into styled Avalonia runs inside a <see cref="MarkdownTextBlock"/>.</summary>
public static class InlineBuilder
{
    /// <summary>
    /// How many characters a <see cref="LineBreak"/> occupies in the text layout (it emits
    /// the platform newline); measured once so link offsets match hit-testing on every OS.
    /// </summary>
    private static readonly Lazy<int> LineBreakLength =
        new(() => new InlineCollection { new LineBreak() }.Text?.Length ?? 1);

    /// <summary>An embedded control (<see cref="InlineUIContainer"/>) occupies one position in the text layout.</summary>
    private const int EmbeddedControlLength = 1;

    public static void Build(ContainerInline? inlines, MarkdownTextBlock target, RenderContext ctx)
    {
        target.LinkActivated = ctx.OnLinkActivated;
        if (inlines is not null)
        {
            new Builder(target, ctx).AddChildren(inlines, default);
        }
    }

    private readonly record struct RunStyle(
        bool Italic,
        bool Bold,
        bool Strikethrough,
        bool Underline,
        bool Code,
        bool Link,
        bool Mark,
        bool ImagePlaceholder,
        BaselineAlignment? Baseline);

    private sealed class Builder(MarkdownTextBlock target, RenderContext ctx)
    {
        private readonly InlineCollection _inlines = target.Inlines ??= [];
        private int _offset;

        /// <summary>Set after a task-list marker so the space that separated it from the item text is dropped.</summary>
        private bool _trimLeadingSpace;

        public void AddChildren(ContainerInline container, RunStyle style)
        {
            for (var child = container.FirstChild; child is not null; child = child.NextSibling)
            {
                Add(child, style);
            }
        }

        private void Add(MarkdigInline inline, RunStyle style)
        {
            switch (inline)
            {
                case LiteralInline literal:
                    Emit(literal.Content.ToString(), style);
                    break;
                case CodeInline code:
                    Emit(code.Content, style with { Code = true });
                    break;
                case LineBreakInline lineBreak when lineBreak.IsHard:
                    _inlines.Add(new LineBreak());
                    _offset += LineBreakLength.Value;
                    break;
                case LineBreakInline:
                    Emit(" ", style);
                    break;
                case HtmlInline html:
                    Emit(html.Tag, style);
                    break;
                case HtmlEntityInline entity:
                    Emit(entity.Transcoded.ToString(), style);
                    break;
                case AutolinkInline autolink:
                    AddLink(autolink.IsEmail ? "mailto:" + autolink.Url : autolink.Url, style, s => Emit(autolink.Url, s));
                    break;
                case LinkInline { IsImage: true } image:
                    AddImage(image, style);
                    break;
                case LinkInline link:
                    AddLink(link.Url ?? string.Empty, style, s => AddChildren(link, s));
                    break;
                case EmphasisInline emphasis:
                    AddChildren(emphasis, Apply(emphasis, style));
                    break;
                case ContainerInline container:
                    AddChildren(container, style);
                    break;
                case TaskList:
                    // The list item shows a check box instead; the "[ ]" text is not repeated.
                    _trimLeadingSpace = true;
                    break;
                case MathInline math:
                    // Centred on the line so tall formulas (fractions) do not stand above the text.
                    AddEmbedded(MathRenderer.CreateInline(math.Content.ToString()), BaselineAlignment.Center);
                    break;
                case FootnoteLink { IsBackLink: true } backLink:
                    Emit(" ", style);
                    AddLink("#fnref:" + backLink.Index.ToString(CultureInfo.InvariantCulture), style, s => Emit("↩", s));
                    break;
                case FootnoteLink reference:
                    var order = reference.Footnote.Order.ToString(CultureInfo.InvariantCulture);
                    AddLink("#fn:" + order, style with { Baseline = BaselineAlignment.Superscript }, s => Emit(order, s));
                    AddAnchor("fnref:" + reference.Index.ToString(CultureInfo.InvariantCulture));
                    break;
                default:
                    // An inline type without dedicated rendering keeps its literal source so no text disappears.
                    Emit(SourceOf(inline), style);
                    break;
            }
        }

        private string SourceOf(MarkdigInline inline) =>
            ctx.Source is { } source && inline.Span.Start >= 0 && inline.Span.End >= inline.Span.Start
            && inline.Span.End < source.Length
                ? source.Substring(inline.Span.Start, inline.Span.Length)
                : string.Empty;

        /// <summary>An image as an embedded control, else placeholder text with the alt text and URL (or, for an
        /// allowed remote image, its load state).</summary>
        private void AddImage(LinkInline image, RunStyle style)
        {
            var url = image.Url ?? string.Empty;
            if (ImageInlineRenderer.TryCreate(url, ctx) is { } control)
            {
                AddEmbedded(control);
            }
            else
            {
                Emit(ImageInlineRenderer.PlaceholderText(AltText(image), url, ctx), style with { ImagePlaceholder = true });
            }
        }

        /// <summary>A zero-size marker carrying an anchor id, so in-document links can scroll to this spot.</summary>
        private void AddAnchor(string id)
        {
            var marker = new Panel { Width = 0, Height = 0 };
            PreviewProperties.SetAnchorId(marker, id);
            AddEmbedded(marker);
        }

        private void AddEmbedded(Control control, BaselineAlignment baseline = BaselineAlignment.Baseline)
        {
            _trimLeadingSpace = false;
            _inlines.Add(new InlineUIContainer(control) { BaselineAlignment = baseline });
            _offset += EmbeddedControlLength;
        }

        private static string AltText(ContainerInline container)
        {
            var builder = new StringBuilder();
            AppendAltText(container, builder);
            return builder.ToString();
        }

        private static void AppendAltText(ContainerInline container, StringBuilder builder)
        {
            for (var child = container.FirstChild; child is not null; child = child.NextSibling)
            {
                switch (child)
                {
                    case LiteralInline literal:
                        builder.Append(literal.Content.AsSpan());
                        break;
                    case CodeInline code:
                        builder.Append(code.Content);
                        break;
                    case MathInline math:
                        var fence = new string('$', math.DelimiterCount);
                        builder.Append(fence).Append(math.Content.AsSpan()).Append(fence);
                        break;
                    case HtmlEntityInline entity:
                        builder.Append(entity.Transcoded.AsSpan());
                        break;
                    case LineBreakInline:
                        builder.Append(' ');
                        break;
                    case ContainerInline nested:
                        AppendAltText(nested, builder);
                        break;
                }
            }
        }

        private static RunStyle Apply(EmphasisInline emphasis, RunStyle style) =>
            (emphasis.DelimiterChar, emphasis.DelimiterCount) switch
            {
                ('*' or '_', 1) => style with { Italic = true },
                ('*' or '_', _) => style with { Bold = true },
                ('~', 1) => style with { Baseline = BaselineAlignment.Subscript },
                ('~', _) => style with { Strikethrough = true },
                ('^', _) => style with { Baseline = BaselineAlignment.Superscript },
                ('+', _) => style with { Underline = true },
                ('=', _) => style with { Mark = true },
                _ => style,
            };

        /// <summary>Resolves the URL; actionable links become recorded, link-styled ranges, others plain text.</summary>
        private void AddLink(string url, RunStyle style, Action<RunStyle> addContent)
        {
            var linkTarget = LinkResolver.Resolve(url, ctx.DocumentPath);
            if (linkTarget is LinkTarget.Unsupported)
            {
                addContent(style);
                return;
            }

            var start = _offset;
            addContent(style with { Link = true });
            target.AddLink(start, _offset - start, linkTarget);
        }

        private void Emit(string text, RunStyle style)
        {
            if (_trimLeadingSpace)
            {
                _trimLeadingSpace = false;
                text = text.TrimStart(' ');
            }

            if (text.Length == 0)
            {
                return;
            }

            var run = new Run(text);
            if (style.Italic)
            {
                run.FontStyle = FontStyle.Italic;
            }

            if (style.Bold)
            {
                run.FontWeight = FontWeight.Bold;
            }

            if (style.Baseline is { } baseline)
            {
                run.BaselineAlignment = baseline;
            }

            if (style.Strikethrough || style.Underline || style.Link)
            {
                var decorations = new TextDecorationCollection();
                if (style.Strikethrough)
                {
                    decorations.AddRange(TextDecorations.Strikethrough);
                }

                if (style.Underline || style.Link)
                {
                    decorations.AddRange(TextDecorations.Underline);
                }

                run.TextDecorations = decorations;
            }

            if (style.Code)
            {
                run.Classes.Add("md-code-inline");
                run.FontFamily = MarkdownRenderer.MonospaceFont;
            }

            if (style.Link)
            {
                run.Classes.Add("md-link");
            }

            if (style.Mark)
            {
                run.Classes.Add("md-mark");
            }

            if (style.ImagePlaceholder)
            {
                run.Classes.Add("md-image-placeholder");
            }

            _inlines.Add(run);
            _offset += text.Length;
        }
    }
}
