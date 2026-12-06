using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using MDownPad.App.Preview;

namespace MDownPad.App.Tests.Preview;

public sealed class DecodedImageCacheTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mdownpad-image-cache-").FullName;
    private readonly List<string> _decoded = [];
    private readonly List<Bitmap> _disposed = [];
    private readonly DecodedImageCache _cache;

    public DecodedImageCacheTests() => _cache = new DecodedImageCache(Decode, _disposed.Add);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static string SamplePng => Path.Combine(AppContext.BaseDirectory, "samples", "images", "sample.png");

    private Bitmap? Decode(string path)
    {
        _decoded.Add(path);
        return new Bitmap(path);
    }

    private string Image(string name)
    {
        var path = Path.Combine(_dir, name);
        File.Copy(SamplePng, path, overwrite: true);
        return path;
    }

    [AvaloniaFact]
    public void Acquire_SameFileTwice_DecodesOnce()
    {
        var path = Image("a.png");

        var first = _cache.CreateLease().Acquire(path);
        var second = _cache.CreateLease().Acquire(path);

        Assert.NotNull(first);
        Assert.Same(first, second);
        Assert.Single(_decoded);
    }

    [AvaloniaFact]
    public void Acquire_FileChangedOnDisk_DecodesAgain()
    {
        var path = Image("a.png");
        var first = _cache.CreateLease().Acquire(path);

        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(5));
        var second = _cache.CreateLease().Acquire(path);

        Assert.NotSame(first, second);
        Assert.Equal(2, _decoded.Count);
    }

    [AvaloniaFact]
    public void Acquire_MissingOrUndecodable_ReturnsNullAndCachesNothing()
    {
        var lease = _cache.CreateLease();
        Assert.Null(lease.Acquire(Path.Combine(_dir, "missing.png")));

        var cache = new DecodedImageCache(_ => null, _disposed.Add);
        Assert.Null(cache.CreateLease().Acquire(Image("a.png")));
        Assert.Equal(0, cache.Count);
    }

    [AvaloniaFact]
    public void Release_KeepsBoundedNumberOfUnusedBitmaps_DisposingOldestFirst()
    {
        var leases = new List<(DecodedImageCache.Lease Lease, Bitmap Bitmap)>();
        for (var i = 0; i < DecodedImageCache.MaxUnusedEntries + 3; i++)
        {
            var lease = _cache.CreateLease();
            leases.Add((lease, lease.Acquire(Image($"img{i}.png"))!));
        }

        foreach (var (lease, _) in leases)
        {
            lease.Release();
        }

        Assert.Equal(leases.Take(3).Select(l => l.Bitmap), _disposed);
        Assert.Equal(DecodedImageCache.MaxUnusedEntries, _cache.Count);
    }

    [AvaloniaFact]
    public void Release_BitmapStillReferenced_IsNeverDisposed()
    {
        var shared = Image("shared.png");
        var keeper = _cache.CreateLease();
        var bitmap = keeper.Acquire(shared);
        var other = _cache.CreateLease();
        other.Acquire(shared);
        other.Release();

        for (var i = 0; i < DecodedImageCache.MaxUnusedEntries + 5; i++)
        {
            var lease = _cache.CreateLease();
            lease.Acquire(Image($"img{i}.png"));
            lease.Release();
        }

        Assert.DoesNotContain(bitmap!, _disposed);
        Assert.Same(bitmap, _cache.CreateLease().Acquire(shared));
    }

    [AvaloniaFact]
    public void Acquire_UnusedEntry_IsReusedAndProtectedAgain()
    {
        var path = Image("a.png");
        var lease = _cache.CreateLease();
        var bitmap = lease.Acquire(path);
        lease.Release();

        var again = _cache.CreateLease();
        Assert.Same(bitmap, again.Acquire(path));
        for (var i = 0; i < DecodedImageCache.MaxUnusedEntries + 1; i++)
        {
            var filler = _cache.CreateLease();
            filler.Acquire(Image($"img{i}.png"));
            filler.Release();
        }

        Assert.DoesNotContain(bitmap!, _disposed);
        Assert.Single(_decoded, path);
    }

    [AvaloniaFact]
    public void Clear_DisposesReferencedAndUnusedBitmaps_LaterReleaseIsHarmless()
    {
        var shown = _cache.CreateLease();
        var shownBitmap = shown.Acquire(Image("shown.png"));
        var released = _cache.CreateLease();
        var releasedBitmap = released.Acquire(Image("released.png"));
        released.Release();

        _cache.Clear();

        Assert.Equal(0, _cache.Count);
        Assert.Equal(2, _disposed.Count);
        Assert.Contains(shownBitmap!, _disposed);
        Assert.Contains(releasedBitmap!, _disposed);
        shown.Release();
        Assert.Equal(2, _disposed.Count);
    }
}
