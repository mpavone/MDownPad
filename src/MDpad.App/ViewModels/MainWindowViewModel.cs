using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MDpad.Core.Settings;

namespace MDpad.App.ViewModels;

/// <summary>
/// One window: its ordered tabs, the active one and the commands acting on them. Created by
/// <see cref="Workspace.CreateWindow"/>. Must be used on the UI thread.
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject
{
    private const string AppName = "MDpad";

    private readonly Workspace _workspace;

    internal MainWindowViewModel(Workspace workspace)
    {
        _workspace = workspace;
        Tabs.CollectionChanged += (_, _) => OnPropertyChanged(nameof(IsEmpty));
    }

    public ObservableCollection<DocumentViewModel> Tabs { get; } = [];

    /// <summary>The selected tab; null only when the window has no tabs. A document that is not one of
    /// <see cref="Tabs"/> is ignored.</summary>
    public DocumentViewModel? ActiveTab
    {
        get;
        set
        {
            if (value is not null && !Tabs.Contains(value))
            {
                return;
            }

            var old = field;
            if (SetProperty(ref field, value))
            {
                if (old is not null)
                {
                    old.PropertyChanged -= OnActiveTabPropertyChanged;
                }

                if (value is not null)
                {
                    value.PropertyChanged += OnActiveTabPropertyChanged;
                }

                OnPropertyChanged(nameof(Title));
            }
        }
    }

    public string Title => ActiveTab is null
        ? AppName
        : $"{AppName} — {ActiveTab.DisplayName}{(ActiveTab.IsDirty ? " *" : "")}";

    public bool IsEmpty => Tabs.Count == 0;

    [RelayCommand]
    public void NewTab() => AddAndActivate(DocumentViewModel.CreateNew(_workspace.Services));

    [RelayCommand]
    public async Task OpenFilesAsync()
    {
        var paths = await _workspace.Services.Dialogs.PickFilesToOpenAsync();
        if (paths.Count > 0)
        {
            _workspace.LastActiveWindow = this;
            _workspace.OpenPaths(paths);
        }
    }

    [RelayCommand]
    public void OpenRecent(string path)
    {
        if (!File.Exists(path))
        {
            RecentFiles.Remove(_workspace.Settings.RecentFiles, path);
            _workspace.ReportOpenError(path, "the file no longer exists.");
            return;
        }

        _workspace.LastActiveWindow = this;
        _workspace.OpenPaths([path]);
    }

    /// <summary>Closes the tab after asking about unsaved changes; a cancelled prompt leaves it open.</summary>
    [RelayCommand]
    public async Task CloseTabAsync(DocumentViewModel tab)
    {
        if (Tabs.Contains(tab) && await _workspace.ConfirmDiscardAsync(() => Tabs.Contains(tab) ? [tab] : []))
        {
            RemoveTab(tab);
        }
    }

    [RelayCommand]
    public async Task CloseOthersAsync(DocumentViewModel keep)
    {
        if (!Tabs.Contains(keep))
        {
            return;
        }

        List<DocumentViewModel> Others() => Tabs.Where(t => !ReferenceEquals(t, keep)).ToList();
        if (await _workspace.ConfirmDiscardAsync(Others))
        {
            foreach (var tab in Others())
            {
                RemoveTab(tab);
            }
        }
    }

    [RelayCommand]
    public async Task CloseAllAsync()
    {
        if (await _workspace.ConfirmDiscardAsync(() => Tabs.ToList()))
        {
            RemoveAllTabs();
        }
    }

    [RelayCommand]
    public void NextTab() => ActivateRelative(1);

    [RelayCommand]
    public void PreviousTab() => ActivateRelative(-1);

    /// <summary>Moves a tab within the strip (drag to reorder); the active tab stays active.</summary>
    public void MoveTab(int from, int to)
    {
        if (from != to && from >= 0 && from < Tabs.Count && to >= 0 && to < Tabs.Count)
        {
            Tabs.Move(from, to);
        }
    }

    /// <summary>Command form of <see cref="MoveTab(int, int)"/> (commands take a single parameter).</summary>
    [RelayCommand]
    public void MoveTab(TabMove move) => MoveTab(move.From, move.To);

    [RelayCommand]
    public void SetViewMode(ViewMode mode)
    {
        if (ActiveTab is not null)
        {
            ActiveTab.ViewMode = mode;
        }
    }

    [RelayCommand]
    public void CycleViewMode()
    {
        if (ActiveTab is not null)
        {
            ActiveTab.ViewMode = ActiveTab.ViewMode switch
            {
                ViewMode.Edit => ViewMode.Split,
                ViewMode.Split => ViewMode.Preview,
                _ => ViewMode.Edit,
            };
        }
    }

    [RelayCommand]
    public void NewWindow()
    {
        var window = _workspace.CreateWindow();
        window.NewTab();
        _workspace.LastActiveWindow = window;
    }

    [RelayCommand]
    public Task SaveAsync() => ActiveTab?.SaveAsync() ?? Task.CompletedTask;

    [RelayCommand]
    public Task SaveAsAsync() => ActiveTab?.SaveAsAsync() ?? Task.CompletedTask;

    /// <summary>
    /// Asks about unsaved changes in this window's tabs. When the window may close, its tabs are closed and
    /// it is removed from the workspace; otherwise nothing changes.
    /// </summary>
    public async Task<bool> ConfirmCloseWindowAsync()
    {
        if (!await _workspace.ConfirmDiscardAsync(() => Tabs.ToList()))
        {
            return false;
        }

        RemoveAllTabs();
        _workspace.RemoveWindow(this);
        return true;
    }

    /// <summary>Adds a document opened from disk, replacing the window's only tab if it is a pristine Untitled one.</summary>
    internal void AddOpenedDocument(DocumentViewModel document)
    {
        var pristine = Tabs.Count == 1 && IsPristine(Tabs[0]) ? Tabs[0] : null;
        AddAndActivate(document);
        if (pristine is not null)
        {
            RemoveTab(pristine);
        }
    }

    /// <summary>Closes every tab without asking; callers confirm first.</summary>
    internal void RemoveAllTabs()
    {
        ActiveTab = null;
        var tabs = Tabs.ToList();
        Tabs.Clear();
        foreach (var tab in tabs)
        {
            tab.Dispose();
        }
    }

    private void OnActiveTabPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DocumentViewModel.DisplayName) or nameof(DocumentViewModel.IsDirty)
            or null or "")
        {
            OnPropertyChanged(nameof(Title));
        }
    }

    private static bool IsPristine(DocumentViewModel tab) =>
        tab.FilePath is null && !tab.IsDirty && tab.Document.TextLength == 0;

    private void AddAndActivate(DocumentViewModel document)
    {
        Tabs.Add(document);
        ActiveTab = document;
    }

    /// <summary>Removes and disposes a tab; if it was active, its right neighbour (else the left one) becomes active.</summary>
    private void RemoveTab(DocumentViewModel tab)
    {
        var index = Tabs.IndexOf(tab);
        if (index < 0)
        {
            return;
        }

        Tabs.RemoveAt(index);
        if (ReferenceEquals(ActiveTab, tab))
        {
            ActiveTab = Tabs.Count == 0 ? null : Tabs[Math.Min(index, Tabs.Count - 1)];
        }

        tab.Dispose();
    }

    private void ActivateRelative(int step)
    {
        if (Tabs.Count == 0)
        {
            return;
        }

        var index = ActiveTab is null ? 0 : Tabs.IndexOf(ActiveTab);
        ActiveTab = Tabs[((index + step) % Tabs.Count + Tabs.Count) % Tabs.Count];
    }
}

/// <summary>A tab reorder: the tab at index <paramref name="From"/> moves to index <paramref name="To"/>.</summary>
public sealed record TabMove(int From, int To);
