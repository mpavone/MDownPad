namespace MDpad.Core.Settings;

public enum HostOs
{
    Windows,
    Linux,
    MacOS,
}

/// <summary>Resolves where settings and cache live; a settings file next to the executable means portable mode.</summary>
public sealed class AppPaths
{
    public const string PortableFileName = "mdpad.settings.json";

    public AppPaths(string executableDir, HostOs os, Func<string, string?> getEnv, string homeDir)
    {
        var portable = Path.Combine(executableDir, PortableFileName);
        IsPortable = File.Exists(portable);

        string config;
        switch (os)
        {
            case HostOs.Windows:
                config = Path.Combine(NonEmpty(getEnv("APPDATA")) ?? Path.Combine(homeDir, "AppData", "Roaming"), "MDpad");
                CacheDir = Path.Combine(
                    NonEmpty(getEnv("LOCALAPPDATA")) ?? Path.Combine(homeDir, "AppData", "Local"), "MDpad", "Cache");
                break;
            case HostOs.MacOS:
                config = Path.Combine(homeDir, "Library", "Application Support", "MDpad");
                CacheDir = Path.Combine(homeDir, "Library", "Caches", "MDpad");
                break;
            default:
                config = Path.Combine(Absolute(getEnv("XDG_CONFIG_HOME")) ?? Path.Combine(homeDir, ".config"), "mdpad");
                CacheDir = Path.Combine(Absolute(getEnv("XDG_CACHE_HOME")) ??Path.Combine(homeDir, ".cache"), "mdpad");
                break;
        }

        SettingsFile = IsPortable ? portable : Path.Combine(config, "settings.json");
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
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    }

    // The XDG spec says relative values must be ignored.
    private static string? Absolute(string? value) => !string.IsNullOrEmpty(value) && Path.IsPathRooted(value) ? value : null;

    private static string? NonEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;
}
