using Avalonia;
using Avalonia.Headless;
using MDpad.App;
using MDpad.App.Tests;
using MDpad.Core.Association;
using MDpad.Core.Settings;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace MDpad.App.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()
    {
        // Point the real App at a throwaway settings location so tests never touch user settings.
        var dir = Directory.CreateTempSubdirectory("mdpad-apptests-").FullName;
        App.Services = new AppServices(new AppPaths(
            dir,
            HostOs.Linux,
            name => name switch
            {
                "XDG_CONFIG_HOME" => Path.Combine(dir, "config"),
                "XDG_CACHE_HOME" => Path.Combine(dir, "cache"),
                _ => null,
            },
            dir),
            fileAssociation: new UnavailableFileAssociation());

        return AppBuilder.Configure<App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = true });
    }
}
