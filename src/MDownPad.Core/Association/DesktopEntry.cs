using System.Text;

namespace MDownPad.Core.Association;

/// <summary>Builds and reads MDownPad's own freedesktop desktop entry.</summary>
public static class DesktopEntry
{
    /// <summary>File name of MDownPad's desktop entry; differs from the README's hand-made <c>mdownpad.desktop</c>.</summary>
    public const string DesktopId = "io.github.mdownpad.MDownPad.desktop";

    /// <summary>Icon theme name of MDownPad's icon.</summary>
    public const string IconName = "io.github.mdownpad.MDownPad";

    /// <summary>
    /// Encodes <paramref name="exePath"/> as it appears in the file's Exec value. Two levels apply, per the
    /// Desktop Entry spec: the Exec quoting rule (double quotes, with <c>"</c>, <c>`</c>, <c>$</c> and <c>\</c>
    /// backslash-escaped), then the string-value rule (every backslash doubled). <c>%</c> is doubled.
    /// </summary>
    public static string QuoteExec(string exePath)
    {
        var builder = new StringBuilder(exePath.Length + 2).Append('"');
        foreach (var c in exePath)
        {
            switch (c)
            {
                case '"' or '`' or '$':
                    builder.Append(@"\\").Append(c);
                    break;
                case '\\':
                    builder.Append(@"\\\\");
                    break;
                case '%':
                    builder.Append("%%");
                    break;
                default:
                    builder.Append(c);
                    break;
            }
        }

        return builder.Append('"').ToString();
    }

    /// <summary>The X11 WM_CLASS of MDownPad's windows (set in Program.cs); docks such as GNOME's match it to this
    /// desktop file through <c>StartupWMClass</c> to show MDownPad's icon, since they no longer use window icons.</summary>
    public const string WindowClass = "mdownpad";

    /// <summary>The full desktop file text for <paramref name="exePath"/>, with <c>\n</c> line endings.</summary>
    public static string Build(string exePath) =>
        "[Desktop Entry]\n" +
        "Type=Application\n" +
        "Name=MDownPad\n" +
        $"Exec={QuoteExec(exePath)} %F\n" +
        $"Icon={IconName}\n" +
        "MimeType=text/markdown;text/x-markdown;\n" +
        "Categories=Utility;TextEditor;\n" +
        "Terminal=false\n" +
        $"StartupWMClass={WindowClass}\n";

    /// <summary>Unquotes the first token of the first <c>Exec=</c> line; null when absent or malformed.</summary>
    public static string? ReadExecPath(string desktopFileText)
    {
        var line = (desktopFileText ?? string.Empty)
            .Split('\n')
            .Select(l => l.TrimEnd('\r').TrimStart())
            .FirstOrDefault(l => l.StartsWith("Exec=", StringComparison.Ordinal));
        if (line is null)
        {
            return null;
        }

        var value = UnescapeString(line["Exec=".Length..].Trim());
        if (value.Length == 0)
        {
            return null;
        }

        var token = new StringBuilder();
        if (value[0] == '"')
        {
            var closed = false;
            for (var i = 1; i < value.Length; i++)
            {
                var c = value[i];
                if (c == '\\' && i + 1 < value.Length)
                {
                    token.Append(value[++i]);
                }
                else if (c == '"')
                {
                    closed = true;
                    break;
                }
                else
                {
                    token.Append(c);
                }
            }

            if (!closed)
            {
                return null;
            }
        }
        else
        {
            token.Append(value.Split(' ', 2)[0]);
        }

        var path = token.ToString().Replace("%%", "%", StringComparison.Ordinal);
        return path.Length == 0 ? null : path;
    }

    // String-value escapes: \s, \n, \t, \r and \\. Unknown escapes are kept as written.
    private static string UnescapeString(string value)
    {
        var builder = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] != '\\' || i + 1 == value.Length)
            {
                builder.Append(value[i]);
                continue;
            }

            var next = value[++i];
            switch (next)
            {
                case 's': builder.Append(' '); break;
                case 'n': builder.Append('\n'); break;
                case 't': builder.Append('\t'); break;
                case 'r': builder.Append('\r'); break;
                case '\\': builder.Append('\\'); break;
                default: builder.Append('\\').Append(next); break;
            }
        }

        return builder.ToString();
    }
}

/// <summary>The XDG locations and environment the Linux association works with.</summary>
public sealed record LinuxDesktopPaths(
    string DataHome,
    string ConfigHome,
    IReadOnlyList<string> CurrentDesktops,
    string? SearchPath)
{
    /// <summary>Applies the XDG base-directory rules: relative <c>XDG_*_HOME</c> values are ignored.</summary>
    public static LinuxDesktopPaths FromEnvironment(Func<string, string?> getEnv, string homeDir)
    {
        static string? Absolute(string? value) => value is not null && value.StartsWith('/') ? value : null;
        // Linux paths: joined with '/' whatever the host, as ToolLocator does (Path.Combine would use '\' on Windows).
        string UnderHome(string relative) => homeDir.TrimEnd('/') + "/" + relative;

        var desktops = (getEnv("XDG_CURRENT_DESKTOP") ?? string.Empty)
            .Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return new LinuxDesktopPaths(
            Absolute(getEnv("XDG_DATA_HOME")) ?? UnderHome(".local/share"),
            Absolute(getEnv("XDG_CONFIG_HOME")) ?? UnderHome(".config"),
            desktops,
            getEnv("PATH"));
    }
}
