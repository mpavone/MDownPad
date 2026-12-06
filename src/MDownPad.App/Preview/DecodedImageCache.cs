using System.Security;
using Avalonia.Media.Imaging;
using MDownPad.App.Preview.BlockRenderers;

namespace MDownPad.App.Preview;

/// <summary>
/// Decoded images shared across preview rebuilds, keyed by (full path, last-write time, length), plus the URL for
/// a remote image's cached file, so an edited block does not decode its images again. Each rendered block holds a <see cref="Lease"/> on the bitmaps
/// it shows; a bitmap no lease references is kept for reuse among the <see cref="MaxUnusedEntries"/> most
/// recently released ones, and disposed when it falls out of that set. A referenced bitmap is never disposed.
/// </summary>
/// <remarks>Not thread-safe: used on the UI thread only, like the controls it serves.</remarks>
internal sealed class DecodedImageCache
{
    /// <summary>How many bitmaps that no block shows any more are kept for reuse.</summary>
    public const int MaxUnusedEntries = 16;

    private readonly Func<string, Bitmap?> _decode;
    private readonly Action<Bitmap> _dispose;
    private readonly Dictionary<ImageKey, Entry> _entries = [];

    /// <summary>Unreferenced entries, least recently released first.</summary>
    private readonly LinkedList<ImageKey> _unused = new();

    public DecodedImageCache()
        : this(ImageInlineRenderer.TryDecode, bitmap => bitmap.Dispose())
    {
    }

    internal DecodedImageCache(Func<string, Bitmap?> decode, Action<Bitmap> dispose)
    {
        _decode = decode;
        _dispose = dispose;
    }

    /// <summary>Number of cached bitmaps, referenced or not.</summary>
    public int Count => _entries.Count;

    /// <summary>A new, empty set of references (one per rendered block).</summary>
    public Lease CreateLease() => new(this);

    private Bitmap? Acquire(string path, string? remoteUrl, List<ImageKey> held)
    {
        if (KeyOf(path, remoteUrl) is not { } key)
        {
            return null;
        }

        if (!_entries.TryGetValue(key, out var entry))
        {
            if (_decode(path) is not { } bitmap)
            {
                return null;
            }

            entry = new Entry(bitmap);
            _entries.Add(key, entry);
        }
        else if (entry.UnusedNode is { } node)
        {
            _unused.Remove(node);
            entry.UnusedNode = null;
        }

        entry.References++;
        held.Add(key);
        return entry.Bitmap;
    }

    private void Release(List<ImageKey> held)
    {
        foreach (var key in held)
        {
            if (_entries.TryGetValue(key, out var entry) && --entry.References == 0)
            {
                entry.UnusedNode = _unused.AddLast(key);
            }
        }

        held.Clear();
        while (_unused.First is { } oldest && _unused.Count > MaxUnusedEntries)
        {
            _unused.Remove(oldest);
            if (_entries.Remove(oldest.Value, out var evicted))
            {
                _dispose(evicted.Bitmap);
            }
        }
    }

    /// <summary>
    /// Disposes every cached bitmap, referenced or not, and forgets all entries. Only for when nothing shows these
    /// bitmaps any more (the owning preview was emptied); leases taken earlier then release nothing.
    /// </summary>
    public void Clear()
    {
        foreach (var entry in _entries.Values)
        {
            _dispose(entry.Bitmap);
        }

        _entries.Clear();
        _unused.Clear();
    }

    private static ImageKey? KeyOf(string path, string? remoteUrl)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? new ImageKey(info.FullName, info.LastWriteTimeUtc, info.Length, remoteUrl) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
                                      or NotSupportedException or SecurityException)
        {
            return null;
        }
    }

    /// <param name="RemoteUrl">For a remote image, its URL (the path is then its file in the download cache).</param>
    private readonly record struct ImageKey(string FullPath, DateTime LastWriteUtc, long Length, string? RemoteUrl);

    private sealed class Entry(Bitmap bitmap)
    {
        public Bitmap Bitmap { get; } = bitmap;

        public int References { get; set; }

        public LinkedListNode<ImageKey>? UnusedNode { get; set; }
    }

    /// <summary>The bitmaps one rendered block uses; released when the block's control is discarded.</summary>
    public sealed class Lease
    {
        private readonly DecodedImageCache _cache;
        private readonly List<ImageKey> _held = [];

        internal Lease(DecodedImageCache cache) => _cache = cache;

        /// <summary>The decoded image at <paramref name="path"/>, or null when it is missing or cannot be decoded.</summary>
        public Bitmap? Acquire(string path) => _cache.Acquire(path, remoteUrl: null, _held);

        /// <summary>The decoded remote image <paramref name="url"/>, downloaded to <paramref name="path"/>, or null
        /// when that file is missing or cannot be decoded.</summary>
        public Bitmap? AcquireRemote(string url, string path) => _cache.Acquire(path, url, _held);

        /// <summary>Drops every reference this lease holds. The lease can be used again afterwards.</summary>
        public void Release() => _cache.Release(_held);
    }
}
