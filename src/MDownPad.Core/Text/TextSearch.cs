using System.Text.RegularExpressions;

namespace MDownPad.Core.Text;

public sealed record SearchOptions(bool MatchCase, bool WholeWord, bool UseRegex);

public readonly record struct TextMatch(int Start, int Length);

public static class TextSearch
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);

    public static bool TryValidate(string query, SearchOptions o, out string? error)
    {
        try
        {
            _ = Build(query, o);
            error = null;
            return true;
        }
        catch (ArgumentException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// Finds the next (or previous) non-empty match relative to caret offset <paramref name="from"/>,
    /// wrapping around the document. Returns null when there is no match, the query is invalid or the regex times out.
    /// </summary>
    public static TextMatch? FindNext(string text, string query, int from, SearchOptions o, bool backward = false)
    {
        if (query.Length == 0)
        {
            return null;
        }

        from = Math.Clamp(from, 0, text.Length);
        try
        {
            if (backward)
            {
                var matches = FindAll(text, query, o);
                for (var i = matches.Count - 1; i >= 0; i--)
                {
                    if (matches[i].Start + matches[i].Length <= from)
                    {
                        return matches[i];
                    }
                }

                return matches.Count > 0 ? matches[^1] : null;
            }

            var regex = Build(query, o);
            var found = FirstNonEmpty(regex.Match(text, from), int.MaxValue);
            return found ?? FirstNonEmpty(regex.Match(text, 0), from);
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    private static TextMatch? FirstNonEmpty(Match m, int startLimit)
    {
        for (; m.Success && m.Index < startLimit; m = m.NextMatch())
        {
            if (m.Length > 0)
            {
                return new TextMatch(m.Index, m.Length);
            }
        }

        return null;
    }

    /// <summary>All non-empty matches in document order. Zero-length matches are skipped.</summary>
    public static IReadOnlyList<TextMatch> FindAll(string text, string query, SearchOptions o)
    {
        if (query.Length == 0)
        {
            return [];
        }

        try
        {
            var result = new List<TextMatch>();
            foreach (Match m in Build(query, o).Matches(text))
            {
                if (m.Length > 0)
                {
                    result.Add(new TextMatch(m.Index, m.Length));
                }
            }

            return result;
        }
        catch (ArgumentException)
        {
            return [];
        }
        catch (RegexMatchTimeoutException)
        {
            return [];
        }
    }

    /// <summary>
    /// The replacement text for a match; <c>$1</c>-style groups are expanded only in regex mode (plain mode returns
    /// the replacement literally and never null). Returns null in regex mode when the match cannot be reproduced
    /// with full surrounding context, on timeout, or on a regex error; callers should skip such matches.
    /// </summary>
    public static string? ExpandReplacement(string text, TextMatch m, string query, string replacement, SearchOptions o)
    {
        if (!o.UseRegex)
        {
            return replacement;
        }

        try
        {
            var match = Build(query, o).Match(text, Math.Clamp(m.Start, 0, text.Length));
            return match.Success && match.Index == m.Start && match.Length == m.Length ? match.Result(replacement) : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    private static Regex Build(string query, SearchOptions o)
    {
        var pattern = o.UseRegex ? query : Regex.Escape(query);
        if (o.WholeWord)
        {
            pattern = $@"\b(?:{pattern})\b";
        }

        var options = RegexOptions.CultureInvariant;
        if (!o.MatchCase)
        {
            options |= RegexOptions.IgnoreCase;
        }

        return new Regex(pattern, options, Timeout);
    }
}
