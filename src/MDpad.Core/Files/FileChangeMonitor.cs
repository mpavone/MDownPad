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
    private bool _disposed;

    public FileChangeMonitor(string path, FileStamp? knownStamp, TimeSpan settleDelay)
    {
        _path = Path.GetFullPath(path);
        _known = knownStamp;
        _settleDelay = settleDelay;
        _timer = new Timer(OnTimer, null, Timeout.Infinite, Timeout.Infinite);

        var name = Path.GetFileName(_path);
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
            if (e.Name == name || e.OldName == name)
            {
                Arm();
            }
        };
        _watcher.Error += (_, _) => Arm();
        _watcher.EnableRaisingEvents = true;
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
        }

        var first = DocumentFileService.GetStamp(_path);
        Thread.Sleep(SettleProbe);
        var second = DocumentFileService.GetStamp(_path);
        if (first != second)
        {
            Arm();
            return;
        }

        ExternalChangeKind kind;
        lock (_gate)
        {
            if (_disposed || second == _known)
            {
                return;
            }

            _known = second;
            kind = second is null ? ExternalChangeKind.Deleted : ExternalChangeKind.Modified;
        }

        Changed?.Invoke(kind);
    }
}
