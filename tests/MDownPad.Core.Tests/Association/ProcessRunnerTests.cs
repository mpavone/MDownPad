using System.Diagnostics;
using MDownPad.Core.Association;

namespace MDownPad.Core.Tests.Association;

public sealed class ProcessRunnerTests
{
    private static readonly TimeSpan Generous = TimeSpan.FromSeconds(10);

    [Fact]
    public void Captures_stdout_and_applies_environment()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only.");

        var result = new ProcessRunner().Run(
            "/bin/sh", ["-c", "echo $FOO"], new Dictionary<string, string> { ["FOO"] = "bar" }, Generous);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("bar\n", result.StandardOutput);
    }

    [Fact]
    public void Times_out_and_kills_the_process()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only.");

        var watch = Stopwatch.StartNew();
        var result = new ProcessRunner().Run("/bin/sleep", ["5"], null, TimeSpan.FromMilliseconds(200));

        Assert.Equal(-1, result.ExitCode);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"took {watch.Elapsed}");
    }

    [Fact]
    public void Grandchild_holding_stdout_open_does_not_block_past_the_timeout()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only.");

        // The shell exits at once, but the background sleep inherits stdout and keeps the pipe open.
        var watch = Stopwatch.StartNew();
        var result = new ProcessRunner().Run("/bin/sh", ["-c", "sleep 5 & echo hi"], null, TimeSpan.FromSeconds(1));

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"took {watch.Elapsed}");
        Assert.Equal(new ProcessResult(-1, string.Empty), result);
    }

    [Fact]
    public void Child_exiting_near_the_timeout_still_gets_a_grace_period_for_stdout()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only.");

        // The shell exits about 0.3 s before the timeout; a grandchild writes and closes stdout 0.35 s after
        // that, inside the 0.5 s grace period but past the timeout itself.
        var result = new ProcessRunner().Run(
            "/bin/sh", ["-c", "(sleep 2.05; echo late) & sleep 1.7"], null, TimeSpan.FromSeconds(2));

        Assert.Equal(new ProcessResult(0, "late\n"), result);
    }

    [Fact]
    public void Missing_file_returns_minus_one()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only.");

        var result = new ProcessRunner().Run("/nonexistent/tool", [], null, Generous);

        Assert.Equal(-1, result.ExitCode);
    }
}
