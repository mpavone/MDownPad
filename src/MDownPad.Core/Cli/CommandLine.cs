namespace MDownPad.Core.Cli;

/// <summary>What standard input is connected to.</summary>
public enum StdinKind
{
    /// <summary>An interactive terminal: nothing is being piped in.</summary>
    Terminal,

    /// <summary>A pipe or a regular file: Markdown is being passed in.</summary>
    Data,

    /// <summary>Anything else (no input, <c>/dev/null</c>, a socket, a device). A desktop launch gets one of these,
    /// so it must not be taken for piped Markdown.</summary>
    Other,
}

/// <summary>How MDownPad was asked to run.</summary>
public abstract record LaunchPlan;

/// <summary>Open the window. <paramref name="Args"/> are the arguments for it, without any <c>-mode</c> option.</summary>
public sealed record GuiLaunch(IReadOnlyList<string> Args) : LaunchPlan
{
    public bool Equals(GuiLaunch? other) => other is not null && Args.SequenceEqual(other.Args);

    public override int GetHashCode() => Args.Count;
}

/// <summary>Print the files (or standard input) formatted in the console, then exit.</summary>
public sealed record ConsoleLaunch(IReadOnlyList<string> Files, bool ReadStdin) : LaunchPlan
{
    public bool Equals(ConsoleLaunch? other) =>
        other is not null && ReadStdin == other.ReadStdin && Files.SequenceEqual(other.Files);

    public override int GetHashCode() => HashCode.Combine(Files.Count, ReadStdin);
}

/// <summary>Print the help that explains the parameters, then exit with code 0.</summary>
public sealed record HelpRequest : LaunchPlan;

/// <summary>The command line is wrong: print <paramref name="Message"/> and the usage, exit with code 2.</summary>
public sealed record UsageError(string Message) : LaunchPlan;

/// <summary>
/// Decides between the window and console mode. Console mode runs with <c>-mode cmd</c> (also <c>--mode</c>,
/// <c>-mode=cmd</c>), or without any option when Markdown is piped into standard input and no file is named.
/// <c>-mode gui</c> always opens the window. A help option (<c>-h</c>, <c>--help</c>, <c>-?</c>, <c>/?</c>) wins over
/// everything else. <c>--</c> ends the options.
/// </summary>
public static class CommandLine
{
    private static readonly string[] HelpOptions = ["-h", "--help", "-help", "-?", "/?"];

    /// <summary>
    /// The Store edition has no console mode: it always opens the window. The <c>-mode</c> options (with their value)
    /// and the help options are dropped so they are never taken for file names; the first <c>--</c> is dropped and
    /// everything after it is kept as written.
    /// </summary>
    public static GuiLaunch PlanForStore(IReadOnlyList<string> args)
    {
        var files = new List<string>();
        var optionsEnded = false;
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (optionsEnded)
            {
                files.Add(arg);
            }
            else if (arg == "--")
            {
                optionsEnded = true;
            }
            else if (arg is "-mode" or "--mode")
            {
                i++;
            }
            else if (!arg.StartsWith("-mode=", StringComparison.Ordinal)
                     && !arg.StartsWith("--mode=", StringComparison.Ordinal)
                     && !HelpOptions.Contains(arg, StringComparer.OrdinalIgnoreCase))
            {
                files.Add(arg);
            }
        }

        return new GuiLaunch(files);
    }

    public static LaunchPlan Plan(IReadOnlyList<string> args, StdinKind stdin)
    {
        foreach (var arg in args.TakeWhile(a => a != "--"))
        {
            if (HelpOptions.Contains(arg, StringComparer.OrdinalIgnoreCase))
            {
                return new HelpRequest();
            }
        }

        string? mode = null;
        var hasModeOption = false;
        var rest = new List<string>();
        var optionsEnded = false;
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (!optionsEnded && arg == "--")
            {
                optionsEnded = true;
                rest.Add(arg);
                continue;
            }

            if (!optionsEnded && (arg is "-mode" or "--mode"))
            {
                hasModeOption = true;
                mode = i + 1 < args.Count ? args[++i] : null;
                continue;
            }

            if (!optionsEnded && (arg.StartsWith("-mode=", StringComparison.Ordinal)
                                  || arg.StartsWith("--mode=", StringComparison.Ordinal)))
            {
                hasModeOption = true;
                mode = arg[(arg.IndexOf('=') + 1)..];
                continue;
            }

            rest.Add(arg);
        }

        if (hasModeOption && !string.Equals(mode, "cmd", StringComparison.OrdinalIgnoreCase)
                          && !string.Equals(mode, "gui", StringComparison.OrdinalIgnoreCase))
        {
            return new UsageError(string.IsNullOrEmpty(mode)
                ? "-mode needs a value: cmd or gui."
                : $"unknown mode '{mode}': use cmd or gui.");
        }

        // The window keeps receiving its arguments exactly as before when no -mode option was given.
        var files = rest.Where(a => a != "--" && !string.IsNullOrWhiteSpace(a)).ToList();
        if (string.Equals(mode, "gui", StringComparison.OrdinalIgnoreCase))
        {
            return new GuiLaunch(rest.Where(a => a != "--").ToList());
        }

        if (string.Equals(mode, "cmd", StringComparison.OrdinalIgnoreCase))
        {
            if (files.Count > 0)
            {
                return new ConsoleLaunch(files, false);
            }

            return stdin == StdinKind.Terminal
                ? new UsageError("no input: name a Markdown file or pipe one into standard input.")
                : new ConsoleLaunch([], true);
        }

        return files.Count == 0 && stdin == StdinKind.Data ? new ConsoleLaunch([], true) : new GuiLaunch(args.ToList());
    }
}
