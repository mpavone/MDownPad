namespace MDownPad.Core.Association;

/// <summary>Finds helper executables by absolute path only, never via the current or application directory.</summary>
public static class ToolLocator
{
    private const string FallbackDirectory = "/usr/bin/";

    /// <summary>
    /// Looks <paramref name="name"/> up in the absolute entries of a Unix <paramref name="searchPath"/>
    /// (empty and relative entries are skipped), then in /usr/bin. Returns null when not found.
    /// </summary>
    public static string? Find(string name, string? searchPath, Func<string, bool> fileExists)
    {
        foreach (var entry in (searchPath ?? string.Empty).Split(':'))
        {
            if (!entry.StartsWith('/'))
            {
                continue;
            }

            var candidate = entry.TrimEnd('/') + "/" + name;
            if (fileExists(candidate))
            {
                return candidate;
            }
        }

        var fallback = FallbackDirectory + name;
        return fileExists(fallback) ? fallback : null;
    }
}
