using Avalonia;
using Avalonia.Headless;
using MDownPad.App;
using MDownPad.App.Tests;
using MDownPad.Core.Association;
using MDownPad.Core.Settings;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace MDownPad.App.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()
    {
        // Point the real App at a throwaway settings location so tests never touch user settings.
        var dir = Directory.CreateTempSubdirectory("mdownpad-apptests-").FullName;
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
