using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using MDownPad.Core.Markdown;
using SkiaSharp;

namespace MDownPad.App.Preview.BlockRenderers;

/// <summary>
/// Image inlines. Local files are loaded; remote (http/https) images only when the context allows them, through its
/// <see cref="RemoteImageService"/>. Anything that cannot be shown — remote and not allowed, still loading, failed,
/// missing, unreadable, not an image, too large — becomes placeholder text instead.
/// </summary>
internal static class ImageInlineRenderer
{
    /// <summary>Images are decoded at most this many pixels wide.</summary>
    public const int MaxDecodeWidth = 2048;

    /// <summary>Larger files are not read at all (the decoder buffers the whole file).</summary>
    public const long MaxFileBytes = 64L * 1024 * 1024;

    /// <summary>
    /// Upper bound for the intermediate bitmap the decoder allocates before scaling down (4 bytes per pixel);
    /// PNG cannot be decoded at a reduced size, so a huge PNG is refused rather than decoded in full.
    /// </summary>
    public const long MaxDecodePixels = 40_000_000;

    /// <summary>The placeholder of an image that is not shown (v1's, also for remote images not allowed).</summary>
    public static string PlaceholderText(string alt, string url) => $"[image: {alt}] {url}";

    /// <summary>
    /// The placeholder for an image <see cref="TryCreate"/> did not show: for an allowed remote image it tells its
    /// load state (call it after <see cref="TryCreate"/>, which may have changed that state).
    /// </summary>
    public static string PlaceholderText(string alt, string url, RenderContext ctx)
    {
        if (LinkResolver.IsRemote(url) && ctx.AllowedRemoteImages is { } remote)
        {
            switch (remote.GetState(url, out var detail))
            {
                case RemoteImageState.NotRequested or RemoteImageState.Loading:
                    return $"[image: {alt}] loading…";
                case RemoteImageState.Failed:
                    return $"[image: {alt}] {url} — not loaded: {detail}";
            }
        }

        return PlaceholderText(alt, url);
    }

    /// <summary>
    /// An <c>md-image</c> control for the image, or null when it must be shown as a placeholder. Embedded in a
    /// text block, the image is measured against the block's width and shrinks (never grows) to fit it.
    /// The bitmap comes from <see cref="RenderContext.Images"/> when the context has one, else it is decoded here.
    /// An allowed remote image not requested yet is requested here.
    /// </summary>
    public static Control? TryCreate(string url, RenderContext ctx)
    {
        var bitmap = LinkResolver.IsRemote(url)
            ? TryAcquireRemote(url, ctx)
            : LinkResolver.ResolveLocalImage(url, ctx.DocumentPath) is { } path
                ? ctx.Images is { } images ? images.Acquire(path) : TryDecode(path)
                : null;
        if (bitmap is null)
        {
            return null;
        }

        var image = new Image { Source = bitmap, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
        image.Classes.Add("md-image");
        return image;
    }

    private static Bitmap? TryAcquireRemote(string url, RenderContext ctx)
    {
        if (ctx.AllowedRemoteImages is not { } remote)
        {
            return null;
        }

        switch (remote.GetState(url, out var file))
        {
            case RemoteImageState.NotRequested:
                remote.Request(url);
                return null;
            case RemoteImageState.Ready when !File.Exists(file):
                // Evicted from the disk cache (or removed by a cleaner) since it was downloaded: not a decode failure.
                remote.Refetch(url);
                return null;
            case RemoteImageState.Ready:
                var bitmap = ctx.Images is { } images ? images.AcquireRemote(url, file!) : TryDecode(file!);
                if (bitmap is null)
                {
                    remote.MarkUndecodable(url, DecodeFailureReason(file!));
                }

                return bitmap;
            default:
                return null;
        }
    }

    internal static Bitmap? TryDecode(string path) => TryDecode(path, out _);

    /// <summary>
    /// Decodes the image at <paramref name="path"/> within the limits, or returns null with the short reason
    /// (<c>too large</c>, <c>unsupported format</c>, <c>not an image</c>).
    /// </summary>
    internal static Bitmap? TryDecode(string path, out string? failure)
    {
        try
        {
            using var stream = OpenWithinLimits(path, out failure);
            if (stream is null || (ReadDecodeWidth(stream, out failure) is not { } width))
            {
                return null;
            }

            stream.Position = 0;
            return Bitmap.DecodeToWidth(stream, width);
        }
        // Deliberately catches everything: a bad image file (I/O error, access denied, corrupt data the decoder
        // rejects) must only turn into a placeholder, never break the preview.
        catch (Exception)
        {
            failure = "unsupported format";
            return null;
        }
    }

    /// <summary>
    /// Why the image at <paramref name="path"/> cannot be shown, reading only its header (for a bitmap the decoded
    /// image cache could not produce).
    /// </summary>
    internal static string DecodeFailureReason(string path)
    {
        try
        {
            using var stream = OpenWithinLimits(path, out var failure);
            return stream is null || ReadDecodeWidth(stream, out failure) is null
                ? failure ?? "not an image"
                // The header is fine, so the decoder itself rejected the data.
                : "unsupported format";
        }
        catch (Exception)
        {
            return "not an image";
        }
    }

    /// <summary>The file opened for reading, or null (with the reason) when it is empty, missing or too large.</summary>
    private static FileStream? OpenWithinLimits(string path, out string? failure)
    {
        // Checked before opening: FIFOs and devices report length 0, and opening a FIFO would block.
        var info = new FileInfo(path);
        if (!info.Exists || info.Length == 0 || info.Length > MaxFileBytes)
        {
            failure = info.Exists && info.Length > MaxFileBytes ? "too large" : "not an image";
            return null;
        }

        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length == 0 || stream.Length > MaxFileBytes)
        {
            failure = stream.Length > MaxFileBytes ? "too large" : "not an image";
            stream.Dispose();
            return null;
        }

        failure = null;
        return stream;
    }

    /// <summary>
    /// Reads only the image header: the width to decode at, or null (with the reason) when the data is not an image,
    /// is an image format Skia cannot decode, or would need too much memory to decode.
    /// </summary>
    private static int? ReadDecodeWidth(Stream stream, out string? failure)
    {
        using (var skStream = new SKManagedStream(stream, disposeManagedStream: false))
        using (var codec = SKCodec.Create(skStream))
        {
            if (codec is not null && codec.Info.Width > 0 && codec.Info.Height > 0)
            {
                var width = Math.Min(codec.Info.Width, MaxDecodeWidth);
                // The size the decoder really allocates: formats like JPEG can decode directly at a reduced scale.
                var decoded = codec.GetScaledDimensions((float)width / codec.Info.Width);
                failure = (long)decoded.Width * decoded.Height <= MaxDecodePixels ? null : "too large";
                return failure is null ? width : null;
            }

            if (codec is not null)
            {
                failure = "unsupported format";
                return null;
            }
        }

        stream.Position = 0;
        failure = HasKnownImageHeader(stream) ? "unsupported format" : "not an image";
        return null;
    }

    /// <summary>
    /// Whether the data starts like an image format Skia has no codec for (TIFF, PSD, JPEG XL, HEIF/AVIF, SVG), as
    /// opposed to something that is no image at all (an HTML error page, say).
    /// </summary>
    private static bool HasKnownImageHeader(Stream stream)
    {
        var head = new byte[1024];
        var length = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        var bytes = head.AsSpan(0, length);
        if (bytes.StartsWith("II*\0"u8) || bytes.StartsWith("MM\0*"u8) || bytes.StartsWith("8BPS"u8)
            || bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0x0A]) || bytes.StartsWith("\0\0\0\u000CJXL "u8))
        {
            return true;
        }

        if (length >= 12 && bytes.Slice(4, 4).SequenceEqual("ftyp"u8))
        {
            var brand = bytes.Slice(8, 4);
            return brand.SequenceEqual("avif"u8) || brand.SequenceEqual("avis"u8) || brand.SequenceEqual("heic"u8)
                   || brand.SequenceEqual("heix"u8) || brand.SequenceEqual("mif1"u8) || brand.SequenceEqual("msf1"u8);
        }

        // SVG: XML text whose root element is <svg>.
        var text = System.Text.Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        return (text.StartsWith("<svg", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase))
               && text.Contains("<svg", StringComparison.OrdinalIgnoreCase);
    }
}
