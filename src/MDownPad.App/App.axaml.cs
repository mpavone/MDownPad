using System.Diagnostics;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;
using MDownPad.App.Services;
using MDownPad.App.ViewModels;
using MDownPad.App.Views;
using MDownPad.App.Views.Dialogs;
using MDownPad.Core.Ipc;
using MDownPad.Core.Settings;

namespace MDownPad.App;

public partial class App : Application
{
    private static AppServices? _services;

    /// <summary>Shared services; created on first access with the real paths unless set earlier (tests set it).</summary>
    public static AppServices Services
    {
        get => _services ??= new AppServices(RealPaths());
        set => _services = value;
    }

    private static AppPaths RealPaths()
    {
        var paths = AppPaths.ForCurrentProcess();
        // Settings of the app's earlier name (MDpad) carry over on the first start.
        paths.MigrateLegacySettings();
        return paths;
    }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        RequestedThemeVariant = ToThemeVariant(Services.Settings.Theme);
    }

    /// <summary>Switches the whole app (and so the preview colors, which are theme resources) to the theme.</summary>
    public static void ApplyTheme(ThemePreference theme)
    {
        if (Current is { } app)
        {
            app.RequestedThemeVariant = ToThemeVariant(theme);
        }
    }

    public static ThemeVariant ToThemeVariant(ThemePreference theme) => theme switch
    {
        ThemePreference.Light => ThemeVariant.Light,
        ThemePreference.Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default,
    };

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var services = Services;
            var workspace = services.Workspace;
            // Every window the workspace adds (startup, File → New Window) gets its view; views close themselves when
            // the workspace removes their window. Only the first window gets the saved placement.
            workspace.Windows.CollectionChanged += (_, e) =>
            {
                foreach (var window in e.NewItems?.OfType<MainWindowViewModel>() ?? [])
                {
                    var view = new MainWindow { DataContext = window };
                    view.RestorePlacement(services.TakeStartupPlacement());
                    view.Show();
                }
            };
            // Later launches are no longer acknowledged once the last window is closing (or, at the latest, on exit).
            Startup.StopServerWithLastWindow(workspace, StopInstanceServer);
            // A change queued just before the last window closed is still written.
            desktop.Exit += (_, _) =>
            {
                services.FlushSettings();
                StopInstanceServer();
            };

            // Browser-preview files older than a day are removed, off the UI thread.
            _ = Task.Run(() => HtmlExportCommands.CleanPreviewCache(services.Paths.CacheDir, DateTime.UtcNow));

            var first = workspace.CreateWindow();
            workspace.LastActiveWindow = first;
            desktop.MainWindow = desktop.Windows.OfType<MainWindow>().First(w => ReferenceEquals(w.DataContext, first));

            // One tab per command-line file; without any, one empty tab.
            var paths = Startup.PrepareArgs(desktop.Args ?? []);
            if (paths.Count > 0)
            {
                workspace.OpenPaths(paths);
            }

            if (first.Tabs.Count == 0)
            {
                first.NewTab();
            }

            // A registration left by a moved or updated copy is silently re-pointed to this one.
            _ = Task.Run(() =>
            {
                try
                {
                    services.FileAssociation.Repair();
                }
                catch (Exception ex)
                {
                    Trace.TraceWarning($"MDownPad: could not repair the file association: {ex}");
                }
            });

            // Paths from later launches (including any that arrived while starting up) open from now on.
            Forwarded?.AttachTo(workspace);

            var crash = new CrashReporter(
                services.Paths.CacheDir,
                workspace,
                (logPath, unsaved) => new CrashDialog(logPath, unsaved).AskAsync(services.DialogOwner()),
                code => ExitAfterCrash(services, code));
            Dispatcher.UIThread.UnhandledException += (_, e) =>
            {
                e.Handled = true;
                crash.Report(e.Exception);
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Paths forwarded by later launches; set by <c>Program.Main</c> before the app is built (null when
    /// running without the single-instance channel, e.g. in tests).</summary>
    internal static ForwardedPaths? Forwarded { get; set; }

    /// <summary>The single-instance server of this (primary) process; set by <c>Program.Main</c>, null when running
    /// without it.</summary>
    internal static InstanceChannel? InstanceServer { get; set; }

    private static void StopInstanceServer()
    {
        var server = InstanceServer;
        InstanceServer = null;
        Startup.StopServer(server);
    }

    /// <summary>Ends the process after the crash dialog. The windows were already dropped from the workspace, and
    /// the UI may be in a broken state, so the process exits right away instead of going through the normal
    /// window-closing path; settings are still written and the server is stopped first (both best-effort).</summary>
    private static void ExitAfterCrash(AppServices services, int code)
    {
        try
        {
            services.FlushSettings();
            StopInstanceServer();
        }
        finally
        {
            Environment.Exit(code);
        }
    }
}
