namespace MDpad.Core.Files;

public enum ExternalChangeKind
{
    Modified,
    Deleted,
}

public enum ExternalChangeAction
{
    ReloadSilently,
    AskUser,
    MarkMissing,
}

public static class ExternalChangePolicy
{
    public static ExternalChangeAction Decide(ExternalChangeKind kind, bool isDirty) => kind switch
    {
        ExternalChangeKind.Deleted => ExternalChangeAction.MarkMissing,
        _ => isDirty ? ExternalChangeAction.AskUser : ExternalChangeAction.ReloadSilently,
    };
}

/// <summary>
/// Watches one file for external changes. Raw watcher events are debounced, then the file stamp must
/// be stable across two reads before <see cref="Changed"/> is raised (on a thread-pool thread).
/// When the path is a symbolic link, the link's target is what is stamped and watched (the link itself is
/// watched too, so retargeting it counts as a change and the new target is watched from then on).
/// <see cref="Changed"/> is raised while an internal lock is held so it can never fire after
/// <see cref="Dispose"/> returns. Handlers must therefore be quick, must not throw, and must marshal
/// to the UI thread asynchronously (for example Dispatcher.Post, never Invoke) to avoid cross-thread deadlock.
/// </summary>
public sealed class FileChangeMonitor : IDisposable
{
    private static readonly TimeSpan SettleProbe = TimeSpan.FromMilliseconds(50);

    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private readonly object _gate = new();
    private readonly string _path;
    private readonly TimeSpan _settleDelay;
    private readonly Timer _timer;

    /// <summary>The file <see cref="_path"/> resolved to when the watchers were created.</summary>
    private string _target;

    private List<FileSystemWatcher> _watchers = [];
    private FileStamp? _known;
    private bool _callbackRunning;
    private bool _disposed;

    /// <exception cref="ArgumentException">The directory of <paramref name="path"/> is invalid.</exception>
    /// <exception cref="IOException">The directory does not exist or cannot be watched; callers should degrade gracefully.</exception>
    public FileChangeMonitor(string path, FileStamp? knownStamp, TimeSpan settleDelay)
    {
        _path = Path.GetFullPath(path);
        _target = PathIdentity.Resolve(_path);
        _known = knownStamp;
        _settleDelay = settleDelay;
        _timer = new Timer(OnTimer, null, Timeout.Infinite, Timeout.Infinite);
        try
        {
            foreach (var file in WatchedFiles(_target))
            {
                _watchers.Add(CreateWatcher(file));
            }
        }
        catch
        {
            DisposeAll(_watchers);
            _timer.Dispose();
            throw;
        }
    }

    public event Action<ExternalChangeKind>? Changed;

    /// <summary>Records the stamp of a write made by this process so it does not raise <see cref="Changed"/>.</summary>
    public void Acknowledge(FileStamp? stamp)
    {
        lock (_gate)
        {
            _known = stamp;
        }
    }

    public void Dispose()
    {
        List<FileSystemWatcher> watchers;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            watchers = _watchers;
            _watchers = [];
        }

        DisposeAll(watchers);
        _timer.Dispose();
    }

    private static void DisposeAll(List<FileSystemWatcher> watchers)
    {
        foreach (var watcher in watchers)
        {
            watcher.Dispose();
        }
    }

    /// <summary>The target, plus the link location when the path is a link.</summary>
    private string[] WatchedFiles(string target) =>
        string.Equals(target, _path, PathComparison) ? [target] : [target, _path];

    private FileSystemWatcher CreateWatcher(string file)
    {
        var name = Path.GetFileName(file);
        var watcher = new FileSystemWatcher(Path.GetDirectoryName(file)!, name)
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.CreationTime,
            IncludeSubdirectories = false,
        };
        try
        {
            watcher.Changed += (_, _) => Arm();
            watcher.Created += (_, _) => Arm();
            watcher.Deleted += (_, _) => Arm();
            watcher.Renamed += (_, e) =>
            {
                if (string.Equals(e.Name, name, PathComparison) || string.Equals(e.OldName, name, PathComparison))
                {
                    Arm();
                }
            };
            watcher.Error += (_, _) => Arm();
            watcher.EnableRaisingEvents = true;
            return watcher;
        }
        catch
        {
            watcher.Dispose();
            throw;
        }
    }

    /// <summary>Watches <paramref name="target"/> (and the link location) instead of the previous target. Best
    /// effort: a location that cannot be watched now is skipped. Call with <see cref="_gate"/> held.</summary>
    private void Retarget(string target)
    {
        DisposeAll(_watchers);
        _watchers = [];
        _target = target;
        foreach (var file in WatchedFiles(target))
        {
            try
            {
                _watchers.Add(CreateWatcher(file));
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
            {
                // Not watchable now (e.g. the new target's directory does not exist).
            }
        }
    }

    private void Arm()
    {
        lock (_gate)
        {
            if (!_disposed)
            {
                _timer.Change(_settleDelay, Timeout.InfiniteTimeSpan);
            }
        }
    }

    private void OnTimer(object? state)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            if (_callbackRunning)
            {
                Arm();
                return;
            }

            _callbackRunning = true;
        }

        try
        {
            var target = PathIdentity.Resolve(_path);
            var first = DocumentFileService.GetStamp(_path);
            Thread.Sleep(SettleProbe);
            var second = DocumentFileService.GetStamp(_path);
            if (first != second)
            {
                Arm();
                return;
            }

            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                // A retargeted link is a change even when both targets happen to have the same stamp.
                var retargeted = !string.Equals(target, _target, PathComparison);
                if (retargeted)
                {
                    Retarget(target);
                }
                else if (second == _known)
                {
                    return;
                }

                _known = second;
                Changed?.Invoke(second is null ? ExternalChangeKind.Deleted : ExternalChangeKind.Modified);
            }
        }
        finally
        {
            lock (_gate)
            {
                _callbackRunning = false;
            }
        }
    }
}
