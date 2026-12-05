using System.Text;
using MDpad.Core.Markdown;
using MDpad.Core.Text;

namespace MDpad.Core.Cli;

/// <summary>The console MDpad prints to in console mode.</summary>
public interface IConsoleIo
{
    /// <summary>Line width in characters.</summary>
    int Width { get; }

    /// <summary>True when terminal styles (colors, bold) may be written.</summary>
    bool Color { get; }

    byte[] ReadStandardInput();

    void Write(string text);

    void WriteError(string text);
}

/// <summary>Console mode: prints Markdown formatted for reading in a terminal.</summary>
public static class ConsoleRunner
{
    public const string Usage =
        "Usage:\n" +
        "  mdpad -mode cmd FILE...         print Markdown files formatted in the console\n" +
        "  command | mdpad [-mode cmd]     print Markdown read from standard input\n" +
        "  mdpad [-mode gui] [FILE...]     open the files in the window\n";

    /// <returns>The exit code: 0, 1 when a file could not be read, 2 for a wrong command line.</returns>
    public static int Run(LaunchPlan plan, IConsoleIo console)
    {
        switch (plan)
        {
            case UsageError error:
                console.WriteError($"mdpad: {error.Message}\n{Usage}");
                return 2;
            case ConsoleLaunch { ReadStdin: true }:
                console.Write(Render(console.ReadStandardInput(), console));
                return 0;
            case ConsoleLaunch launch:
                return PrintFiles(launch.Files, console);
            default:
                throw new ArgumentException("Not a console plan.", nameof(plan));
        }
    }

    private static int PrintFiles(IReadOnlyList<string> files, IConsoleIo console)
    {
        var code = 0;
        var printed = 0;
        foreach (var file in files)
        {
            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
                                          or NotSupportedException)
            {
                console.WriteError($"mdpad: cannot read {file}: {e.Message}\n");
                code = 1;
                continue;
            }

            var sb = new StringBuilder();
            if (printed > 0)
            {
                sb.Append('\n');
            }

            if (files.Count > 1)
            {
                var header = $"── {Clean(Path.GetFileName(file))} ──";
                sb.Append(console.Color ? $"\e[0;1m{header}\e[0m" : header).Append("\n\n");
            }

            sb.Append(Render(bytes, console));
            console.Write(sb.ToString());
            printed++;
        }

        return code;
    }

    private static string Render(byte[] bytes, IConsoleIo console)
    {
        var text = Clean(TextCodec.Decode(bytes).Text);
        return ConsoleMarkdownRenderer.Render(ParsedDocument.Parse(text), console.Width, console.Color);
    }

    /// <summary>Drops control characters (except tab and line breaks), so a document cannot send its own escape
    /// sequences to the terminal.</summary>
    internal static string Clean(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c is '\t' or '\n' or '\r' || !char.IsControl(c))
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }
}
