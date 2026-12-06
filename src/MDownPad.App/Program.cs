using Avalonia;
using MDownPad.Core;
using MDownPad.Core.Cli;
using MDownPad.Core.Diagnostics;
using MDownPad.Core.Settings;

namespace MDownPad.App;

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

        // Console mode (-mode cmd, or Markdown piped in) prints and exits before anything of the window starts, so
        // it also works without a display. The window gets its arguments without the -mode option. The Store edition
        // has no console mode and always opens the window.
        var plan = AppEdition.IsStore
            ? CommandLine.PlanForStore(args)
            : CommandLine.Plan(args, SystemConsole.ProbeStdin());
        if (plan is not GuiLaunch gui)
        {
            return SystemConsole.Run(plan);
        }

        args = [.. gui.Args];

        // Single instance, decided before Avalonia is built so a forwarding launch exits quickly. Forwarded paths
        // are held until the app attaches its workspace. Any failure here is logged and MDownPad runs without IPC:
        // the election must never keep it from starting.
        var forwarded = new ForwardedPaths();
        StartupElection election;
        try
        {
            election = Startup.ElectAsync(args, Startup.PipeNameForCurrentUser(), forwarded.Receive, LogError)
                .GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            LogError(ex);
            election = new StartupElection(false, null);
        }

        if (election.HandedOff)
        {
            return 0;
        }

        App.Forwarded = forwarded;
        App.InstanceServer = election.Server;
        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            Startup.StopServer(election.Server);
        }
    }

    private static void LogError(Exception ex) => CrashLog.Write(CacheDir(), ex);

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            // Linux: software rendering instead of GLX. Loading the Mesa GL drivers (libLLVM, libgallium) pushed idle
            // memory to ~195 MB; software rendering measured 127 MB, within the spec's 150 MB target (§5.11).
            // X11PlatformOptions only affect the X11 backend, so Windows rendering is unchanged.
            // WmClass must match the StartupWMClass of the association's desktop file, so the dock shows MDownPad's icon.
            .With(new X11PlatformOptions
            {
                RenderingMode = [X11RenderingMode.Software],
                WmClass = MDownPad.Core.Association.DesktopEntry.WindowClass,
            })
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
            return Path.Combine(Path.GetTempPath(), "mdownpad");
        }
    }
}
