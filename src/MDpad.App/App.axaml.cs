using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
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
            desktop.MainWindow = new MainWindow();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
