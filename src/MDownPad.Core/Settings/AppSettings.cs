using System.Text.Json.Serialization;

namespace MDownPad.Core.Settings;

public enum ThemePreference
{
    System,
    Light,
    Dark,
}

public enum ViewMode
{
    Edit,
    Split,
    Preview,
}

public enum ScrollSyncMode
{
    Off,
    EditorToPreview,
    Both,
}

public sealed record WindowPlacement(int X, int Y, int Width, int Height, bool Maximized);

public sealed class AppSettings
{
    public const double MinZoom = 0.5;
    public const double MaxZoom = 3.0;
    public const double ZoomStep = 0.1;

    public ThemePreference Theme { get; set; } = ThemePreference.System;

    public double Zoom { get; set; } = 1.0;

    public bool WordWrap { get; set; } = true;

    /// <summary>The editor shows line numbers. On by default (also for settings files written before it existed).</summary>
    public bool ShowLineNumbers { get; set; } = true;

    /// <summary>The formatting toolbar is shown above the editor (Edit and Split mode). On by default (also for
    /// settings files written before it existed).</summary>
    public bool ShowFormatToolbar { get; set; } = true;

    /// <summary>Every tab loads its remote (http/https) images without asking. Off by default: no network request
    /// without the user's consent.</summary>
    public bool LoadRemoteImages { get; set; }

    public double SplitterRatio { get; set; } = 0.5;

    public ScrollSyncMode ScrollSync { get; set; } = ScrollSyncMode.EditorToPreview;

    public List<string> RecentFiles { get; set; } = [];

    public WindowPlacement? Window { get; set; }
}

[JsonSourceGenerationOptions(UseStringEnumConverter = true, WriteIndented = true)]
[JsonSerializable(typeof(AppSettings))]
public sealed partial class SettingsJsonContext : JsonSerializerContext;
