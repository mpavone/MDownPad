using MDownPad.Core.Settings;

namespace MDownPad.Core.Tests.Settings;

public sealed class AppPathsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mdownpad-paths-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static Func<string, string?> Env(Dictionary<string, string> vars) =>
        name => vars.GetValueOrDefault(name);

    [Fact]
    public void AppPaths_PortableFileNextToExe_IsPortable()
    {
        var portable = Path.Combine(_dir, "mdownpad.settings.json");
        File.WriteAllText(portable, "{}");

        var paths = new AppPaths(_dir, HostOs.Linux, Env([]), Path.Combine(_dir, "home"));

        Assert.True(paths.IsPortable);
        Assert.Equal(portable, paths.SettingsFile);
    }

    [Fact]
    public void AppPaths_Linux_HonorsXdgConfigHome()
    {
        var home = Path.Combine(_dir, "home");
        var cfg = Path.Combine(_dir, "cfg");
        var cache = Path.Combine(_dir, "cch");
        var paths = new AppPaths(_dir, HostOs.Linux,
            Env(new() { ["XDG_CONFIG_HOME"] = cfg, ["XDG_CACHE_HOME"] = cache }), home);

        Assert.False(paths.IsPortable);
        Assert.Equal(Path.Combine(cfg, "mdownpad", "settings.json"), paths.SettingsFile);
        Assert.Equal(Path.Combine(cache, "mdownpad"), paths.CacheDir);
    }

    [Fact]
    public void AppPaths_Linux_DefaultsToDotConfig()
    {
        var home = Path.Combine(_dir, "home");
        var paths = new AppPaths(_dir, HostOs.Linux, Env([]), home);

        Assert.Equal(Path.Combine(home, ".config", "mdownpad", "settings.json"), paths.SettingsFile);
        Assert.Equal(Path.Combine(home, ".cache", "mdownpad"), paths.CacheDir);
    }

    [Fact]
    public void AppPaths_Linux_IgnoresRelativeXdgValues()
    {
        var home = Path.Combine(_dir, "home");
        var paths = new AppPaths(_dir, HostOs.Linux,
            Env(new() { ["XDG_CONFIG_HOME"] = "rel/cfg", ["XDG_CACHE_HOME"] = "rel/cache" }), home);

        Assert.Equal(Path.Combine(home, ".config", "mdownpad", "settings.json"), paths.SettingsFile);
        Assert.Equal(Path.Combine(home, ".cache", "mdownpad"), paths.CacheDir);
    }

    [Fact]
    public void AppPaths_Windows_UsesAppData()
    {
        var appData = Path.Combine(_dir, "Roaming");
        var local = Path.Combine(_dir, "Local");
        var paths = new AppPaths(_dir, HostOs.Windows,
            Env(new() { ["APPDATA"] = appData, ["LOCALAPPDATA"] = local }), Path.Combine(_dir, "home"));

        Assert.Equal(Path.Combine(appData, "MDownPad", "settings.json"), paths.SettingsFile);
        Assert.Equal(Path.Combine(local, "MDownPad", "Cache"), paths.CacheDir);
    }

    [Fact]
    public void AppPaths_MacOs_UsesLibrary()
    {
        var home = Path.Combine(_dir, "home");
        var paths = new AppPaths(_dir, HostOs.MacOS, Env([]), home);

        Assert.Equal(Path.Combine(home, "Library", "Application Support", "MDownPad", "settings.json"), paths.SettingsFile);
        Assert.Equal(Path.Combine(home, "Library", "Caches", "MDownPad"), paths.CacheDir);
    }

    [Fact]
    public void Store_Windows_UsesTheStoreFolders()
    {
        var appData = Path.Combine(_dir, "Roaming");
        var local = Path.Combine(_dir, "Local");
        var paths = new AppPaths(_dir, HostOs.Windows,
            Env(new() { ["APPDATA"] = appData, ["LOCALAPPDATA"] = local }), Path.Combine(_dir, "home"), Edition.Store);

        Assert.Equal(Path.Combine(appData, "MDownPad Store", "settings.json"), paths.SettingsFile);
        Assert.Equal(Path.Combine(local, "MDownPad Store", "Cache"), paths.CacheDir);
    }

    [Fact]
    public void Store_Linux_UsesTheStoreFolders()
    {
        var home = Path.Combine(_dir, "home");
        var paths = new AppPaths(_dir, HostOs.Linux, Env([]), home, Edition.Store);

        Assert.Equal(Path.Combine(home, ".config", "mdownpad-store", "settings.json"), paths.SettingsFile);
        Assert.Equal(Path.Combine(home, ".cache", "mdownpad-store"), paths.CacheDir);
    }

    [Fact]
    public void Store_IgnoresPortableFile()
    {
        File.WriteAllText(Path.Combine(_dir, "mdownpad.settings.json"), "{}");
        var appData = Path.Combine(_dir, "Roaming");
        var paths = new AppPaths(_dir, HostOs.Windows,
            Env(new() { ["APPDATA"] = appData, ["LOCALAPPDATA"] = appData }), Path.Combine(_dir, "home"), Edition.Store);

        Assert.False(paths.IsPortable);
        Assert.Equal(Path.Combine(appData, "MDownPad Store", "settings.json"), paths.SettingsFile);
    }

    [Fact]
    public void Standard_Windows_IsUnchanged()
    {
        var appData = Path.Combine(_dir, "Roaming");
        var local = Path.Combine(_dir, "Local");
        var paths = new AppPaths(_dir, HostOs.Windows,
            Env(new() { ["APPDATA"] = appData, ["LOCALAPPDATA"] = local }), Path.Combine(_dir, "home"), Edition.Standard);

        Assert.Equal(Path.Combine(appData, "MDownPad", "settings.json"), paths.SettingsFile);
        Assert.Equal(Path.Combine(local, "MDownPad", "Cache"), paths.CacheDir);
    }

    // Settings of MDownPad's earlier name (MDpad 0.2.0) are copied once, so renaming does not reset them.
    [Fact]
    public void Legacy_Windows_SettingsAreCopied()
    {
        var appData = Path.Combine(_dir, "Roaming");
        Directory.CreateDirectory(Path.Combine(appData, "MDpad"));
        File.WriteAllText(Path.Combine(appData, "MDpad", "settings.json"), "{\"old\":1}");
        var paths = new AppPaths(_dir, HostOs.Windows,
            Env(new() { ["APPDATA"] = appData, ["LOCALAPPDATA"] = appData }), Path.Combine(_dir, "home"));

        Assert.True(paths.MigrateLegacySettings());

        Assert.Equal("{\"old\":1}", File.ReadAllText(Path.Combine(appData, "MDownPad", "settings.json")));
        Assert.True(File.Exists(Path.Combine(appData, "MDpad", "settings.json")));
    }

    [Fact]
    public void Legacy_Linux_SettingsAreCopied()
    {
        var home = Path.Combine(_dir, "home");
        Directory.CreateDirectory(Path.Combine(home, ".config", "mdpad"));
        File.WriteAllText(Path.Combine(home, ".config", "mdpad", "settings.json"), "{}");
        var paths = new AppPaths(_dir, HostOs.Linux, Env([]), home);

        Assert.True(paths.MigrateLegacySettings());
        Assert.True(File.Exists(Path.Combine(home, ".config", "mdownpad", "settings.json")));
    }

    [Fact]
    public void Legacy_NeverOverwritesNewSettings()
    {
        var home = Path.Combine(_dir, "home");
        Directory.CreateDirectory(Path.Combine(home, ".config", "mdpad"));
        Directory.CreateDirectory(Path.Combine(home, ".config", "mdownpad"));
        File.WriteAllText(Path.Combine(home, ".config", "mdpad", "settings.json"), "old");
        File.WriteAllText(Path.Combine(home, ".config", "mdownpad", "settings.json"), "new");
        var paths = new AppPaths(_dir, HostOs.Linux, Env([]), home);

        Assert.False(paths.MigrateLegacySettings());
        Assert.Equal("new", File.ReadAllText(paths.SettingsFile));
    }

    [Fact]
    public void Legacy_NothingToCopy_ReturnsFalse()
    {
        var paths = new AppPaths(_dir, HostOs.Linux, Env([]), Path.Combine(_dir, "home"));

        Assert.False(paths.MigrateLegacySettings());
        Assert.False(File.Exists(paths.SettingsFile));
    }

    [Fact]
    public void Legacy_PortableFile_StaysPortable()
    {
        File.WriteAllText(Path.Combine(_dir, "mdpad.settings.json"), "{\"p\":1}");
        var paths = new AppPaths(_dir, HostOs.Windows, Env([]), Path.Combine(_dir, "home"));

        Assert.True(paths.IsPortable);
        Assert.Equal(Path.Combine(_dir, "mdownpad.settings.json"), paths.SettingsFile);
        Assert.True(paths.MigrateLegacySettings());
        Assert.Equal("{\"p\":1}", File.ReadAllText(paths.SettingsFile));
    }

    [Fact]
    public void Legacy_StoreEdition_HasNone()
    {
        var appData = Path.Combine(_dir, "Roaming");
        Directory.CreateDirectory(Path.Combine(appData, "MDpad"));
        File.WriteAllText(Path.Combine(appData, "MDpad", "settings.json"), "{}");
        var paths = new AppPaths(_dir, HostOs.Windows,
            Env(new() { ["APPDATA"] = appData, ["LOCALAPPDATA"] = appData }), Path.Combine(_dir, "home"), Edition.Store);

        Assert.False(paths.MigrateLegacySettings());
        Assert.False(File.Exists(paths.SettingsFile));
    }
}
