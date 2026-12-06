using System.Text;
using Markdig.Extensions.DefinitionLists;
using Markdig.Extensions.Footnotes;
using Markdig.Extensions.Mathematics;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Extensions.Yaml;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MDownPad.Core.Markdown;
using MdTable = Markdig.Extensions.Tables.Table;

namespace MDownPad.Core.Cli;

/// <summary>
/// Renders a parsed document as text for a terminal: headings, lists, quotes, code and tables laid out to the
/// width, with terminal styles (bold, italic, colors) when <c>color</c> is true and plain text otherwise.
/// </summary>
public static class ConsoleMarkdownRenderer
{
    private static readonly string[] Bullets = ["•", "◦", "▪"];

    public static string Render(ParsedDocument doc, int width, bool color)
    {
        width = Math.Max(10, width);
        var lines = doc.ParseWarning is null
            ? new Writer(color).Blocks(doc.Ast, width)
            : [doc.ParseWarning, string.Empty, .. doc.Source.Replace("\r\n", "\n").Split('\n')];

        var sb = new StringBuilder();
        foreach (var line in lines)
        {
            sb.Append(line).Append('\n');
        }

        return sb.ToString();
    }

    private sealed class Writer(bool color)
    {
        private int listDepth;

        /// <summary>The blocks of a container, separated by a blank line (or none, in a tight list item).</summary>
        public List<string> Blocks(ContainerBlock container, int width, bool tight = false)
        {
            var lines = new List<string>();
            foreach (var block in container)
            {
                var rendered = Block(block, width);
                if (rendered is null)
                {
                    continue;
                }

                if (lines.Count > 0 && !tight)
                {
                    lines.Add(string.Empty);
                }

                lines.AddRange(rendered);
            }

            return lines;
        }

        private List<string>? Block(Block block, int width) => block switch
        {
            YamlFrontMatterBlock or LinkReferenceDefinitionGroup or LinkReferenceDefinition => null,
            HeadingBlock heading => Heading(heading, width),
            ThematicBreakBlock => [Styled(new Style { Dim = true }, new string('─', width))],
            MathBlock math => MathLines(math), // before CodeBlock: it derives from it
            CodeBlock code => Code(code),
            HtmlBlock html => Lines(html.Lines.ToString()).Select(l => Styled(new Style { Dim = true }, l)).ToList(),
            MdTable table => TableLines(table, width),
            ListBlock list => List(list, width),
            QuoteBlock quote => Quote(quote, width),
            FootnoteGroup group => Footnotes(group, width),
            DefinitionList definitions => Definitions(definitions, width),
            LeafBlock { Inline: not null } leaf => TextWrapper.Wrap(Inlines(leaf.Inline, default), width),
            ContainerBlock container => Blocks(container, width),
            LeafBlock leaf => Lines(leaf.Lines.ToString()),
            _ => null,
        };

        private List<string> Heading(HeadingBlock heading, int width)
        {
            var accent = heading.Level switch { 1 => 96, 2 => 36, _ => 0 };
            var text = heading.Inline is null ? string.Empty : Inlines(heading.Inline, new Style { Bold = true, Fg = accent });
            var lines = TextWrapper.Wrap(text, width);
            if (heading.Level <= 2)
            {
                var rule = heading.Level == 1 ? '═' : '─';
                var length = Math.Min(width, lines.Max(TextWrapper.VisibleWidth));
                lines.Add(Styled(new Style { Fg = accent }, new string(rule, Math.Max(1, length))));
            }

            return lines;
        }

        private List<string> Code(CodeBlock code)
        {
            var style = new Style { Fg = 32 };
            return Lines(code.Lines.ToString()).Select(l => "    " + Styled(style, l.Replace("\t", "    "))).ToList();
        }

        private List<string> MathLines(MathBlock math)
        {
            var style = new Style { Fg = 33 };
            return Lines(math.Lines.ToString()).Select(l => "    " + Styled(style, l.Replace("\t", "    "))).ToList();
        }

        private List<string> List(ListBlock list, int width)
        {
            var bullet = Bullets[Math.Min(listDepth, Bullets.Length - 1)];
            var number = int.TryParse(list.OrderedStart, out var start) ? start : 1;
            var lines = new List<string>();
            listDepth++;
            try
            {
                foreach (var item in list.OfType<ListItemBlock>())
                {
                    string prefix;
                    var task = (item.FirstOrDefault() as ParagraphBlock)?.Inline?.FirstChild as TaskList;
                    if (task is not null)
                    {
                        prefix = task.Checked ? Styled(new Style { Fg = 32 }, "☑") + " " : "☐ ";
                    }
                    else
                    {
                        prefix = list.IsOrdered ? $"{number}{list.OrderedDelimiter} " : bullet + " ";
                    }

                    number++;
                    var indent = TextWrapper.VisibleWidth(prefix);
                    var body = Blocks(item, width - indent, tight: !list.IsLoose);
                    if (lines.Count > 0 && list.IsLoose)
                    {
                        lines.Add(string.Empty);
                    }

                    for (var i = 0; i < body.Count; i++)
                    {
                        lines.Add(i == 0 ? prefix + body[i] : Indented(new string(' ', indent), body[i]));
                    }

                    if (body.Count == 0)
                    {
                        lines.Add(prefix.TrimEnd());
                    }
                }
            }
            finally
            {
                listDepth--;
            }

            return lines;
        }

        private List<string> Quote(QuoteBlock quote, int width)
        {
            var bar = Styled(new Style { Dim = true }, "│");
            return Blocks(quote, width - 2)
                .Select(l => l.Length == 0 ? bar : bar + " " + l)
                .ToList();
        }

        private List<string> Footnotes(FootnoteGroup group, int width)
        {
            var lines = new List<string>();
            foreach (var footnote in group.OfType<Footnote>())
            {
                var prefix = $"[{footnote.Order}] ";
                var body = Blocks(footnote, width - prefix.Length, tight: true);
                for (var i = 0; i < body.Count; i++)
                {
                    lines.Add(i == 0 ? prefix + body[i] : Indented(new string(' ', prefix.Length), body[i]));
                }
            }

            return lines;
        }

        private List<string> Definitions(DefinitionList list, int width)
        {
            var lines = new List<string>();
            foreach (var item in list.OfType<DefinitionItem>())
            {
                if (lines.Count > 0)
                {
                    lines.Add(string.Empty);
                }

                foreach (var block in item)
                {
                    if (block is DefinitionTerm term)
                    {
                        lines.AddRange(TextWrapper.Wrap(Inlines(term.Inline!, new Style { Bold = true }), width));
                    }
                    else if (Block(block, width - 4) is { } body)
                    {
                        lines.AddRange(body.Select(l => Indented("    ", l)));
                    }
                }
            }

            return lines;
        }

        private List<string> TableLines(MdTable table, int width)
        {
            var rows = table.OfType<TableRow>().ToList();
            var columns = rows.Count == 0 ? 0 : rows.Max(r => r.Count);
            if (columns == 0)
            {
                return [];
            }

            var cells = rows
                .Select(r => Enumerable.Range(0, columns)
                    .Select(c => c < r.Count ? CellText((TableCell)r[c], r.IsHeader) : string.Empty)
                    .ToArray())
                .ToList();

            var natural = Enumerable.Range(0, columns)
                .Select(c => Math.Max(1, cells.Max(row => TextWrapper.VisibleWidth(row[c]))))
                .ToArray();
            var widths = FitColumns(natural, width - (3 * columns + 1));

            // Wrapping may leave a column narrower than its share: shrink it to its longest line.
            var wrapped = cells.Select(row => row.Select((text, c) => TextWrapper.Wrap(text, widths[c])).ToArray()).ToList();
            for (var c = 0; c < columns; c++)
            {
                widths[c] = Math.Max(1, wrapped.Max(row => row[c].Max(TextWrapper.VisibleWidth)));
            }

            var border = new Style { Dim = true };
            string Rule(char left, char middle, char right) =>
                Styled(border, left + string.Join(middle, widths.Select(w => new string('─', w + 2))) + right);

            var lines = new List<string> { Rule('┌', '┬', '┐') };
            var bar = Styled(border, "│");
            for (var r = 0; r < rows.Count; r++)
            {
                var height = wrapped[r].Max(cell => cell.Count);
                for (var k = 0; k < height; k++)
                {
                    var sb = new StringBuilder(bar);
                    for (var c = 0; c < columns; c++)
                    {
                        var text = k < wrapped[r][c].Count ? wrapped[r][c][k] : string.Empty;
                        var align = c < table.ColumnDefinitions.Count ? Align(table.ColumnDefinitions[c].Alignment) : Alignment.Left;
                        sb.Append(' ').Append(TextWrapper.Pad(text, widths[c], align)).Append(' ').Append(bar);
                    }

                    lines.Add(sb.ToString());
                }

                if (rows[r].IsHeader && r + 1 < rows.Count && !rows[r + 1].IsHeader)
                {
                    lines.Add(Rule('├', '┼', '┤'));
                }
            }

            lines.Add(Rule('└', '┴', '┘'));
            return lines;
        }

        private string CellText(TableCell cell, bool header)
        {
            var style = new Style { Bold = header };
            var parts = cell.OfType<LeafBlock>().Where(b => b.Inline is not null).Select(b => Inlines(b.Inline!, style));
            return string.Join(" ", parts);
        }

        private static Alignment Align(TableColumnAlign? align) => align switch
        {
            TableColumnAlign.Center => Alignment.Center,
            TableColumnAlign.Right => Alignment.Right,
            _ => Alignment.Left,
        };

        /// <summary>Column widths that fit <paramref name="available"/>: narrow columns keep their width, the wide
        /// ones share what is left equally.</summary>
        private static int[] FitColumns(int[] natural, int available)
        {
            var widths = (int[])natural.Clone();
            if (natural.Sum() <= available)
            {
                return widths;
            }

            var open = Enumerable.Range(0, natural.Length).ToList();
            var left = Math.Max(open.Count, available);
            bool changed;
            do
            {
                changed = false;
                var share = left / open.Count;
                foreach (var c in open.ToList().Where(c => natural[c] <= share))
                {
                    left -= natural[c];
                    open.Remove(c);
                    changed = true;
                }
            }
            while (changed && open.Count > 0);

            for (var i = 0; i < open.Count; i++)
            {
                widths[open[i]] = Math.Max(1, left / open.Count + (i < left % open.Count ? 1 : 0));
            }

            return widths;
        }

        private string Inlines(ContainerInline container, Style style)
        {
            var sb = new StringBuilder();
            if (!style.IsPlain && color)
            {
                sb.Append(style.Sgr());
            }

            Append(sb, container, style);
            if (!style.IsPlain && color)
            {
                sb.Append(TextWrapper.Reset);
            }

            return sb.ToString();
        }

        private void Append(StringBuilder sb, ContainerInline container, Style style)
        {
            for (var inline = container.FirstChild; inline is not null; inline = inline.NextSibling)
            {
                switch (inline)
                {
                    case LiteralInline literal:
                        sb.Append(literal.Content.ToString());
                        break;
                    case CodeInline code:
                        Span(sb, style, style with { Fg = 33 }, color ? code.Content : "`" + code.Content + "`");
                        break;
                    case MathInline math:
                        var fence = new string('$', math.DelimiterCount);
                        Span(sb, style, style with { Fg = 33 }, fence + math.Content + fence);
                        break;
                    case LineBreakInline lineBreak:
                        sb.Append(lineBreak.IsHard ? '\n' : ' ');
                        break;
                    case TaskList:
                        break; // shown as the item's check box
                    case HtmlEntityInline entity:
                        sb.Append(entity.Transcoded.ToString());
                        break;
                    case HtmlInline html:
                        sb.Append(html.Tag);
                        break;
                    case AutolinkInline auto:
                        Span(sb, style, style with { Underline = true, Fg = 34 }, auto.Url);
                        break;
                    case FootnoteLink { IsBackLink: true }:
                        break;
                    case FootnoteLink note:
                        sb.Append('[').Append(note.Footnote.Order).Append(']');
                        break;
                    case LinkInline { IsImage: true } image:
                        sb.Append("[image: ");
                        Append(sb, image, style);
                        sb.Append(']');
                        break;
                    case LinkInline link:
                        Link(sb, link, style);
                        break;
                    case EmphasisInline emphasis:
                        var inner = emphasis.DelimiterChar == '~'
                            ? style with { Strike = true }
                            : emphasis.DelimiterCount >= 2 ? style with { Bold = true } : style with { Italic = true };
                        Switch(sb, style, inner);
                        Append(sb, emphasis, inner);
                        Switch(sb, inner, style);
                        break;
                    case LinkDelimiterInline unmatched: // a '[' that opens no link
                        sb.Append(unmatched.ToLiteral());
                        Append(sb, unmatched, style);
                        break;
                    case ContainerInline child:
                        Append(sb, child, style);
                        break;
                }
            }
        }

        private void Link(StringBuilder sb, LinkInline link, Style style)
        {
            var linkStyle = style with { Underline = true, Fg = 34 };
            Switch(sb, style, linkStyle);
            var textStart = sb.Length;
            Append(sb, link, linkStyle);
            var text = sb.ToString(textStart, sb.Length - textStart);
            Switch(sb, linkStyle, style);

            var url = link.Url ?? string.Empty;
            var shown = url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ? url[7..] : url;
            if (!link.IsAutoLink && url.Length > 0 && text != url && text != shown)
            {
                sb.Append(' ');
                Span(sb, style, style with { Dim = true }, "(" + url + ")");
            }

        }

        private void Span(StringBuilder sb, Style outer, Style inner, string text)
        {
            Switch(sb, outer, inner);
            sb.Append(text);
            Switch(sb, inner, outer);
        }

        private void Switch(StringBuilder sb, Style from, Style to)
        {
            if (color && from != to)
            {
                sb.Append(to.Sgr());
            }
        }

        private string Styled(Style style, string text) =>
            color && !style.IsPlain && text.Length > 0 ? style.Sgr() + text + TextWrapper.Reset : text;

        private static string Indented(string indent, string line) => line.Length == 0 ? string.Empty : indent + line;

        private static List<string> Lines(string text)
        {
            var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
            while (lines.Count > 0 && lines[^1].Length == 0)
            {
                lines.RemoveAt(lines.Count - 1);
            }

            return lines;
        }
    }

    /// <summary>A whole terminal style; <see cref="Sgr"/> states all of it, starting with a reset.</summary>
    private readonly record struct Style(bool Bold, bool Dim, bool Italic, bool Underline, bool Strike, int Fg)
    {
        public bool IsPlain => this == default;

        public string Sgr()
        {
            var sb = new StringBuilder("\e[0");
            if (Bold) sb.Append(";1");
            if (Dim) sb.Append(";2");
            if (Italic) sb.Append(";3");
            if (Underline) sb.Append(";4");
            if (Strike) sb.Append(";9");
            if (Fg != 0) sb.Append(';').Append(Fg);
            return sb.Append('m').ToString();
        }
    }
}
