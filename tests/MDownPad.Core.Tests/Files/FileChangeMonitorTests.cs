using MDownPad.Core.Files;
using MDownPad.Core.Text;

namespace MDownPad.Core.Tests.Files;

public sealed class FileChangeMonitorTests : IDisposable
{
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(1);

    private readonly string _dir = Directory.CreateTempSubdirectory("mdownpad-monitor-").FullName;
    private readonly List<ExternalChangeKind> _events = new();
    private readonly SemaphoreSlim _signal = new(0);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string P(string name) => Path.Combine(_dir, name);

    private FileChangeMonitor Watch(string path, TimeSpan? recoveryInterval = null)
    {
        var monitor = new FileChangeMonitor(
            path, DocumentFileService.GetStamp(path), Settle, recoveryInterval ?? FileChangeMonitor.DefaultRecoveryInterval);
        monitor.Changed += kind =>
        {
            lock (_events)
            {
                _events.Add(kind);
            }

            _signal.Release();
        };
        return monitor;
    }

    private Task<bool> NextEvent() => _signal.WaitAsync(Wait, TestContext.Current.CancellationToken);

    private ExternalChangeKind[] Events()
    {
        lock (_events)
        {
            return _events.ToArray();
        }
    }

    [Theory]
    [InlineData(ExternalChangeKind.Deleted, true, ExternalChangeAction.MarkMissing)]
    [InlineData(ExternalChangeKind.Deleted, false, ExternalChangeAction.MarkMissing)]
    [InlineData(ExternalChangeKind.Modified, false, ExternalChangeAction.ReloadSilently)]
    [InlineData(ExternalChangeKind.Modified, true, ExternalChangeAction.AskUser)]
    public void Policy_Decides(ExternalChangeKind kind, bool dirty, ExternalChangeAction expected)
    {
        Assert.Equal(expected, ExternalChangePolicy.Decide(kind, dirty));
    }

    [Fact]
    public async Task ExternalWrite_RaisesModified()
    {
        var path = P("a.md");
        File.WriteAllText(path, "one");
        using var monitor = Watch(path);

        File.WriteAllText(path, "two two");

        Assert.True(await NextEvent());
        Assert.Equal(new[] { ExternalChangeKind.Modified }, Events());
    }

    [Fact]
    public async Task OwnSave_Acknowledged_NoEvent()
    {
        var path = P("a.md");
        File.WriteAllText(path, "one");
        using var monitor = Watch(path);

        var stamp = new DocumentFileService().Save(path, "own save content", TextEncodingInfo.Utf8NoBom);
        monitor.Acknowledge(stamp);

        Assert.False(await _signal.WaitAsync(Quiet, TestContext.Current.CancellationToken));
        Assert.Empty(Events());
    }

    [Fact]
    public async Task TruncateThenWrite_SingleModifiedEventAfterSettle()
    {
        var path = P("a.md");
        File.WriteAllText(path, "original content");
        using var monitor = Watch(path);
        string? seen = null;
        monitor.Changed += _ => Volatile.Write(ref seen, Volatile.Read(ref seen) ?? File.ReadAllText(path));

        using (File.Open(path, FileMode.Truncate, FileAccess.Write, FileShare.ReadWrite))
        {
        }

        await Task.Delay(50, TestContext.Current.CancellationToken);
        File.WriteAllText(path, "the full new content");

        Assert.True(await NextEvent());
        Assert.False(await _signal.WaitAsync(Quiet, TestContext.Current.CancellationToken));
        Assert.Equal(new[] { ExternalChangeKind.Modified }, Events());
        Assert.Equal("the full new content", Volatile.Read(ref seen));
    }

    [Fact]
    public async Task ReplaceViaRename_RaisesModified()
    {
        var path = P("a.md");
        File.WriteAllText(path, "one");
        using var monitor = Watch(path);

        var temp = P("a.md.tmp");
        File.WriteAllText(temp, "replacement content");
        File.Move(temp, path, true);

        Assert.True(await NextEvent());
        Assert.Equal(new[] { ExternalChangeKind.Modified }, Events());
    }

    [Fact]
    public async Task Delete_RaisesDeleted_ThenRecreate_RaisesModified()
    {
        var path = P("a.md");
        File.WriteAllText(path, "one");
        using var monitor = Watch(path);

        File.Delete(path);
        Assert.True(await NextEvent());

        File.WriteAllText(path, "back again");
        Assert.True(await NextEvent());

        Assert.Equal(new[] { ExternalChangeKind.Deleted, ExternalChangeKind.Modified }, Events());
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task Symlink_TargetInOtherDirectoryModified_RaisesModified()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix only.");
        var target = Path.Combine(Directory.CreateDirectory(P("real")).FullName, "doc.md");
        File.WriteAllText(target, "one");
        var link = P("link.md");
        File.CreateSymbolicLink(link, target);
        using var monitor = Watch(link);

        File.WriteAllText(target, "two two");

        Assert.True(await NextEvent());
        Assert.Equal(new[] { ExternalChangeKind.Modified }, Events());
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task Symlink_Retargeted_RaisesModified()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix only.");
        var first = Path.Combine(Directory.CreateDirectory(P("one")).FullName, "doc.md");
        var second = Path.Combine(Directory.CreateDirectory(P("two")).FullName, "doc.md");
        File.WriteAllText(first, "first");
        File.WriteAllText(second, "second target");
        var link = P("link.md");
        File.CreateSymbolicLink(link, first);
        using var monitor = Watch(link);

        var temp = P("link.tmp");
        File.CreateSymbolicLink(temp, second);
        File.Move(temp, link, overwrite: true);
        Assert.True(await NextEvent());

        // The new target is watched from now on.
        File.WriteAllText(second, "second target, edited");
        Assert.True(await NextEvent());
        Assert.Equal(new[] { ExternalChangeKind.Modified, ExternalChangeKind.Modified }, Events());
    }

    [Fact]
    public async Task DirectoryDeletedAndRecreated_WatchingResumes()
    {
        var dir = Directory.CreateDirectory(P("sub")).FullName;
        var path = Path.Combine(dir, "a.md");
        File.WriteAllText(path, "one");
        using var monitor = Watch(path, recoveryInterval: TimeSpan.FromMilliseconds(200));

        Directory.Delete(dir, recursive: true);
        Assert.True(await NextEvent());

        Directory.CreateDirectory(dir);
        File.WriteAllText(path, "back again");
        Assert.True(await NextEvent());

        // The watcher was re-created: later edits are seen too.
        await Task.Delay(500, TestContext.Current.CancellationToken);
        File.WriteAllText(path, "edited once more after coming back");
        Assert.True(await NextEvent());
        Assert.Equal(new[] { ExternalChangeKind.Deleted, ExternalChangeKind.Modified, ExternalChangeKind.Modified }, Events());
    }

    [Fact]
    public async Task Dispose_RightAfterExternalWrite_NoEventAndSecondDisposeSafe()
    {
        var path = P("a.md");
        File.WriteAllText(path, "one");
        var monitor = Watch(path);

        File.WriteAllText(path, "changed content");
        monitor.Dispose();

        Assert.False(await _signal.WaitAsync(Quiet, TestContext.Current.CancellationToken));
        Assert.Empty(Events());
        monitor.Dispose();
    }
}
