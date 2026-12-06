using MDownPad.Core.Text;

namespace MDownPad.Core.Files;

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
        var stamp = GetStamp(path) ?? throw new FileNotFoundException("File not found.", path);
        var bytes = File.ReadAllBytes(path);
        var decoded = forced is { } kind ? TextCodec.Decode(bytes, kind) : TextCodec.Decode(bytes);
        return new LoadedFile(path, decoded.Text, decoded.Encoding, stamp);
    }

    public FileStamp Save(string path, string text, TextEncodingInfo encoding)
    {
        if (!TextCodec.TryEncode(text, encoding, out var bytes))
        {
            throw new UnrepresentableTextException(encoding);
        }

        var target = PathIdentity.Resolve(path);
        var dir = Path.GetDirectoryName(target)!;
        var temp = Path.Combine(dir, $".{Path.GetFileName(target)}.mdownpad-{Guid.NewGuid():N}.tmp");
        try
        {
            var options = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
                Options = FileOptions.WriteThrough,
            };
            if (!OperatingSystem.IsWindows() && File.Exists(target))
            {
                // Never create the temp file wider than the document it replaces.
                options.UnixCreateMode = File.GetUnixFileMode(target);
            }

            using (var stream = new FileStream(temp, options))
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

    /// <summary>The stamp of the file <paramref name="path"/> names, following symbolic links to their target;
    /// null when there is no such file (including a dangling link).</summary>
    public static FileStamp? GetStamp(string path)
    {
        var info = new FileInfo(PathIdentity.Resolve(path));
        return info.Exists ? new FileStamp(info.LastWriteTimeUtc, info.Length) : null;
    }
}
