using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MDownPad.App.Services;
using MDownPad.App.ViewModels;
using MDownPad.Core;
using MDownPad.Core.Markdown;
using MDownPad.Core.Settings;

namespace MDownPad.App.Views;

/// <summary>
/// One MDownPad window: menu, tab strip, view-mode toolbar, the active document and the status bar, for the
/// <see cref="MainWindowViewModel"/> set as DataContext. Every tab keeps its own live <see cref="DocumentView"/>
/// (only the active one is visible), so switching tabs keeps each document's preview, scroll position and caret.
/// The window closes only after its unsaved changes were confirmed, and closes itself when the workspace removes it.
/// </summary>
public partial class MainWindow : Window
{
    private readonly Dictionary<DocumentViewModel, DocumentView> _views = [];
    private MainWindowViewModel? _vm;
    private Workspace? _workspace;
    private PlatformLauncher _launcher = App.Services.Launcher;

    /// <summary>The user confirmed closing (or the workspace removed the window): the next Closing goes through.</summary>
    private bool _closeApproved;
    private bool _closed;

    /// <summary>True while the tab strip's selection changes because of this view (set from
    /// <see cref="MainWindowViewModel.ActiveTab"/>, or a reorder): such changes do not activate a tab.</summary>
    private bool _syncingSelection;

    public MainWindow()
    {
        InitializeComponent();
        ClipboardService = new ClipboardService(() => this);

        // Tunnel: the window's shortcuts win over the editor, the preview and the tab strip, wherever the focus is.
        AddHandler(KeyDownEvent, OnShortcutKeyDown, RoutingStrategies.Tunnel);
        // Avalonia raises drag-and-drop events as bubbling only (a tunnel handler is never called). The editor does not
        // take file drops, so files dropped on it still reach the window and open as tabs.
        AddHandler(DragDrop.DragOverEvent, OnFileDragOver);
        AddHandler(DragDrop.DropEvent, OnFileDrop);

        InitializeTabStrip();
        InitializeMenu();
        InitializeFormatting();
        InitializePlacementTracking();

        Activated += (_, _) =>
        {
            if (_workspace is not null && _vm is not null)
            {
                _workspace.LastActiveWindow = _vm;
            }
        };
        Closing += OnClosing;
    }

    /// <summary>Reveals files for the tab context menu and opens web links in every tab.</summary>
    public PlatformLauncher PlatformLauncher
    {
        get => _launcher;
        set
        {
            _launcher = value;
            foreach (var view in _views.Values)
            {
                view.Launcher = value;
            }
        }
    }

    /// <summary>Receives Copy Path and Copy Rendered Text.</summary>
    public IClipboardService ClipboardService { get; set; }

    private DocumentView? ActiveView => _vm?.ActiveTab is { } tab ? ViewFor(tab) : null;

    /// <summary>The live view of a tab of this window; null for a document that is not one of its tabs.</summary>
    internal DocumentView? ViewFor(DocumentViewModel tab) => _views.GetValueOrDefault(tab);

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (!_closed)
        {
            Follow(DataContext as MainWindowViewModel);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        SavePlacement();
        Follow(null);
        base.OnClosed(e);
    }

    // ---- Following the view-model ----

    private void Follow(MainWindowViewModel? vm)
    {
        if (ReferenceEquals(vm, _vm))
        {
            return;
        }

        if (_vm is not null)
        {
            _vm.Tabs.CollectionChanged -= OnTabsChanged;
            _vm.PropertyChanged -= OnViewModelPropertyChanged;
            _workspace!.Windows.CollectionChanged -= OnWindowsChanged;
            _workspace.SettingsChanged -= OnSettingsChanged;
            _workspace.ActivateWindowRequested -= OnActivateWindowRequested;
            _vm = null;
            _workspace = null;
            SyncViews();
        }

        if (vm is null)
        {
            return;
        }

        _vm = vm;
        _workspace = vm.Workspace;
        vm.Tabs.CollectionChanged += OnTabsChanged;
        vm.PropertyChanged += OnViewModelPropertyChanged;
        _workspace.Windows.CollectionChanged += OnWindowsChanged;
        _workspace.SettingsChanged += OnSettingsChanged;
        _workspace.ActivateWindowRequested += OnActivateWindowRequested;
        SyncViews();
        ShowActiveTab();
    }

    private void OnTabsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        SyncViews();
        // Not right away: the strip may not have seen this change yet (handlers run in subscription order), and a
        // reorder can drop its selection.
        Dispatcher.UIThread.Post(SyncSelection);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainWindowViewModel.ActiveTab))
        {
            ShowActiveTab();
        }
    }

    /// <summary>Creates a view for every new tab and drops the views of closed tabs (which releases their preview).
    /// Views of tabs that stay are never recreated, also when tabs are reordered.</summary>
    private void SyncViews()
    {
        var tabs = _vm?.Tabs ?? [];
        foreach (var (tab, view) in _views.ToList())
        {
            if (!tabs.Contains(tab))
            {
                _views.Remove(tab);
                DocumentHost.Children.Remove(view);
            }
        }

        foreach (var tab in tabs)
        {
            if (!_views.ContainsKey(tab))
            {
                var view = new DocumentView
                {
                    Settings = _workspace!.Settings,
                    Launcher = _launcher,
                    Workspace = _workspace,
                    IsVisible = ReferenceEquals(tab, _vm!.ActiveTab),
                    DataContext = tab,
                };
                _views.Add(tab, view);
                DocumentHost.Children.Add(view);
            }
        }
    }

    private void ShowActiveTab()
    {
        var active = _vm?.ActiveTab;
        foreach (var (tab, view) in _views)
        {
            view.IsVisible = ReferenceEquals(tab, active);
        }

        SyncSelection();
        ActiveView?.FocusContent();
    }

    private void SyncSelection()
    {
        _syncingSelection = true;
        try
        {
            TabStrip.SelectedItem = _vm?.ActiveTab;
        }
        finally
        {
            _syncingSelection = false;
        }
    }

    private void OnTabStripSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelection || _vm is null)
        {
            return;
        }

        if (TabStrip.SelectedItem is DocumentViewModel tab)
        {
            _vm.ActiveTab = tab;
        }
        else if (_vm.ActiveTab is not null)
        {
            // The strip dropped its selection while the tabs changed (e.g. a reorder): restore it once they settled.
            Dispatcher.UIThread.Post(SyncSelection);
        }
    }

    private void OnWindowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // Removed by the workspace (quit, or this window's own close confirmation): close once outside any Closing handler.
        if (_vm is not null && _workspace is not null && !_workspace.Windows.Contains(_vm))
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!_closed)
                {
                    _closeApproved = true;
                    Close();
                }
            });
        }
    }

    private void OnActivateWindowRequested(MainWindowViewModel window)
    {
        if (ReferenceEquals(window, _vm))
        {
            BringToFront();
        }
    }

    /// <summary>Restores the window if minimized and activates it. Linux window managers often refuse focus
    /// requests from background processes (e.g. after a forwarded launch), so the window is also raised by briefly
    /// making it topmost.</summary>
    private void BringToFront()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        if (OperatingSystem.IsLinux() && !Topmost)
        {
            Topmost = true;
            Topmost = false;
        }
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        if (_workspace is null)
        {
            return;
        }

        App.ApplyTheme(_workspace.Settings.Theme);
        foreach (var view in _views.Values)
        {
            view.ApplySettings();
        }
    }

    // ---- Closing ----

    /// <remarks>
    /// Every close reason, OS shutdown and session end included, goes through the same confirmation: unsaved
    /// changes are never dropped silently. The shutdown is cancelled while the question is open; the OS keeps
    /// control (Windows lists MDownPad as blocking the shutdown and offers to shut down anyway), so the shutdown is
    /// never blocked indefinitely. Where the session ends by terminating the process instead, no Closing is raised.
    /// </remarks>
    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closeApproved || _vm is not { } vm || _workspace is null || !_workspace.Windows.Contains(vm))
        {
            return;
        }

        // The questions are owned by the window being closed.
        _workspace.LastActiveWindow = vm;
        var confirm = vm.ConfirmCloseWindowAsync();
        if (confirm.IsCompleted)
        {
            // Nothing to ask (or another confirmation is in progress): decide right away.
            e.Cancel = !await confirm;
            _closeApproved = !e.Cancel;
            return;
        }

        e.Cancel = true;
        if (await confirm && !_closed)
        {
            _closeApproved = true;
            Close();
        }
    }

    // ---- Files dropped on the window ----

    /// <summary>Only drags that carry files are taken; anything else (e.g. text) goes on to its target.</summary>
    private static void OnFileDragOver(object? sender, DragEventArgs e)
    {
        if (e.DataTransfer.Contains(DataFormat.File))
        {
            e.DragEffects = DragDropEffects.Copy;
            e.Handled = true;
        }
    }

    private void OnFileDrop(object? sender, DragEventArgs e)
    {
        if (_vm is null || _workspace is null || !e.DataTransfer.Contains(DataFormat.File)
            || e.DataTransfer.TryGetFiles() is not { } items)
        {
            return;
        }

        var paths = items.Select(item => item.TryGetLocalPath()).OfType<string>().ToList();
        if (paths.Count > 0)
        {
            _workspace.LastActiveWindow = _vm;
            _workspace.OpenPaths(paths);
            e.Handled = true;
        }
    }
}
