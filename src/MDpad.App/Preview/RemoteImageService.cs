using Avalonia.Threading;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MDpad.Core.Markdown;
using MDpad.Core.RemoteImages;

namespace MDpad.App.Preview;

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
    private readonly Dictionary<string, (RemoteImageState State, string? Detail)> _states = new(StringComparer.Ordinal);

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

        _states[url] = (RemoteImageState.Loading, null);
        _ = DownloadAsync(url);
    }

    /// <summary>
    /// The downloaded file could not be decoded as an image: the URL fails with "not an image" and its cache entry
    /// is dropped.
    /// </summary>
    public void MarkUndecodable(string url)
    {
        cache.Invalidate(url);
        Set(url, RemoteImageState.Failed, "not an image");
    }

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
            detail = await cache.GetFileAsync(url, CancellationToken.None).ConfigureAwait(false);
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
        _states[url] = (state, detail);
        Changed?.Invoke(url);
    }
}
