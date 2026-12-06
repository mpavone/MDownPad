using Microsoft.Extensions.Time.Testing;
using MDownPad.Core.RemoteImages;
using MDownPad.Core.Tests.Fakes;

namespace MDownPad.Core.Tests.RemoteImages;

public sealed class RemoteImageCacheTests : IDisposable
{
    private const string UrlA = "https://example.com/a.png";
    private const string UrlB = "https://example.com/b.png";
    private const string UrlC = "https://example.com/c.png";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mdownpad-cache-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new();

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private RemoteImageCache Create(FakeHttpHandler handler, RemoteImageLimits? limits = null) =>
        new(_dir, new RemoteImageFetcher(handler, limits), limits, _time);

    [Fact]
    public async Task Get_SecondCall_UsesDisk_NoSecondRequest()
    {
        var handler = FakeHttpHandler.Bytes([1, 2, 3]);
        var cache = Create(handler);

        var first = await cache.GetFileAsync(UrlA, CancellationToken.None);
        var second = await cache.GetFileAsync(UrlA, CancellationToken.None);

        Assert.Equal(first, second);
        Assert.Equal(new byte[] { 1, 2, 3 }, await File.ReadAllBytesAsync(first, TestContext.Current.CancellationToken));
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task Get_ConcurrentSameUrl_OneRequest()
    {
        var gate = new TaskCompletionSource();
        var handler = new FakeHttpHandler(async (_, _) =>
        {
            await gate.Task;
            return FakeHttpHandler.Ok([7]);
        });
        var cache = Create(handler);

        var tasks = Enumerable.Range(0, 5).Select(_ => cache.GetFileAsync(UrlA, CancellationToken.None)).ToArray();
        gate.SetResult();
        var paths = await Task.WhenAll(tasks);

        Assert.Single(paths.Distinct());
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task Get_OlderThan7Days_Refetches()
    {
        var handler = FakeHttpHandler.Bytes([1]);
        var cache = Create(handler);

        await cache.GetFileAsync(UrlA, CancellationToken.None);
        _time.Advance(TimeSpan.FromDays(7) + TimeSpan.FromMinutes(1));
        await cache.GetFileAsync(UrlA, CancellationToken.None);

        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task Get_YoungerThan7Days_DoesNotRefetch()
    {
        var handler = FakeHttpHandler.Bytes([1]);
        var cache = Create(handler);

        await cache.GetFileAsync(UrlA, CancellationToken.None);
        _time.Advance(TimeSpan.FromDays(6));
        await cache.GetFileAsync(UrlA, CancellationToken.None);

        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task Get_CorruptMetadata_Refetches()
    {
        var handler = FakeHttpHandler.Bytes([1]);
        var cache = Create(handler);
        var path = await cache.GetFileAsync(UrlA, CancellationToken.None);

        await File.WriteAllTextAsync(Path.ChangeExtension(path, ".json"), "{ not json", TestContext.Current.CancellationToken);
        await cache.GetFileAsync(UrlA, CancellationToken.None);

        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task Store_OverCap_EvictsOldestAccessed()
    {
        var limits = RemoteImageLimits.Default with { CacheCapBytes = 5 };
        var handler = FakeHttpHandler.Bytes([1, 2]);
        var cache = Create(handler, limits);

        var a = await cache.GetFileAsync(UrlA, CancellationToken.None);
        _time.Advance(TimeSpan.FromMinutes(1));
        var b = await cache.GetFileAsync(UrlB, CancellationToken.None);
        _time.Advance(TimeSpan.FromMinutes(1));
        await cache.GetFileAsync(UrlA, CancellationToken.None); // touch A, so B is now the oldest-accessed
        _time.Advance(TimeSpan.FromMinutes(1));
        var c = await cache.GetFileAsync(UrlC, CancellationToken.None);

        Assert.True(File.Exists(a));
        Assert.False(File.Exists(b));
        Assert.False(File.Exists(Path.ChangeExtension(b, ".json")));
        Assert.True(File.Exists(c));
    }

    [Fact]
    public async Task Get_FetchFails_ExceptionPropagates_NothingStored()
    {
        var handler = new FakeHttpHandler((_, _) =>
            Task.FromResult(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.NotFound)));
        var cache = Create(handler);

        var ex = await Assert.ThrowsAsync<RemoteImageException>(() => cache.GetFileAsync(UrlA, CancellationToken.None));

        Assert.Equal("HTTP 404", ex.Message);
        Assert.True(!Directory.Exists(_dir) || !Directory.EnumerateFiles(_dir).Any());
    }

    [Fact]
    public async Task Invalidate_RemovesEntry()
    {
        var handler = FakeHttpHandler.Bytes([1]);
        var cache = Create(handler);
        var path = await cache.GetFileAsync(UrlA, CancellationToken.None);

        cache.Invalidate(UrlA);

        Assert.False(File.Exists(path));
        Assert.False(File.Exists(Path.ChangeExtension(path, ".json")));
        await cache.GetFileAsync(UrlA, CancellationToken.None);
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task Get_AfterSoleWaiterCancelled_NextCallFetchesFresh()
    {
        var gate = new TaskCompletionSource();
        var calls = 0;
        var handler = new FakeHttpHandler(async (_, _) =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                await gate.Task;
                return new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable);
            }

            return FakeHttpHandler.Ok([5]);
        });
        var cache = Create(handler);
        using var cts = new CancellationTokenSource();

        var abandoned = cache.GetFileAsync(UrlA, cts.Token);
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => abandoned);
        gate.SetResult();

        // The shared download (that nobody waits for any more) forgets itself when it ends.
        Assert.True(SpinWait.SpinUntil(() => cache.InFlightCount == 0, TimeSpan.FromSeconds(5)));
        var path = await cache.GetFileAsync(UrlA, CancellationToken.None);

        Assert.Equal(new byte[] { 5 }, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task Store_Fails_LeavesNoTempFile()
    {
        var handler = FakeHttpHandler.Bytes([1, 2, 3]);
        var cache = Create(handler);
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(UrlA)));
        // A directory where the cache file should go makes the final move fail.
        Directory.CreateDirectory(Path.Combine(_dir, hash + ".bin"));

        var ex = await Assert.ThrowsAsync<RemoteImageException>(() => cache.GetFileAsync(UrlA, CancellationToken.None));

        Assert.Equal("network error", ex.Message);
        Assert.Empty(Directory.EnumerateFiles(_dir, "*.tmp"));
    }
}
