using MDownPad.Core.Cli;

namespace MDownPad.Core.Tests.Cli;

public sealed class CommandLineTests
{
    private static LaunchPlan Plan(StdinKind stdin, params string[] args) => CommandLine.Plan(args, stdin);

    [Fact]
    public void NoArguments_TerminalStdin_StartsTheWindow() =>
        Assert.Equal(new GuiLaunch([]), Plan(StdinKind.Terminal));

    [Fact]
    public void Files_StartTheWindowWithTheSameArguments()
    {
        var plan = Assert.IsType<GuiLaunch>(Plan(StdinKind.Terminal, "a.md", "b.md"));
        Assert.Equal(["a.md", "b.md"], plan.Args);
    }

    [Theory]
    [InlineData("-mode", "cmd")]
    [InlineData("--mode", "cmd")]
    [InlineData("-mode", "CMD")]
    [InlineData("-mode=cmd")]
    [InlineData("--mode=cmd")]
    public void ModeCmd_WithFile_PrintsTheFile(params string[] mode)
    {
        var plan = Assert.IsType<ConsoleLaunch>(Plan(StdinKind.Terminal, [.. mode, "a.md"]));
        Assert.Equal(["a.md"], plan.Files);
        Assert.False(plan.ReadStdin);
    }

    [Fact]
    public void ModeCmd_AfterTheFiles_IsRecognizedToo()
    {
        var plan = Assert.IsType<ConsoleLaunch>(Plan(StdinKind.Terminal, "a.md", "b.md", "-mode", "cmd"));
        Assert.Equal(["a.md", "b.md"], plan.Files);
    }

    [Theory]
    [InlineData(StdinKind.Data)]
    [InlineData(StdinKind.Other)]
    public void ModeCmd_NoFile_ReadsStandardInput(StdinKind stdin)
    {
        var plan = Assert.IsType<ConsoleLaunch>(Plan(stdin, "-mode", "cmd"));
        Assert.Empty(plan.Files);
        Assert.True(plan.ReadStdin);
    }

    [Fact]
    public void ModeCmd_NoFile_StdinIsTheTerminal_IsAnError() =>
        Assert.IsType<UsageError>(Plan(StdinKind.Terminal, "-mode", "cmd"));

    [Fact]
    public void NoMode_PipedInput_NoFile_PrintsStandardInput() =>
        Assert.Equal(new ConsoleLaunch([], true), Plan(StdinKind.Data));

    [Fact]
    public void NoMode_PipedInput_WithFile_StartsTheWindow() =>
        Assert.IsType<GuiLaunch>(Plan(StdinKind.Data, "a.md"));

    [Fact]
    public void NoMode_StdinNeitherPipeNorFile_StartsTheWindow() =>
        // A desktop launch may give /dev/null or a socket as standard input: that is no Markdown to print.
        Assert.IsType<GuiLaunch>(Plan(StdinKind.Other));

    [Fact]
    public void ModeGui_ForcesTheWindow_AndIsRemovedFromItsArguments()
    {
        var plan = Assert.IsType<GuiLaunch>(Plan(StdinKind.Data, "-mode", "gui", "a.md"));
        Assert.Equal(["a.md"], plan.Args);
    }

    [Fact]
    public void ModeGui_NoFile_PipedInput_StillStartsTheWindow() =>
        Assert.Equal(new GuiLaunch([]), Plan(StdinKind.Data, "--mode=gui"));

    [Theory]
    [InlineData("-mode")]
    [InlineData("-mode", "web")]
    [InlineData("--mode=")]
    public void Mode_MissingOrUnknownValue_IsAnError(params string[] args) =>
        Assert.IsType<UsageError>(Plan(StdinKind.Terminal, args));

    [Fact]
    public void DoubleDash_EndsOptions_SoAFileMayBeNamedLikeOne()
    {
        var plan = Assert.IsType<ConsoleLaunch>(Plan(StdinKind.Terminal, "-mode", "cmd", "--", "-mode"));
        Assert.Equal(["-mode"], plan.Files);
    }

    [Fact]
    public void BlankArguments_AreNotFiles()
    {
        var plan = Assert.IsType<ConsoleLaunch>(Plan(StdinKind.Data, "-mode", "cmd", " "));
        Assert.Empty(plan.Files);
        Assert.True(plan.ReadStdin);
    }

    [Theory]
    [InlineData("-h")]
    [InlineData("--help")]
    [InlineData("-?")]
    [InlineData("/?")]
    [InlineData("-help")]
    [InlineData("--HELP")]
    public void HelpOption_AsksForHelp(string option) =>
        Assert.IsType<HelpRequest>(Plan(StdinKind.Terminal, option));

    [Theory]
    [InlineData(StdinKind.Terminal, "a.md", "--help")]
    [InlineData(StdinKind.Data, "-mode", "cmd", "-h")]
    [InlineData(StdinKind.Terminal, "-mode", "gui", "-h")]
    [InlineData(StdinKind.Terminal, "-mode", "nonsense", "--help")]
    [InlineData(StdinKind.Terminal, "--help", "-mode")]
    public void HelpOption_WinsOverEverythingElse(StdinKind stdin, params string[] args) =>
        Assert.IsType<HelpRequest>(Plan(stdin, args));

    [Fact]
    public void HelpOption_AfterDoubleDash_IsAFileName()
    {
        var plan = Assert.IsType<ConsoleLaunch>(Plan(StdinKind.Terminal, "-mode", "cmd", "--", "--help"));
        Assert.Equal(["--help"], plan.Files);
    }

    [Theory]
    [InlineData("-mode", "cmd", "a.md")]
    [InlineData("--mode", "gui", "a.md")]
    [InlineData("-mode=cmd", "a.md")]
    [InlineData("--mode=gui", "a.md")]
    [InlineData("a.md", "-mode")]
    [InlineData("-mode", "nonsense", "a.md")]
    public void PlanForStore_DropsModeOptions(params string[] args) =>
        Assert.Equal(["a.md"], CommandLine.PlanForStore(args).Args);

    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    [InlineData("-?")]
    [InlineData("/?")]
    [InlineData("-help")]
    public void PlanForStore_DropsHelpOptions(string option) =>
        Assert.Empty(CommandLine.PlanForStore([option]).Args);

    [Fact]
    public void PlanForStore_DoubleDash_KeepsWhatFollowsAsFiles() =>
        Assert.Equal(["--help", "-mode"], CommandLine.PlanForStore(["--", "--help", "-mode"]).Args);

    [Fact]
    public void PlanForStore_KeepsOtherArguments() =>
        Assert.Equal(["a.md", "b.md"], CommandLine.PlanForStore(["a.md", "b.md"]).Args);
}
