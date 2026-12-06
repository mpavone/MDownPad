using System.IO.Pipes;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using MDownPad.App.Services;
using MDownPad.App.Tests.Fakes;
using MDownPad.App.ViewModels;
using MDownPad.Core.Files;
using MDownPad.Core.Ipc;
using MDownPad.Core.Settings;

namespace MDownPad.App.Tests;

public sealed class StartupTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private readonly string _dir = Directory.CreateTempSubdirectory("mdownpad-startup-").FullName;
    private readonly List<IAsyncDisposable> _servers = [];

    public void Dispose()
    {
        foreach (var server in _servers)
        {
            server.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public async Task HandOff_NoPrimary_ReturnsFalse()
    {
        Assert.False(await Startup.TryHandOffAsync([Write("a.md")], NewPipeName()));
    }

    [Fact]
    public async Task HandOff_WithPrimary_ForwardsPathsAndReturnsTrue()
    {
        var name = NewPipeName();
        var received = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        Serve(InstanceChannel.TryStartServer(name, paths => received.TrySetResult(paths)));
        var absolute = Write("a.md");

        Assert.True(await Startup.TryHandOffAsync(["", "  ", absolute, "relative.md"], name));

        var paths = await received.Task.WaitAsync(Wait, TestContext.Current.CancellationToken);
        Assert.Equal([absolute, Path.GetFullPath("relative.md")], paths);
    }

    [Fact]
    public void PrepareArgs_DropsBlankArgsAndMakesPathsFull() =>
        Assert.Equal(
            [Path.GetFullPath("x.md"), Path.Combine(_dir, "y.md")],
            Startup.PrepareArgs(["x.md", " ", "", "bad\0.md", Path.Combine(_dir, "y.md")]));

    [Fact]
    public void PipeNameForCurrentUser_IsDerivedFromTheUser()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        var expected = Startup.PipeNameFor(
            OperatingSystem.IsWindows(), Environment.UserDomainName, Environment.UserName, process.SessionId);

        Assert.Equal(expected, Startup.PipeNameForCurrentUser());
        Assert.NotEqual(InstanceChannel.PipeName(Environment.UserName + "-other"), Startup.PipeNameForCurrentUser());
    }

    [Fact]
    public void PipeNameFor_Windows_DiffersPerSessionAndUser()
    {
        var name = Startup.PipeNameFor(windows: true, "CORP", "ann", sessionId: 1);

        Assert.Equal(InstanceChannel.PipeName(@"CORP\ann\session-1"), name);
        Assert.NotEqual(name, Startup.PipeNameFor(windows: true, "CORP", "ann", sessionId: 2));
        Assert.NotEqual(name, Startup.PipeNameFor(windows: true, "CORP", "bob", sessionId: 1));
    }

    [Fact]
    public void PipeNameFor_Unix_IsTheUserName()
    {
        Assert.Equal(InstanceChannel.PipeName("ann"), Startup.PipeNameFor(windows: false, "host", "ann", sessionId: 7));
    }

    [Fact]
    public async Task Elect_ServerStartThrows_RunsWithoutIpcAndReportsError()
    {
        var errors = new List<Exception>();

        var election = await Startup.ElectAsync(
            [], NewPipeName(), _ => { }, errors.Add, (_, _) => throw new ArgumentOutOfRangeException("path"));

        Assert.False(election.HandedOff);
        Assert.Null(election.Server);
        Assert.IsType<ArgumentOutOfRangeException>(Assert.Single(errors));
    }

    [Fact]
    public async Task Elect_UnusablePipeName_RunsWithoutIpc()
    {
        // E.g. a long TMPDIR pushes the Unix socket path over its length limit.
        var election = await Startup.ElectAsync([Write("a.md")], new string('x', 300), _ => { }, _ => { });

        Assert.False(election.HandedOff);
        Assert.Null(election.Server);
    }

    [Fact]
    public async Task StopServer_LaterHandOffsAreNotAcknowledged()
    {
        var name = NewPipeName();
        var server = InstanceChannel.TryStartServer(name, _ => { });
        Assert.NotNull(server);

        Startup.StopServer(server);
        Startup.StopServer(null);

        Assert.False(await Startup.TryHandOffAsync([Write("a.md")], name));
    }

    [AvaloniaFact]
    public async Task StopServerWithLastWindow_StopsOnlyWhenTheLastWindowIsRemoved()
    {
        var name = NewPipeName();
        var server = InstanceChannel.TryStartServer(name, _ => { });
        Assert.NotNull(server);
        _servers.Add(server);
        var (workspace, _) = NewWorkspace();
        var first = workspace.CreateWindow();
        var second = workspace.CreateWindow();
        var stops = 0;
        Startup.StopServerWithLastWindow(workspace, () =>
        {
            stops++;
            Startup.StopServer(server);
        });

        workspace.RemoveWindow(first);
        Assert.Equal(0, stops);
        Assert.True(await Startup.TryHandOffAsync([], name));

        workspace.RemoveWindow(second);
        Assert.Equal(1, stops);
        Assert.False(await Startup.TryHandOffAsync([], name));
    }

    [AvaloniaFact]
    public void OpenForwarded_NoWindow_CreatesWindowWithEmptyTabAndActivatesIt()
    {
        var (workspace, activated) = NewWorkspace();

        Startup.OpenForwarded(workspace, []);

        var window = Assert.Single(workspace.Windows);
        Assert.Same(window, workspace.LastActiveWindow);
        Assert.Null(Assert.Single(window.Tabs).FilePath);
        Assert.Equal([window], activated);
        DisposeTabs(workspace);
    }

    [Fact]
    public async Task Elect_NoPrimary_StartsServer()
    {
        var name = NewPipeName();

        var election = await Startup.ElectAsync([], name, _ => { }, _ => { });
        Serve(election.Server);

        Assert.False(election.HandedOff);
        Assert.NotNull(election.Server);
    }

    [Fact]
    public async Task Elect_WithPrimary_HandsOffWithoutServer()
    {
        var name = NewPipeName();
        var received = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        Serve((await Startup.ElectAsync([], name, paths => received.TrySetResult(paths), _ => { })).Server);
        var file = Write("b.md");

        var second = await Startup.ElectAsync([file], name, _ => { }, _ => { });

        Assert.True(second.HandedOff);
        Assert.Null(second.Server);
        Assert.Equal([file], await received.Task.WaitAsync(Wait, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Elect_PrimaryNotAnswering_RunsWithoutIpc()
    {
        var name = NewPipeName();
        // Holds the name like a primary that never answers.
        await using var stuck = new NamedPipeServerStream(
            name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);

        var election = await Startup.ElectAsync([Write("c.md")], name, _ => { }, _ => { });
        Serve(election.Server);

        Assert.False(election.HandedOff);
        Assert.Null(election.Server);
    }

    [AvaloniaFact]
    public async Task ForwardedPaths_OpenAsTabsInLastActiveWindow()
    {
        var (workspace, activated) = NewWorkspace();
        var first = workspace.CreateWindow();
        first.NewTab();
        var last = workspace.CreateWindow();
        last.NewTab();
        workspace.LastActiveWindow = last;
        var inbox = new ForwardedPaths();
        inbox.AttachTo(workspace);
        var name = NewPipeName();
        Serve(InstanceChannel.TryStartServer(name, inbox.Receive));
        var a = Write("a.md");
        var b = Write("b.md");

        Assert.True(await Startup.TryHandOffAsync([a, b], name));
        await PumpUntil(() => last.Tabs.Count == 2);

        Assert.Equal([a, b], last.Tabs.Select(t => t.FilePath));
        Assert.Null(Assert.Single(first.Tabs).FilePath);
        Assert.Equal([last], activated);
        DisposeTabs(workspace);
    }

    [AvaloniaFact]
    public async Task ForwardedPaths_ReceivedBeforeAttach_OpenOnAttach()
    {
        var (workspace, _) = NewWorkspace();
        var window = workspace.CreateWindow();
        workspace.LastActiveWindow = window;
        var inbox = new ForwardedPaths();
        var a = Write("a.md");

        inbox.Receive([a]);
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(window.Tabs);

        inbox.AttachTo(workspace);
        await PumpUntil(() => window.Tabs.Count == 1);

        Assert.Equal(a, window.Tabs[0].FilePath);
        DisposeTabs(workspace);
    }

    [AvaloniaFact]
    public async Task ForwardedPaths_NoPaths_ActivatesLastWindow()
    {
        var (workspace, activated) = NewWorkspace();
        var window = workspace.CreateWindow();
        window.NewTab();
        workspace.LastActiveWindow = window;
        var inbox = new ForwardedPaths();
        inbox.AttachTo(workspace);

        inbox.Receive([]);
        await PumpUntil(() => activated.Count == 1);

        Assert.Equal([window], activated);
        Assert.Single(window.Tabs);
        DisposeTabs(workspace);
    }

    private static string NewPipeName() => "mdownpad-test-" + Guid.NewGuid().ToString("N")[..16];

    private static (Workspace Workspace, List<MainWindowViewModel> Activated) NewWorkspace()
    {
        var workspace = new Workspace(
            new DocumentServices(new DocumentFileService(), new FakeDialogService(), TimeSpan.FromMilliseconds(150),
                action => Dispatcher.UIThread.Post(action)),
            new AppSettings());
        var activated = new List<MainWindowViewModel>();
        workspace.ActivateWindowRequested += activated.Add;
        return (workspace, activated);
    }

    private static async Task PumpUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Wait;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for the forwarded paths.");
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    private static void DisposeTabs(Workspace workspace)
    {
        foreach (var tab in workspace.Windows.SelectMany(w => w.Tabs))
        {
            tab.Dispose();
        }
    }

    private void Serve(InstanceChannel? server)
    {
        if (server is not null)
        {
            _servers.Add(server);
        }
    }

    private string Write(string name)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, "# " + name);
        return path;
    }
}
