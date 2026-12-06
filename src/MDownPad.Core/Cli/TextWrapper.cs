using System.Text;

namespace MDownPad.Core.Cli;

public enum Alignment
{
    Left,
    Center,
    Right,
}

/// <summary>
/// Word wrapping and padding for text that may contain SGR escapes (<c>ESC [ ... m</c>). Every escape the renderer
/// writes states the whole style (it starts with <c>0</c>), so the style in force is simply the last escape seen.
/// </summary>
public static class TextWrapper
{
    public const string Reset = "\e[0m";

    /// <summary>Characters shown, not counting escapes; a surrogate pair counts once.</summary>
    public static int VisibleWidth(string text)
    {
        var width = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var escapeEnd = EscapeEnd(text, i);
            if (escapeEnd > i)
            {
                i = escapeEnd - 1;
            }
            else if (!char.IsLowSurrogate(text[i]))
            {
                width++;
            }
        }

        return width;
    }

    /// <summary>Wraps between words to at most <paramref name="width"/> visible characters; '\n' forces a break and
    /// a longer word is split. A style open at a break is closed there and reopened on the next line.</summary>
    public static List<string> Wrap(string text, int width)
    {
        width = Math.Max(1, width);
        var lines = new List<string>();
        var active = Reset;
        foreach (var paragraph in text.Split('\n'))
        {
            var line = new StringBuilder(LineStart(active));
            var lineWidth = 0;
            var pendingSpace = false;
            foreach (var word in Words(paragraph))
            {
                var wordWidth = VisibleWidth(word);
                if (wordWidth > 0 && lineWidth > 0 && lineWidth + (pendingSpace ? 1 : 0) + wordWidth > width)
                {
                    lines.Add(line + LineEnd(active));
                    line.Clear().Append(LineStart(active));
                    lineWidth = 0;
                    pendingSpace = false;
                }

                if (word.Length == 0)
                {
                    pendingSpace = lineWidth > 0;
                    continue;
                }

                if (pendingSpace)
                {
                    line.Append(' ');
                    lineWidth++;
                    pendingSpace = false;
                }

                // A word that does not fit on a line of its own is split.
                var i = 0;
                while (i < word.Length)
                {
                    var escapeEnd = EscapeEnd(word, i);
                    if (escapeEnd > i)
                    {
                        active = word[i..escapeEnd];
                        line.Append(active);
                        i = escapeEnd;
                        continue;
                    }

                    if (lineWidth == width)
                    {
                        lines.Add(line + LineEnd(active));
                        line.Clear().Append(LineStart(active));
                        lineWidth = 0;
                    }

                    var length = char.IsHighSurrogate(word[i]) && i + 1 < word.Length ? 2 : 1;
                    line.Append(word, i, length);
                    lineWidth++;
                    i += length;
                }
            }

            lines.Add(line.ToString());
            if (active != Reset)
            {
                lines[^1] += Reset;
            }
        }

        return lines;
    }

    /// <summary>Pads <paramref name="text"/> with spaces to <paramref name="width"/> visible characters.</summary>
    public static string Pad(string text, int width, Alignment alignment)
    {
        var missing = Math.Max(0, width - VisibleWidth(text));
        return alignment switch
        {
            Alignment.Right => new string(' ', missing) + text,
            Alignment.Center => new string(' ', missing / 2) + text + new string(' ', missing - missing / 2),
            _ => text + new string(' ', missing),
        };
    }

    private static string LineStart(string active) => active == Reset ? string.Empty : active;

    private static string LineEnd(string active) => active == Reset ? string.Empty : Reset;

    /// <summary>The words of a line, with an empty string for each run of spaces.</summary>
    private static IEnumerable<string> Words(string line)
    {
        var start = 0;
        var i = 0;
        while (i < line.Length)
        {
            if (line[i] == ' ')
            {
                if (i > start)
                {
                    yield return line[start..i];
                }

                while (i < line.Length && line[i] == ' ')
                {
                    i++;
                }

                yield return string.Empty;
                start = i;
            }
            else
            {
                i++;
            }
        }

        if (i > start)
        {
            yield return line[start..i];
        }
    }

    /// <summary>The index just past an SGR escape starting at <paramref name="i"/>, or <paramref name="i"/>.</summary>
    private static int EscapeEnd(string text, int i)
    {
        if (text[i] != '\e' || i + 1 >= text.Length || text[i + 1] != '[')
        {
            return i;
        }

        var j = i + 2;
        while (j < text.Length && (char.IsAsciiDigit(text[j]) || text[j] == ';'))
        {
            j++;
        }

        return j < text.Length && text[j] == 'm' ? j + 1 : i;
    }
}
