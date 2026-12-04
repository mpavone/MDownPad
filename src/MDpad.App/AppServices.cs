using MDpad.App.Services;
using MDpad.Core.Files;
using MDpad.Core.Settings;

namespace MDpad.App;

/// <summary>Composition root: the long-lived services shared by the UI. Later tasks add members.</summary>
public sealed class AppServices
{
    public AppServices(AppPaths paths)
    {
        Paths = paths;
        SettingsStore = new SettingsStore(paths.SettingsFile);
        Settings = SettingsStore.Load();
        Files = new DocumentFileService();
    }

    public AppPaths Paths { get; }

    public SettingsStore SettingsStore { get; }

    public AppSettings Settings { get; }

    public DocumentFileService Files { get; }

    /// <summary>Opens web links and reveals local files (never opens them).</summary>
    public PlatformLauncher Launcher { get; } = new();
}
