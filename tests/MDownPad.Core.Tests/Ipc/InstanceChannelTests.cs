using System.Diagnostics;
using MDownPad.Core.Ipc;

namespace MDownPad.Core.Tests.Ipc;

public sealed class InstanceChannelTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private static string NewName() => "mdownpad-test-" + Guid.NewGuid().ToString("N");

    private static string FullPath(string name) =>
        Path.GetFullPath(Path.Combine(Path.GetTempPath(), name));

    [Fact]
    public void PipeName_IsStableHexOfHashedUserName()
    {
        var a = InstanceChannel.PipeName("alice");
        Assert.Equal(a, InstanceChannel.PipeName("alice"));
        Assert.NotEqual(a, InstanceChannel.PipeName("bob"));
        Assert.Matches("^mdownpad-[0-9a-f]{16}$", a);
    }

    [Fact]
    public async Task TryForward_NoServer_ReturnsFalseWithinTimeout()
    {
        var sw = Stopwatch.StartNew();
        var ok = await InstanceChannel.TryForwardAsync(NewName(), [FullPath("a.md")], TimeSpan.FromSeconds(1));
        Assert.False(ok);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"took {sw.Elapsed}");
    }

    [Fact]
    public async Task Server_ReceivesForwardedPaths()
    {
        var name = NewName();
        var received = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = InstanceChannel.TryStartServer(name, p => received.TrySetResult(p));
        Assert.NotNull(server);

        string[] paths = [FullPath("a.md"), FullPath("b c.md")];
        Assert.True(await InstanceChannel.TryForwardAsync(name, paths, Wait));

        Assert.Equal(paths, await received.Task.WaitAsync(Wait, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Forward_RelativePath_IsMadeAbsoluteByClient()
    {
        var name = NewName();
        var received = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = InstanceChannel.TryStartServer(name, p => received.TrySetResult(p));
        Assert.NotNull(server);

        Assert.True(await InstanceChannel.TryForwardAsync(name, [Path.Combine("docs", "x.md")], Wait));

        var got = await received.Task.WaitAsync(Wait, TestContext.Current.CancellationToken);
        Assert.Equal([Path.GetFullPath(Path.Combine("docs", "x.md"))], got);
    }

    [Fact]
    public async Task Forward_EmptyList_IsDeliveredAsEmpty()
    {
        var name = NewName();
        var received = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = InstanceChannel.TryStartServer(name, p => received.TrySetResult(p));
        Assert.NotNull(server);

        Assert.True(await InstanceChannel.TryForwardAsync(name, [], Wait));

        Assert.Empty(await received.Task.WaitAsync(Wait, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task TryStartServer_SecondServerSameName_ReturnsNull()
    {
        var name = NewName();
        await using var first = InstanceChannel.TryStartServer(name, _ => { });
        Assert.NotNull(first);

        var second = InstanceChannel.TryStartServer(name, _ => { });
        Assert.Null(second);
    }

    [Fact]
    public async Task Server_HandlesSequentialClients()
    {
        var name = NewName();
        var all = new List<string>();
        var gate = new SemaphoreSlim(0);
        await using var server = InstanceChannel.TryStartServer(name, p =>
        {
            lock (all) all.AddRange(p);
            gate.Release();
        });
        Assert.NotNull(server);

        Assert.True(await InstanceChannel.TryForwardAsync(name, [FullPath("one.md")], Wait));
        Assert.True(await InstanceChannel.TryForwardAsync(name, [FullPath("two.md")], Wait));
        Assert.True(await gate.WaitAsync(Wait, TestContext.Current.CancellationToken));
        Assert.True(await gate.WaitAsync(Wait, TestContext.Current.CancellationToken));

        lock (all) Assert.Equal([FullPath("one.md"), FullPath("two.md")], all);
    }

    [Fact]
    public async Task Server_SurvivesThrowingCallback()
    {
        var name = NewName();
        var calls = 0;
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = InstanceChannel.TryStartServer(name, _ =>
        {
            if (Interlocked.Increment(ref calls) == 1) throw new InvalidOperationException("boom");
            second.TrySetResult();
        });
        Assert.NotNull(server);

        await InstanceChannel.TryForwardAsync(name, [FullPath("a.md")], Wait);
        Assert.True(await InstanceChannel.TryForwardAsync(name, [FullPath("b.md")], Wait));
        await second.Task.WaitAsync(Wait, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task TryStartServer_AfterPreviousServerDisposed_Succeeds()
    {
        var name = NewName();
        var first = InstanceChannel.TryStartServer(name, _ => { });
        Assert.NotNull(first);
        await first.DisposeAsync();

        await using var again = InstanceChannel.TryStartServer(name, _ => { });
        Assert.NotNull(again);
    }

    [Fact]
    public async Task DisposeAsync_IsIdempotentAndDoesNotThrow()
    {
        var server = InstanceChannel.TryStartServer(NewName(), _ => { });
        Assert.NotNull(server);
        await server.DisposeAsync();
        await server.DisposeAsync();
    }

    // A name too long for the platform (e.g. a Unix socket path over its ~108-byte limit, which a long TMPDIR
    // causes) makes the pipe streams throw ArgumentOutOfRangeException; the channel must report failure instead.
    [Fact]
    public void TryStartServer_UnusableName_ReturnsNull() =>
        Assert.Null(InstanceChannel.TryStartServer(new string('x', 300), _ => { }));

    [Fact]
    public async Task TryForward_UnusableName_ReturnsFalse() =>
        Assert.False(await InstanceChannel.TryForwardAsync(new string('x', 300), [FullPath("a.md")], TimeSpan.FromSeconds(1)));

    [Fact]
    public void PipeName_Store_DiffersFromStandard()
    {
        Assert.Equal(InstanceChannel.PipeName("u") + "-store", InstanceChannel.PipeName("u", Edition.Store));
        Assert.Equal(InstanceChannel.PipeName("u"), InstanceChannel.PipeName("u", Edition.Standard));
    }
}
