namespace MDownPad.Core.Editing;

/// <summary>Formatting that wraps text inside a line: emphasis, strikethrough, inline code, links and images.</summary>
internal static class InlineFormatting
{
    /// <summary>
    /// Wraps the selection in <paramref name="marker"/>, or unwraps it when the marker is already there (inside the
    /// selection's ends or just outside them). Surrounding whitespace is left out of the selection first, because
    /// Markdown does not render emphasis that starts or ends with a space. With nothing selected, the marker is
    /// inserted around <paramref name="placeholder"/>, which ends up selected.
    /// </summary>
    public static TextEdit ToggleWrap(string text, int start, int length, string marker, string placeholder)
    {
        var (s, e) = TrimWhitespace(text, start, start + length);
        if (s == e)
        {
            return new TextEdit(s, 0, marker + placeholder + marker, s + marker.Length, placeholder.Length);
        }

        return marker[0] == '*' ? ToggleAsterisks(text, s, e, marker.Length) : ToggleExact(text, s, e, marker);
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

    /// <summary>
    /// Bold (<paramref name="width"/> 2) and italic (1) share the asterisk: the runs of asterisks on both sides of the
    /// text decide what is present. Bold is present when both runs have at least two, italic when both are odd
    /// (so <c>***b***</c> is both).
    /// </summary>
    private static TextEdit ToggleAsterisks(string text, int s, int e, int width)
    {
        // Asterisks selected along with the text belong to the runs, not to the text.
        var inner = (Start: s, End: e);
        while (inner.Start < inner.End - 1 && text[inner.Start] == '*' && text[inner.End - 1] == '*')
        {
            inner = (inner.Start + 1, inner.End - 1);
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
        var newBefore = present ? before - width : before + width;
        var newAfter = present ? after - width : after + width;

        var content = text[inner.Start..inner.End];
        var replacement = new string('*', newBefore) + content + new string('*', newAfter);
        return new TextEdit(runStart, runEnd - runStart, replacement, runStart + newBefore, content.Length);
    }

    private static TextEdit ToggleExact(string text, int s, int e, string marker)
    {
        var m = marker.Length;
        if (e - s > 2 * m && text.AsSpan(s, m).SequenceEqual(marker) && text.AsSpan(e - m, m).SequenceEqual(marker))
        {
            return new TextEdit(s, e - s, text[(s + m)..(e - m)], s, e - s - 2 * m);
        }

        if (s >= m && e + m <= text.Length && text.AsSpan(s - m, m).SequenceEqual(marker)
            && text.AsSpan(e, m).SequenceEqual(marker))
        {
            return new TextEdit(s - m, e - s + 2 * m, text[s..e], s - m, e - s);
        }

        return new TextEdit(s, e - s, marker + text[s..e] + marker, s + m, e - s);
    }
}
