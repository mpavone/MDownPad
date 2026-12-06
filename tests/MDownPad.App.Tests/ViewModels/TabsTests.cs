using System.ComponentModel;
using Avalonia.Headless.XUnit;
using MDownPad.App.Services;
using MDownPad.App.Tests.Fakes;
using MDownPad.App.ViewModels;
using MDownPad.Core.Files;
using MDownPad.Core.Settings;

namespace MDownPad.App.Tests.ViewModels;

public sealed class TabsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mdownpad-tabs-").FullName;
    private readonly FakeDialogService _dialogs = new();
    private readonly AppSettings _settings = new();
    private readonly Workspace _workspace;
    private readonly List<MainWindowViewModel> _activated = [];

    public TabsTests()
    {
        _workspace = new Workspace(
            new DocumentServices(new DocumentFileService(), _dialogs, TimeSpan.FromMilliseconds(150), action => action()),
            _settings);
        _workspace.ActivateWindowRequested += _activated.Add;
    }

    public void Dispose()
    {
        foreach (var tab in _workspace.Windows.SelectMany(w => w.Tabs))
        {
            tab.Dispose();
        }

        Directory.Delete(_dir, recursive: true);
    }

    [AvaloniaFact]
    public void NewTab_AddsUntitledEditTabAndActivates()
    {
        var window = _workspace.CreateWindow();
        window.NewTab();
        var first = window.ActiveTab;

        window.NewTab();

        Assert.Equal(2, window.Tabs.Count);
        Assert.NotNull(window.ActiveTab);
        Assert.NotSame(first, window.ActiveTab);
        Assert.Same(window.Tabs[1], window.ActiveTab);
        Assert.Null(window.ActiveTab.FilePath);
        Assert.Equal(ViewMode.Edit, window.ActiveTab.ViewMode);
        Assert.False(window.IsEmpty);
    }

    [AvaloniaFact]
    public void OpenPath_AddsPreviewTabAndRecent()
    {
        var window = _workspace.CreateWindow();
        _workspace.LastActiveWindow = window;
        var path = Write("doc.md", "# hi");

        _workspace.OpenPaths([path]);

        var tab = Assert.Single(window.Tabs);
        Assert.Same(tab, window.ActiveTab);
        Assert.Equal(path, tab.FilePath);
        Assert.Equal(ViewMode.Preview, tab.ViewMode);
        Assert.Equal([path], _settings.RecentFiles);
    }

    [AvaloniaFact]
    public void OpenPaths_WithoutWindow_CreatesOne()
    {
        var path = Write("doc.md", "x");

        _workspace.OpenPaths([path]);

        var window = Assert.Single(_workspace.Windows);
        Assert.Same(window, _workspace.LastActiveWindow);
        Assert.Equal(path, Assert.Single(window.Tabs).FilePath);
    }

    [AvaloniaFact]
    public void OpenPath_ReplacesPristineUntitledTab()
    {
        var window = _workspace.CreateWindow();
        _workspace.LastActiveWindow = window;
        window.NewTab();
        var untitled = window.ActiveTab!;
        var path = Write("doc.md", "x");

        _workspace.OpenPaths([path]);

        var tab = Assert.Single(window.Tabs);
        Assert.NotSame(untitled, tab);
        Assert.Equal(path, tab.FilePath);
    }

    [AvaloniaFact]
    public void OpenPath_KeepsEditedUntitledTab()
    {
        var window = _workspace.CreateWindow();
        _workspace.LastActiveWindow = window;
        window.NewTab();
        var untitled = window.ActiveTab!;
        untitled.Document.Insert(0, "draft");

        _workspace.OpenPaths([Write("doc.md", "x")]);

        Assert.Equal(2, window.Tabs.Count);
        Assert.Same(untitled, window.Tabs[0]);
    }

    [AvaloniaFact]
    public void OpenPath_AlreadyOpenInOtherWindow_ActivatesExistingTab()
    {
        var path = Write("doc.md", "x");
        var first = _workspace.CreateWindow();
        _workspace.LastActiveWindow = first;
        _workspace.OpenPaths([path, Write("other.md", "y")]);
        var existing = first.Tabs[0];
        var second = _workspace.CreateWindow();
        second.NewTab();
        _workspace.LastActiveWindow = second;

        _workspace.OpenPaths([path]);

        Assert.Equal(2, first.Tabs.Count);
        Assert.Single(second.Tabs);
        Assert.Same(existing, first.ActiveTab);
        Assert.Same(first, _workspace.LastActiveWindow);
        Assert.Equal([first], _activated);
        Assert.Equal((first, existing), _workspace.FindOpen(path));
    }

    [AvaloniaFact]
    public void OpenPath_SameFileViaSymlink_ActivatesExistingTab()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Symbolic links need extra privileges on Windows.");
        }

        var path = Write("doc.md", "x");
        var link = Path.Combine(_dir, "link.md");
        File.CreateSymbolicLink(link, path);
        var window = _workspace.CreateWindow();
        _workspace.LastActiveWindow = window;
        _workspace.OpenPaths([path]);

        _workspace.OpenPaths([link]);

        Assert.Single(window.Tabs);
        Assert.Equal([window], _activated);
    }

    [AvaloniaFact]
    public void OpenPath_SameFileViaRelativePath_ActivatesExistingTab()
    {
        var path = Write("doc.md", "x");
        var window = _workspace.CreateWindow();
        _workspace.LastActiveWindow = window;
        _workspace.OpenPaths([path]);

        _workspace.OpenPaths([Path.GetRelativePath(Environment.CurrentDirectory, path)]);

        Assert.Single(window.Tabs);
        Assert.Equal([window], _activated);
    }

    [AvaloniaFact]
    public void OpenPath_Missing_ShowsErrorNoTab()
    {
        var window = _workspace.CreateWindow();
        _workspace.LastActiveWindow = window;
        var missing = Path.Combine(_dir, "nope.md");

        _workspace.OpenPaths([missing]);

        Assert.True(window.IsEmpty);
        Assert.StartsWith($"Could not open {missing}: ", Assert.Single(_dialogs.Errors));
        Assert.Empty(_settings.RecentFiles);
    }

    [AvaloniaFact]
    public async Task OpenFiles_OpensPickedPathsInThisWindow()
    {
        var other = _workspace.CreateWindow();
        var window = _workspace.CreateWindow();
        _workspace.LastActiveWindow = other;
        _dialogs.FilesToOpen.Enqueue([Write("a.md", "a"), Write("b.md", "b")]);

        await window.OpenFilesCommand.ExecuteAsync(null);

        Assert.Equal(["a.md", "b.md"], window.Tabs.Select(t => t.DisplayName));
        Assert.Empty(other.Tabs);
    }

    [AvaloniaFact]
    public void OpenRecent_Missing_RemovesFromRecentAndShowsError()
    {
        var window = _workspace.CreateWindow();
        var missing = Path.Combine(_dir, "gone.md");
        var kept = Path.Combine(_dir, "kept.md");
        _settings.RecentFiles.AddRange([missing, kept]);

        window.OpenRecent(missing);

        Assert.True(window.IsEmpty);
        Assert.Equal([kept], _settings.RecentFiles);
        Assert.StartsWith($"Could not open {missing}: ", Assert.Single(_dialogs.Errors));
    }

    [AvaloniaFact]
    public async Task CloseTab_DirtyCancel_KeepsTab()
    {
        var window = WindowWithFiles("a.md");
        var tab = window.Tabs[0];
        tab.Document.Insert(0, "edit ");
        _dialogs.SaveChoices.Enqueue(SaveChoice.Cancel);

        await window.CloseTabAsync(tab);

        Assert.Same(tab, Assert.Single(window.Tabs));
        Assert.Same(tab, window.ActiveTab);
        Assert.Equal(["AskSaveChanges:a.md"], _dialogs.Calls);

        // Not disposed: dirty tracking still works.
        tab.Document.UndoStack.Undo();
        Assert.False(tab.IsDirty);
    }

    [AvaloniaFact]
    public async Task CloseTab_DirtyDontSave_RemovesTab()
    {
        var window = WindowWithFiles("a.md", "b.md");
        var tab = window.Tabs[0];
        tab.Document.Insert(0, "edit ");
        _dialogs.SaveChoices.Enqueue(SaveChoice.DontSave);

        await window.CloseTabAsync(tab);

        Assert.Equal("b.md", Assert.Single(window.Tabs).DisplayName);
        Assert.Equal("a", File.ReadAllText(Path.Combine(_dir, "a.md")));
    }

    [AvaloniaFact]
    public async Task CloseTab_ActivatesRightNeighbourThenLeft()
    {
        var window = WindowWithFiles("a.md", "b.md", "c.md");
        window.ActiveTab = window.Tabs[1];

        await window.CloseTabAsync(window.Tabs[1]);
        Assert.Equal("c.md", window.ActiveTab!.DisplayName);

        await window.CloseTabAsync(window.ActiveTab);
        Assert.Equal("a.md", window.ActiveTab!.DisplayName);
    }

    [AvaloniaFact]
    public async Task CloseTab_Inactive_KeepsActiveTab()
    {
        var window = WindowWithFiles("a.md", "b.md", "c.md");
        window.ActiveTab = window.Tabs[2];

        await window.CloseTabAsync(window.Tabs[0]);

        Assert.Equal("c.md", window.ActiveTab!.DisplayName);
    }

    [AvaloniaFact]
    public async Task CloseLastTab_WindowEmptyTitleMDownPad()
    {
        var window = WindowWithFiles("a.md");

        await window.CloseTabAsync(window.Tabs[0]);

        Assert.True(window.IsEmpty);
        Assert.Null(window.ActiveTab);
        Assert.Equal("MDownPad", window.Title);
        Assert.Contains(window, _workspace.Windows);
    }

    [AvaloniaFact]
    public async Task CloseOthers_PromptsOnlyDirtyOthers()
    {
        var window = WindowWithFiles("a.md", "b.md", "c.md");
        var (a, b) = (window.Tabs[0], window.Tabs[1]); // c.md stays clean
        a.Document.Insert(0, "edit ");
        b.Document.Insert(0, "edit ");
        _dialogs.SaveChoices.Enqueue(SaveChoice.DontSave);

        await window.CloseOthersAsync(b);

        Assert.Equal(["AskSaveChanges:a.md"], _dialogs.Calls);
        Assert.Same(b, Assert.Single(window.Tabs));
        Assert.Same(b, window.ActiveTab);
        Assert.True(b.IsDirty);
    }

    [AvaloniaFact]
    public async Task CloseAll_TwoDirtyCancel_KeepsAll()
    {
        var window = WindowWithFiles("a.md", "b.md");
        window.Tabs[0].Document.Insert(0, "edit ");
        window.Tabs[1].Document.Insert(0, "edit ");
        _dialogs.MultiSaveChoices.Enqueue(MultiSaveChoice.Cancel);

        await window.CloseAllAsync();

        Assert.Equal(2, window.Tabs.Count);
        Assert.Equal(["AskSaveAll:a.md,b.md"], _dialogs.Calls);
    }

    [AvaloniaFact]
    public async Task CloseAll_DiscardAll_EmptiesWindow()
    {
        var window = WindowWithFiles("a.md", "b.md");
        window.Tabs[0].Document.Insert(0, "edit ");
        window.Tabs[1].Document.Insert(0, "edit ");
        _dialogs.MultiSaveChoices.Enqueue(MultiSaveChoice.DiscardAll);

        await window.CloseAllAsync();

        Assert.True(window.IsEmpty);
        Assert.Equal("a", File.ReadAllText(Path.Combine(_dir, "a.md")));
    }

    [AvaloniaFact]
    public void NextPrevious_Wrap()
    {
        var window = WindowWithFiles("a.md", "b.md", "c.md");
        window.ActiveTab = window.Tabs[2];

        window.NextTab();
        Assert.Same(window.Tabs[0], window.ActiveTab);

        window.PreviousTab();
        Assert.Same(window.Tabs[2], window.ActiveTab);

        window.PreviousTab();
        Assert.Same(window.Tabs[1], window.ActiveTab);
    }

    [AvaloniaFact]
    public void MoveTab_Reorders()
    {
        var window = WindowWithFiles("a.md", "b.md", "c.md");
        var active = window.ActiveTab;

        window.MoveTab(0, 2);

        Assert.Equal(["b.md", "c.md", "a.md"], window.Tabs.Select(t => t.DisplayName));
        Assert.Same(active, window.ActiveTab);
    }

    [AvaloniaFact]
    public void MoveTabCommand_Reorders()
    {
        var window = WindowWithFiles("a.md", "b.md", "c.md");

        window.MoveTabCommand.Execute(new TabMove(2, 0));

        Assert.Equal(["c.md", "a.md", "b.md"], window.Tabs.Select(t => t.DisplayName));
    }

    [AvaloniaFact]
    public void CycleViewMode_Order()
    {
        var window = _workspace.CreateWindow();
        window.NewTab();
        var tab = window.ActiveTab!;

        window.CycleViewMode();
        Assert.Equal(ViewMode.Split, tab.ViewMode);
        window.CycleViewMode();
        Assert.Equal(ViewMode.Preview, tab.ViewMode);
        window.CycleViewMode();
        Assert.Equal(ViewMode.Edit, tab.ViewMode);

        window.SetViewMode(ViewMode.Preview);
        Assert.Equal(ViewMode.Preview, tab.ViewMode);
    }

    [AvaloniaFact]
    public async Task Title_TracksActiveTabAndDirty()
    {
        var window = WindowWithFiles("a.md", "b.md");
        var (a, b) = (window.Tabs[0], window.Tabs[1]);
        var titles = new List<string>();
        window.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainWindowViewModel.Title))
            {
                titles.Add(window.Title);
            }
        };

        Assert.Equal("MDownPad — b.md", window.Title);
        window.ActiveTab = a;
        Assert.Equal("MDownPad — a.md", window.Title);
        a.Document.Insert(0, "edit ");
        Assert.Equal("MDownPad — a.md *", window.Title);
        Assert.Equal(["MDownPad — a.md", "MDownPad — a.md *"], titles);

        // Inactive tabs do not affect the title.
        b.Document.Insert(0, "edit ");
        Assert.Equal(2, titles.Count);

        // A closed tab is no longer observed.
        _dialogs.SaveChoices.Enqueue(SaveChoice.DontSave);
        await window.CloseTabAsync(a);
        Assert.Equal("MDownPad — b.md *", window.Title);
        Assert.Equal(0, SubscriberCount(a));
    }

    [AvaloniaFact]
    public async Task Save_SavesActiveTab()
    {
        var window = WindowWithFiles("a.md");
        window.ActiveTab!.Document.Insert(1, "!");

        await window.SaveCommand.ExecuteAsync(null);

        Assert.Equal("a!", File.ReadAllText(Path.Combine(_dir, "a.md")));
        Assert.Equal("MDownPad — a.md", window.Title);
    }

    [AvaloniaFact]
    public void NewWindow_AddsWindowWithOneEmptyTab()
    {
        var window = _workspace.CreateWindow();

        window.NewWindow();

        Assert.Equal(2, _workspace.Windows.Count);
        var created = _workspace.Windows[1];
        Assert.Single(created.Tabs);
        Assert.Same(created, _workspace.LastActiveWindow);
    }

    [AvaloniaFact]
    public async Task ConfirmCloseWindow_Clean_ClosesAndRemovesWindow()
    {
        var window = WindowWithFiles("a.md");

        Assert.True(await window.ConfirmCloseWindowAsync());

        Assert.Empty(window.Tabs);
        Assert.DoesNotContain(window, _workspace.Windows);
        Assert.Null(_workspace.LastActiveWindow);
        Assert.Empty(_dialogs.Calls);
    }

    [AvaloniaFact]
    public async Task ConfirmCloseWindow_WhileAnotherConfirmationIsOpen_ActivatesTheWindowAsking()
    {
        var first = _workspace.CreateWindow();
        first.NewTab();
        first.ActiveTab!.Document.Insert(0, "draft");
        var second = _workspace.CreateWindow();
        second.NewTab();
        second.ActiveTab!.Document.Insert(0, "other");
        _workspace.LastActiveWindow = first;
        var pending = new TaskCompletionSource<SaveChoice>();
        _dialogs.PendingSaveChoice = pending;
        var firstClosing = first.ConfirmCloseWindowAsync();

        _workspace.LastActiveWindow = second;
        Assert.False(await second.ConfirmCloseWindowAsync());

        Assert.Equal([first], _activated);
        Assert.Single(_dialogs.Calls);
        pending.SetResult(SaveChoice.Cancel);
        Assert.False(await firstClosing);
    }

    [AvaloniaFact]
    public async Task ConfirmCloseWindow_TwoDirty_AsksSaveAllWithBothNames()
    {
        var window = WindowWithFiles("a.md", "b.md", "c.md");
        window.Tabs[0].Document.Insert(0, "edit ");
        window.Tabs[2].Document.Insert(0, "edit ");
        _dialogs.MultiSaveChoices.Enqueue(MultiSaveChoice.SaveAll);

        Assert.True(await window.ConfirmCloseWindowAsync());

        Assert.Equal(["AskSaveAll:a.md,c.md"], _dialogs.Calls);
        Assert.Equal("edit a", File.ReadAllText(Path.Combine(_dir, "a.md")));
        Assert.Equal("edit c", File.ReadAllText(Path.Combine(_dir, "c.md")));
        Assert.DoesNotContain(window, _workspace.Windows);
    }

    [AvaloniaFact]
    public async Task ConfirmCloseWindow_OneDirty_AsksSaveChanges()
    {
        var window = WindowWithFiles("a.md", "b.md");
        window.Tabs[1].Document.Insert(0, "edit ");
        _dialogs.SaveChoices.Enqueue(SaveChoice.Cancel);

        Assert.False(await window.ConfirmCloseWindowAsync());

        Assert.Equal(["AskSaveChanges:b.md"], _dialogs.Calls);
        Assert.Equal(2, window.Tabs.Count);
        Assert.Contains(window, _workspace.Windows);
    }

    [AvaloniaFact]
    public async Task ConfirmCloseWindow_SaveAll_UntitledCancelled_ReturnsFalse()
    {
        var window = WindowWithFiles("a.md");
        window.Tabs[0].Document.Insert(0, "edit ");
        window.NewTab();
        var untitled = window.ActiveTab!;
        untitled.Document.Insert(0, "draft");
        _dialogs.MultiSaveChoices.Enqueue(MultiSaveChoice.SaveAll);
        _dialogs.SavePaths.Enqueue(null);

        Assert.False(await window.ConfirmCloseWindowAsync());

        Assert.Equal(2, window.Tabs.Count);
        Assert.True(untitled.IsDirty);
        Assert.False(window.Tabs[0].IsDirty); // Saved before the cancelled one; stays saved.
        Assert.Equal("edit a", File.ReadAllText(Path.Combine(_dir, "a.md")));
        Assert.Contains(window, _workspace.Windows);
    }

    [AvaloniaFact]
    public async Task ConfirmQuit_DirtyInTwoWindows_OneDialog()
    {
        var first = WindowWithFiles("a.md");
        var second = _workspace.CreateWindow();
        second.NewTab();
        var untitled = second.ActiveTab!;
        first.Tabs[0].Document.Insert(0, "edit ");
        untitled.Document.Insert(0, "draft");
        _dialogs.MultiSaveChoices.Enqueue(MultiSaveChoice.DiscardAll);

        Assert.True(await _workspace.ConfirmQuitAsync());

        Assert.Equal([$"AskSaveAll:a.md,{untitled.DisplayName}"], _dialogs.Calls);
        Assert.Empty(_workspace.Windows);
        Assert.Equal("a", File.ReadAllText(Path.Combine(_dir, "a.md")));
    }

    [AvaloniaFact]
    public async Task ConfirmQuit_Cancel_KeepsEverything()
    {
        var first = WindowWithFiles("a.md");
        first.Tabs[0].Document.Insert(0, "edit ");
        _dialogs.SaveChoices.Enqueue(SaveChoice.Cancel);

        Assert.False(await _workspace.ConfirmQuitAsync());

        Assert.Equal(["AskSaveChanges:a.md"], _dialogs.Calls);
        Assert.Same(first, Assert.Single(_workspace.Windows));
        Assert.Single(first.Tabs);
    }

    [AvaloniaFact]
    public void OpenPaths_EmptyPath_ShowsErrorAndOpensRest()
    {
        var window = _workspace.CreateWindow();
        _workspace.LastActiveWindow = window;
        var path = Write("doc.md", "x");

        _workspace.OpenPaths(["", "bad\0name.md", path]);

        Assert.Equal(path, Assert.Single(window.Tabs).FilePath);
        Assert.Equal(2, _dialogs.Errors.Count);
        Assert.StartsWith("Could not open : ", _dialogs.Errors[0]);
        Assert.StartsWith("Could not open bad\0name.md: ", _dialogs.Errors[1]);
    }

    [AvaloniaFact]
    public void OpenPaths_FollowsMostRecentlyActiveWindowPerPath()
    {
        var first = WindowWithFiles("a.md");
        var second = _workspace.CreateWindow();
        _workspace.LastActiveWindow = second;

        _workspace.OpenPaths([Path.Combine(_dir, "a.md"), Write("b.md", "b")]);

        Assert.Equal(["a.md", "b.md"], first.Tabs.Select(t => t.DisplayName));
        Assert.Empty(second.Tabs);
        Assert.Same(first, _workspace.LastActiveWindow);
    }

    [AvaloniaFact]
    public void ActiveTab_DocumentFromAnotherWindow_IsIgnored()
    {
        var first = WindowWithFiles("a.md");
        var second = WindowWithFiles("b.md");
        var active = second.ActiveTab;

        second.ActiveTab = first.Tabs[0];

        Assert.Same(active, second.ActiveTab);
        Assert.Equal("MDownPad — b.md", second.Title);
    }

    [AvaloniaFact]
    public async Task CloseOthers_NotInWindow_DoesNothing()
    {
        var first = WindowWithFiles("a.md");
        var second = WindowWithFiles("b.md", "c.md");

        await second.CloseOthersAsync(first.Tabs[0]);

        Assert.Equal(2, second.Tabs.Count);
        Assert.Empty(_dialogs.Calls);
    }

    [AvaloniaFact]
    public async Task CloseOthers_Cancelled_KeepsEveryTab()
    {
        var window = WindowWithFiles("a.md", "b.md", "c.md");
        window.Tabs[0].Document.Insert(0, "edit ");
        window.Tabs[2].Document.Insert(0, "edit ");
        _dialogs.MultiSaveChoices.Enqueue(MultiSaveChoice.Cancel);

        await window.CloseOthersAsync(window.Tabs[1]);

        Assert.Equal(["a.md", "b.md", "c.md"], window.Tabs.Select(t => t.DisplayName));
        Assert.Equal(["AskSaveAll:a.md,c.md"], _dialogs.Calls);
    }

    [AvaloniaFact]
    public async Task Title_UpdatesWhenSaveAsRenames()
    {
        var window = _workspace.CreateWindow();
        window.NewTab();
        window.ActiveTab!.Document.Insert(0, "text");
        _dialogs.SavePaths.Enqueue(Path.Combine(_dir, "named.md"));

        await window.SaveAsCommand.ExecuteAsync(null);

        Assert.Equal("MDownPad — named.md", window.Title);
    }

    [AvaloniaFact]
    public async Task ConfirmCloseWindow_TabDirtiedDuringDialog_IsAskedAgain()
    {
        var window = WindowWithFiles("a.md", "b.md", "c.md");
        window.Tabs[0].Document.Insert(0, "edit ");
        window.Tabs[1].Document.Insert(0, "edit ");
        var late = window.Tabs[2];
        _dialogs.OnCall = call =>
        {
            if (call.StartsWith("AskSaveAll:", StringComparison.Ordinal))
            {
                late.Document.Insert(0, "late ");
            }
        };
        _dialogs.MultiSaveChoices.Enqueue(MultiSaveChoice.DiscardAll);
        _dialogs.SaveChoices.Enqueue(SaveChoice.Cancel);

        Assert.False(await window.ConfirmCloseWindowAsync());

        Assert.Equal(["AskSaveAll:a.md,b.md", "AskSaveChanges:c.md"], _dialogs.Calls);
        Assert.Equal(3, window.Tabs.Count);
        Assert.True(late.IsDirty);
        Assert.Contains(window, _workspace.Windows);
    }

    [AvaloniaFact]
    public async Task ConfirmCloseWindow_TabAddedDuringDialog_IsAskedAbout()
    {
        var window = WindowWithFiles("a.md", "b.md");
        window.Tabs[0].Document.Insert(0, "edit ");
        window.Tabs[1].Document.Insert(0, "edit ");
        DocumentViewModel? added = null;
        _dialogs.OnCall = call =>
        {
            if (call.StartsWith("AskSaveAll:", StringComparison.Ordinal))
            {
                window.NewTab();
                added = window.ActiveTab!;
                added.Document.Insert(0, "draft");
            }
        };
        _dialogs.MultiSaveChoices.Enqueue(MultiSaveChoice.DiscardAll);
        _dialogs.SaveChoices.Enqueue(SaveChoice.Cancel);

        Assert.False(await window.ConfirmCloseWindowAsync());

        Assert.Equal(["AskSaveAll:a.md,b.md", $"AskSaveChanges:{added!.DisplayName}"], _dialogs.Calls);
        Assert.Contains(added, window.Tabs);
        Assert.True(added.IsDirty);
    }

    [AvaloniaFact]
    public async Task ConfirmCloseWindow_SavedTabDirtiedAgain_IsAskedAgain()
    {
        var window = WindowWithFiles("a.md");
        var a = window.Tabs[0];
        a.Document.Insert(0, "edit ");
        window.NewTab();
        window.ActiveTab!.Document.Insert(0, "draft");
        _dialogs.MultiSaveChoices.Enqueue(MultiSaveChoice.SaveAll);
        _dialogs.SavePaths.Enqueue(Path.Combine(_dir, "draft.md"));
        _dialogs.OnCall = call =>
        {
            if (call.StartsWith("PickSavePath:", StringComparison.Ordinal))
            {
                a.Document.Insert(0, "more ");
            }
        };
        _dialogs.SaveChoices.Enqueue(SaveChoice.Cancel);

        Assert.False(await window.ConfirmCloseWindowAsync());

        Assert.Equal("AskSaveChanges:a.md", _dialogs.Calls[^1]);
        Assert.True(a.IsDirty);
        Assert.Equal(2, window.Tabs.Count);
    }

    [AvaloniaFact]
    public async Task ConfirmQuit_SaveAll_FirstSaveFails_LaterDocumentsUntouched()
    {
        var first = _workspace.CreateWindow();
        first.NewTab();
        first.ActiveTab!.Document.Insert(0, "draft");
        var second = WindowWithFiles("a.md");
        second.Tabs[0].Document.Insert(0, "edit ");
        _dialogs.MultiSaveChoices.Enqueue(MultiSaveChoice.SaveAll);
        _dialogs.SavePaths.Enqueue(null);

        Assert.False(await _workspace.ConfirmQuitAsync());

        Assert.Equal("a", File.ReadAllText(Path.Combine(_dir, "a.md")));
        Assert.True(second.Tabs[0].IsDirty);
        Assert.Equal(2, _workspace.Windows.Count);
    }

    private MainWindowViewModel WindowWithFiles(params string[] names)
    {
        var window = _workspace.CreateWindow();
        _workspace.LastActiveWindow = window;
        _workspace.OpenPaths(names.Select(name => Write(name, Path.GetFileNameWithoutExtension(name))).ToList());
        return window;
    }

    private string Write(string name, string text)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, text);
        return path;
    }

    private static int SubscriberCount(INotifyPropertyChanged source)
    {
        var field = typeof(CommunityToolkit.Mvvm.ComponentModel.ObservableObject)
            .GetField(nameof(INotifyPropertyChanged.PropertyChanged), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        var handler = (Delegate?)field!.GetValue(source);
        return handler?.GetInvocationList().Length ?? 0;
    }
}
