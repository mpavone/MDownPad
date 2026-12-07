using System.Text;
using System.Text.RegularExpressions;

namespace MDownPad.Core.Editing;

/// <summary>Formatting that wraps text inside a line: emphasis, strikethrough, inline code, links and images.</summary>
internal static partial class InlineFormatting
{
    /// <summary>A line's Markdown prefix: indentation, quote markers, then a heading or list marker.</summary>
    [GeneratedRegex(@"^[ \t]*(?:>[ \t]?)*[ \t]*(?:#{1,6}[ \t]+|[-*+][ \t]+|\d+[.)][ \t]+)?")]
    private static partial Regex LinePrefix();

    [GeneratedRegex(@"(?<!\*)\*(?!\*)")]
    private static partial Regex LoneAsterisk();

    /// <summary>
    /// Wraps the selected text in <paramref name="marker"/>, or unwraps it when the marker is already there (inside the
    /// selection's ends or just outside them). Each selected line is formatted on its own, after its heading, quote or
    /// list prefix, because Markdown emphasis neither spans paragraphs nor starts before a line's prefix; when every
    /// line is already formatted they are all unwrapped, otherwise the others are wrapped. Surrounding whitespace is
    /// left out, because Markdown does not render emphasis that starts or ends with a space. With nothing selected,
    /// the marker is inserted around <paramref name="placeholder"/>, which ends up selected.
    /// </summary>
    public static TextEdit ToggleWrap(string text, int start, int length, string marker, string placeholder)
    {
        var segments = Segments(text, start, start + length);
        if (segments.Count == 0)
        {
            var (s, _) = TrimWhitespace(text, start, start + length);
            return new TextEdit(s, 0, marker + placeholder + marker, s + marker.Length, placeholder.Length);
        }

        var states = segments.ConvertAll(segment => Analyze(text, segment.Start, segment.End, marker));
        if (states.Count == 1)
        {
            return states[0].Wrapped ? states[0].Unwrap : states[0].Wrap;
        }

        var unwrapAll = states.TrueForAll(state => state.Wrapped);
        var edits = states.Where(state => unwrapAll || !state.Wrapped)
            .Select(state => unwrapAll ? state.Unwrap : state.Wrap)
            .ToList();
        return Combine(text, segments[0].Start, segments[^1].End, edits);
    }

    /// <summary>
    /// <c>[selection](url)</c> (or <c>![selection](url)</c>) with <c>url</c> selected; with nothing selected, a
    /// placeholder label is inserted and selected instead.
    /// </summary>
    public static TextEdit InsertLink(string text, int start, int length, bool image)
    {
        var (s, e) = TrimWhitespace(text, start, start + length);
        var prefix = image ? "![" : "[";
        if (s == e)
        {
            var label = image ? "alt text" : "link text";
            return new TextEdit(s, 0, $"{prefix}{label}](url)", s + prefix.Length, label.Length);
        }

        var selected = text[s..e];
        return new TextEdit(s, e - s, $"{prefix}{selected}](url)", s + prefix.Length + selected.Length + 2, 3);
    }

    /// <summary>The selected text of each line the selection touches, after the line's prefix, trimmed; empty
    /// pieces are left out.</summary>
    private static List<(int Start, int End)> Segments(string text, int start, int end)
    {
        var segments = new List<(int, int)>();
        var lineStart = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;
        while (lineStart <= end && lineStart <= text.Length)
        {
            var newLine = text.IndexOf('\n', lineStart);
            var lineEnd = newLine < 0 ? text.Length : newLine > lineStart && text[newLine - 1] == '\r' ? newLine - 1 : newLine;
            var contentStart = lineStart + LinePrefix().Match(text, lineStart, lineEnd - lineStart).Length;
            var (s, e) = TrimWhitespace(text, Math.Max(start, contentStart), Math.Min(end, lineEnd));
            if (s < e)
            {
                segments.Add((s, e));
            }

            if (newLine < 0)
            {
                break;
            }

            lineStart = newLine + 1;
        }

        return segments;
    }

    private static (int Start, int End) TrimWhitespace(string text, int start, int end)
    {
        while (start < end && char.IsWhiteSpace(text[start]))
        {
            start++;
        }

        while (end > start && char.IsWhiteSpace(text[end - 1]))
        {
            end--;
        }

        return (start, end);
    }

    /// <summary>Whether one piece of text is wrapped in the marker, and the edits that wrap or unwrap it.</summary>
    private readonly record struct Piece(bool Wrapped, TextEdit Wrap, TextEdit Unwrap);

    private static Piece Analyze(string text, int s, int e, string marker) =>
        marker[0] == '*' ? AnalyzeAsterisks(text, s, e, marker.Length) : AnalyzeExact(text, s, e, marker);

    /// <summary>
    /// Bold (<paramref name="width"/> 2) and italic (1) share the asterisk: the runs of asterisks on both sides of the
    /// text decide what is present. Bold is present when both runs have at least two, italic when both are odd
    /// (so <c>***b***</c> is both). A selection that starts and ends with markers but has more of them inside
    /// (<c>**a** and **b**</c>) is not one formatted span: wrapping it formats the whole and drops the inner markers.
    /// </summary>
    private static Piece AnalyzeAsterisks(string text, int s, int e, int width)
    {
        var marker = new string('*', width);
        // Asterisks selected along with the text belong to the runs, not to the text.
        var inner = (Start: s, End: e);
        while (inner.Start < inner.End - 1 && text[inner.Start] == '*' && text[inner.End - 1] == '*')
        {
            inner = (inner.Start + 1, inner.End - 1);
        }

        var content = text[inner.Start..inner.End];
        var selectedEnds = inner.Start > s;
        if (selectedEnds && (width == 2 ? content.Contains("**", StringComparison.Ordinal) : LoneAsterisk().IsMatch(content)))
        {
            var merged = width == 2
                ? text[s..e].Replace("**", "", StringComparison.Ordinal)
                : LoneAsterisk().Replace(text[s..e], "");
            var wrap = new TextEdit(s, e - s, marker + merged + marker, s + width, merged.Length);
            return new Piece(false, wrap, wrap);
        }

        var runStart = inner.Start;
        while (runStart > 0 && text[runStart - 1] == '*')
        {
            runStart--;
        }

        var runEnd = inner.End;
        while (runEnd < text.Length && text[runEnd] == '*')
        {
            runEnd++;
        }

        var before = inner.Start - runStart;
        var after = runEnd - inner.End;
        var present = width == 2 ? before >= 2 && after >= 2 : before % 2 == 1 && after % 2 == 1;

        TextEdit Rewrite(int newBefore, int newAfter) => new(runStart, runEnd - runStart,
            new string('*', newBefore) + content + new string('*', newAfter), runStart + newBefore, content.Length);

        return new Piece(present, Rewrite(before + width, after + width),
            present ? Rewrite(before - width, after - width) : default);
    }

    private static Piece AnalyzeExact(string text, int s, int e, string marker)
    {
        var m = marker.Length;
        var wrap = new TextEdit(s, e - s, marker + text[s..e] + marker, s + m, e - s);
        if (e - s > 2 * m && text.AsSpan(s, m).SequenceEqual(marker) && text.AsSpan(e - m, m).SequenceEqual(marker))
        {
            var inner = text[(s + m)..(e - m)];
            if (inner.Contains(marker, StringComparison.Ordinal))
            {
                var merged = text[s..e].Replace(marker, "", StringComparison.Ordinal);
                var mergedWrap = new TextEdit(s, e - s, marker + merged + marker, s + m, merged.Length);
                return new Piece(false, mergedWrap, mergedWrap);
            }

            return new Piece(true, wrap, new TextEdit(s, e - s, inner, s, inner.Length));
        }

        if (s >= m && e + m <= text.Length && text.AsSpan(s - m, m).SequenceEqual(marker)
            && text.AsSpan(e, m).SequenceEqual(marker))
        {
            return new Piece(true, wrap, new TextEdit(s - m, e - s + 2 * m, text[s..e], s - m, e - s));
        }

        return new Piece(false, wrap, default);
    }

    /// <summary>
    /// One edit made of several non-overlapping edits inside <paramref name="from"/>..<paramref name="to"/> (each may
    /// reach a little outside, over the markers around its piece); the whole changed range ends up selected.
    /// </summary>
    private static TextEdit Combine(string text, int from, int to, List<TextEdit> edits)
    {
        edits.Sort((a, b) => a.Offset.CompareTo(b.Offset));
        var rangeStart = Math.Min(from, edits.Count > 0 ? edits[0].Offset : from);
        var rangeEnd = Math.Max(to, edits.Count > 0 ? edits.Max(edit => edit.Offset + edit.Length) : to);

        var sb = new StringBuilder();
        var pos = rangeStart;
        foreach (var edit in edits)
        {
            sb.Append(text, pos, edit.Offset - pos).Append(edit.Replacement);
            pos = edit.Offset + edit.Length;
        }

        sb.Append(text, pos, rangeEnd - pos);
        return new TextEdit(rangeStart, rangeEnd - rangeStart, sb.ToString(), rangeStart, sb.Length);
    }
}
