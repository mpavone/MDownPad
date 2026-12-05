using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MDpad.Core.RemoteImages;

/// <summary>
/// On-disk cache of downloaded images. One <c>&lt;sha256(url)&gt;.bin</c> per URL plus a <c>.json</c> metadata file.
/// </summary>
public sealed class RemoteImageCache(
    string directory,
    RemoteImageFetcher fetcher,
    RemoteImageLimits? limits = null,
    TimeProvider? time = null)
{
    private readonly RemoteImageLimits _limits = limits ?? RemoteImageLimits.Default;
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, Lazy<Task<string>>> _inFlight = new();
    private readonly object _diskLock = new();

    public async Task<string> GetFileAsync(string url, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var lazy = _inFlight.GetOrAdd(url, u => new Lazy<Task<string>>(() => LoadAsync(u)));
        try
        {
            // The shared download is not tied to one caller's token; each caller only stops waiting.
            return await lazy.Value.WaitAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            if (lazy.IsValueCreated && lazy.Value.IsCompleted)
            {
                _inFlight.TryRemove(new KeyValuePair<string, Lazy<Task<string>>>(url, lazy));
            }
        }
    }

    public void Invalidate(string url)
    {
        var (bin, json) = PathsFor(url);
        lock (_diskLock)
        {
            TryDelete(bin);
            TryDelete(json);
        }
    }

    private async Task<string> LoadAsync(string url)
    {
        await Task.Yield();
        var (bin, json) = PathsFor(url);
        if (TryHit(url, bin, json))
        {
            return bin;
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            throw new RemoteImageException("network error");
        }

        var bytes = await fetcher.FetchAsync(uri, CancellationToken.None).ConfigureAwait(false);
        Store(url, bin, json, bytes);
        return bin;
    }

    private bool TryHit(string url, string bin, string json)
    {
        lock (_diskLock)
        {
            try
            {
                if (!File.Exists(bin) || !File.Exists(json))
                {
                    return false;
                }

                var meta = JsonSerializer.Deserialize(File.ReadAllText(json), CacheMetadataJsonContext.Default.CacheMetadata);
                if (meta is null
                    || meta.Url != url
                    || meta.Size != new FileInfo(bin).Length
                    || _time.GetUtcNow().UtcDateTime - meta.FetchedUtc >= _limits.MaxAge)
                {
                    return false;
                }

                File.SetLastAccessTimeUtc(bin, _time.GetUtcNow().UtcDateTime);
                return true;
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    private void Store(string url, string bin, string json, byte[] bytes)
    {
        lock (_diskLock)
        {
            try
            {
                Directory.CreateDirectory(directory);
                var now = _time.GetUtcNow().UtcDateTime;
                var tmp = bin + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllBytes(tmp, bytes);
                File.Move(tmp, bin, overwrite: true);
                File.SetLastAccessTimeUtc(bin, now);
                File.WriteAllText(json, JsonSerializer.Serialize(new CacheMetadata(url, now, bytes.LongLength), CacheMetadataJsonContext.Default.CacheMetadata));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new RemoteImageException("network error");
            }

            Evict(keep: bin);
        }
    }

    private void Evict(string keep)
    {
        try
        {
            var files = new DirectoryInfo(directory).EnumerateFiles("*.bin")
                .Select(f => (File: f, Access: f.LastAccessTimeUtc))
                .ToList();
            var total = files.Sum(f => f.File.Length);
            foreach (var (file, _) in files.OrderBy(f => f.Access))
            {
                if (total <= _limits.CacheCapBytes)
                {
                    break;
                }

                if (file.FullName == keep)
                {
                    continue;
                }

                total -= file.Length;
                TryDelete(file.FullName);
                TryDelete(Path.ChangeExtension(file.FullName, ".json"));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Eviction is best effort; the next store retries it.
        }
    }

    private (string Bin, string Json) PathsFor(string url)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(url)));
        return (Path.Combine(directory, hash + ".bin"), Path.Combine(directory, hash + ".json"));
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}

internal sealed record CacheMetadata(string Url, DateTime FetchedUtc, long Size);

[JsonSerializable(typeof(CacheMetadata))]
internal sealed partial class CacheMetadataJsonContext : JsonSerializerContext;
