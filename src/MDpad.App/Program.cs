using Avalonia;
using MDpad.Core.Diagnostics;
using MDpad.Core.Settings;

namespace MDpad.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        var cacheDir = AppPaths.ForCurrentProcess().CacheDir;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
            {
                CrashLog.Write(cacheDir, ex);
            }
        };
        TaskScheduler.UnobservedTaskException += (_, e) => CrashLog.Write(cacheDir, e.Exception);

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
