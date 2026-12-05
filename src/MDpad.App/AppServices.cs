using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using MDpad.App.Services;
using MDpad.App.ViewModels;
using MDpad.App.Views;
using MDpad.Core.Files;
using MDpad.Core.Settings;

namespace MDpad.App;

/// <summary>Composition root: the long-lived services shared by the UI. Later tasks add members.</summary>
public sealed class AppServices
{
    /// <summary>How long a file must stay unchanged on disk before an external change is acted upon.</summary>
    private static readonly TimeSpan FileSettleDelay = TimeSpan.FromMilliseconds(300);

    public AppServices(AppPaths paths)
    {
        Paths = paths;
        SettingsStore = new SettingsStore(paths.SettingsFile);
        Settings = SettingsStore.Load();
        Files = new DocumentFileService();
        Dialogs = new DialogService(FindDialogOwner);
        Workspace = new Workspace(
            new DocumentServices(Files, Dialogs, FileSettleDelay, action => Dispatcher.UIThread.Post(action)),
            Settings);
    }

    public AppPaths Paths { get; }

    public SettingsStore SettingsStore { get; }

    public AppSettings Settings { get; }

    public DocumentFileService Files { get; }

    /// <summary>Opens web links and reveals local files (never opens them).</summary>
    public PlatformLauncher Launcher { get; } = new();

    public IDialogService Dialogs { get; }

    /// <summary>All windows and tabs of the process.</summary>
    public Workspace Workspace { get; }

    /// <summary>Dialogs belong to the window the user last worked in (else any open MDpad window).</summary>
    private Window? FindDialogOwner()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
        {
            return null;
        }

        var windows = desktop.Windows.OfType<MainWindow>().ToList();
        return windows.FirstOrDefault(w => ReferenceEquals(w.DataContext, Workspace.LastActiveWindow))
               ?? windows.FirstOrDefault(w => w.IsActive)
               ?? windows.FirstOrDefault();
    }
}
