using Avalonia;
using MDpad.Core.Diagnostics;
using MDpad.Core.Settings;

namespace MDpad.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Exceptions outside the UI thread cannot be recovered from here: they are only logged (UI-thread ones are
        // handled by the crash dialog, see App).
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
            {
                CrashLog.Write(CacheDir(), ex);
            }
        };
        TaskScheduler.UnobservedTaskException += (_, e) => CrashLog.Write(CacheDir(), e.Exception);

        // Single instance, decided before Avalonia is built so a forwarding launch exits quickly. Forwarded paths
        // are held until the app attaches its workspace.
        var forwarded = new ForwardedPaths();
        var election = Startup.ElectAsync(args, Startup.PipeNameForCurrentUser(), forwarded.Receive)
            .GetAwaiter().GetResult();
        if (election.HandedOff)
        {
            return 0;
        }

        App.Forwarded = forwarded;
        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            election.Server?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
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
