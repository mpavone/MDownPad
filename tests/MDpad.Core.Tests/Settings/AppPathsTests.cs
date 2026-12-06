using MDpad.Core.Settings;

namespace MDpad.Core.Tests.Settings;

public sealed class AppPathsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mdpad-paths-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static Func<string, string?> Env(Dictionary<string, string> vars) =>
        name => vars.GetValueOrDefault(name);

    [Fact]
    public void AppPaths_PortableFileNextToExe_IsPortable()
    {
        var portable = Path.Combine(_dir, "mdpad.settings.json");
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
        Assert.Equal(Path.Combine(cfg, "mdpad", "settings.json"), paths.SettingsFile);
        Assert.Equal(Path.Combine(cache, "mdpad"), paths.CacheDir);
    }

    [Fact]
    public void AppPaths_Linux_DefaultsToDotConfig()
    {
        var home = Path.Combine(_dir, "home");
        var paths = new AppPaths(_dir, HostOs.Linux, Env([]), home);

        Assert.Equal(Path.Combine(home, ".config", "mdpad", "settings.json"), paths.SettingsFile);
        Assert.Equal(Path.Combine(home, ".cache", "mdpad"), paths.CacheDir);
    }

    [Fact]
    public void AppPaths_Linux_IgnoresRelativeXdgValues()
    {
        var home = Path.Combine(_dir, "home");
        var paths = new AppPaths(_dir, HostOs.Linux,
            Env(new() { ["XDG_CONFIG_HOME"] = "rel/cfg", ["XDG_CACHE_HOME"] = "rel/cache" }), home);

        Assert.Equal(Path.Combine(home, ".config", "mdpad", "settings.json"), paths.SettingsFile);
        Assert.Equal(Path.Combine(home, ".cache", "mdpad"), paths.CacheDir);
    }

    [Fact]
    public void AppPaths_Windows_UsesAppData()
    {
        var appData = Path.Combine(_dir, "Roaming");
        var local = Path.Combine(_dir, "Local");
        var paths = new AppPaths(_dir, HostOs.Windows,
            Env(new() { ["APPDATA"] = appData, ["LOCALAPPDATA"] = local }), Path.Combine(_dir, "home"));

        Assert.Equal(Path.Combine(appData, "MDpad", "settings.json"), paths.SettingsFile);
        Assert.Equal(Path.Combine(local, "MDpad", "Cache"), paths.CacheDir);
    }

    [Fact]
    public void AppPaths_MacOs_UsesLibrary()
    {
        var home = Path.Combine(_dir, "home");
        var paths = new AppPaths(_dir, HostOs.MacOS, Env([]), home);

        Assert.Equal(Path.Combine(home, "Library", "Application Support", "MDpad", "settings.json"), paths.SettingsFile);
        Assert.Equal(Path.Combine(home, "Library", "Caches", "MDpad"), paths.CacheDir);
    }

    [Fact]
    public void Store_Windows_UsesTheStoreFolders()
    {
        var appData = Path.Combine(_dir, "Roaming");
        var local = Path.Combine(_dir, "Local");
        var paths = new AppPaths(_dir, HostOs.Windows,
            Env(new() { ["APPDATA"] = appData, ["LOCALAPPDATA"] = local }), Path.Combine(_dir, "home"), Edition.Store);

        Assert.Equal(Path.Combine(appData, "MDpad Store", "settings.json"), paths.SettingsFile);
        Assert.Equal(Path.Combine(local, "MDpad Store", "Cache"), paths.CacheDir);
    }

    [Fact]
    public void Store_Linux_UsesTheStoreFolders()
    {
        var home = Path.Combine(_dir, "home");
        var paths = new AppPaths(_dir, HostOs.Linux, Env([]), home, Edition.Store);

        Assert.Equal(Path.Combine(home, ".config", "mdpad-store", "settings.json"), paths.SettingsFile);
        Assert.Equal(Path.Combine(home, ".cache", "mdpad-store"), paths.CacheDir);
    }

    [Fact]
    public void Store_IgnoresPortableFile()
    {
        File.WriteAllText(Path.Combine(_dir, "mdpad.settings.json"), "{}");
        var appData = Path.Combine(_dir, "Roaming");
        var paths = new AppPaths(_dir, HostOs.Windows,
            Env(new() { ["APPDATA"] = appData, ["LOCALAPPDATA"] = appData }), Path.Combine(_dir, "home"), Edition.Store);

        Assert.False(paths.IsPortable);
        Assert.Equal(Path.Combine(appData, "MDpad Store", "settings.json"), paths.SettingsFile);
    }

    [Fact]
    public void Standard_Windows_IsUnchanged()
    {
        var appData = Path.Combine(_dir, "Roaming");
        var local = Path.Combine(_dir, "Local");
        var paths = new AppPaths(_dir, HostOs.Windows,
            Env(new() { ["APPDATA"] = appData, ["LOCALAPPDATA"] = local }), Path.Combine(_dir, "home"), Edition.Standard);

        Assert.Equal(Path.Combine(appData, "MDpad", "settings.json"), paths.SettingsFile);
        Assert.Equal(Path.Combine(local, "MDpad", "Cache"), paths.CacheDir);
    }
}
