using System.Collections.ObjectModel;
using MDpad.App.Services;
using MDpad.Core.Files;
using MDpad.Core.Settings;

namespace MDpad.App.ViewModels;

/// <summary>
/// All open windows of the process, the routing of opened files to them (no duplicate tabs for the same
/// file across windows) and the quit confirmation. Must be used on the UI thread.
/// </summary>
public sealed class Workspace
{
    public Workspace(DocumentServices services, AppSettings settings)
    {
        Services = services;
        Settings = settings;
    }

    /// <summary>Raised when a window should be brought to the front (an already open file was activated in it).</summary>
    public event Action<MainWindowViewModel>? ActivateWindowRequested;

    public ObservableCollection<MainWindowViewModel> Windows { get; } = [];

    /// <summary>The window that receives opened files; views set it when a window is activated.</summary>
    public MainWindowViewModel? LastActiveWindow { get; set; }

    internal DocumentServices Services { get; }

    internal AppSettings Settings { get; }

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
    /// Opens each path as a tab in <see cref="LastActiveWindow"/> (created if there is none). A file already
    /// open in any window is activated there instead; a file that cannot be read is reported and skipped.
    /// </summary>
    public void OpenPaths(IReadOnlyList<string> paths)
    {
        var target = LastActiveWindow ?? CreateWindow();
        LastActiveWindow ??= target;
        foreach (var path in paths)
        {
            if (FindOpen(path) is var (window, existing))
            {
                window.ActiveTab = existing;
                LastActiveWindow = window;
                ActivateWindowRequested?.Invoke(window);
                continue;
            }

            DocumentViewModel document;
            try
            {
                document = DocumentViewModel.Open(path, Services);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                           or NotSupportedException)
            {
                Services.Dialogs.ShowError($"Could not open {path}: {ex.Message}");
                continue;
            }

            RecentFiles.Add(Settings.RecentFiles, document.FilePath!);
            target.AddOpenedDocument(document);
        }
    }

    /// <summary>
    /// Asks about unsaved changes in every window at once. When the answer allows quitting, all tabs are
    /// closed and every window is removed; otherwise nothing is closed.
    /// </summary>
    public async Task<bool> ConfirmQuitAsync()
    {
        if (!await ConfirmDiscardAsync(Windows.SelectMany(w => w.Tabs).ToList()))
        {
            return false;
        }

        foreach (var window in Windows.ToList())
        {
            window.RemoveAllTabs();
            RemoveWindow(window);
        }

        return true;
    }

    /// <summary>
    /// Returns true when <paramref name="documents"/> may be closed: none dirty; the single dirty one saved or
    /// discarded; or, for several dirty ones, Discard All or Save All with every save succeeding (saving
    /// stops at the first failure or cancellation; documents saved before it stay saved).
    /// </summary>
    internal async Task<bool> ConfirmDiscardAsync(IReadOnlyList<DocumentViewModel> documents)
    {
        var dirty = documents.Where(d => d.IsDirty).ToList();
        switch (dirty.Count)
        {
            case 0:
                return true;
            case 1:
                return await dirty[0].ConfirmCloseAsync();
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

                return true;
            case MultiSaveChoice.DiscardAll:
                return true;
            default:
                return false;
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
}
