using Avalonia.Input;
using MDownPad.App.ViewModels;
using MDownPad.Core.Settings;

namespace MDownPad.App.Views;

/// <summary>The window-wide keyboard shortcuts.</summary>
public partial class MainWindow
{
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
                Key.B when ShownEditor is not null => () => ApplyFormat(Core.Editing.MarkdownFormat.Bold),
                Key.I when ShownEditor is not null => () => ApplyFormat(Core.Editing.MarkdownFormat.Italic),
                Key.K when ShownEditor is not null => () => ApplyFormat(Core.Editing.MarkdownFormat.Link),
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
                Key.E => async () => await ExportHtmlAsync(),
                Key.B => async () => await OpenInBrowserAsync(),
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
}
