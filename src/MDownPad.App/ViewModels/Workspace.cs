using System.Collections.ObjectModel;
using MDownPad.App.Services;
using MDownPad.Core.Files;
using MDownPad.Core.Settings;

namespace MDownPad.App.ViewModels;

/// <summary>
/// All open windows of the process, the routing of opened files to them (no duplicate tabs for the same
/// file across windows) and the quit confirmation. Must be used on the UI thread.
/// </summary>
public sealed class Workspace
{
    private bool _confirming;

    /// <summary>The window the dialogs of the confirmation in progress belong to (the last active one when it
    /// started).</summary>
    private MainWindowViewModel? _confirmingWindow;

    public Workspace(DocumentServices services, AppSettings settings)
    {
        Services = services;
        Settings = settings;
        LastScrollSyncOnMode = settings.ScrollSync == ScrollSyncMode.Off ? ScrollSyncMode.EditorToPreview : settings.ScrollSync;
    }

    /// <summary>Raised when a window should be brought to the front (an already open file was activated in it).</summary>
    public event Action<MainWindowViewModel>? ActivateWindowRequested;

    /// <summary>Raised after a setting (theme, zoom, word wrap, scroll sync) was changed from the UI; a save of the
    /// settings is requested right after.</summary>
    public event EventHandler? SettingsChanged;

    /// <summary>Raised when the settings should be written to disk (a setting, the recent files or a window's
    /// placement changed). The host coalesces the writes.</summary>
    public event EventHandler? SettingsSaveRequested;

    public ObservableCollection<MainWindowViewModel> Windows { get; } = [];

    /// <summary>The window that receives opened files; views set it when a window is activated.</summary>
    public MainWindowViewModel? LastActiveWindow { get; set; }

    internal DocumentServices Services { get; }

    internal AppSettings Settings { get; }

    /// <summary>The scroll sync mode the toolbar toggle turns back on (the last mode other than Off).</summary>
    internal ScrollSyncMode LastScrollSyncOnMode { get; set; }

    /// <summary>Adds a window without tabs.</summary>
    public MainWindowViewModel CreateWindow()
    {
        var window = new MainWindowViewModel(this);
        Windows.Add(window);
        return window;
    }

    /// <summary>Finds the tab, in any window, showing the same file as <paramref name="path"/> (links resolved).</summary>
    public (MainWindowViewModel Window, DocumentViewModel Document)? FindOpen(string path)
    {
        var key = PathIdentity.Key(path);
        foreach (var window in Windows)
        {
            foreach (var tab in window.Tabs)
            {
                if (tab.FilePath is not null && string.Equals(PathIdentity.Key(tab.FilePath), key, StringComparison.Ordinal))
                {
                    return (window, tab);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Opens each path as a tab in <see cref="LastActiveWindow"/> (created if there is none), re-read for every
    /// path. A file already open in any window is activated there instead (that window becomes the most
    /// recently active one); a path that cannot be opened is reported and skipped. Never throws for a bad path.
    /// </summary>
    public void OpenPaths(IReadOnlyList<string> paths)
    {
        foreach (var path in paths)
        {
            OpenPath(path);
        }
    }

    /// <summary>
    /// Asks about unsaved changes in every window at once. When the answer allows quitting, all tabs are
    /// closed and every window is removed; otherwise nothing is closed.
    /// </summary>
    public async Task<bool> ConfirmQuitAsync()
    {
        if (!await ConfirmDiscardAsync(() => Windows.SelectMany(w => w.Tabs).ToList()))
        {
            return false;
        }

        CloseAllWithoutSaving();
        return true;
    }

    /// <summary>Closes all tabs and removes every window without asking anything; unsaved changes are lost.</summary>
    public void CloseAllWithoutSaving()
    {
        foreach (var window in Windows.ToList())
        {
            window.RemoveAllTabs();
            RemoveWindow(window);
        }
    }

    /// <summary>Asks the view of <paramref name="window"/> to bring it to the front.</summary>
    public void RequestActivate(MainWindowViewModel window) => ActivateWindowRequested?.Invoke(window);

    internal void ReportOpenError(string path, string reason) =>
        Services.Dialogs.ShowError($"Could not open {path}: {reason}");

    /// <summary>
    /// Returns true when the documents returned by <paramref name="documents"/> may be closed. Dirty ones are
    /// asked about: one with Save / Don't Save / Cancel, several with Save All / Discard All / Cancel (Save All
    /// stops at the first failed or cancelled save; documents saved before it stay saved). The documents are
    /// re-read after every answer, because the user can keep editing (or open tabs) in other windows while a
    /// dialog is shown: a document that became dirty meanwhile, or dirty again after being saved, is asked
    /// about again. Only documents the user chose to discard may be closed while dirty. The caller must close
    /// exactly <paramref name="documents"/>() right after a true result, without awaiting in between.
    /// Only one confirmation runs at a time (dialogs owned by one window leave the other windows usable): while one
    /// is in progress, another one is refused (false) unless none of its documents is dirty; a refusal brings the
    /// window showing the open dialog to the front, so the user sees what is pending.
    /// </summary>
    internal async Task<bool> ConfirmDiscardAsync(Func<IReadOnlyList<DocumentViewModel>> documents)
    {
        if (_confirming)
        {
            if (!documents().Any(d => d.IsDirty))
            {
                return true;
            }

            if (_confirmingWindow is { } asking && Windows.Contains(asking))
            {
                RequestActivate(asking);
            }

            return false;
        }

        _confirming = true;
        _confirmingWindow = LastActiveWindow;
        try
        {
            return await AskAboutDirtyAsync(documents);
        }
        finally
        {
            _confirming = false;
            _confirmingWindow = null;
        }
    }

    /// <summary>Raises <see cref="SettingsChanged"/> after a setting was changed from the UI; every window's
    /// settings-backed properties are refreshed first.</summary>
    internal void NotifySettingsChanged()
    {
        foreach (var window in Windows)
        {
            window.OnSettingsChanged();
        }

        SettingsChanged?.Invoke(this, EventArgs.Empty);
        RequestSettingsSave();
    }

    /// <summary>Asks the host to write the settings (see <see cref="SettingsSaveRequested"/>).</summary>
    internal void RequestSettingsSave() => SettingsSaveRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Puts a file first in the recent files (opened, or saved under a new name).</summary>
    internal void AddRecentFile(string path)
    {
        RecentFiles.Add(Settings.RecentFiles, path);
        RequestSettingsSave();
    }

    /// <summary>Drops a file from the recent files (e.g. it no longer exists).</summary>
    internal void RemoveRecentFile(string path)
    {
        RecentFiles.Remove(Settings.RecentFiles, path);
        RequestSettingsSave();
    }

    private async Task<bool> AskAboutDirtyAsync(Func<IReadOnlyList<DocumentViewModel>> documents)
    {
        var discarded = new HashSet<DocumentViewModel>();
        while (true)
        {
            var dirty = documents().Where(d => d.IsDirty && !discarded.Contains(d)).ToList();
            if (dirty.Count == 0)
            {
                return true;
            }

            if (dirty.Count == 1)
            {
                switch (await Services.Dialogs.AskSaveChangesAsync(dirty[0].DisplayName))
                {
                    case SaveChoice.Save:
                        if (!await dirty[0].SaveAsync())
                        {
                            return false;
                        }

                        break;
                    case SaveChoice.DontSave:
                        discarded.Add(dirty[0]);
                        break;
                    default:
                        return false;
                }

                continue;
            }

            switch (await Services.Dialogs.AskSaveAllAsync(dirty.Select(d => d.DisplayName).ToList()))
            {
                case MultiSaveChoice.SaveAll:
                    foreach (var document in dirty)
                    {
                        if (!await document.SaveAsync())
                        {
                            return false;
                        }
                    }

                    break;
                case MultiSaveChoice.DiscardAll:
                    discarded.UnionWith(dirty);
                    break;
                default:
                    return false;
            }
        }
    }

    internal void RemoveWindow(MainWindowViewModel window)
    {
        Windows.Remove(window);
        if (ReferenceEquals(LastActiveWindow, window))
        {
            LastActiveWindow = Windows.LastOrDefault();
        }
    }

    private void OpenPath(string path)
    {
        var target = LastActiveWindow ?? CreateWindow();
        LastActiveWindow = target;
        DocumentViewModel document;
        try
        {
            if (FindOpen(path) is var (window, existing))
            {
                window.ActiveTab = existing;
                LastActiveWindow = window;
                RequestActivate(window);
                return;
            }

            document = DocumentViewModel.Open(path, Services);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or NotSupportedException)
        {
            ReportOpenError(path, ex.Message);
            return;
        }

        AddRecentFile(document.FilePath!);
        target.AddOpenedDocument(document);
    }
}
