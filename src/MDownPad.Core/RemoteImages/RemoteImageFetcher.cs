using System.Net;
using System.Net.Http.Headers;

namespace MDownPad.Core.RemoteImages;

public sealed class RemoteImageFetcher : IDisposable
{
    private readonly HttpClient _client;
    private readonly RemoteImageLimits _limits;
    private readonly SemaphoreSlim _gate;

    public RemoteImageFetcher(HttpMessageHandler? handler = null, RemoteImageLimits? limits = null)
    {
        _limits = limits ?? RemoteImageLimits.Default;
        handler ??= new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            Credentials = null,
            UseProxy = true,
        };
        // The per-image timeout is enforced by FetchAsync, not by the client.
        _client = new HttpClient(handler) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
        _client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("MDownPad", AppInfo.Version));
        _gate = new SemaphoreSlim(_limits.MaxConcurrent);
    }

    public async Task<byte[]> FetchAsync(Uri url, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!IsHttp(url))
        {
            throw new ArgumentException("Only http and https URLs can be fetched.", nameof(url));
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(_limits.Timeout);
            try
            {
                return await DownloadAsync(url, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new RemoteImageException("timed out");
            }
            catch (HttpRequestException)
            {
                throw new RemoteImageException("network error");
            }
            catch (IOException)
            {
                throw new RemoteImageException("network error");
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<byte[]> DownloadAsync(Uri url, CancellationToken ct)
    {
        var current = url;
        for (var hop = 0; ; hop++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            using var response = await _client
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

            if (IsRedirect(response.StatusCode))
            {
                var location = response.Headers.Location;
                if (location is null || hop >= _limits.MaxRedirects)
                {
                    throw new RemoteImageException("unsupported redirect");
                }

                current = location.IsAbsoluteUri ? location : new Uri(current, location);
                if (!IsHttp(current))
                {
                    throw new RemoteImageException("unsupported redirect");
                }

                continue;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new RemoteImageException($"HTTP {(int)response.StatusCode}");
            }

            return await ReadBodyAsync(response.Content, ct).ConfigureAwait(false);
        }
    }

    private async Task<byte[]> ReadBodyAsync(HttpContent content, CancellationToken ct)
    {
        if (content.Headers.ContentLength > _limits.MaxBytes)
        {
            throw new RemoteImageException("too large");
        }

        await using var stream = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > _limits.MaxBytes)
            {
                throw new RemoteImageException("too large");
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private static bool IsHttp(Uri uri) =>
        uri.IsAbsoluteUri && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private static bool IsRedirect(HttpStatusCode code) =>
        code is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    public void Dispose()
    {
        _client.Dispose();
        _gate.Dispose();
    }
}
