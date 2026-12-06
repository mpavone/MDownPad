namespace MDownPad.Core.Text;

public enum LineEndingStyle
{
    None,
    Lf,
    CrLf,
    Mixed,
}

public static class LineEndings
{
    public static LineEndingStyle Detect(string text)
    {
        var (crLf, lf) = Count(text);
        if (crLf == 0 && lf == 0)
        {
            return LineEndingStyle.None;
        }

        if (lf == 0)
        {
            return LineEndingStyle.CrLf;
        }

        return crLf == 0 ? LineEndingStyle.Lf : LineEndingStyle.Mixed;
    }

    /// <summary>
    /// Returns the newline sequence used most often in the text. Ties (including text without newlines)
    /// fall back to <paramref name="platformDefault"/>.
    /// </summary>
    public static string DominantNewLine(string text, string platformDefault)
    {
        var (crLf, lf) = Count(text);
        if (crLf == lf)
        {
            return platformDefault;
        }

        return crLf > lf ? "\r\n" : "\n";
    }

    public static string DisplayName(LineEndingStyle style) => style switch
    {
        LineEndingStyle.None => "",
        LineEndingStyle.Lf => "LF",
        LineEndingStyle.CrLf => "CRLF",
        LineEndingStyle.Mixed => "Mixed",
        _ => throw new ArgumentOutOfRangeException(nameof(style)),
    };

    private static (int CrLf, int Lf) Count(string text)
    {
        var crLf = 0;
        var lf = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '\n')
            {
                continue;
            }

            if (i > 0 && text[i - 1] == '\r')
            {
                crLf++;
            }
            else
            {
                lf++;
            }
        }

        return (crLf, lf);
    }
}
