namespace MDownPad.Core.Files;

public static class PathIdentity
{
    private const int MaxLinkHops = 40;

    private static readonly char[] Separators = { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar };

    /// <summary>
    /// Canonical key for a path: full path with every symlink (in any segment, including
    /// ancestors and the final target's directory) resolved, upper-invariant on Windows.
    /// Segments that do not exist are kept as-is.
    /// </summary>
    public static string Key(string path)
    {
        var full = Resolve(path);
        return OperatingSystem.IsWindows() ? full.ToUpperInvariant() : full;
    }

    public static bool AreSame(string a, string b) => string.Equals(Key(a), Key(b), StringComparison.Ordinal);

    /// <summary>Full path with all existing symlinks resolved (dangling links resolve to their target path).</summary>
    internal static string Resolve(string path)
    {
        var full = Path.GetFullPath(path);
        try
        {
            return ResolveSegments(full);
        }
        catch (IOException)
        {
            // Unresolvable (e.g. link cycle): fall back to the normalized path.
            return full;
        }
        catch (UnauthorizedAccessException)
        {
            return full;
        }
    }

    private static string ResolveSegments(string full)
    {
        var root = Path.GetPathRoot(full)!;
        var current = root;
        var pending = new Stack<string>(full[root.Length..].Split(Separators, StringSplitOptions.RemoveEmptyEntries).Reverse());
        var hops = 0;
        while (pending.Count > 0)
        {
            var segment = pending.Pop();
            if (segment == ".")
            {
                continue;
            }

            if (segment == "..")
            {
                current = Path.GetDirectoryName(current.TrimEnd(Separators)) ?? root;
                continue;
            }

            var candidate = Path.Combine(current, segment);
            var linkTarget = new FileInfo(candidate).LinkTarget;
            if (linkTarget is null)
            {
                current = candidate;
                continue;
            }

            if (++hops > MaxLinkHops)
            {
                throw new IOException("Too many levels of symbolic links.");
            }

            if (Path.IsPathRooted(linkTarget))
            {
                current = Path.GetPathRoot(linkTarget)!;
                linkTarget = linkTarget[current.Length..];
            }

            foreach (var part in linkTarget.Split(Separators, StringSplitOptions.RemoveEmptyEntries).Reverse())
            {
                pending.Push(part);
            }
        }

        return current;
    }
}
