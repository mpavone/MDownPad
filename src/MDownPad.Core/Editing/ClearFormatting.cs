using System.Text;
using System.Text.RegularExpressions;

namespace MDownPad.Core.Editing;

/// <summary>
/// Removes emphasis, strikethrough and inline-code markers inside the selection, and heading, quote and list prefixes
/// from the selected lines (the caret line when nothing is selected). Nothing is lost: link and image syntax and their
/// destinations, autolinks and bare URLs, the contents of code spans and inline math, and every line of a fenced code
/// or math block are left as they are. Markers are removed only around non-space text, and underscores only at word
/// boundaries, so arithmetic (<c>2 * 3</c>) and identifiers (<c>snake_case</c>) are left alone.
/// </summary>
internal static partial class ClearFormatting
{
    private const char FirstPlaceholder = '';

    private static readonly Regex[] InlineMarkers = [Bold(), BoldUnderscore(), Italic(), ItalicUnderscore(), Strikethrough()];

    /// <summary>Text that must come out unchanged: link/image destinations, autolinks, bare URLs, inline math and
    /// code spans (whose backticks alone are removed).</summary>
    [GeneratedRegex(@"\]\([^)\s]*(?:\s+""[^""]*"")?\)|<[A-Za-z][A-Za-z0-9+.\-]*:[^>\s]*>|https?://[^\s<>()\[\]]+|\$[^$\r\n]+\$|`([^`\r\n]+)`")]
    private static partial Regex Protected();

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

    /// <summary>A line that opens or closes a fenced code block (``` or ~~~) or a display-math block ($$).</summary>
    [GeneratedRegex(@"^\s{0,3}(```|~~~|\$\$)")]
    private static partial Regex Fence();

    public static TextEdit Clear(string text, int start, int length)
    {
        var block = LineFormatting.LineBlock.Of(text, start, length);
        var (s, e) = length == 0 ? (block.Start, block.End) : (Math.Max(start, block.Start), Math.Min(start + length, block.End));
        var inFence = FenceOpenBefore(text, block.Start);

        var sb = new StringBuilder();
        var lineStart = block.Start;
        while (true)
        {
            var newLine = text.IndexOf('\n', lineStart);
            var breakStart = newLine < 0 || newLine >= block.End
                ? block.End
                : newLine > lineStart && text[newLine - 1] == '\r' ? newLine - 1 : newLine;
            var line = text[lineStart..breakStart];

            if (Fence().IsMatch(line))
            {
                inFence = !inFence;
                sb.Append(line);
            }
            else if (inFence)
            {
                sb.Append(line);
            }
            else
            {
                // Inline markers only inside the selection; prefixes on the whole line.
                var from = Math.Clamp(s, lineStart, breakStart);
                var to = Math.Clamp(e, lineStart, breakStart);
                var cleared = text[lineStart..from] + ClearInline(text[from..to]) + text[to..breakStart];
                sb.Append(ClearPrefixes(cleared));
            }

            if (breakStart >= block.End)
            {
                break;
            }

            sb.Append(text, breakStart, newLine + 1 - breakStart);
            lineStart = newLine + 1;
        }

        var replacement = sb.ToString();
        return new TextEdit(block.Start, block.End - block.Start, replacement, block.Start, replacement.Length);
    }

    /// <summary>Whether a fenced block opened above <paramref name="offset"/> is still open there.</summary>
    private static bool FenceOpenBefore(string text, int offset)
    {
        var open = false;
        var lineStart = 0;
        while (lineStart < offset)
        {
            var newLine = text.IndexOf('\n', lineStart);
            var lineEnd = newLine < 0 ? text.Length : newLine;
            if (Fence().IsMatch(text.AsSpan(lineStart, lineEnd - lineStart)))
            {
                open = !open;
            }

            if (newLine < 0)
            {
                break;
            }

            lineStart = newLine + 1;
        }

        return open;
    }

    private static string ClearInline(string text)
    {
        // Protected spans are swapped for private-use placeholders, cleared around, then put back.
        var kept = new List<string>();
        var masked = Protected().Replace(text, match =>
        {
            kept.Add(match.Groups[1].Success ? match.Groups[1].Value : match.Value);
            return ((char)(FirstPlaceholder + kept.Count - 1)).ToString();
        });

        foreach (var marker in InlineMarkers)
        {
            masked = marker.Replace(masked, "$1");
        }

        var sb = new StringBuilder(masked.Length);
        foreach (var c in masked)
        {
            var index = c - FirstPlaceholder;
            sb.Append(index >= 0 && index < kept.Count ? kept[index] : c.ToString());
        }

        return sb.ToString();
    }

    private static string ClearPrefixes(string line)
    {
        line = QuotePrefix().Replace(line, "$1", 1);
        line = LineFormatting.HeadingMarker().Replace(line, "$1", 1);
        line = LineFormatting.BulletMarker().Replace(line, "$1", 1);
        return LineFormatting.NumberMarker().Replace(line, "$1", 1);
    }
}
