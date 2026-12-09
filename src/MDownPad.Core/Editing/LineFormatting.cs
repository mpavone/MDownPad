using System.Text;
using System.Text.RegularExpressions;

namespace MDownPad.Core.Editing;

/// <summary>The line prefixes the toolbar toggles.</summary>
internal enum LinePrefix
{
    Quote,
    Bulleted,
    Numbered,
}

/// <summary>
/// Formatting that prefixes whole lines: quotes, lists and headings. The affected lines are every line the selection
/// touches (the caret line when nothing is selected); their own line breaks are kept.
/// </summary>
internal static partial class LineFormatting
{
    [GeneratedRegex(@"^\s*>")]
    private static partial Regex QuotePattern();

    [GeneratedRegex(@"^(\s*)> ?")]
    private static partial Regex QuoteMarker();

    [GeneratedRegex(@"^(\s*)[-*+](\s+|$)")]
    internal static partial Regex BulletMarker();

    [GeneratedRegex(@"^(\s*)\d+[.)](\s+|$)")]
    internal static partial Regex NumberMarker();

    [GeneratedRegex(@"^(\s*)(#{1,6})(\s+|$)")]
    internal static partial Regex HeadingMarker();

    public static TextEdit TogglePrefix(string text, int start, int length, LinePrefix kind)
    {
        var block = LineBlock.Of(text, start, length);
        var all = block.AllNonBlank(line => kind switch
        {
            LinePrefix.Quote => QuotePattern().IsMatch(line),
            LinePrefix.Bulleted => BulletMarker().IsMatch(line),
            _ => NumberMarker().IsMatch(line),
        });

        var number = 0;
        return block.Transform(start, length, (line, blank) =>
        {
            if (kind == LinePrefix.Quote)
            {
                if (all)
                {
                    return QuoteMarker().Replace(line, "$1", 1);
                }

                return blank && block.IsMultiLine ? ">" : Indent(line) + "> " + line[Indent(line).Length..];
            }

            if (blank && block.IsMultiLine)
            {
                return line;
            }

            var marker = kind == LinePrefix.Bulleted ? BulletMarker() : NumberMarker();
            if (all)
            {
                return marker.Replace(line, "$1", 1);
            }

            var bare = NumberMarker().Replace(BulletMarker().Replace(line, "$1", 1), "$1", 1);
            var indent = Indent(bare);
            var prefix = kind == LinePrefix.Bulleted ? "- " : $"{++number}. ";
            return indent + prefix + bare[indent.Length..];
        });
    }

    public static TextEdit ToggleHeading(string text, int start, int length, int level)
    {
        var block = LineBlock.Of(text, start, length);
        var all = block.AllNonBlank(line => HeadingMarker().Match(line) is { Success: true } m && m.Groups[2].Length == level);

        return block.Transform(start, length, (line, blank) =>
        {
            if (blank && block.IsMultiLine)
            {
                return line;
            }

            var bare = HeadingMarker().Replace(line, "$1", 1);
            if (all)
            {
                return bare;
            }

            var indent = Indent(bare);
            return indent + new string('#', level) + " " + bare[indent.Length..];
        });
    }

    private static string Indent(string line)
    {
        var i = 0;
        while (i < line.Length && line[i] is ' ' or '\t')
        {
            i++;
        }

        return line[..i];
    }

    /// <summary>The whole lines a selection touches, each with the line break that follows it.</summary>
    internal sealed class LineBlock
    {
        private readonly List<(string Content, string Break)> _lines;

        private LineBlock(int start, int end, List<(string Content, string Break)> lines)
        {
            Start = start;
            End = end;
            _lines = lines;
        }

        /// <summary>Offset of the first line's start.</summary>
        public int Start { get; }

        /// <summary>Offset of the last line's end, before its line break.</summary>
        public int End { get; }

        public bool IsMultiLine => _lines.Count > 1;

        public IReadOnlyList<string> Lines => _lines.ConvertAll(l => l.Content);

        public static LineBlock Of(string text, int start, int length)
        {
            var end = start + length;
            // A selection that ends right after a line break does not touch the next line.
            if (length > 0 && text[end - 1] == '\n')
            {
                end--;
                if (end > start && text[end - 1] == '\r')
                {
                    end--;
                }
            }

            var first = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;
            var last = text.IndexOf('\n', end);
            last = last < 0 ? text.Length : last > 0 && text[last - 1] == '\r' ? last - 1 : last;
            if (last < first)
            {
                last = first;
            }

            var lines = new List<(string, string)>();
            var pos = first;
            while (true)
            {
                var nl = text.IndexOf('\n', pos);
                if (nl < 0 || nl >= last)
                {
                    lines.Add((text[pos..last], ""));
                    break;
                }

                var contentEnd = nl > pos && text[nl - 1] == '\r' ? nl - 1 : nl;
                lines.Add((text[pos..contentEnd], text[contentEnd..(nl + 1)]));
                pos = nl + 1;
            }

            return new LineBlock(first, last, lines);
        }

        /// <summary>True when every non-blank line matches; false when there is none.</summary>
        public bool AllNonBlank(Func<string, bool> predicate)
        {
            var nonBlank = _lines.Where(l => !string.IsNullOrWhiteSpace(l.Content)).ToList();
            return nonBlank.Count > 0 && nonBlank.All(l => predicate(l.Content));
        }

        /// <summary>
        /// Replaces every line with <paramref name="map"/>(content, isBlank). With nothing selected on a single line the
        /// caret goes to that line's end; otherwise the whole block is selected.
        /// </summary>
        public TextEdit Transform(int start, int length, Func<string, bool, string> map)
        {
            var sb = new StringBuilder();
            foreach (var (content, lineBreak) in _lines)
            {
                sb.Append(map(content, string.IsNullOrWhiteSpace(content))).Append(lineBreak);
            }

            var replacement = sb.ToString();
            return length == 0 && !IsMultiLine
                ? new TextEdit(Start, End - Start, replacement, Start + replacement.Length, 0)
                : new TextEdit(Start, End - Start, replacement, Start, replacement.Length);
        }
    }
}
