using System.Globalization;
using System.Runtime.InteropServices;

namespace MDpad.Core.Diagnostics;

/// <summary>Writes unhandled-exception reports to the cache directory.</summary>
public static class CrashLog
{
    /// <summary>Writes <c>crash-yyyyMMdd-HHmmss.log</c> (UTC) and returns its path, or "" on failure. Never throws.</summary>
    public static string Write(string cacheDir, Exception ex)
    {
        try
        {
            Directory.CreateDirectory(cacheDir);
            var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var path = Path.Combine(cacheDir, $"crash-{stamp}.log");
            var text = $"{AppInfo.Name} {AppInfo.Version}{Environment.NewLine}" +
                       $"{RuntimeInformation.OSDescription}{Environment.NewLine}{Environment.NewLine}" +
                       ex;
            File.WriteAllText(path, text);
            return path;
        }
        catch (Exception)
        {
            return "";
        }
    }
}
