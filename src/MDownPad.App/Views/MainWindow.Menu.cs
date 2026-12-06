using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using MDownPad.App.Services;
using MDownPad.Core;
using MDownPad.Core.Markdown;

namespace MDownPad.App.Views;

/// <summary>The menu actions that are not plain view-model commands.</summary>
public partial class MainWindow
{
    private void InitializeMenu()
    {
        // The Store edition declares its file types in its package, so it has no association item.
        FileAssociationItem.IsVisible = !AppEdition.IsStore;
        FileMenu.SubmenuOpened += async (_, _) =>
        {
            RebuildOpenRecentMenu();
            if (FileAssociationItem.IsVisible)
            {
                await RefreshAssociationItemAsync(App.Services.AssociationController.GetMenuStateAsync);
            }
        };
        // The click flips the check by itself; the state the controller returns overrides that.
        FileAssociationItem.Click += async (_, _) =>
        {
            FileAssociationItem.IsEnabled = false;
            await RefreshAssociationItemAsync(() => App.Services.AssociationController.ToggleAsync(
                () => TryGetPlatformHandle()?.Handle ?? 0));
        };
        ExitItem.Click += async (_, _) => await (_workspace?.ConfirmQuitAsync() ?? Task.FromResult(false));
        // The editing commands act on the editor only while it is shown: in Preview mode it is hidden, and e.g. Cut
        // with no selection would delete the caret line out of sight (these items are disabled then, see the XAML).
        UndoItem.Click += (_, _) => ShownEditor?.Undo();
        RedoItem.Click += (_, _) => ShownEditor?.Redo();
        CutItem.Click += (_, _) => ShownEditor?.Cut();
        PasteItem.Click += (_, _) => ShownEditor?.Paste();
        CopyItem.Click += async (_, _) => await CopyAsync();
        SelectAllItem.Click += async (_, _) => await SelectAllAsync();
        FindItem.Click += (_, _) => ActiveView?.OpenFind(replace: false);
        ReplaceItem.Click += (_, _) => ActiveView?.OpenFind(replace: true);
        CopyRenderedItem.Click += async (_, _) => await CopyRenderedTextAsync();
        ExportHtmlItem.Click += async (_, _) => await ExportHtmlAsync();
        OpenInBrowserItem.Click += async (_, _) => await OpenInBrowserAsync();
        AboutItem.Click += async (_, _) => await ShowAboutAsync();
    }

    private async Task RefreshAssociationItemAsync(Func<Task<AssociationMenuState>> getState)
    {
        AssociationMenuState state;
        try
        {
            state = await getState();
        }
        // The association never throws, but a dialog might; the menu must not crash the app.
        catch (Exception ex)
        {
            Trace.TraceWarning($"MDownPad: could not update the file association item: {ex}");
            return;
        }

        FileAssociationItem.IsEnabled = state.IsEnabled;
        FileAssociationItem.IsChecked = state.IsChecked;
        ToolTip.SetTip(FileAssociationItem, state.ToolTip);
    }

    /// <summary>The active tab's editor while it is shown (Edit or Split mode); null in Preview mode.</summary>
    private AvaloniaEdit.TextEditor? ShownEditor => _vm?.IsEditorShown == true ? ActiveView?.Editor : null;

    /// <summary>Copy: the editor's selection, or in Preview mode the preview's selection (within one block).</summary>
    private async Task CopyAsync()
    {
        if (ShownEditor is { } editor)
        {
            editor.Copy();
        }
        else if (ActiveView?.Preview.GetSelectedText() is { Length: > 0 } selected)
        {
            await SetClipboardTextAsync(selected, "the preview selection");
        }
    }

    /// <summary>Select All: the editor's text, or in Preview mode what Ctrl+A does there (copy the whole document).</summary>
    private async Task SelectAllAsync()
    {
        if (ShownEditor is { } editor)
        {
            editor.SelectAll();
        }
        else if (ActiveView is { } view)
        {
            await SetClipboardTextAsync(view.Preview.GetPlainText(), "the preview text");
        }
    }

    private async Task SetClipboardTextAsync(string text, string what)
    {
        try
        {
            await ClipboardService.SetTextAsync(text);
        }
        // A clipboard the platform refuses must not crash the app.
        catch (Exception ex)
        {
            Trace.TraceWarning($"MDownPad: could not copy {what} to the clipboard: {ex}");
        }
    }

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
        await SetClipboardTextAsync(PlainTextExtractor.Extract(parsed), "the rendered text");
    }

    /// <summary>Test seam: commands to use instead of the ones built from the app services.</summary>
    internal HtmlExportCommands? ExportCommandsOverride { get; set; }

    private HtmlExportCommands? ExportCommands() =>
        ExportCommandsOverride ?? (_workspace is null
            ? null
            : new HtmlExportCommands(App.Services.Dialogs, _launcher, _workspace.Settings, App.Services.Paths.CacheDir));

    internal async Task ExportHtmlAsync()
    {
        if (_vm?.ActiveTab is { } tab && ExportCommands() is { } commands)
        {
            await commands.ExportAsync(tab);
        }
    }

    internal async Task OpenInBrowserAsync()
    {
        if (_vm?.ActiveTab is { } tab && ExportCommands() is { } commands)
        {
            await commands.OpenInBrowserAsync(tab);
        }
    }

    private Task ShowAboutAsync()
    {
        var ok = new Button { Content = "OK", IsDefault = true, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right };
        var about = new Window
        {
            Title = "About MDownPad",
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
        if (AppEdition.Label is { } label)
        {
            ((StackPanel)about.Content).Children.Insert(1, new TextBlock { Text = label });
        }

        ok.Click += (_, _) => about.Close();
        return about.ShowDialog(this);
    }
}
