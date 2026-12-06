using Avalonia.Threading;
using MDownPad.App.ViewModels;
using MDownPad.Core;
using MDownPad.Core.Ipc;

namespace MDownPad.App;

/// <summary>Outcome of <see cref="Startup.ElectAsync"/>.</summary>
/// <param name="HandedOff">True when a running instance took the paths: this process exits with code 0.</param>
/// <param name="Server">The single-instance server this (primary) process serves for its lifetime; null when
/// handed off, or when no server could be started (the process then runs on its own, without IPC).</param>
public sealed record StartupElection(bool HandedOff, InstanceChannel? Server);

/// <summary>
/// Single-instance startup (spec §5.3), run in <c>Program.Main</c> before Avalonia is built: either hand the
/// command-line paths to the running MDownPad instance, or become that instance.
/// </summary>
public static class Startup
{
    /// <summary>How long a running instance has to answer a hand-off (spec: ~1 s).</summary>
    public static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The channel name of the current user. <see cref="InstanceChannel.PipeName"/> hashes the user name; the
    /// channel itself is created with <c>PipeOptions.CurrentUserOnly</c> (an owner-only ACL on Windows, a peer
    /// uid check on Unix), so another user's process never talks to this one even if the names collided. On
    /// Windows the domain and the session id are part of the name (pipe names are machine-wide there, and the same
    /// user may be signed in to several sessions, e.g. over Remote Desktop: each gets its own instance).
    /// </summary>
    public static string PipeNameForCurrentUser()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        return PipeNameFor(OperatingSystem.IsWindows(), Environment.UserDomainName, Environment.UserName, process.SessionId);
    }

    internal static string PipeNameFor(bool windows, string domain, string user, int sessionId) =>
        InstanceChannel.PipeName(windows ? $@"{domain}\{user}\session-{sessionId}" : user, AppEdition.Current);

    /// <summary>Drops blank arguments and makes the others full paths against the current directory. An argument
    /// that is no path at all (only possible with an embedded NUL) is dropped too, so it cannot make a hand-off
    /// fail.</summary>
    public static IReadOnlyList<string> PrepareArgs(IEnumerable<string> args)
    {
        var paths = new List<string>();
        foreach (var arg in args)
        {
            if (string.IsNullOrWhiteSpace(arg))
            {
                continue;
            }

            try
            {
                paths.Add(Path.GetFullPath(arg));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                // Not a path: skipped.
            }
        }

        return paths;
    }

    /// <summary>Forwards the command-line paths to the running instance; true when it answered within
    /// <see cref="AnswerTimeout"/> (this process should then exit with code 0).</summary>
    public static Task<bool> TryHandOffAsync(string[] args, string pipeName) =>
        InstanceChannel.TryForwardAsync(pipeName, PrepareArgs(args), AnswerTimeout);

    /// <summary>
    /// Decides whether this process is the primary instance. Starting the server first keeps the common case (no
    /// MDownPad running) fast; when a live server owns the name, the paths are handed to it. If that instance does not
    /// answer, the server start is retried once (it may have just exited); if the name is still taken, this process
    /// runs without IPC rather than exiting, so the user's files are never lost. Never throws: any failure is
    /// passed to <paramref name="onError"/> and the process runs without IPC.
    /// </summary>
    /// <param name="onPaths">Receives forwarded paths on a background thread; it must not block.</param>
    /// <param name="onError">Receives an unexpected failure of the election (to be logged).</param>
    public static Task<StartupElection> ElectAsync(
        string[] args, string pipeName, Action<IReadOnlyList<string>> onPaths, Action<Exception> onError) =>
        ElectAsync(args, pipeName, onPaths, onError, InstanceChannel.TryStartServer);

    /// <param name="startServer">Starts the server (<see cref="InstanceChannel.TryStartServer"/>; tests inject
    /// failures).</param>
    internal static async Task<StartupElection> ElectAsync(
        string[] args, string pipeName, Action<IReadOnlyList<string>> onPaths, Action<Exception> onError,
        Func<string, Action<IReadOnlyList<string>>, InstanceChannel?> startServer)
    {
        try
        {
            if (startServer(pipeName, onPaths) is { } server)
            {
                return new StartupElection(false, server);
            }

            if (await TryHandOffAsync(args, pipeName).ConfigureAwait(false))
            {
                return new StartupElection(true, null);
            }

            return new StartupElection(false, startServer(pipeName, onPaths));
        }
        catch (Exception ex)
        {
            onError(ex);
            return new StartupElection(false, null);
        }
    }

    /// <summary>How long <see cref="StopServer"/> waits for the server to stop.</summary>
    public static readonly TimeSpan ServerStopWait = TimeSpan.FromMilliseconds(500);

    /// <summary>Stops the single-instance server so later launches are no longer acknowledged once the app is
    /// going away (they then start as the primary). Best-effort: waits at most <see cref="ServerStopWait"/>, never
    /// throws; null and repeated calls do nothing.</summary>
    public static void StopServer(InstanceChannel? server)
    {
        if (server is null)
        {
            return;
        }

        try
        {
            server.DisposeAsync().AsTask().Wait(ServerStopWait);
        }
        catch (Exception)
        {
            // Best-effort: the process is exiting anyway.
        }
    }

    /// <summary>Calls <paramref name="stopServer"/> once the workspace's last window is removed (the user confirmed
    /// closing it, so the app is about to exit): a launch forwarded after that would be acknowledged and then lost.
    /// </summary>
    internal static void StopServerWithLastWindow(Workspace workspace, Action stopServer) =>
        workspace.Windows.CollectionChanged += (_, e) =>
        {
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Remove
                && workspace.Windows.Count == 0)
            {
                stopServer();
            }
        };

    /// <summary>Opens forwarded paths as tabs (in the most recently active window) and brings that window to the
    /// front; without paths it only brings it to the front. Must run on the UI thread.</summary>
    public static void OpenForwarded(Workspace workspace, IReadOnlyList<string> paths)
    {
        if (paths.Count > 0)
        {
            workspace.OpenPaths(paths);
        }

        if (workspace.LastActiveWindow is not { } window)
        {
            window = workspace.CreateWindow();
            window.NewTab();
            workspace.LastActiveWindow = window;
        }

        workspace.RequestActivate(window);
    }
}

/// <summary>
/// Hands paths forwarded by later launches to the workspace. The server starts before Avalonia exists, so paths
/// received before <see cref="AttachTo"/> are kept and opened once the workspace is attached.
/// </summary>
public sealed class ForwardedPaths
{
    private readonly Lock _lock = new();
    private readonly List<IReadOnlyList<string>> _early = [];
    private Workspace? _workspace;

    /// <summary>Called by the server on a background thread: never blocks, only posts to the UI thread.</summary>
    public void Receive(IReadOnlyList<string> paths)
    {
        lock (_lock)
        {
            if (_workspace is null)
            {
                _early.Add(paths);
                return;
            }

            Post(_workspace, paths);
        }
    }

    /// <summary>Starts delivering to <paramref name="workspace"/>, beginning with the paths received so far.
    /// Call on the UI thread once the startup window exists.</summary>
    public void AttachTo(Workspace workspace)
    {
        lock (_lock)
        {
            _workspace = workspace;
            foreach (var paths in _early)
            {
                Post(workspace, paths);
            }

            _early.Clear();
        }
    }

    private static void Post(Workspace workspace, IReadOnlyList<string> paths) =>
        Dispatcher.UIThread.Post(() => Startup.OpenForwarded(workspace, paths));
}
