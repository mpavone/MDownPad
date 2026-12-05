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
using MDpad.App.Services;
using MDpad.App.ViewModels;
using MDpad.Core;
using MDpad.Core.Markdown;
using MDpad.Core.Settings;

namespace MDpad.App.Views;

/// <summary>
/// One MDpad window: menu, tab strip, view-mode toolbar, the active document and the status bar, for the
/// <see cref="MainWindowViewModel"/> set as DataContext. Every tab keeps its own live <see cref="DocumentView"/>
/// (only the active one is visible), so switching tabs keeps each document's preview, scroll position and caret.
/// The window closes only after its unsaved changes were confirmed, and closes itself when the workspace removes it.
/// </summary>
public partial class MainWindow : Window
{
    /// <summary>How far the pointer must move with the button down before a tab is dragged.</summary>
    private const double DragThreshold = 4;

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

    /// <summary>The tab being dragged within the strip (its current index), and where the drag started.</summary>
    private int? _dragIndex;
    private Point _dragStart;
    private bool _dragging;

    public MainWindow()
    {
        InitializeComponent();
        ClipboardService = new ClipboardService(() => this);

        // Tunnel: the window's shortcuts win over the editor, the preview and the tab strip, wherever the focus is.
        AddHandler(KeyDownEvent, OnShortcutKeyDown, RoutingStrategies.Tunnel);
        AddHandler(DragDrop.DragOverEvent, OnFileDragOver);
        AddHandler(DragDrop.DropEvent, OnFileDrop);

        TabStrip.SelectionChanged += OnTabStripSelectionChanged;
        TabStrip.AddHandler(PointerPressedEvent, OnTabPointerPressed, RoutingStrategies.Tunnel);
        TabStrip.AddHandler(PointerMovedEvent, OnTabPointerMoved, RoutingStrategies.Bubble, handledEventsToo: true);
        TabStrip.AddHandler(PointerReleasedEvent, OnTabPointerReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        TabStrip.AddHandler(PointerCaptureLostEvent, (_, _) => EndTabDrag(), RoutingStrategies.Bubble, handledEventsToo: true);

        FileMenu.SubmenuOpened += (_, _) => RebuildOpenRecentMenu();
        ExitItem.Click += async (_, _) => await (_workspace?.ConfirmQuitAsync() ?? Task.FromResult(false));
        UndoItem.Click += (_, _) => ActiveView?.Editor.Undo();
        RedoItem.Click += (_, _) => ActiveView?.Editor.Redo();
        CutItem.Click += (_, _) => ActiveView?.Editor.Cut();
        CopyItem.Click += (_, _) => ActiveView?.Editor.Copy();
        PasteItem.Click += (_, _) => ActiveView?.Editor.Paste();
        SelectAllItem.Click += (_, _) => ActiveView?.Editor.SelectAll();
        FindItem.Click += (_, _) => ActiveView?.OpenFind(replace: false);
        ReplaceItem.Click += (_, _) => ActiveView?.OpenFind(replace: true);
        CopyRenderedItem.Click += async (_, _) => await CopyRenderedTextAsync();
        AboutItem.Click += async (_, _) => await ShowAboutAsync();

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
            Activate();
        }
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        if (_workspace is null)
        {
            return;
        }

        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = App.ToThemeVariant(_workspace.Settings.Theme);
        }

        foreach (var view in _views.Values)
        {
            view.ApplySettings();
        }
    }

    // ---- Closing ----

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closeApproved || _vm is not { } vm || _workspace is null || !_workspace.Windows.Contains(vm))
        {
            return;
        }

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

    // ---- Shortcuts ----

    private void OnShortcutKeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm is not null && ShortcutFor(_vm, e.Key, e.KeyModifiers) is { } action)
        {
            action();
            e.Handled = true;
        }
    }

    private Action? ShortcutFor(MainWindowViewModel vm, Key key, KeyModifiers modifiers)
    {
        var command = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        if (modifiers == command)
        {
            return key switch
            {
                Key.N => vm.NewTab,
                Key.O => () => vm.OpenFilesCommand.Execute(null),
                Key.S => () => vm.SaveCommand.Execute(null),
                Key.W => () => vm.CloseTabCommand.Execute(vm.ActiveTab),
                Key.Tab or Key.PageDown => vm.NextTab,
                Key.PageUp => vm.PreviousTab,
                Key.E => vm.CycleViewMode,
                Key.D1 or Key.NumPad1 => () => vm.SetViewMode(ViewMode.Edit),
                Key.D2 or Key.NumPad2 => () => vm.SetViewMode(ViewMode.Split),
                Key.D3 or Key.NumPad3 => () => vm.SetViewMode(ViewMode.Preview),
                Key.F when ActiveView is { } view => () => view.OpenFind(replace: false),
                Key.H when ActiveView is { } view => () => view.OpenFind(replace: true),
                Key.OemPlus or Key.Add => vm.ZoomIn,
                Key.OemMinus or Key.Subtract => vm.ZoomOut,
                Key.D0 or Key.NumPad0 => vm.ZoomReset,
                _ => null,
            };
        }

        if (modifiers == (command | KeyModifiers.Shift))
        {
            return key switch
            {
                Key.N => vm.NewWindow,
                Key.S => () => vm.SaveAsCommand.Execute(null),
                Key.Tab => vm.PreviousTab,
                // Ctrl++ on layouts where + needs Shift.
                Key.OemPlus or Key.Add => vm.ZoomIn,
                _ => null,
            };
        }

        if (modifiers == KeyModifiers.None && key == Key.Escape && ActiveView is { } active && active.FindBar.IsVisible)
        {
            return () => active.CloseFindBar();
        }

        return null;
    }

    // ---- Tab strip: header buttons, context menu, middle-click, drag to reorder ----

    private static DocumentViewModel? TabOf(object? source) => (source as StyledElement)?.DataContext as DocumentViewModel;

    private void OnTabCloseClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is not null && TabOf(sender) is { } tab)
        {
            _vm.CloseTabCommand.Execute(tab);
            e.Handled = true;
        }
    }

    private void OnTabCloseOthersClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is not null && TabOf(sender) is { } tab)
        {
            _vm.CloseOthersCommand.Execute(tab);
        }
    }

    private void OnTabCloseAllClick(object? sender, RoutedEventArgs e) => _vm?.CloseAllCommand.Execute(null);

    private async void OnTabCopyPathClick(object? sender, RoutedEventArgs e)
    {
        if (TabOf(sender)?.FilePath is { } path)
        {
            try
            {
                await ClipboardService.SetTextAsync(path);
            }
            // A clipboard the platform refuses must not crash the app.
            catch (Exception ex)
            {
                Trace.TraceWarning($"MDpad: could not copy the path to the clipboard: {ex}");
            }
        }
    }

    /// <summary>Security boundary: the file is only revealed in the file manager, never opened.</summary>
    private void OnTabRevealClick(object? sender, RoutedEventArgs e)
    {
        if (TabOf(sender)?.FilePath is { } path)
        {
            _launcher.RevealInFileManager(path);
        }
    }

    private int IndexOfTabAt(PointerEventArgs e)
    {
        var count = _vm?.Tabs.Count ?? 0;
        for (var i = 0; i < count; i++)
        {
            if (TabStrip.ContainerFromIndex(i) is { } container)
            {
                var position = e.GetPosition(container);
                if (position.X >= 0 && position.X < container.Bounds.Width && position.Y >= 0
                    && position.Y < container.Bounds.Height)
                {
                    return i;
                }
            }
        }

        return -1;
    }

    private void OnTabPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var index = IndexOfTabAt(e);
        if (index >= 0 && e.GetCurrentPoint(TabStrip).Properties.IsLeftButtonPressed
            && e.Source is Visual source && source.FindAncestorOfType<Button>(includeSelf: true) is null)
        {
            _dragIndex = index;
            _dragStart = e.GetPosition(TabStrip);
            _dragging = false;
        }
    }

    private void OnTabPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragIndex is not { } from || _vm is null || !e.GetCurrentPoint(TabStrip).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (!_dragging)
        {
            var delta = e.GetPosition(TabStrip) - _dragStart;
            if (Math.Abs(delta.X) < DragThreshold && Math.Abs(delta.Y) < DragThreshold)
            {
                return;
            }

            _dragging = true;
        }

        var to = IndexOfTabAt(e);
        if (to >= 0 && to != from)
        {
            // The strip keeps the selected index, not the item, across a move: ignore that selection (the tabs-changed
            // handler restores the active tab's).
            _syncingSelection = true;
            try
            {
                _vm.MoveTab(from, to);
            }
            finally
            {
                _syncingSelection = false;
            }

            _dragIndex = to;
        }
    }

    private void OnTabPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        EndTabDrag();
        if (e.InitialPressMouseButton == MouseButton.Middle && _vm is not null)
        {
            var index = IndexOfTabAt(e);
            if (index >= 0)
            {
                _vm.CloseTabCommand.Execute(_vm.Tabs[index]);
                e.Handled = true;
            }
        }
    }

    private void EndTabDrag()
    {
        _dragIndex = null;
        _dragging = false;
    }

    // ---- Files dropped on the window ----

    private static void OnFileDragOver(object? sender, DragEventArgs e) =>
        e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;

    private void OnFileDrop(object? sender, DragEventArgs e)
    {
        if (_vm is null || _workspace is null || e.DataTransfer.TryGetFiles() is not { } items)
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

    // ---- Menu actions ----

    private void RebuildOpenRecentMenu()
    {
        if (_vm is null || _workspace is null)
        {
            return;
        }

        var recent = _workspace.Settings.RecentFiles;
        // A TextBlock header: a path's underscores must not turn into access keys.
        OpenRecentMenu.ItemsSource = recent.Count == 0
            ? [new MenuItem { Header = "No recent files", IsEnabled = false }]
            : recent.Select(path => new MenuItem
            {
                Header = new TextBlock { Text = path },
                Command = _vm.OpenRecentCommand,
                CommandParameter = path,
            }).ToList();
    }

    private async Task CopyRenderedTextAsync()
    {
        if (_vm?.ActiveTab is not { } tab)
        {
            return;
        }

        var text = tab.Document.Text;
        var parsed = tab.Parsed is { } p && string.Equals(p.Source, text, StringComparison.Ordinal)
            ? p
            : ParsedDocument.Parse(text);
        try
        {
            await ClipboardService.SetTextAsync(PlainTextExtractor.Extract(parsed));
        }
        // A clipboard the platform refuses must not crash the app.
        catch (Exception ex)
        {
            Trace.TraceWarning($"MDpad: could not copy the rendered text to the clipboard: {ex}");
        }
    }

    private Task ShowAboutAsync()
    {
        var ok = new Button { Content = "OK", IsDefault = true, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right };
        var about = new Window
        {
            Title = "About MDpad",
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(20),
                Spacing = 12,
                Children =
                {
                    new TextBlock { Text = $"{AppInfo.Name} {AppInfo.Version}", FontWeight = Avalonia.Media.FontWeight.Bold },
                    new TextBlock { Text = "A lightweight Markdown viewer and editor." },
                    ok,
                },
            },
        };
        ok.Click += (_, _) => about.Close();
        return about.ShowDialog(this);
    }
}
