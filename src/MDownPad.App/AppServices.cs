using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Threading;
using MDownPad.App.Preview;
using MDownPad.App.Services;
using MDownPad.App.ViewModels;
using MDownPad.App.Views;
using MDownPad.Core.Association;
using MDownPad.Core.Files;
using MDownPad.Core.RemoteImages;
using MDownPad.Core.Settings;

namespace MDownPad.App;

/// <summary>Composition root: the long-lived services shared by the UI, and the persistence of the settings.</summary>
public sealed class AppServices
{
    /// <summary>How long a file must stay unchanged on disk before an external change is acted upon.</summary>
    private static readonly TimeSpan FileSettleDelay = TimeSpan.FromMilliseconds(300);

    /// <summary>True once the first window took the saved placement.</summary>
    private bool _startupPlacementTaken;

    /// <summary>True while a settings write is queued (see <see cref="SaveSettings"/>).</summary>
    private bool _savePending;

    /// <param name="paths">Where the settings file lives.</param>
    /// <param name="dialogs">The dialog service; null for the real one (tests pass a fake).</param>
    /// <param name="fileAssociation">The file association; null for the real one of this process (tests pass a fake
    /// or an unavailable one so they never touch the desktop).</param>
    public AppServices(AppPaths paths, IDialogService? dialogs = null, IFileAssociation? fileAssociation = null)
    {
        Paths = paths;
        SettingsStore = new SettingsStore(paths.SettingsFile);
        Settings = SettingsStore.Load();
        Files = new DocumentFileService();
        Dialogs = dialogs ?? new DialogService(DialogOwner);
        FileAssociation = fileAssociation ?? MDownPad.Core.Association.FileAssociation.ForCurrentProcess(LoadIconPng);
        AssociationController = new FileAssociationController(FileAssociation, Dialogs);
        Workspace = new Workspace(
            new DocumentServices(Files, Dialogs, FileSettleDelay, action => Dispatcher.UIThread.Post(action)),
            Settings);
        Workspace.SettingsSaveRequested += (_, _) => SaveSettings();
        RemoteImages = new RemoteImageService(
            new RemoteImageCache(Path.Combine(paths.CacheDir, "images"), new RemoteImageFetcher()));
    }

    public AppPaths Paths { get; }

    public SettingsStore SettingsStore { get; }

    public AppSettings Settings { get; }

    public DocumentFileService Files { get; }

    /// <summary>Opens web links and reveals local files (never opens them).</summary>
    public PlatformLauncher Launcher { get; } = new();

    public IDialogService Dialogs { get; }

    /// <summary>Remote images of every tab: downloaded only for tabs that allow them, at most once per URL.</summary>
    public RemoteImageService RemoteImages { get; }

    /// <summary>Per-user registration as the .md handler.</summary>
    public IFileAssociation FileAssociation { get; }

    /// <summary>Drives the File-menu association toggle.</summary>
    public FileAssociationController AssociationController { get; }

    /// <summary>The 256 px app icon (PNG bytes) installed with the Linux association.</summary>
    internal static byte[] LoadIconPng()
    {
        using var stream = AssetLoader.Open(new Uri("avares://mdownpad/Assets/mdownpad.png"));
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    /// <summary>All windows and tabs of the process.</summary>
    public Workspace Workspace { get; }

    /// <summary>How many times the settings were written (or a write was attempted); for tests.</summary>
    internal int SettingsWriteCount { get; private set; }

    /// <summary>
    /// Queues a write of <see cref="Settings"/> to disk. Several requests made before the UI thread gets to it (e.g.
    /// one action changing several settings) are written once. Must be called on the UI thread.
    /// </summary>
    public void SaveSettings()
    {
        if (_savePending)
        {
            return;
        }

        _savePending = true;
        Dispatcher.UIThread.Post(FlushSettings, DispatcherPriority.Background);
    }

    /// <summary>Writes a queued settings change now (e.g. when the app exits); does nothing when none is queued.
    /// Never throws: settings are best-effort.</summary>
    public void FlushSettings()
    {
        if (!_savePending)
        {
            return;
        }

        _savePending = false;
        SettingsWriteCount++;
        try
        {
            SettingsStore.Save(Settings);
        }
        catch (Exception ex)
        {
            // SettingsStore swallows IO failures; anything else (e.g. an invalid path) must not crash the app either.
            Trace.TraceWarning($"MDownPad: could not save the settings to {Paths.SettingsFile}: {ex}");
        }
    }

    /// <summary>The saved window placement for the first window of the process; later calls (later windows) get null.</summary>
    public WindowPlacement? TakeStartupPlacement()
    {
        if (_startupPlacementTaken)
        {
            return null;
        }

        _startupPlacementTaken = true;
        return Settings.Window;
    }

    /// <summary>Dialogs belong to the window the user last worked in (else any open MDownPad window).</summary>
    internal Window? DialogOwner()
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
