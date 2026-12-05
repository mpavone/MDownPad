using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using MDpad.Core.Markdown;
using SkiaSharp;

namespace MDpad.App.Preview.BlockRenderers;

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
            case RemoteImageState.Ready:
                var bitmap = ctx.Images is { } images ? images.AcquireRemote(url, file!) : TryDecode(file!);
                if (bitmap is null)
                {
                    remote.MarkUndecodable(url);
                }

                return bitmap;
            default:
                return null;
        }
    }

    internal static Bitmap? TryDecode(string path)
    {
        try
        {
            // Checked before opening: FIFOs and devices report length 0, and opening a FIFO would block.
            var info = new FileInfo(path);
            if (!info.Exists || info.Length == 0 || info.Length > MaxFileBytes)
            {
                return null;
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length == 0 || stream.Length > MaxFileBytes || ReadDecodeWidth(stream) is not { } width)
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
            return null;
        }
    }

    /// <summary>
    /// Reads only the image header: the width to decode at, or null when the data is not a supported image or would
    /// need too much memory to decode.
    /// </summary>
    private static int? ReadDecodeWidth(Stream stream)
    {
        using var skStream = new SKManagedStream(stream, disposeManagedStream: false);
        using var codec = SKCodec.Create(skStream);
        if (codec is null || codec.Info.Width <= 0 || codec.Info.Height <= 0)
        {
            return null;
        }

        var width = Math.Min(codec.Info.Width, MaxDecodeWidth);
        // The size the decoder really allocates: formats like JPEG can decode directly at a reduced scale.
        var decoded = codec.GetScaledDimensions((float)width / codec.Info.Width);
        return (long)decoded.Width * decoded.Height <= MaxDecodePixels ? width : null;
    }
}
