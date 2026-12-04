namespace MDpad.Core.Files;

public static class PathIdentity
{
    /// <summary>
    /// Canonical key for a path: full path with symlinks resolved to the final target
    /// (for the file itself and its parent directory), upper-invariant on Windows.
    /// </summary>
    public static string Key(string path)
    {
        var full = Path.GetFullPath(path);
        try
        {
            full = ResolveParent(full);
            var info = new FileInfo(full);
            var target = info.Exists ? info.ResolveLinkTarget(returnFinalTarget: true) : null;
            if (target is not null)
            {
                full = Path.GetFullPath(target.FullName);
            }
        }
        catch (IOException)
        {
            // Unresolvable link: fall back to the normalized path.
        }
        catch (UnauthorizedAccessException)
        {
            // Same fallback.
        }

        return OperatingSystem.IsWindows() ? full.ToUpperInvariant() : full;
    }

    public static bool AreSame(string a, string b) => string.Equals(Key(a), Key(b), StringComparison.Ordinal);

    private static string ResolveParent(string full)
    {
        var dir = Path.GetDirectoryName(full);
        if (dir is null)
        {
            return full;
        }

        var info = new DirectoryInfo(dir);
        var resolved = info.Exists ? info.ResolveLinkTarget(returnFinalTarget: true) : null;
        return resolved is null ? full : Path.Combine(Path.GetFullPath(resolved.FullName), Path.GetFileName(full));
    }
}
