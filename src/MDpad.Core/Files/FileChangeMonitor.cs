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
/// <see cref="Changed"/> is raised while an internal lock is held so it can never fire after
/// <see cref="Dispose"/> returns. Handlers must therefore be quick, must not throw, and must marshal
/// to the UI thread asynchronously (for example Dispatcher.Post, never Invoke) to avoid cross-thread deadlock.
/// </summary>
public sealed class FileChangeMonitor : IDisposable
{
    private static readonly TimeSpan SettleProbe = TimeSpan.FromMilliseconds(50);

    private readonly object _gate = new();
    private readonly string _path;
    private readonly TimeSpan _settleDelay;
    private readonly FileSystemWatcher _watcher;
    private readonly Timer _timer;
    private FileStamp? _known;
    private bool _callbackRunning;
    private bool _disposed;

    /// <exception cref="ArgumentException">The directory of <paramref name="path"/> is invalid.</exception>
    /// <exception cref="IOException">The directory does not exist or cannot be watched; callers should degrade gracefully.</exception>
    public FileChangeMonitor(string path, FileStamp? knownStamp, TimeSpan settleDelay)
    {
        _path = Path.GetFullPath(path);
        _known = knownStamp;
        _settleDelay = settleDelay;
        _timer = new Timer(OnTimer, null, Timeout.Infinite, Timeout.Infinite);

        var name = Path.GetFileName(_path);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        try
        {
            _watcher = new FileSystemWatcher(Path.GetDirectoryName(_path)!, name)
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.CreationTime,
                IncludeSubdirectories = false,
            };
            _watcher.Changed += (_, _) => Arm();
            _watcher.Created += (_, _) => Arm();
            _watcher.Deleted += (_, _) => Arm();
            _watcher.Renamed += (_, e) =>
            {
                if (string.Equals(e.Name, name, comparison) || string.Equals(e.OldName, name, comparison))
                {
                    Arm();
                }
            };
            _watcher.Error += (_, _) => Arm();
            _watcher.EnableRaisingEvents = true;
        }
        catch
        {
            _watcher?.Dispose();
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
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        _watcher.Dispose();
        _timer.Dispose();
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
                if (_disposed || second == _known)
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
