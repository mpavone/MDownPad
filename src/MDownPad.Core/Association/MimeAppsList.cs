namespace MDownPad.Core.Association;

/// <summary>
/// Minimal lossless editor for freedesktop <c>mimeapps.list</c> files. Raw lines and their
/// terminators are kept, so anything not explicitly edited round-trips byte for byte.
/// </summary>
public sealed class MimeAppsList
{
    public const string DefaultSection = "Default Applications";
    public const string AddedSection = "Added Associations";

    private sealed class Line(string text, string terminator)
    {
        public string Text { get; set; } = text;
        public string Terminator { get; set; } = terminator;
    }

    private readonly List<Line> _lines;
    private readonly string _newline;

    private MimeAppsList(List<Line> lines, string newline)
    {
        _lines = lines;
        _newline = newline;
    }

    public static MimeAppsList Parse(string text)
    {
        text ??= "";
        var lines = new List<Line>();
        int crlf = 0, lf = 0, start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '\n') continue;
            var crPrefixed = i > start && text[i - 1] == '\r';
            var textEnd = crPrefixed ? i - 1 : i;
            lines.Add(new Line(text[start..textEnd], crPrefixed ? "\r\n" : "\n"));
            if (crPrefixed) crlf++; else lf++;
            start = i + 1;
        }
        if (start < text.Length) lines.Add(new Line(text[start..], ""));
        return new MimeAppsList(lines, crlf > lf ? "\r\n" : "\n");
    }

    public string? Get(string section, string key)
    {
        var (start, end) = FindSection(section);
        if (start < 0) return null;
        for (var i = start + 1; i < end; i++)
            if (TryKeyValue(_lines[i].Text, out var k, out var v) && k == key) return v;
        return null;
    }

    public void Set(string section, string key, string value)
    {
        var (start, end) = FindSection(section);
        if (start < 0)
        {
            AppendSection(section, key, value);
            return;
        }

        for (var i = start + 1; i < end; i++)
        {
            if (TryKeyValue(_lines[i].Text, out var k, out _) && k == key)
            {
                _lines[i].Text = $"{key}={value}";
                return;
            }
        }

        // Insert after the last non-blank line of the section, keeping trailing blank separators.
        var at = start;
        for (var i = start + 1; i < end; i++)
            if (_lines[i].Text.Trim().Length > 0) at = i;
        EnsureTerminator(at);
        _lines.Insert(at + 1, new Line($"{key}={value}", _newline));
    }

    public void Remove(string section, string key)
    {
        var (start, end) = FindSection(section);
        if (start < 0) return;
        for (var i = end - 1; i > start; i--)
            if (TryKeyValue(_lines[i].Text, out var k, out _) && k == key) _lines.RemoveAt(i);
    }

    public void RemoveDesktopId(string section, string key, string desktopId)
    {
        var (start, end) = FindSection(section);
        if (start < 0) return;
        for (var i = end - 1; i > start; i--)
        {
            if (!TryKeyValue(_lines[i].Text, out var k, out var v) || k != key) continue;
            var ids = v.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (!ids.Contains(desktopId)) continue;
            var kept = ids.Where(id => id != desktopId).ToArray();
            if (kept.Length == 0) _lines.RemoveAt(i);
            else _lines[i].Text = $"{key}={string.Join(';', kept)};";
        }
    }

    public override string ToString() =>
        string.Concat(_lines.Select(l => l.Text + l.Terminator));

    private void AppendSection(string section, string key, string value)
    {
        if (_lines.Count > 0)
        {
            EnsureTerminator(_lines.Count - 1);
            if (_lines[^1].Text.Trim().Length > 0) _lines.Add(new Line("", _newline));
        }
        _lines.Add(new Line($"[{section}]", _newline));
        _lines.Add(new Line($"{key}={value}", _newline));
    }

    private void EnsureTerminator(int index)
    {
        if (_lines[index].Terminator.Length == 0) _lines[index].Terminator = _newline;
    }

    // Returns the header index and the exclusive end of the first section with this exact name.
    private (int Start, int End) FindSection(string section)
    {
        var header = $"[{section}]";
        for (var i = 0; i < _lines.Count; i++)
        {
            if (_lines[i].Text.Trim() != header) continue;
            var end = i + 1;
            while (end < _lines.Count && !IsHeader(_lines[end].Text)) end++;
            return (i, end);
        }
        return (-1, -1);
    }

    private static bool IsHeader(string text)
    {
        var t = text.Trim();
        return t.Length > 1 && t[0] == '[' && t[^1] == ']';
    }

    private static bool TryKeyValue(string text, out string key, out string value)
    {
        key = value = "";
        var t = text.TrimStart();
        if (t.Length == 0 || t[0] == '#' || t[0] == ';' || t[0] == '[') return false;
        var eq = t.IndexOf('=');
        if (eq <= 0) return false;
        key = t[..eq].Trim();
        value = t[(eq + 1)..].Trim();
        return key.Length > 0;
    }
}
