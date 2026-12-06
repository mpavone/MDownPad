using System.Globalization;
using System.Runtime.InteropServices;

namespace MDownPad.Core.Diagnostics;

/// <summary>Writes unhandled-exception reports to the cache directory.</summary>
public static class CrashLog
{
    private const int MaxCollisions = 100;

    /// <summary>
    /// Writes <c>crash-yyyyMMdd-HHmmss.log</c> (UTC; <c>-1</c>, <c>-2</c>, ... appended on a name collision, so earlier
    /// reports are never overwritten) and returns its path, or "" on failure. Never throws.
    /// </summary>
    public static string Write(string cacheDir, Exception ex)
    {
        try
        {
            Directory.CreateDirectory(cacheDir);
            var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var text = $"{AppInfo.Name} {AppInfo.Version}{Environment.NewLine}" +
                       $"{RuntimeInformation.OSDescription}{Environment.NewLine}{Environment.NewLine}" +
                       ex;
            for (var attempt = 0; attempt <= MaxCollisions; attempt++)
            {
                var suffix = attempt == 0 ? "" : $"-{attempt}";
                var path = Path.Combine(cacheDir, $"crash-{stamp}{suffix}.log");
                try
                {
                    using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
                    using var writer = new StreamWriter(stream);
                    writer.Write(text);
                    return path;
                }
                catch (IOException) when (File.Exists(path))
                {
                    // Name taken: try the next suffix.
                }
            }

            return "";
        }
        catch (Exception)
        {
            return "";
        }
    }
}
