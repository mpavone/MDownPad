using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using MDownPad.App.ViewModels;

namespace MDownPad.App.Views;

/// <summary>The tab strip: header buttons, context menu, middle-click and drag to reorder.</summary>
public partial class MainWindow
{
    /// <summary>How far the pointer must move with the button down before a tab is dragged.</summary>
    private const double DragThreshold = 4;

    /// <summary>The tab being dragged within the strip (its current index), and where the drag started.</summary>
    private int? _dragIndex;
    private Point _dragStart;
    private bool _dragging;

    private void InitializeTabStrip()
    {
        TabStrip.SelectionChanged += OnTabStripSelectionChanged;
        TabStrip.AddHandler(PointerPressedEvent, OnTabPointerPressed, RoutingStrategies.Tunnel);
        TabStrip.AddHandler(PointerMovedEvent, OnTabPointerMoved, RoutingStrategies.Bubble, handledEventsToo: true);
        TabStrip.AddHandler(PointerReleasedEvent, OnTabPointerReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        TabStrip.AddHandler(PointerCaptureLostEvent, (_, _) => EndTabDrag(), RoutingStrategies.Bubble, handledEventsToo: true);
    }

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
                Trace.TraceWarning($"MDownPad: could not copy the path to the clipboard: {ex}");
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
}
