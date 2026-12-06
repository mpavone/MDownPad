using System.Net;
using MDownPad.Core.RemoteImages;
using MDownPad.Core.Tests.Fakes;

namespace MDownPad.Core.Tests.RemoteImages;

public class RemoteImageFetcherTests
{
    private static readonly Uri Url = new("https://example.com/a.png");

    [Fact]
    public async Task Fetch_ReturnsBody()
    {
        var handler = FakeHttpHandler.Bytes([1, 2, 3]);
        using var fetcher = new RemoteImageFetcher(handler);

        Assert.Equal(new byte[] { 1, 2, 3 }, await fetcher.FetchAsync(Url, CancellationToken.None));
    }

    [Fact]
    public async Task Fetch_FollowsUpTo5Redirects_ThenFails()
    {
        var hops = 0;
        var handler = new FakeHttpHandler((_, _) =>
            Task.FromResult(FakeHttpHandler.Redirect($"https://example.com/{++hops}")));
        using var fetcher = new RemoteImageFetcher(handler);

        var ex = await Assert.ThrowsAsync<RemoteImageException>(() => fetcher.FetchAsync(Url, CancellationToken.None));

        Assert.Equal("unsupported redirect", ex.Message);
        Assert.Equal(6, handler.RequestCount); // original + 5 followed redirects
    }

    [Fact]
    public async Task Fetch_FiveRedirects_Succeeds()
    {
        var handler = new FakeHttpHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            var n = path == "/a.png" ? 0 : int.Parse(path[1..]);
            return Task.FromResult(n < 5
                ? FakeHttpHandler.Redirect($"/{n + 1}")
                : FakeHttpHandler.Ok([9]));
        });
        using var fetcher = new RemoteImageFetcher(handler);

        Assert.Equal(new byte[] { 9 }, await fetcher.FetchAsync(Url, CancellationToken.None));
    }

    [Fact]
    public async Task Fetch_RedirectToFileScheme_Fails()
    {
        var handler = new FakeHttpHandler((_, _) =>
            Task.FromResult(FakeHttpHandler.Redirect("file:///etc/passwd")));
        using var fetcher = new RemoteImageFetcher(handler);

        var ex = await Assert.ThrowsAsync<RemoteImageException>(() => fetcher.FetchAsync(Url, CancellationToken.None));

        Assert.Equal("unsupported redirect", ex.Message);
    }

    [Fact]
    public async Task Fetch_BodyOverMaxBytes_FailsTooLarge()
    {
        var handler = new FakeHttpHandler((_, _) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new GeneratedContent(21L * 1024 * 1024),
            }));
        using var fetcher = new RemoteImageFetcher(handler);

        var ex = await Assert.ThrowsAsync<RemoteImageException>(() => fetcher.FetchAsync(Url, CancellationToken.None));

        Assert.Equal("too large", ex.Message);
    }

    [Fact]
    public async Task Fetch_Status404_Fails()
    {
        var handler = new FakeHttpHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));
        using var fetcher = new RemoteImageFetcher(handler);

        var ex = await Assert.ThrowsAsync<RemoteImageException>(() => fetcher.FetchAsync(Url, CancellationToken.None));

        Assert.Equal("HTTP 404", ex.Message);
    }

    [Fact]
    public async Task Fetch_SlowerThanTimeout_FailsTimedOut()
    {
        var handler = new FakeHttpHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return FakeHttpHandler.Ok([1]);
        });
        var limits = RemoteImageLimits.Default with { Timeout = TimeSpan.FromMilliseconds(100) };
        using var fetcher = new RemoteImageFetcher(handler, limits);

        var ex = await Assert.ThrowsAsync<RemoteImageException>(() => fetcher.FetchAsync(Url, CancellationToken.None));

        Assert.Equal("timed out", ex.Message);
    }

    [Fact]
    public async Task Fetch_CallerCancellation_PropagatesAsCancellation()
    {
        var handler = new FakeHttpHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return FakeHttpHandler.Ok([1]);
        });
        using var fetcher = new RemoteImageFetcher(handler);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fetcher.FetchAsync(Url, cts.Token));
    }

    [Fact]
    public async Task Fetch_NetworkFailure_FailsNetworkError()
    {
        var handler = new FakeHttpHandler((_, _) => throw new HttpRequestException("boom"));
        using var fetcher = new RemoteImageFetcher(handler);

        var ex = await Assert.ThrowsAsync<RemoteImageException>(() => fetcher.FetchAsync(Url, CancellationToken.None));

        Assert.Equal("network error", ex.Message);
    }

    [Fact]
    public async Task Fetch_SendsUserAgent_AndNoCookieHeader()
    {
        var handler = FakeHttpHandler.Bytes([1]);
        using var fetcher = new RemoteImageFetcher(handler);

        await fetcher.FetchAsync(Url, CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal($"MDownPad/{AppInfo.Version}", request.Headers.UserAgent.ToString());
        Assert.False(request.Headers.Contains("Cookie"));
    }

    [Fact]
    public async Task Fetch_NonHttpScheme_Throws()
    {
        using var fetcher = new RemoteImageFetcher(FakeHttpHandler.Bytes([1]));

        await Assert.ThrowsAsync<ArgumentException>(
            () => fetcher.FetchAsync(new Uri("file:///x"), CancellationToken.None));
    }

    /// <summary>Streams zero bytes without allocating them and without a Content-Length.</summary>
    private sealed class GeneratedContent(long length) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            var chunk = new byte[64 * 1024];
            for (long sent = 0; sent < length; sent += chunk.Length)
            {
                await stream.WriteAsync(chunk);
            }
        }

        protected override bool TryComputeLength(out long len)
        {
            len = 0;
            return false;
        }
    }
}
