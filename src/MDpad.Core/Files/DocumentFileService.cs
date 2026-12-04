using MDpad.Core.Text;

namespace MDpad.Core.Files;

public sealed record FileStamp(DateTime LastWriteUtc, long Length);

public sealed record LoadedFile(string Path, string Text, TextEncodingInfo Encoding, FileStamp Stamp);

public sealed class UnrepresentableTextException : IOException
{
    public UnrepresentableTextException(TextEncodingInfo encoding)
        : base($"The text contains characters that cannot be represented in {encoding.DisplayName}.")
    {
    }
}

public sealed class DocumentFileService
{
    public LoadedFile Load(string path, TextEncodingKind? forced = null)
    {
        var bytes = File.ReadAllBytes(path);
        var stamp = GetStamp(path) ?? throw new FileNotFoundException("File disappeared while loading.", path);
        var decoded = forced is { } kind ? TextCodec.Decode(bytes, kind) : TextCodec.Decode(bytes);
        return new LoadedFile(path, decoded.Text, decoded.Encoding, stamp);
    }

    public FileStamp Save(string path, string text, TextEncodingInfo encoding)
    {
        if (!TextCodec.TryEncode(text, encoding, out var bytes))
        {
            throw new UnrepresentableTextException(encoding);
        }

        var info = new FileInfo(path);
        var target = info.Exists ? info.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? path : path;
        var dir = Path.GetDirectoryName(Path.GetFullPath(target))!;
        var temp = Path.Combine(dir, $".{Path.GetFileName(target)}.mdpad-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                       4096, FileOptions.WriteThrough))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            if (OperatingSystem.IsWindows())
            {
                if (File.Exists(target))
                {
                    File.Replace(temp, target, null);
                }
                else
                {
                    File.Move(temp, target);
                }
            }
            else
            {
                if (File.Exists(target))
                {
                    File.SetUnixFileMode(temp, File.GetUnixFileMode(target));
                }

                File.Move(temp, target, overwrite: true);
            }
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }

        return GetStamp(target) ?? throw new FileNotFoundException("File missing after save.", target);
    }

    public static FileStamp? GetStamp(string path)
    {
        var info = new FileInfo(path);
        return info.Exists ? new FileStamp(info.LastWriteTimeUtc, info.Length) : null;
    }
}
