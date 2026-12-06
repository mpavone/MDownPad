using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MDownPad.Core.Ipc;

/// <summary>
/// Single-instance channel: the first MDownPad process serves a per-user named pipe; later launches
/// forward their file paths to it. Wire format: 4-byte little-endian length + UTF-8 JSON string
/// array; the server answers one byte (<c>1</c>).
/// </summary>
public sealed class InstanceChannel : IAsyncDisposable
{
    private const int MaxMessageBytes = 1024 * 1024;
    private const int MaxPaths = 1000;
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan DisposeWait = TimeSpan.FromSeconds(2);
    private const PipeOptions Options = PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous;

    private readonly string _pipeName;
    private readonly Action<IReadOnlyList<string>> _onPaths;
    private readonly CancellationTokenSource _cts = new();
    private NamedPipeServerStream? _pending;
    private Task _loop = Task.CompletedTask;
    private int _disposed;

    private InstanceChannel(string pipeName, Action<IReadOnlyList<string>> onPaths, NamedPipeServerStream first)
    {
        _pipeName = pipeName;
        _onPaths = onPaths;
        _pending = first;
    }

    /// <summary>The channel name for <paramref name="userName"/>; the Store edition has its own, so the two editions
    /// never hand files to each other.</summary>
    public static string PipeName(string userName, Edition edition = Edition.Standard)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(userName));
        return "mdownpad-" + Convert.ToHexStringLower(hash)[..16] + (edition == Edition.Store ? "-store" : "");
    }

    /// <summary>
    /// Sends <paramref name="paths"/> (made absolute against this process's cwd) to the running
    /// instance. Returns false if no instance answered within <paramref name="timeout"/>.
    /// </summary>
    public static async Task<bool> TryForwardAsync(string pipeName, IReadOnlyList<string> paths, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            var full = paths.Select(Path.GetFullPath).ToArray();
            var json = JsonSerializer.SerializeToUtf8Bytes(full, InstanceChannelJsonContext.Default.StringArray);
            if (json.Length > MaxMessageBytes) return false;

            var message = new byte[4 + json.Length];
            BinaryPrimitives.WriteInt32LittleEndian(message, json.Length);
            json.CopyTo(message, 4);

            // The server re-creates its listening stream between clients, so an attempt can briefly
            // fail (connect refused, or the connection dropped unanswered) even though a server is
            // alive: retry the whole exchange until the overall timeout expires.
            while (true)
            {
                try
                {
                    if (await ExchangeAsync(pipeName, message, cts.Token).ConfigureAwait(false)) return true;
                }
                catch (IOException)
                {
                }

                await Task.Delay(20, cts.Token).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
        catch (Exception e)
        {
            // Never throws: e.g. a name the platform cannot use (a Unix socket path over its length limit).
            Trace.TraceWarning($"MDownPad: could not forward to instance channel {pipeName}: {e}");
            return false;
        }
    }

    private static async Task<bool> ExchangeAsync(string pipeName, byte[] message, CancellationToken token)
    {
        await using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, Options);
        await client.ConnectAsync(token).ConfigureAwait(false);
        await client.WriteAsync(message, token).ConfigureAwait(false);
        await client.FlushAsync(token).ConfigureAwait(false);

        var answer = new byte[1];
        return await client.ReadAsync(answer, token).ConfigureAwait(false) == 1 && answer[0] == 1;
    }

    /// <summary>Starts serving, or returns null if another server already owns the pipe name or the channel
    /// cannot be created at all (never throws).</summary>
    public static InstanceChannel? TryStartServer(string pipeName, Action<IReadOnlyList<string>> onPaths)
    {
        // On Windows, a second server with maxNumberOfServerInstances = 1 fails with IOException.
        // On Unix the pipe is a Unix domain socket in the temp dir, and creating a second server
        // with the same name may silently unlink/replace the live socket instead of failing. So
        // probe first: if a client can connect, a live server exists. If not, any socket file is
        // stale (e.g. crashed instance) and is safely replaced by the new server.
        if (!OperatingSystem.IsWindows() && IsServerAlive(pipeName)) return null;

        NamedPipeServerStream first;
        try
        {
            first = CreateServerStream(pipeName);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
        catch (Exception e)
        {
            // E.g. a name the platform cannot use (a Unix socket path over its length limit).
            Trace.TraceWarning($"MDownPad: could not create instance channel {pipeName}: {e}");
            return null;
        }

        var channel = new InstanceChannel(pipeName, onPaths, first);
        channel._loop = Task.Run(channel.RunAsync);
        return channel;
    }

    private static bool IsServerAlive(string pipeName)
    {
        try
        {
            using var probe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, Options);
            probe.Connect((int)ProbeTimeout.TotalMilliseconds);
            return true;
        }
        catch (Exception)
        {
            // Timeout, refused, foreign owner, or a name the platform cannot use: no live server to defer to
            // (creating the server then decides).
            return false;
        }
    }

    private static NamedPipeServerStream CreateServerStream(string pipeName) =>
        new(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, Options);

    private async Task RunAsync()
    {
        var token = _cts.Token;
        while (!token.IsCancellationRequested)
        {
            NamedPipeServerStream? stream = null;
            try
            {
                stream = Interlocked.Exchange(ref _pending, null) ?? CreateServerStream(_pipeName);
                await stream.WaitForConnectionAsync(token).ConfigureAwait(false);
                await HandleAsync(stream, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Disposed, or a per-connection timeout; the loop condition decides.
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Broken client or transient pipe-creation failure: keep serving.
                if (!token.IsCancellationRequested)
                    await Task.Delay(50, token).ContinueWith(_ => { }, CancellationToken.None).ConfigureAwait(false);
            }
            finally
            {
                if (stream is not null) await stream.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private async Task HandleAsync(NamedPipeServerStream stream, CancellationToken token)
    {
        string[]? paths;
        using (var cts = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            cts.CancelAfter(ReadTimeout);
            try
            {
                paths = await ReadMessageAsync(stream, cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                return; // slow/stuck client: drop the connection, keep serving
            }
        }

        if (paths is null) return; // malformed or oversized

        try
        {
            await stream.WriteAsync(new byte[] { 1 }, token).ConfigureAwait(false);
            await stream.FlushAsync(token).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // Client went away before reading the answer; still deliver the paths.
        }

        var valid = paths.Where(p => !string.IsNullOrEmpty(p) && Path.IsPathRooted(p)).ToArray();
        try
        {
            _onPaths(valid);
        }
        catch (Exception)
        {
            // A faulty handler must never kill the accept loop.
        }
    }

    private static async Task<string[]?> ReadMessageAsync(Stream stream, CancellationToken token)
    {
        var header = new byte[4];
        if (!await ReadExactAsync(stream, header, token).ConfigureAwait(false)) return null;

        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length < 0 || length > MaxMessageBytes) return null;

        var body = new byte[length];
        if (!await ReadExactAsync(stream, body, token).ConfigureAwait(false)) return null;

        try
        {
            var paths = JsonSerializer.Deserialize(body, InstanceChannelJsonContext.Default.StringArray);
            return paths is { Length: <= MaxPaths } ? paths.Where(p => p is not null).ToArray() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken token)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(read), token).ConfigureAwait(false);
            if (n == 0) return false;
            read += n;
        }

        return true;
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        try
        {
            await _cts.CancelAsync().ConfigureAwait(false);
            await _loop.WaitAsync(DisposeWait).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Disposal is best-effort: a stuck loop is abandoned after DisposeWait.
        }

        if (Interlocked.Exchange(ref _pending, null) is { } unused) await unused.DisposeAsync().ConfigureAwait(false);
        _cts.Dispose();
    }
}

[JsonSerializable(typeof(string[]))]
internal sealed partial class InstanceChannelJsonContext : JsonSerializerContext;
