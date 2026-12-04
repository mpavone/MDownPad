using Avalonia.Controls.Documents;
using Avalonia.Media;
using Markdig.Syntax.Inlines;
using MDpad.Core.Markdown;
using MarkdigInline = Markdig.Syntax.Inlines.Inline;

namespace MDpad.App.Preview;

/// <summary>Turns a Markdig inline tree into styled Avalonia runs inside a <see cref="MarkdownTextBlock"/>.</summary>
public static class InlineBuilder
{
    /// <summary>
    /// How many characters a <see cref="LineBreak"/> occupies in the text layout (it emits
    /// the platform newline); measured once so link offsets match hit-testing on every OS.
    /// </summary>
    private static readonly Lazy<int> LineBreakLength =
        new(() => new InlineCollection { new LineBreak() }.Text?.Length ?? 1);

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
        BaselineAlignment? Baseline);

    private sealed class Builder(MarkdownTextBlock target, RenderContext ctx)
    {
        private readonly InlineCollection _inlines = target.Inlines ??= [];
        private int _offset;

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
                    // Images get real rendering in a later task; until then their alt text stands in.
                    AddChildren(image, style);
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

            _inlines.Add(run);
            _offset += text.Length;
        }
    }
}
