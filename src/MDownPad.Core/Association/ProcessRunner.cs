using System.ComponentModel;
using System.Diagnostics;

namespace MDownPad.Core.Association;

/// <summary>Outcome of a helper process; <paramref name="ExitCode"/> -1 means it could not start or timed out.</summary>
public sealed record ProcessResult(int ExitCode, string StandardOutput);

/// <summary>Runs helper processes; a seam so association code can be tested without real tools.</summary>
public interface IProcessRunner
{
    /// <summary>Runs <paramref name="fileName"/> with <paramref name="arguments"/> and waits up to <paramref name="timeout"/>.</summary>
    ProcessResult Run(
        string fileName,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string>? environment,
        TimeSpan timeout);
}

/// <summary>Starts processes directly (no shell), capturing standard output and discarding standard error.</summary>
public sealed class ProcessRunner : IProcessRunner
{
    private static readonly TimeSpan OutputGrace = TimeSpan.FromMilliseconds(500);

    /// <inheritdoc />
    public ProcessResult Run(
        string fileName,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string>? environment,
        TimeSpan timeout)
    {
        var info = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        if (environment is not null)
        {
            foreach (var (key, value) in environment)
            {
                info.Environment[key] = value;
            }
        }

        try
        {
            using var process = Process.Start(info);
            if (process is null)
            {
                return new ProcessResult(-1, string.Empty);
            }

            var watch = Stopwatch.StartNew();
            var output = process.StandardOutput.ReadToEndAsync();
            // Stderr is redirected only so it cannot reach the console; drain it so the child never blocks.
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeout))
            {
                Kill(process);
                return new ProcessResult(-1, string.Empty);
            }

            // Stdout ends only when every writer closes it: a background grandchild that inherited the pipe can
            // keep it open long after the child exits, so the read gets the time left, but at least a short grace
            // period so a child exiting just before the timeout still has its output read.
            var remaining = timeout - watch.Elapsed;
            var window = remaining > OutputGrace ? remaining : OutputGrace;
            // The wait handle never throws; a faulted read surfaces from GetResult as an IOException below.
            if (!((IAsyncResult)output).AsyncWaitHandle.WaitOne(window))
            {
                return new ProcessResult(-1, string.Empty);
            }

            return new ProcessResult(process.ExitCode, output.GetAwaiter().GetResult());
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException
                                      or PlatformNotSupportedException)
        {
            return new ProcessResult(-1, string.Empty);
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // Already gone.
        }
    }
}
