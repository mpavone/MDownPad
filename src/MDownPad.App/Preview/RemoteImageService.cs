using System.Globalization;
using Avalonia.Threading;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MDownPad.Core.Markdown;
using MDownPad.Core.RemoteImages;

namespace MDownPad.App.Preview;

/// <summary>Where a remote image stands in this process.</summary>
public enum RemoteImageState
{
    NotRequested,
    Loading,
    Ready,
    Failed,
}

/// <summary>
/// The load state of every remote image URL the previews asked for, shared by all tabs so a URL is downloaded once.
/// Downloads go through the disk cache off the UI thread; their results are posted back to the UI thread, which
/// then raises <see cref="Changed"/>. Nothing here refers to a view: a download that ends after its tab closed
/// only updates the state.
/// </summary>
/// <remarks>Not thread-safe: used on the UI thread only.</remarks>
public sealed class RemoteImageService(RemoteImageCache cache)
{
    private readonly Dictionary<string, (RemoteImageState State, string? Detail, long Version)> _states =
        new(StringComparer.Ordinal);

    /// <summary>URLs already refetched automatically after their cached file went missing.</summary>
    private readonly HashSet<string> _refetched = new(StringComparer.Ordinal);

    /// <summary>Bumped at every finished download or failure, so each outcome gets its own <see cref="KeyToken"/>.</summary>
    private long _version;

    /// <summary>Raised on the UI thread with the URL whose download ended (ready or failed).</summary>
    public event Action<string>? Changed;

    /// <summary>How many handlers listen to <see cref="Changed"/>; for tests (views must not leak).</summary>
    internal int ListenerCount => Changed?.GetInvocationList().Length ?? 0;

    /// <summary>
    /// The state of <paramref name="url"/>; <paramref name="filePathOrError"/> is the cached file when it is
    /// <see cref="RemoteImageState.Ready"/>, the short reason when it is <see cref="RemoteImageState.Failed"/>.
    /// </summary>
    public RemoteImageState GetState(string url, out string? filePathOrError)
    {
        if (_states.TryGetValue(url, out var entry))
        {
            filePathOrError = entry.Detail;
            return entry.State;
        }

        filePathOrError = null;
        return RemoteImageState.NotRequested;
    }

    /// <summary>Starts downloading <paramref name="url"/> unless it was requested already.</summary>
    public void Request(string url)
    {
        if (_states.ContainsKey(url))
        {
            return;
        }

        _states[url] = (RemoteImageState.Loading, null, 0);
        _ = DownloadAsync(url);
    }

    /// <summary>
    /// The downloaded file could not be decoded: the URL fails with <paramref name="reason"/> ("not an image",
    /// "unsupported format", "too large") and its cache entry is dropped (off the UI thread: it takes the cache's
    /// disk lock).
    /// </summary>
    public void MarkUndecodable(string url, string reason = "not an image")
    {
        _ = Task.Run(() => cache.Invalidate(url));
        Set(url, RemoteImageState.Failed, reason);
    }

    /// <summary>
    /// The downloaded file of a ready URL is gone from the disk cache (evicted, or removed by a cache cleaner): it is
    /// downloaded again. Its new outcome gets a new <see cref="KeyToken"/>, so blocks rendered meanwhile rebuild.
    /// </summary>
    public void Refetch(string url)
    {
        // At most one automatic refetch per URL: with the cache cap evicting the oldest-accessed files, a missing
        // file would otherwise loop on re-downloads. Later it fails (retried on reload like other failures).
        if (!_refetched.Add(url))
        {
            _states[url] = (RemoteImageState.Failed, "cache full", ++_version);
            return;
        }

        _states.Remove(url);
        Request(url);
    }

    /// <summary>
    /// What a block key records about <paramref name="url"/>: "loading" while it is not finished (not requested counts
    /// as loading: rendering requests it at once), else the outcome and its version.
    /// </summary>
    internal string KeyToken(string url) =>
        _states.TryGetValue(url, out var entry) && entry.State is RemoteImageState.Ready or RemoteImageState.Failed
            ? (entry.State == RemoteImageState.Ready ? "ready" : "failed") + entry.Version.ToString(CultureInfo.InvariantCulture)
            : "loading";

    /// <summary>
    /// Forgets the failures among <paramref name="urls"/>, so they are requested again (spec: a failed URL is retried
    /// when the document is reloaded or its tab reopened).
    /// </summary>
    public void ForgetFailures(IEnumerable<string> urls)
    {
        foreach (var url in urls)
        {
            if (_states.TryGetValue(url, out var entry) && entry.State == RemoteImageState.Failed)
            {
                _states.Remove(url);
                _refetched.Remove(url);
            }
        }
    }

    /// <summary>The distinct remote (http/https) image URLs in <paramref name="block"/> and its descendants.</summary>
    internal static void CollectUrls(Block block, ISet<string> urls) =>
        BlockSignature.Visit(block, item =>
        {
            if (item is LinkInline { IsImage: true, Url: { } url } && LinkResolver.IsRemote(url))
            {
                urls.Add(url);
            }

            return false;
        });

    private async Task DownloadAsync(string url)
    {
        RemoteImageState state;
        string detail;
        try
        {
            // On the thread pool: a cache hit reads the disk and takes the cache's disk lock synchronously.
            detail = await Task.Run(() => cache.GetFileAsync(url, CancellationToken.None)).ConfigureAwait(false);
            state = RemoteImageState.Ready;
        }
        catch (RemoteImageException e)
        {
            (state, detail) = (RemoteImageState.Failed, e.Message);
        }
        catch (OperationCanceledException)
        {
            (state, detail) = (RemoteImageState.Failed, "cancelled");
        }
        // Deliberately catches everything else too: this task is not observed, and a failed download must only
        // become a placeholder, never a stuck "loading…" or an unobserved exception.
        catch (Exception)
        {
            (state, detail) = (RemoteImageState.Failed, "network error");
        }

        Dispatcher.UIThread.Post(() => Set(url, state, detail));
    }

    private void Set(string url, RemoteImageState state, string? detail)
    {
        _states[url] = (state, detail, ++_version);
        Changed?.Invoke(url);
    }
}
