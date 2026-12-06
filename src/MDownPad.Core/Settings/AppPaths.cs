namespace MDownPad.Core.Settings;

public enum HostOs
{
    Windows,
    Linux,
    MacOS,
}

/// <summary>
/// Resolves where settings and cache live; a settings file next to the executable means portable mode. The Store
/// edition has its own folders (so it never shares settings with a normal copy) and is never portable.
/// </summary>
public sealed class AppPaths
{
    public const string PortableFileName = "mdownpad.settings.json";

    // MDownPad was called MDpad up to 0.2.0: its settings are copied once from the old places (MigrateLegacySettings).
    private const string LegacyPortableFileName = "mdpad.settings.json";

    public AppPaths(
        string executableDir, HostOs os, Func<string, string?> getEnv, string homeDir, Edition edition = Edition.Standard)
    {
        var store = edition == Edition.Store;
        var portable = Path.Combine(executableDir, PortableFileName);
        var legacyPortable = Path.Combine(executableDir, LegacyPortableFileName);
        IsPortable = !store && (File.Exists(portable) || File.Exists(legacyPortable));
        var name = store ? "MDownPad Store" : "MDownPad";
        var linuxName = store ? "mdownpad-store" : "mdownpad";

        string config;
        string legacyConfig;
        switch (os)
        {
            case HostOs.Windows:
                var appData = NonEmpty(getEnv("APPDATA")) ?? Path.Combine(homeDir, "AppData", "Roaming");
                config = Path.Combine(appData, name);
                legacyConfig = Path.Combine(appData, "MDpad");
                CacheDir = Path.Combine(
                    NonEmpty(getEnv("LOCALAPPDATA")) ?? Path.Combine(homeDir, "AppData", "Local"), name, "Cache");
                break;
            case HostOs.MacOS:
                config = Path.Combine(homeDir, "Library", "Application Support", name);
                legacyConfig = Path.Combine(homeDir, "Library", "Application Support", "MDpad");
                CacheDir = Path.Combine(homeDir, "Library", "Caches", name);
                break;
            default:
                var configHome = Absolute(getEnv("XDG_CONFIG_HOME")) ?? Path.Combine(homeDir, ".config");
                config = Path.Combine(configHome, linuxName);
                legacyConfig = Path.Combine(configHome, "mdpad");
                CacheDir = Path.Combine(Absolute(getEnv("XDG_CACHE_HOME")) ??Path.Combine(homeDir, ".cache"), linuxName);
                break;
        }

        SettingsFile = IsPortable ? portable : Path.Combine(config, "settings.json");
        // The Store edition never existed under the old name.
        _legacySettingsFile = store ? null : IsPortable ? legacyPortable : Path.Combine(legacyConfig, "settings.json");
    }

    private readonly string? _legacySettingsFile;

    /// <summary>
    /// Copies the settings of MDpad (this app's name up to 0.2.0) to <see cref="SettingsFile"/> when only the old file
    /// exists. The old file is left in place. Returns whether a copy was made; never throws.
    /// </summary>
    public bool MigrateLegacySettings()
    {
        try
        {
            if (_legacySettingsFile is null || File.Exists(SettingsFile) || !File.Exists(_legacySettingsFile))
            {
                return false;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
            File.Copy(_legacySettingsFile, SettingsFile);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public string SettingsFile { get; }

    public bool IsPortable { get; }

    public string CacheDir { get; }

    public static AppPaths ForCurrentProcess()
    {
        var os = OperatingSystem.IsWindows() ? HostOs.Windows
            : OperatingSystem.IsMacOS() ? HostOs.MacOS
            : HostOs.Linux;
        return new AppPaths(
            Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory,
            os,
            Environment.GetEnvironmentVariable,
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            AppEdition.Current);
    }

    // The XDG spec says relative values must be ignored.
    private static string? Absolute(string? value) => !string.IsNullOrEmpty(value) && Path.IsPathRooted(value) ? value : null;

    private static string? NonEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;
}
