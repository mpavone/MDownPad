using MDownPad.Core.Settings;

namespace MDownPad.Core.Tests.Settings;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mdownpad-settings-").FullName;

    public void Dispose()
    {
        if (!OperatingSystem.IsWindows())
        {
            foreach (var d in Directory.EnumerateDirectories(_dir))
            {
                File.SetUnixFileMode(d, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Load_MissingFile_ReturnsDefaults()
    {
        var s = new SettingsStore(Path.Combine(_dir, "none.json")).Load();

        Assert.Equal(ThemePreference.System, s.Theme);
        Assert.Equal(1.0, s.Zoom);
        Assert.Equal(ScrollSyncMode.EditorToPreview, s.ScrollSync);
        Assert.True(s.WordWrap);
        Assert.True(s.ShowLineNumbers);
        Assert.True(s.ShowFormatToolbar);
        Assert.Null(s.Window);
    }

    [Fact]
    public void Load_OldFileWithoutShowLineNumbers_ShowsThem()
    {
        var path = Path.Combine(_dir, "s.json");
        File.WriteAllText(path, """{ "WordWrap": false }""");

        Assert.True(new SettingsStore(path).Load().ShowLineNumbers);
    }

    [Fact]
    public void Load_OldFileWithoutShowFormatToolbar_ShowsIt()
    {
        var path = Path.Combine(_dir, "s.json");
        File.WriteAllText(path, """{ "WordWrap": false }""");

        Assert.True(new SettingsStore(path).Load().ShowFormatToolbar);
    }

    [Fact]
    public void ShowFormatToolbarOff_RoundTrips()
    {
        var store = new SettingsStore(Path.Combine(_dir, "s.json"));

        store.Save(new AppSettings { ShowFormatToolbar = false });

        Assert.False(store.Load().ShowFormatToolbar);
    }

    [Fact]
    public void ShowLineNumbersOff_RoundTrips()
    {
        var store = new SettingsStore(Path.Combine(_dir, "s.json"));

        store.Save(new AppSettings { ShowLineNumbers = false });

        Assert.False(store.Load().ShowLineNumbers);
    }

    [Fact]
    public void Load_OldFileWithoutLoadRemoteImages_DefaultsToFalseAndKeepsOtherValues()
    {
        var path = Path.Combine(_dir, "s.json");
        File.WriteAllText(path, """{ "Zoom": 1.5, "Theme": "Dark", "WordWrap": false }""");

        var s = new SettingsStore(path).Load();

        Assert.False(s.LoadRemoteImages);
        Assert.Equal(1.5, s.Zoom);
        Assert.Equal(ThemePreference.Dark, s.Theme);
        Assert.False(s.WordWrap);
    }

    [Fact]
    public void Load_CorruptJson_ReturnsDefaults()
    {
        var path = Path.Combine(_dir, "s.json");
        File.WriteAllText(path, "{ not json");

        var s = new SettingsStore(path).Load();

        Assert.Equal(1.0, s.Zoom);
        Assert.Equal(ThemePreference.System, s.Theme);
    }

    [Fact]
    public void Load_ZoomOutOfRange_IsClamped()
    {
        var path = Path.Combine(_dir, "s.json");
        File.WriteAllText(path, """{ "Zoom": 7.0, "SplitterRatio": 0.99 }""");

        var s = new SettingsStore(path).Load();

        Assert.Equal(3.0, s.Zoom);
        Assert.Equal(0.9, s.SplitterRatio);
    }

    [Fact]
    public void Load_UnknownProperties_KeepDefaults()
    {
        var path = Path.Combine(_dir, "s.json");
        File.WriteAllText(path, """{ "Future": 1, "Theme": "Dark" }""");

        var s = new SettingsStore(path).Load();

        Assert.Equal(ThemePreference.Dark, s.Theme);
        Assert.Equal(1.0, s.Zoom);
    }

    [Fact]
    public void Load_RecentFilesWithNullAndEmpty_AreDropped()
    {
        var path = Path.Combine(_dir, "s.json");
        File.WriteAllText(path, """{ "RecentFiles": [null, "", "  ", "/a.md"] }""");

        var s = new SettingsStore(path).Load();

        Assert.Equal(["/a.md"], s.RecentFiles);
    }

    [Fact]
    public void Load_UndefinedEnumValue_UsesDefault()
    {
        var path = Path.Combine(_dir, "s.json");
        File.WriteAllText(path, """{ "Theme": 99, "ScrollSync": 42 }""");

        var s = new SettingsStore(path).Load();

        Assert.Equal(ThemePreference.System, s.Theme);
        Assert.Equal(ScrollSyncMode.EditorToPreview, s.ScrollSync);
    }

    [Fact]
    public void Load_WindowWithNonPositiveSize_IsDropped()
    {
        var path = Path.Combine(_dir, "s.json");
        File.WriteAllText(path, """{ "Window": { "X": 1, "Y": 2, "Width": 0, "Height": 600, "Maximized": false } }""");

        Assert.Null(new SettingsStore(path).Load().Window);
    }

    [Fact]
    public void SaveThenLoad_RoundTrips()
    {
        var path = Path.Combine(_dir, "sub", "s.json");
        var store = new SettingsStore(path);
        var original = new AppSettings
        {
            Theme = ThemePreference.Dark,
            Zoom = 1.7,
            WordWrap = false,
            SplitterRatio = 0.3,
            ScrollSync = ScrollSyncMode.Both,
            RecentFiles = ["/a.md", "/b.md"],
            Window = new WindowPlacement(10, 20, 800, 600, true),
        };

        store.Save(original);
        var loaded = store.Load();

        Assert.Equal(original.Theme, loaded.Theme);
        Assert.Equal(original.Zoom, loaded.Zoom);
        Assert.Equal(original.WordWrap, loaded.WordWrap);
        Assert.Equal(original.SplitterRatio, loaded.SplitterRatio);
        Assert.Equal(original.ScrollSync, loaded.ScrollSync);
        Assert.Equal(original.RecentFiles, loaded.RecentFiles);
        Assert.Equal(original.Window, loaded.Window);
        Assert.Contains("\"Dark\"", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!));
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void Save_UnwritableLocation_DoesNotThrow()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix only.");
        Assert.SkipWhen(Environment.UserName == "root", "Permissions are not enforced for root.");
        var ro = Directory.CreateDirectory(Path.Combine(_dir, "ro")).FullName;
        File.SetUnixFileMode(ro, UnixFileMode.UserRead | UnixFileMode.UserExecute);

        var ex = Record.Exception(() => new SettingsStore(Path.Combine(ro, "s.json")).Save(new AppSettings()));

        Assert.Null(ex);
    }
}
