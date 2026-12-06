using System.Net;

namespace MDownPad.Core.Tests.Fakes;

/// <summary>Scripts responses per request and records every request it sees.</summary>
public sealed class FakeHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
    : HttpMessageHandler
{
    private readonly object _lock = new();
    private readonly List<HttpRequestMessage> _requests = [];

    public IReadOnlyList<HttpRequestMessage> Requests
    {
        get { lock (_lock) { return [.. _requests]; } }
    }

    public int RequestCount => Requests.Count;

    public static FakeHttpHandler Bytes(byte[] body) =>
        new((_, _) => Task.FromResult(Ok(body)));

    public static HttpResponseMessage Ok(byte[] body) =>
        new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };

    public static HttpResponseMessage Redirect(string location) =>
        new(HttpStatusCode.Found) { Headers = { Location = new Uri(location, UriKind.RelativeOrAbsolute) } };

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        lock (_lock)
        {
            _requests.Add(request);
        }

        return respond(request, ct);
    }
}
