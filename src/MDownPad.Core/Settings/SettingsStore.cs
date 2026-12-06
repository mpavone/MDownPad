using System.Text.Json;

namespace MDownPad.Core.Settings;

public sealed class SettingsStore(string path)
{
    private const double MinSplitter = 0.1;
    private const double MaxSplitter = 0.9;

    /// <summary>Reads the settings; a missing, unreadable or corrupt file yields defaults. Never throws.</summary>
    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(path))
            {
                return new AppSettings();
            }

            var settings = JsonSerializer.Deserialize(File.ReadAllText(path), SettingsJsonContext.Default.AppSettings)
                ?? new AppSettings();
            return Normalize(settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return new AppSettings();
        }
    }

    /// <summary>Writes a temp file next to the target and moves it over; IO failures are swallowed.</summary>
    public void Save(AppSettings settings)
    {
        string? temp = null;
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
            Directory.CreateDirectory(dir);
            temp = Path.Combine(dir, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, SettingsJsonContext.Default.AppSettings));
            File.Move(temp, path, overwrite: true);
            temp = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Settings are best-effort: a failed save must never disturb the app.
        }
        finally
        {
            if (temp is not null)
            {
                try
                {
                    File.Delete(temp);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Nothing more to do.
                }
            }
        }
    }

    private static AppSettings Normalize(AppSettings s)
    {
        s.Zoom = double.IsFinite(s.Zoom) ? Math.Clamp(s.Zoom, AppSettings.MinZoom, AppSettings.MaxZoom) : 1.0;
        s.SplitterRatio = double.IsFinite(s.SplitterRatio) ? Math.Clamp(s.SplitterRatio, MinSplitter, MaxSplitter) : 0.5;
        if (!Enum.IsDefined(s.Theme))
        {
            s.Theme = ThemePreference.System;
        }

        if (!Enum.IsDefined(s.ScrollSync))
        {
            s.ScrollSync = ScrollSyncMode.EditorToPreview;
        }

        if (s.Window is { Width: <= 0 } or { Height: <= 0 })
        {
            s.Window = null;
        }

        s.RecentFiles ??= [];
        s.RecentFiles.RemoveAll(string.IsNullOrWhiteSpace);
        if (s.RecentFiles.Count > RecentFiles.Max)
        {
            s.RecentFiles.RemoveRange(RecentFiles.Max, s.RecentFiles.Count - RecentFiles.Max);
        }

        return s;
    }
}
