using System.Diagnostics;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MDownPad.App.Services;
using MDownPad.App.Tests.Fakes;
using MDownPad.App.ViewModels;
using MDownPad.App.Views;
using MDownPad.Core.Files;
using MDownPad.Core.Settings;
using MDownPad.Core.Text;

namespace MDownPad.App.Tests.Views;

public sealed class MainWindowTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mdownpad-mainwindow-").FullName;
    private readonly FakeDialogService _dialogs = new();
    private readonly FakeClipboard _clipboard = new();
    private readonly AppSettings _settings = new();
    private readonly List<ProcessStartInfo> _started = [];
    private readonly List<MainWindow> _windows = [];
    private readonly Workspace _workspace;

    public MainWindowTests()
    {
        _workspace = new Workspace(
            new DocumentServices(new DocumentFileService(), _dialogs, TimeSpan.FromMilliseconds(150),
                action => Dispatcher.UIThread.Post(action)),
            _settings);
    }

    public void Dispose()
    {
        foreach (var vm in _workspace.Windows.ToList())
        {
            vm.RemoveAllTabs();
        }

        foreach (var window in _windows)
        {
            window.Close();
        }

        Dispatcher.UIThread.RunJobs();
        Directory.Delete(_dir, recursive: true);
    }

    // ---- Shortcuts ----

    [AvaloniaFact]
    public void CtrlN_AddsTab()
    {
        var (window, vm) = ShowWindow();

        Press(window, Key.N);

        var tab = Assert.Single(vm.Tabs);
        Assert.Same(tab, vm.ActiveTab);
        Assert.Equal(ViewMode.Edit, tab.ViewMode);
        Assert.True(window.ViewFor(tab)!.IsVisible);
    }

    [AvaloniaFact]
    public void CtrlShiftN_AddsWindowWithOneTab()
    {
        var (window, _) = ShowWindow();

        Press(window, Key.N, RawInputModifiers.Control | RawInputModifiers.Shift);

        Assert.Equal(2, _workspace.Windows.Count);
        Assert.Single(_workspace.Windows[1].Tabs);
    }

    [AvaloniaFact]
    public void CtrlW_ClosesActiveTab()
    {
        var (window, vm) = ShowWindow();
        vm.NewTab();
        vm.NewTab();
        var first = vm.Tabs[0];
        var closed = vm.ActiveTab!;

        Press(window, Key.W);

        Assert.Same(first, Assert.Single(vm.Tabs));
        Assert.Same(first, vm.ActiveTab);
        Assert.Null(window.ViewFor(closed));
        Assert.True(window.ViewFor(first)!.IsVisible);
    }

    [AvaloniaFact]
    public void CtrlW_DirtyTab_CancelKeepsIt()
    {
        var (window, vm) = ShowWindow();
        vm.NewTab();
        vm.ActiveTab!.Document.Insert(0, "draft");
        _dialogs.SaveChoices.Enqueue(SaveChoice.Cancel);

        Press(window, Key.W);

        Assert.Single(vm.Tabs);
        Assert.Equal([$"AskSaveChanges:{vm.ActiveTab.DisplayName}"], _dialogs.Calls);
    }

    [AvaloniaFact]
    public void CtrlTab_SwitchesTab()
    {
        var (window, vm) = ShowWindow();
        vm.NewTab();
        vm.NewTab();
        vm.NewTab();
        vm.ActiveTab = vm.Tabs[0];
        Dispatcher.UIThread.RunJobs();

        Press(window, Key.Tab);
        Assert.Same(vm.Tabs[1], vm.ActiveTab);

        Press(window, Key.PageDown);
        Assert.Same(vm.Tabs[2], vm.ActiveTab);

        Press(window, Key.Tab, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Same(vm.Tabs[1], vm.ActiveTab);

        Press(window, Key.PageUp);
        Assert.Same(vm.Tabs[0], vm.ActiveTab);
        Assert.Same(vm.Tabs[0], window.TabStrip.SelectedItem);
        Assert.Equal([true, false, false], vm.Tabs.Select(t => window.ViewFor(t)!.IsVisible));
    }

    [AvaloniaFact]
    public void Ctrl2_SetsSplit()
    {
        var (window, vm) = ShowWindow();
        vm.NewTab();

        Press(window, Key.D2);
        Assert.Equal(ViewMode.Split, vm.ActiveTab!.ViewMode);

        Press(window, Key.D3);
        Assert.Equal(ViewMode.Preview, vm.ActiveTab.ViewMode);

        Press(window, Key.D1);
        Assert.Equal(ViewMode.Edit, vm.ActiveTab.ViewMode);

        Press(window, Key.E);
        Assert.Equal(ViewMode.Split, vm.ActiveTab.ViewMode);
    }

    [AvaloniaFact]
    public void ViewModeToolbar_FollowsAndSetsActiveTabMode()
    {
        var (window, vm) = ShowWindow();
        vm.NewTab();
        var split = window.FindControl<RadioButton>("SplitModeButton")!;
        var edit = window.FindControl<RadioButton>("EditModeButton")!;
        Assert.True(edit.IsChecked);

        split.IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(ViewMode.Split, vm.ActiveTab!.ViewMode);
        Assert.False(edit.IsChecked);

        vm.ActiveTab.ViewMode = ViewMode.Preview;
        Dispatcher.UIThread.RunJobs();
        Assert.True(window.FindControl<RadioButton>("PreviewModeButton")!.IsChecked);
        Assert.False(split.IsChecked);
    }

    // ---- Formatting toolbar ----

    [AvaloniaFact]
    public void FormatToolbar_VisibleOnlyWhenEditorShown()
    {
        var (window, vm) = ShowWindow();
        var toolbar = window.FindControl<Border>("FormatToolbar")!;
        Assert.False(toolbar.IsVisible);

        vm.NewTab();
        Dispatcher.UIThread.RunJobs();
        Assert.True(toolbar.IsVisible);

        vm.ActiveTab!.ViewMode = ViewMode.Preview;
        Dispatcher.UIThread.RunJobs();
        Assert.False(toolbar.IsVisible);

        vm.ActiveTab.ViewMode = ViewMode.Split;
        Dispatcher.UIThread.RunJobs();
        Assert.True(toolbar.IsVisible);
    }

    [AvaloniaFact]
    public void FormatToolbarMenuItem_HidesAndShowsTheToolbar_AndIsSaved()
    {
        var (window, vm) = ShowWindow();
        vm.NewTab();
        Dispatcher.UIThread.RunJobs();
        var toolbar = window.FindControl<Border>("FormatToolbar")!;
        var item = window.FindControl<MenuItem>("FormatToolbarItem")!;
        Assert.True(item.IsChecked);
        Assert.True(toolbar.IsVisible);

        Check(item, isChecked: false);
        Assert.False(_settings.ShowFormatToolbar);
        Assert.False(toolbar.IsVisible);

        // Stays hidden in every mode while turned off.
        vm.ActiveTab!.ViewMode = ViewMode.Split;
        Dispatcher.UIThread.RunJobs();
        Assert.False(toolbar.IsVisible);

        Check(item);
        Assert.True(_settings.ShowFormatToolbar);
        Assert.True(toolbar.IsVisible);

        // Turned on, it still hides in Preview.
        vm.ActiveTab.ViewMode = ViewMode.Preview;
        Dispatcher.UIThread.RunJobs();
        Assert.False(toolbar.IsVisible);
    }

    [AvaloniaFact]
    public void FormatBoldButton_WrapsSelection_OneUndoStep()
    {
        var (window, editor) = ShowEditor("a b c");
        editor.Select(2, 1);

        Click(window, "FormatBoldButton");

        Assert.Equal("a **b** c", editor.Text);
        Assert.Equal((4, 1), (editor.SelectionStart, editor.SelectionLength));
        Assert.True(editor.IsKeyboardFocusWithin);
        editor.Undo();
        Assert.Equal("a b c", editor.Text);
    }

    [AvaloniaFact]
    public void FormatClear_OnPlainText_LeavesTheDocumentUnmodified()
    {
        var (window, editor) = ShowEditor("plain text");
        Assert.False(editor.Document.UndoStack.CanUndo);
        editor.CaretOffset = 0;

        Click(window, "FormatClearFormattingButton");

        Assert.Equal("plain text", editor.Text);
        Assert.False(editor.Document.UndoStack.CanUndo);
    }

    [AvaloniaFact]
    public void FormatTable_InNewDocument_UsesTheTabsLineEnding()
    {
        var (window, editor) = ShowEditor("Notes");
        var newLine = _workspace.Windows[0].ActiveTab!.LineEnding == LineEndingStyle.CrLf ? "\r\n" : "\n";
        editor.CaretOffset = 5;

        Click(window, "FormatTableButton");

        Assert.StartsWith("Notes" + newLine + newLine + "| Column 1", editor.Text, StringComparison.Ordinal);
        if (newLine == "\r\n")
        {
            Assert.DoesNotContain("\n", editor.Text.Replace("\r\n", "", StringComparison.Ordinal), StringComparison.Ordinal);
        }
    }

    [AvaloniaFact]
    public void FormatNewButton_AddsTabAndFocusesItsEditor()
    {
        var (window, _) = ShowEditor("x");
        var vm = _workspace.Windows[0];

        Click(window, "FormatNewButton");

        Assert.Equal(2, vm.Tabs.Count);
        Assert.True(window.ViewFor(vm.ActiveTab!)!.Editor.IsKeyboardFocusWithin);
    }

    [AvaloniaFact]
    public void FormatHeading2Button_SetsHeading()
    {
        var (window, editor) = ShowEditor("Title");
        editor.CaretOffset = 0;

        Click(window, "FormatHeading2Button");

        Assert.Equal("## Title", editor.Text);
    }

    [AvaloniaFact]
    public void CtrlB_CtrlI_CtrlK_FormatTheSelection()
    {
        var (window, editor) = ShowEditor("x");
        foreach (var (key, expected) in new[] { (Key.B, "**x**"), (Key.I, "*x*"), (Key.K, "[x](url)") })
        {
            editor.Text = "x";
            editor.SelectAll();

            Press(window, key);

            Assert.Equal(expected, editor.Text);
        }
    }

    [AvaloniaFact]
    public void CtrlB_InPreview_DoesNothing()
    {
        var (window, editor) = ShowEditor("x");
        editor.SelectAll();
        _workspace.Windows[0].ActiveTab!.ViewMode = ViewMode.Preview;
        Dispatcher.UIThread.RunJobs();

        Press(window, Key.B);

        Assert.Equal("x", editor.Text);
    }

    private (MainWindow Window, AvaloniaEdit.TextEditor Editor) ShowEditor(string text)
    {
        var (window, vm) = ShowWindow();
        vm.NewTab();
        Dispatcher.UIThread.RunJobs();
        var editor = window.ViewFor(vm.ActiveTab!)!.Editor;
        editor.Text = text;
        Dispatcher.UIThread.RunJobs();
        return (window, editor);
    }

    private static void Click(Window window, string buttonName)
    {
        window.FindControl<Button>(buttonName)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void CtrlF_FocusOnTabStrip_OpensFindInActiveTab_EscCloses()
    {
        var (window, vm) = ShowWindow();
        vm.NewTab();
        vm.NewTab();
        Dispatcher.UIThread.RunJobs();
        var view = window.ViewFor(vm.ActiveTab!)!;
        var other = window.ViewFor(vm.Tabs[0])!;
        Assert.True(TabItem(window, 1).Focus());

        Press(window, Key.F);

        Assert.True(view.FindBar.IsVisible);
        Assert.False(other.FindBar.IsVisible);

        Assert.True(TabItem(window, 1).Focus());
        Press(window, Key.Escape, RawInputModifiers.None);
        Assert.False(view.FindBar.IsVisible);

        Press(window, Key.H);
        Assert.True(view.FindBar.IsVisible);
        Assert.True(((FindReplaceViewModel)view.FindBar.DataContext!).IsReplaceVisible);
    }

    [AvaloniaFact]
    public void CtrlPlusMinusZero_ZoomAndApplyToEditors()
    {
        var (window, vm) = ShowWindow();
        vm.NewTab();
        var editor = window.ViewFor(vm.ActiveTab!)!.Editor;
        var baseSize = editor.FontSize;

        Press(window, Key.OemPlus);
        Assert.Equal(1.1, _settings.Zoom, 3);
        Assert.Equal(baseSize * 1.1, editor.FontSize, 3);

        Press(window, Key.OemMinus);
        Press(window, Key.OemMinus);
        Assert.Equal(0.9, _settings.Zoom, 3);

        Press(window, Key.D0);
        Assert.Equal(1.0, _settings.Zoom, 3);
        Assert.Equal(baseSize, editor.FontSize, 3);
    }

    // ---- Tab strip ----

    [AvaloniaFact]
    public void TabHeader_ShowsStarWhenDirty()
    {
        var (window, vm) = ShowWindow();
        var path = Write("notes.md", "# notes");
        _workspace.OpenPaths([path]);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("notes.md", HeaderText(window, 0));
        Assert.Equal(path, ToolTip.GetTip(TabItem(window, 0).GetVisualDescendants().OfType<Control>()
            .First(c => c.Classes.Contains("tab-header"))));

        vm.ActiveTab!.Document.Insert(0, "x");
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("notes.md *", HeaderText(window, 0));
        Assert.Equal("MDownPad — notes.md *", window.Title);
    }

    [AvaloniaFact]
    public void TabCloseButton_And_MiddleClick_CloseTabs()
    {
        var (window, vm) = ShowWindow();
        vm.NewTab();
        vm.NewTab();
        vm.NewTab();
        Dispatcher.UIThread.RunJobs();
        var second = vm.Tabs[1];

        var close = TabItem(window, 0).GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("tab-close"));
        close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, vm.Tabs.Count);
        Assert.Same(second, vm.Tabs[0]);

        var item = TabItem(window, 0);
        var center = item.TranslatePoint(new Point(item.Bounds.Width / 2, item.Bounds.Height / 2), window)!.Value;
        window.MouseDown(center, MouseButton.Middle);
        window.MouseUp(center, MouseButton.Middle);
        Dispatcher.UIThread.RunJobs();

        Assert.DoesNotContain(second, vm.Tabs);
        Assert.Single(vm.Tabs);
    }

    [AvaloniaFact]
    public void TabStrip_CompactHeaders_PlusButtonRightAfterLastTab()
    {
        var (window, vm) = ShowWindow();
        vm.NewTab();
        vm.NewTab();
        Dispatcher.UIThread.RunJobs();
        var last = TabItem(window, 1);
        var title = last.GetVisualDescendants().OfType<TextBlock>().First(t => t.Classes.Contains("tab-title"));
        var plus = window.FindControl<Button>("NewTabButton")!;

        Assert.InRange(title.FontSize, 12, 14);
        Assert.InRange(last.Bounds.Height, 20, 36);
        var lastRight = last.TranslatePoint(new Point(last.Bounds.Width, 0), window)!.Value.X;
        var plusLeft = plus.TranslatePoint(new Point(0, 0), window)!.Value.X;
        Assert.InRange(plusLeft - lastRight, 0, 12);
        Assert.True(plus.Bounds.Width >= 24 && plus.Bounds.Height >= 24, $"{plus.Bounds}");
    }

    [AvaloniaFact]
    public void PlusButton_AddsTab()
    {
        var (window, vm) = ShowWindow();

        ClickAt(window, window.FindControl<Button>("NewTabButton")!);

        Assert.Single(vm.Tabs);
    }

    [AvaloniaFact]
    public void TabContextMenu_CopyPathAndReveal_UseClipboardAndLauncherOnly()
    {
        var (window, vm) = ShowWindow();
        var path = Write("a.md", "a");
        _workspace.OpenPaths([path]);
        Dispatcher.UIThread.RunJobs();

        ClickContextItem(window, 0, "CopyPath");
        ClickContextItem(window, 0, "Reveal");

        Assert.Equal([path], _clipboard.Texts);
        var started = Assert.Single(_started);
        Assert.Equal(PlatformLauncher.FallbackXdgOpen, started.FileName);
        Assert.Equal([_dir], started.ArgumentList);
        Assert.Same(vm.Tabs[0], vm.ActiveTab);
    }

    [AvaloniaFact]
    public void TabContextMenu_CloseOthers_KeepsThatTab()
    {
        var (window, vm) = ShowWindow();
        vm.NewTab();
        vm.NewTab();
        vm.NewTab();
        Dispatcher.UIThread.RunJobs();
        var keep = vm.Tabs[1];

        ClickContextItem(window, 1, "CloseOthers");

        Assert.Same(keep, Assert.Single(vm.Tabs));
        Assert.Same(keep, vm.ActiveTab);
    }

    [AvaloniaFact]
    public void DragTab_ReordersAndKeepsActiveTab()
    {
        var (window, vm) = ShowWindow();
        vm.NewTab();
        vm.NewTab();
        vm.NewTab();
        Dispatcher.UIThread.RunJobs();
        var dragged = vm.Tabs[0];
        var views = vm.Tabs.Select(t => window.ViewFor(t)).ToList();

        var from = Center(window, TabItem(window, 0));
        var to = Center(window, TabItem(window, 2));
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(new Point(from.X + 10, from.Y), RawInputModifiers.LeftMouseButton);
        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        window.MouseUp(to, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.Same(dragged, vm.Tabs[2]);
        Assert.Same(dragged, vm.ActiveTab);
        Assert.Same(dragged, window.TabStrip.SelectedItem);
        Assert.Equal(views.ToHashSet(), vm.Tabs.Select(t => window.ViewFor(t)).ToHashSet());
        Assert.True(window.ViewFor(dragged)!.IsVisible);
    }

    [AvaloniaFact]
    public void SwitchingTabs_KeepsEachDocumentViewAndItsPreviewAlive()
    {
        var (window, vm) = ShowWindow();
        _workspace.OpenPaths([Write("a.md", "# A\n\ntext"), Write("b.md", "# B")]);
        WaitUntil(() => vm.Tabs.All(t => t.Parsed is not null));
        Dispatcher.UIThread.RunJobs();
        vm.ActiveTab = vm.Tabs[0];
        Dispatcher.UIThread.RunJobs();
        var viewA = window.ViewFor(vm.Tabs[0])!;
        var blocksA = PreviewChildren(viewA);
        Assert.NotEmpty(blocksA);

        vm.ActiveTab = vm.Tabs[1];
        Dispatcher.UIThread.RunJobs();
        Assert.False(viewA.IsVisible);
        vm.ActiveTab = vm.Tabs[0];
        Dispatcher.UIThread.RunJobs();

        Assert.Same(viewA, window.ViewFor(vm.Tabs[0]));
        Assert.True(viewA.IsVisible);
        Assert.Equal(blocksA, PreviewChildren(viewA));
        Assert.Same(_workspace, viewA.Workspace);
        Assert.Same(_settings, viewA.Settings);
    }

    [AvaloniaFact]
    public void EmptyWindow_ShowsDropHint()
    {
        var (window, vm) = ShowWindow();
        var hint = window.FindControl<TextBlock>("EmptyHint")!;
        Assert.Equal("Open a file or drop it here", hint.Text);
        Assert.True(hint.IsEffectivelyVisible);

        vm.NewTab();
        Dispatcher.UIThread.RunJobs();
        Assert.False(hint.IsEffectivelyVisible);

        vm.RemoveAllTabs();
        Dispatcher.UIThread.RunJobs();
        Assert.True(hint.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void DropFiles_OpensTabs()
    {
        var (window, vm) = ShowWindow();
        var a = Write("a.md", "a");
        var b = Write("b.md", "b");
        var data = new DataTransfer();
        data.Add(DataTransferItem.CreateFile(LocalFile(a)));
        data.Add(DataTransferItem.CreateFile(LocalFile(b)));
        var point = new Point(window.Bounds.Width / 2, window.Bounds.Height / 2);

        window.DragDrop(point, RawDragEventType.DragEnter, data, DragDropEffects.Copy);
        window.DragDrop(point, RawDragEventType.DragOver, data, DragDropEffects.Copy);
        window.DragDrop(point, RawDragEventType.Drop, data, DragDropEffects.Copy);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal([a, b], vm.Tabs.Select(t => t.FilePath));
    }

    [AvaloniaFact]
    public void DropFileOnEditor_OpensTabInsteadOfInsertingText()
    {
        var (window, vm) = ShowWindow();
        vm.NewTab();
        Dispatcher.UIThread.RunJobs();
        var first = vm.ActiveTab!;
        var editor = window.ViewFor(first)!.Editor;
        var b = Write("b.md", "b");
        var data = new DataTransfer();
        data.Add(DataTransferItem.CreateFile(LocalFile(b)));
        var point = Center(window, editor.TextArea);

        window.DragDrop(point, RawDragEventType.DragEnter, data, DragDropEffects.Copy);
        window.DragDrop(point, RawDragEventType.DragOver, data, DragDropEffects.Copy);
        window.DragDrop(point, RawDragEventType.Drop, data, DragDropEffects.Copy);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("", first.Document.Text);
        Assert.Equal(b, vm.ActiveTab!.FilePath);
    }

    // ---- Title and status bar ----

    [AvaloniaFact]
    public void Title_FollowsActiveTab()
    {
        var (window, vm) = ShowWindow();
        Assert.Equal("MDownPad", window.Title);

        _workspace.OpenPaths([Write("readme.md", "x")]);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("MDownPad — readme.md", window.Title);
    }

    [AvaloniaFact]
    public void StatusBar_ShowsCaretEncodingLineEnding()
    {
        var (window, vm) = ShowWindow();
        var path = Path.Combine(_dir, "crlf.md");
        File.WriteAllText(path, "first\r\nsecond line\r\n", new UTF8Encoding(true));
        _workspace.OpenPaths([path]);
        Dispatcher.UIThread.RunJobs();
        var status = window.FindControl<TextBlock>("StatusText")!;
        Assert.Equal("Ln 1, Col 1   UTF-8 BOM   CRLF", status.Text);

        var editor = window.ViewFor(vm.ActiveTab!)!.Editor;
        vm.ActiveTab!.ViewMode = ViewMode.Edit;
        Dispatcher.UIThread.RunJobs();
        editor.TextArea.Caret.Position = new AvaloniaEdit.TextViewPosition(2, 4);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("Ln 2, Col 4   UTF-8 BOM   CRLF", status.Text);

        vm.RemoveAllTabs();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("", status.Text);
    }

    // ---- Closing ----

    [AvaloniaFact]
    public void Closing_WithDirtyTabs_CancelledWhenDialogCancels()
    {
        var (window, vm) = ShowWindow();
        vm.NewTab();
        vm.NewTab();
        vm.Tabs[0].Document.Insert(0, "one");
        vm.Tabs[1].Document.Insert(0, "two");
        _dialogs.MultiSaveChoices.Enqueue(MultiSaveChoice.Cancel);
        var closed = false;
        window.Closed += (_, _) => closed = true;

        window.Close();
        Dispatcher.UIThread.RunJobs();

        Assert.False(closed);
        Assert.True(window.IsVisible);
        Assert.Equal(2, vm.Tabs.Count);
        Assert.Contains(vm, _workspace.Windows);
        Assert.Equal([$"AskSaveAll:{vm.Tabs[0].DisplayName},{vm.Tabs[1].DisplayName}"], _dialogs.Calls);
    }

    [AvaloniaFact]
    public void Closing_AsksWithTheClosingWindowAsDialogOwner()
    {
        var (first, firstVm) = ShowWindow();
        firstVm.NewTab();
        firstVm.ActiveTab!.Document.Insert(0, "draft");
        var (_, secondVm) = ShowWindow();
        _workspace.LastActiveWindow = secondVm;
        MainWindowViewModel? ownerWhenAsked = null;
        _dialogs.OnCall = _ => ownerWhenAsked = _workspace.LastActiveWindow;
        _dialogs.SaveChoices.Enqueue(SaveChoice.Cancel);

        first.Close();
        Dispatcher.UIThread.RunJobs();

        Assert.Same(firstVm, ownerWhenAsked);
    }

    [AvaloniaFact]
    public void Closing_Confirmed_ClosesWindowAndRemovesIt()
    {
        var (window, vm) = ShowWindow();
        vm.NewTab();
        vm.ActiveTab!.Document.Insert(0, "draft");
        var pending = new TaskCompletionSource<SaveChoice>();
        _dialogs.PendingSaveChoice = pending;
        var closedCount = 0;
        window.Closed += (_, _) => closedCount++;

        window.Close();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, closedCount);

        pending.SetResult(SaveChoice.DontSave);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(1, closedCount);
        Assert.Empty(vm.Tabs);
        Assert.DoesNotContain(vm, _workspace.Windows);
    }

    [AvaloniaFact]
    public void Closing_WhileAConfirmationIsInProgress_IsCancelledWithoutAsking()
    {
        var (first, firstVm) = ShowWindow();
        firstVm.NewTab();
        firstVm.ActiveTab!.Document.Insert(0, "draft");
        var (second, secondVm) = ShowWindow();
        secondVm.NewTab();
        secondVm.ActiveTab!.Document.Insert(0, "other");
        var pending = new TaskCompletionSource<SaveChoice>();
        _dialogs.PendingSaveChoice = pending;
        var closed = new List<Window>();
        first.Closed += (_, _) => closed.Add(first);
        second.Closed += (_, _) => closed.Add(second);

        first.Close();
        Dispatcher.UIThread.RunJobs();
        first.Close();
        second.Close();
        Dispatcher.UIThread.RunJobs();

        Assert.Single(_dialogs.Calls);
        Assert.Empty(closed);

        // A clean tab needs no question, so it still closes meanwhile.
        secondVm.NewTab();
        var clean = secondVm.ActiveTab!;
        Press(second, Key.W);
        Assert.DoesNotContain(clean, secondVm.Tabs);
        Assert.Single(_dialogs.Calls);

        pending.SetResult(SaveChoice.Cancel);
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(closed);
        Assert.Single(_dialogs.Calls);
        Assert.Equal(2, _workspace.Windows.Count);
    }

    [AvaloniaFact]
    public async Task Quit_ClosesEveryWindow()
    {
        var (first, firstVm) = ShowWindow();
        firstVm.NewTab();
        var (second, _) = ShowWindow();
        var closed = 0;
        first.Closed += (_, _) => closed++;
        second.Closed += (_, _) => closed++;

        Assert.True(await _workspace.ConfirmQuitAsync());
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(2, closed);
    }

    // ---- Settings menus ----

    [AvaloniaFact]
    public void ScrollSyncThemeAndWordWrapMenus_WriteSettings()
    {
        var (window, vm) = ShowWindow();
        vm.NewTab();
        var editor = window.ViewFor(vm.ActiveTab!)!.Editor;

        Check(window.FindControl<MenuItem>("ScrollSyncBothItem")!);
        Assert.Equal(ScrollSyncMode.Both, _settings.ScrollSync);
        Assert.False(window.FindControl<MenuItem>("ScrollSyncEditorItem")!.IsChecked);

        var toggle = window.FindControl<ToggleButton>("ScrollSyncToggle")!;
        Assert.True(toggle.IsChecked);
        toggle.IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(ScrollSyncMode.Off, _settings.ScrollSync);
        Assert.True(window.FindControl<MenuItem>("ScrollSyncOffItem")!.IsChecked);
        toggle.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(ScrollSyncMode.Both, _settings.ScrollSync);

        Check(window.FindControl<MenuItem>("WordWrapItem")!, isChecked: false);
        Assert.False(_settings.WordWrap);
        Assert.False(editor.WordWrap);

        var lineNumbers = window.FindControl<MenuItem>("LineNumbersItem")!;
        Assert.True(lineNumbers.IsChecked);
        Check(lineNumbers, isChecked: false);
        Assert.False(_settings.ShowLineNumbers);
        Assert.False(editor.ShowLineNumbers);
        Check(lineNumbers);
        Assert.True(_settings.ShowLineNumbers);
        Assert.True(editor.ShowLineNumbers);

        Check(window.FindControl<MenuItem>("ThemeDarkItem")!);
        Assert.Equal(ThemePreference.Dark, _settings.Theme);
        Assert.Equal("Dark", Application.Current!.RequestedThemeVariant!.Key.ToString());
        Check(window.FindControl<MenuItem>("ThemeSystemItem")!);
        Assert.Equal(ThemePreference.System, _settings.Theme);
        Assert.Equal("Default", Application.Current!.RequestedThemeVariant!.Key.ToString());
    }

    // ---- Edit menu follows the visible pane ----

    [AvaloniaFact]
    public void PreviewMode_CutPasteUndoRedo_AreDisabledAndDoNothing()
    {
        var (window, vm) = ShowWindow();
        var tab = OpenAndShow(vm, "a.md", "first line\nsecond line");
        var view = window.ViewFor(tab)!;
        tab.Document.Insert(0, "x");
        tab.Document.Remove(0, 1);
        _clipboard.Texts.Clear();
        Assert.Equal(ViewMode.Preview, tab.ViewMode);

        foreach (var name in new[] { "CutItem", "PasteItem", "UndoItem", "RedoItem" })
        {
            var item = window.FindControl<MenuItem>(name)!;
            Assert.False(item.IsEffectivelyEnabled, name);
            ClickMenu(item);
        }

        Assert.Equal("first line\nsecond line", tab.Document.Text);
        Assert.Equal(0, view.Editor.SelectionLength);
        Assert.Empty(_clipboard.Texts);
    }

    [AvaloniaFact]
    public void PreviewMode_CopyCopiesPreviewSelection_SelectAllCopiesWholeDocument()
    {
        var (window, vm) = ShowWindow();
        var tab = OpenAndShow(vm, "a.md", "# Title\n\nSome **bold** text.");
        var view = window.ViewFor(tab)!;
        var block = view.Preview.GetVisualDescendants().OfType<SelectableTextBlock>()
            .First(b => b.Inlines?.Count > 0 && TextOf(b).StartsWith("Some", StringComparison.Ordinal));
        block.SelectionStart = 0;
        block.SelectionEnd = 4;

        ClickMenu(window.FindControl<MenuItem>("CopyItem")!);
        Assert.Equal("Some", _clipboard.Text);

        ClickMenu(window.FindControl<MenuItem>("SelectAllItem")!);
        Assert.Equal("Title\n\nSome bold text.", _clipboard.Text?.ReplaceLineEndings("\n").TrimEnd());
        Assert.Equal(0, view.Editor.SelectionLength);
    }

    [AvaloniaFact]
    public void SplitMode_EditMenuActsOnTheEditor()
    {
        var (window, vm) = ShowWindow();
        var tab = OpenAndShow(vm, "a.md", "first line\nsecond line");
        tab.ViewMode = ViewMode.Split;
        Dispatcher.UIThread.RunJobs();
        var editor = window.ViewFor(tab)!.Editor;
        foreach (var name in new[] { "CutItem", "PasteItem", "UndoItem", "RedoItem", "CopyItem", "SelectAllItem" })
        {
            Assert.True(window.FindControl<MenuItem>(name)!.IsEffectivelyEnabled, name);
        }

        ClickMenu(window.FindControl<MenuItem>("SelectAllItem")!);
        Assert.Equal(tab.Document.TextLength, editor.SelectionLength);

        editor.Select(0, 5);
        ClickMenu(window.FindControl<MenuItem>("CutItem")!);
        Assert.Equal(" line\nsecond line", tab.Document.Text);

        ClickMenu(window.FindControl<MenuItem>("UndoItem")!);
        Assert.Equal("first line\nsecond line", tab.Document.Text);
    }

    // ---- Other menu items ----

    [AvaloniaFact]
    public void CopyRenderedText_CopiesTheCurrentTextAsPlainText()
    {
        var (window, vm) = ShowWindow();
        vm.NewTab();
        vm.ActiveTab!.Document.Text = "# Title\n\nSome **bold** text.";

        window.FindControl<MenuItem>("CopyRenderedItem")!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("Title\n\nSome bold text.", _clipboard.Text?.ReplaceLineEndings("\n").TrimEnd());
    }

    [AvaloniaFact]
    public void OpenRecentMenu_ListsRecentFilesAndOpensThem()
    {
        var (window, vm) = ShowWindow();
        var path = Write("my_notes.md", "x");
        _settings.RecentFiles.Add(path);
        var file = window.FindControl<MenuItem>("FileMenu")!;

        file.Open();
        Dispatcher.UIThread.RunJobs();
        var item = Assert.Single(window.FindControl<MenuItem>("OpenRecentMenu")!.Items.OfType<MenuItem>());
        Assert.Equal(path, Assert.IsType<TextBlock>(item.Header).Text);
        item.Command!.Execute(item.CommandParameter);
        file.Close();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(path, Assert.Single(vm.Tabs).FilePath);
    }

    [AvaloniaFact]
    public void MainWindow_FileMenu_HasAssociationItemBeforeExit()
    {
        var (window, _) = ShowWindow();

        var items = window.FileMenu.Items.OfType<Control>().ToList();
        var index = items.IndexOf(window.FileAssociationItem);
        Assert.True(index > 0);
        Assert.Equal("Open .md _Files with MDownPad", window.FileAssociationItem.Header);
        Assert.IsType<Separator>(items[index - 1]);
        Assert.Same(window.ExitItem, items[index + 1]);
    }

    [AvaloniaFact]
    public void MainWindow_FileMenuOpened_UnavailableAssociation_ItemDisabledWithTooltip()
    {
        var (window, _) = ShowWindow();

        window.FileMenu.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent));
        for (var i = 0; i < 200 && window.FileAssociationItem.IsEnabled; i++)
        {
            Thread.Sleep(10);
            Dispatcher.UIThread.RunJobs();
        }

        Assert.False(window.FileAssociationItem.IsEnabled);
        Assert.Equal(
            "Available only when running the published MDownPad executable.",
            ToolTip.GetTip(window.FileAssociationItem));
    }

    // ---- Helpers ----

    private (MainWindow Window, MainWindowViewModel Vm) ShowWindow()
    {
        var vm = _workspace.CreateWindow();
        _workspace.LastActiveWindow = vm;
        var window = new MainWindow
        {
            Width = 1000,
            Height = 700,
            PlatformLauncher = new PlatformLauncher(_started.Add, HostOs.Linux, "", () => "",
                path => path == PlatformLauncher.FallbackXdgOpen),
            ClipboardService = _clipboard,
            DataContext = vm,
        };
        _windows.Add(window);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, vm);
    }

    private static void Press(Window window, Key key, RawInputModifiers modifiers = RawInputModifiers.Control)
    {
        window.KeyPress(key, modifiers, PhysicalKey.None, null);
        window.KeyRelease(key, modifiers, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
    }

    private static TabStripItem TabItem(MainWindow window, int index) =>
        Assert.IsType<TabStripItem>(window.TabStrip.ContainerFromIndex(index));

    private static string? HeaderText(MainWindow window, int index) =>
        TabItem(window, index).GetVisualDescendants().OfType<TextBlock>().First(t => t.Classes.Contains("tab-title")).Text;

    private static Point Center(Window window, Control control) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;

    private static void ClickContextItem(MainWindow window, int tabIndex, string name)
    {
        var header = TabItem(window, tabIndex).GetVisualDescendants().OfType<Control>()
            .First(c => c.Classes.Contains("tab-header"));
        var menu = Assert.IsType<ContextMenu>(header.ContextMenu);
        menu.Open(header);
        Dispatcher.UIThread.RunJobs();
        var item = menu.Items.OfType<MenuItem>().Single(i => i.Name == name);
        Assert.True(item.IsEnabled);
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.Close();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>What clicking a radio or check menu item does (the click itself is Avalonia's internal menu plumbing).</summary>
    private static void Check(MenuItem item, bool isChecked = true)
    {
        Assert.NotEqual(MenuItemToggleType.None, item.ToggleType);
        item.IsChecked = isChecked;
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>A menu item's Click handlers (raised directly, as a disabled item would never be clicked by the user).</summary>
    private static void ClickMenu(MenuItem item)
    {
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private DocumentViewModel OpenAndShow(MainWindowViewModel vm, string name, string text)
    {
        _workspace.OpenPaths([Write(name, text)]);
        WaitUntil(() => vm.ActiveTab?.Parsed is not null);
        Dispatcher.UIThread.RunJobs();
        return vm.ActiveTab!;
    }

    private static string TextOf(TextBlock block) =>
        string.Concat(block.Inlines!.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text));

    private static void ClickAt(Window window, Control control)
    {
        var center = Center(window, control);
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static List<Control> PreviewChildren(DocumentView view) =>
        view.Preview.GetVisualDescendants().OfType<StackPanel>().First(p => p.Classes.Contains("md-preview-blocks"))
            .Children.ToList();

    private string Write(string name, string text)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }

    private static void WaitUntil(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), "Timed out waiting for the condition.");
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
    }

    /// <summary>A local file as the platform hands it to a drop target. IStorageFile cannot be implemented outside
    /// Avalonia and the headless platform has no storage provider, so Avalonia's own file wrapper is used.</summary>
    private static IStorageFile LocalFile(string path)
    {
        var type = typeof(IStorageFile).Assembly.GetType("Avalonia.Platform.Storage.FileIO.BclStorageFile", throwOnError: true)!;
        return (IStorageFile)Activator.CreateInstance(type, new FileInfo(path))!;
    }
}
