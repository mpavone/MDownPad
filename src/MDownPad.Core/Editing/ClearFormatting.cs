using System.Text.RegularExpressions;

namespace MDownPad.Core.Editing;

/// <summary>
/// Removes emphasis, strikethrough and inline-code markers inside the selection, and heading, quote and list prefixes
/// from the selected lines (the caret line when nothing is selected). Link and image syntax is kept, so no URL is lost.
/// Markers are removed only around non-space text, and underscores only at word boundaries, so arithmetic
/// (<c>2 * 3</c>) and identifiers (<c>snake_case</c>) are left alone.
/// </summary>
internal static partial class ClearFormatting
{
    private static readonly Regex[] InlineMarkers =
    [
        InlineCode(), Bold(), BoldUnderscore(), Italic(), ItalicUnderscore(), Strikethrough(),
    ];

    [GeneratedRegex(@"`([^`\r\n]+)`")]
    private static partial Regex InlineCode();

    [GeneratedRegex(@"\*\*(?=\S)(.+?)(?<=\S)\*\*")]
    private static partial Regex Bold();

    [GeneratedRegex(@"(?<!\w)__(?=\S)(.+?)(?<=\S)__(?!\w)")]
    private static partial Regex BoldUnderscore();

    [GeneratedRegex(@"\*(?=\S)(.+?)(?<=\S)\*")]
    private static partial Regex Italic();

    [GeneratedRegex(@"(?<!\w)_(?=\S)(.+?)(?<=\S)_(?!\w)")]
    private static partial Regex ItalicUnderscore();

    [GeneratedRegex(@"~~(.+?)~~")]
    private static partial Regex Strikethrough();

    [GeneratedRegex(@"^(\s*)(>\s?)+")]
    private static partial Regex QuotePrefix();

    public static TextEdit Clear(string text, int start, int length)
    {
        var block = LineFormatting.LineBlock.Of(text, start, length);
        var (s, e) = length == 0 ? (block.Start, block.End) : (start, Math.Min(start + length, block.End));
        if (s < block.Start)
        {
            s = block.Start;
        }

        var cleared = text[block.Start..s] + ClearInline(text[s..e]) + text[e..block.End];
        var lines = Regex.Split(cleared, "(\r?\n)");
        for (var i = 0; i < lines.Length; i += 2)
        {
            lines[i] = ClearPrefixes(lines[i]);
        }

        var replacement = string.Concat(lines);
        return new TextEdit(block.Start, block.End - block.Start, replacement, block.Start, replacement.Length);
    }

    private static string ClearInline(string text)
    {
        foreach (var marker in InlineMarkers)
        {
            text = marker.Replace(text, "$1");
        }

        return text;
    }

    private static string ClearPrefixes(string line)
    {
        line = QuotePrefix().Replace(line, "$1", 1);
        line = LineFormatting.HeadingMarker().Replace(line, "$1", 1);
        line = LineFormatting.BulletMarker().Replace(line, "$1", 1);
        return LineFormatting.NumberMarker().Replace(line, "$1", 1);
    }
}
