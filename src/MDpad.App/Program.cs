using Avalonia;
using MDpad.Core.Diagnostics;
using MDpad.Core.Settings;

namespace MDpad.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
            {
                CrashLog.Write(CacheDir(), ex);
            }
        };
        TaskScheduler.UnobservedTaskException += (_, e) => CrashLog.Write(CacheDir(), e.Exception);

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    // Resolved lazily so a failure here cannot prevent the handlers from being registered.
    private static string CacheDir()
    {
        try
        {
            return AppPaths.ForCurrentProcess().CacheDir;
        }
        catch (Exception)
        {
            return Path.Combine(Path.GetTempPath(), "mdpad");
        }
    }
}
