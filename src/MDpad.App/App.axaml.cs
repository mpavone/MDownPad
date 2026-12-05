using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using MDpad.App.ViewModels;
using MDpad.App.Views;
using MDpad.Core.Settings;

namespace MDpad.App;

public partial class App : Application
{
    private static AppServices? _services;

    /// <summary>Shared services; created on first access with the real paths unless set earlier (tests set it).</summary>
    public static AppServices Services
    {
        get => _services ??= new AppServices(AppPaths.ForCurrentProcess());
        set => _services = value;
    }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        RequestedThemeVariant = ToThemeVariant(Services.Settings.Theme);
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
            var workspace = Services.Workspace;
            // Every window the workspace adds (startup, File → New Window) gets its view; views close themselves when
            // the workspace removes their window.
            workspace.Windows.CollectionChanged += (_, e) =>
            {
                foreach (var window in e.NewItems?.OfType<MainWindowViewModel>() ?? [])
                {
                    new MainWindow { DataContext = window }.Show();
                }
            };

            var first = workspace.CreateWindow();
            workspace.LastActiveWindow = first;
            desktop.MainWindow = desktop.Windows.OfType<MainWindow>().First(w => ReferenceEquals(w.DataContext, first));

            // Command-line files (Task 24 adds forwarding from later launches); without any, one empty tab.
            var paths = desktop.Args ?? [];
            if (paths.Length > 0)
            {
                workspace.OpenPaths(paths);
            }

            if (first.Tabs.Count == 0)
            {
                first.NewTab();
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
