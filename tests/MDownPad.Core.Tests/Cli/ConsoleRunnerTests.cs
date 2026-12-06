using System.Text;
using MDownPad.Core.Cli;

namespace MDownPad.Core.Tests.Cli;

public sealed class ConsoleRunnerTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("mdownpad-cli-").FullName;

    public void Dispose() => Directory.Delete(dir, true);

    private sealed class FakeConsole(byte[]? stdin = null) : IConsoleIo
    {
        public StringBuilder Out { get; } = new();

        public StringBuilder Err { get; } = new();

        public int Width => 40;

        public bool Color => false;

        public byte[] ReadStandardInput() => stdin ?? [];

        public void Write(string text) => Out.Append(text);

        public void WriteError(string text) => Err.Append(text);
    }

    private string File(string name, string text)
    {
        var path = Path.Combine(dir, name);
        System.IO.File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public void File_IsPrintedFormatted()
    {
        var console = new FakeConsole();

        var code = ConsoleRunner.Run(new ConsoleLaunch([File("a.md", "# A\n\ntext")], false), console);

        Assert.Equal(0, code);
        Assert.Equal("A\n═\n\ntext\n", console.Out.ToString());
        Assert.Empty(console.Err.ToString());
    }

    [Fact]
    public void StandardInput_IsDecodedLikeAFile()
    {
        var console = new FakeConsole([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("caffè **forte**")]);

        var code = ConsoleRunner.Run(new ConsoleLaunch([], true), console);

        Assert.Equal(0, code);
        Assert.Equal("caffè forte\n", console.Out.ToString());
    }

    [Fact]
    public void SeveralFiles_EachGetsItsNameAsAHeader()
    {
        var console = new FakeConsole();

        ConsoleRunner.Run(new ConsoleLaunch([File("a.md", "x"), File("b.md", "y")], false), console);

        Assert.Equal("── a.md ──\n\nx\n\n── b.md ──\n\ny\n", console.Out.ToString());
    }

    [Fact]
    public void MissingFile_IsReported_TheOthersArePrinted_AndTheExitCodeIsOne()
    {
        var console = new FakeConsole();
        var missing = Path.Combine(dir, "none.md");

        var code = ConsoleRunner.Run(new ConsoleLaunch([missing, File("b.md", "y")], false), console);

        Assert.Equal(1, code);
        Assert.Contains("── b.md ──\n\ny\n", console.Out.ToString());
        Assert.StartsWith($"mdownpad: cannot read {missing}: ", console.Err.ToString());
    }

    [Fact]
    public void EscapeSequencesInTheDocument_NeverReachTheTerminal()
    {
        var console = new FakeConsole(Encoding.UTF8.GetBytes("a\e]0;title\a\e[2Jb\u009bc"));

        ConsoleRunner.Run(new ConsoleLaunch([], true), console);

        Assert.Equal("a]0;title[2Jbc\n", console.Out.ToString());
    }

    [Fact]
    public void UsageError_IsPrinted_WithExitCodeTwo()
    {
        var console = new FakeConsole();

        var code = ConsoleRunner.Run(new UsageError("bad"), console);

        Assert.Equal(2, code);
        Assert.Equal("mdownpad: bad\n" + ConsoleRunner.Usage, console.Err.ToString());
    }

    [Fact]
    public void Help_IsPrintedToStandardOutput_WithExitCodeZero()
    {
        var console = new FakeConsole();

        var code = ConsoleRunner.Run(new HelpRequest(), console);

        Assert.Equal(0, code);
        Assert.Equal(ConsoleRunner.Help, console.Out.ToString());
        Assert.Empty(console.Err.ToString());
    }

    [Fact]
    public void Help_ExplainsEveryParameter_AndTheExitCodes()
    {
        var help = ConsoleRunner.Help;

        Assert.StartsWith($"MDownPad {MDownPad.Core.AppInfo.Version}", help);
        foreach (var part in new[] { "-mode cmd", "-mode gui", "--help", "-h", "/?", "--", "NO_COLOR", "COLUMNS",
                     "Exit codes", "0 ", "1 ", "2 " })
        {
            Assert.Contains(part, help);
        }

        Assert.All(help.Split('\n'), line => Assert.True(line.Length <= 80, $"line longer than 80: {line}"));
    }

    [Fact]
    public void Usage_PointsToTheHelp() => Assert.Contains("mdownpad --help", ConsoleRunner.Usage);
}
