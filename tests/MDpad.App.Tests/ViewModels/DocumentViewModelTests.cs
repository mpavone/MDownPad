using System.Diagnostics;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using AvaloniaEdit;
using MDpad.App.Services;
using MDpad.App.Tests.Fakes;
using MDpad.App.ViewModels;
using MDpad.Core.Files;
using MDpad.Core.Settings;
using MDpad.Core.Text;

namespace MDpad.App.Tests.ViewModels;

public sealed class DocumentViewModelTests : IDisposable
{
    private static readonly Encoding Cp1252;

    private readonly string _dir = Directory.CreateTempSubdirectory("mdpad-docvm-").FullName;
    private readonly FakeDialogService _dialogs = new();
    private readonly List<DocumentViewModel> _created = [];

    static DocumentViewModelTests()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Cp1252 = Encoding.GetEncoding(1252);
    }

    public void Dispose()
    {
        foreach (var vm in _created)
        {
            vm.Dispose();
        }

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(_dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Directory.Delete(_dir, recursive: true);
    }

    [AvaloniaFact]
    public void CreateNew_IsEditModeUntitledClean()
    {
        var first = New();
        var second = New();

        Assert.Equal(ViewMode.Edit, first.ViewMode);
        Assert.Null(first.FilePath);
        Assert.Matches(@"^Untitled-\d+$", first.DisplayName);
        Assert.Equal(Number(first.DisplayName) + 1, Number(second.DisplayName));
        Assert.False(first.IsDirty);
        Assert.Equal(first.DisplayName, first.HeaderText);
        Assert.Equal(TextEncodingInfo.Utf8NoBom, first.Encoding);
        Assert.Equal("", first.Document.Text);

        static int Number(string name) => int.Parse(name["Untitled-".Length..]);
    }

    [AvaloniaFact]
    public void Open_IsPreviewModeWithEncodingAndLineEnding()
    {
        var path = WriteBytes("doc.md", [0xEF, 0xBB, 0xBF, .. "a\r\nb\r\n"u8]);

        var vm = Open(path);

        Assert.Equal(ViewMode.Preview, vm.ViewMode);
        Assert.Equal(path, vm.FilePath);
        Assert.Equal("doc.md", vm.DisplayName);
        Assert.Equal(new TextEncodingInfo(TextEncodingKind.Utf8, true), vm.Encoding);
        Assert.Equal(LineEndingStyle.CrLf, vm.LineEnding);
        Assert.Equal("a\r\nb\r\n", vm.Document.Text);
        Assert.False(vm.IsDirty);
        Assert.False(vm.IsMissingOnDisk);
    }

    [AvaloniaFact]
    public void Open_MissingFile_Throws()
    {
        Assert.Throws<FileNotFoundException>(() => DocumentViewModel.Open(Path.Combine(_dir, "nope.md"), Services()));
    }

    [AvaloniaFact]
    public void Typing_SetsDirtyAndHeaderStar()
    {
        var vm = Open(WriteText("doc.md", "hello"));
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        vm.Document.Insert(5, "!");

        Assert.True(vm.IsDirty);
        Assert.Equal("doc.md *", vm.HeaderText);
        Assert.Contains(nameof(DocumentViewModel.IsDirty), changed);
        Assert.Contains(nameof(DocumentViewModel.HeaderText), changed);
    }

    [AvaloniaFact]
    public void UndoToOriginal_ClearsDirty()
    {
        var vm = Open(WriteText("doc.md", "hello"));
        vm.Document.Insert(5, "!");

        vm.Document.UndoStack.Undo();

        Assert.False(vm.IsDirty);
        Assert.Equal("doc.md", vm.HeaderText);
    }

    [AvaloniaFact]
    public async Task SaveUntitled_AsksPathAndWrites()
    {
        var vm = New();
        var name = vm.DisplayName;
        vm.Document.Insert(0, "hello");
        var path = Path.Combine(_dir, "saved.md");
        _dialogs.SavePaths.Enqueue(path);

        Assert.True(await vm.SaveAsync());

        Assert.Equal([$"PickSavePath:{name}.md"], _dialogs.Calls);
        Assert.Equal("hello"u8.ToArray(), File.ReadAllBytes(path));
        Assert.Equal(path, vm.FilePath);
        Assert.Equal("saved.md", vm.DisplayName);
        Assert.False(vm.IsDirty);
        Assert.Equal("saved.md", vm.HeaderText);
    }

    [AvaloniaFact]
    public async Task SaveUntitled_PathCancelled_ReturnsFalseStaysDirty()
    {
        var vm = New();
        vm.Document.Insert(0, "hello");
        _dialogs.SavePaths.Enqueue(null);

        Assert.False(await vm.SaveAsync());

        Assert.True(vm.IsDirty);
        Assert.Null(vm.FilePath);
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [AvaloniaFact]
    public async Task SaveAs_WritesNewPathAndKeepsOriginal()
    {
        var original = WriteText("a.md", "one");
        var vm = Open(original);
        vm.Document.Insert(3, "!");
        var target = Path.Combine(_dir, "b.md");
        _dialogs.SavePaths.Enqueue(target);

        Assert.True(await vm.SaveAsAsync());

        Assert.Equal(["PickSavePath:a.md"], _dialogs.Calls);
        Assert.Equal("one", File.ReadAllText(original));
        Assert.Equal("one!", File.ReadAllText(target));
        Assert.Equal(target, vm.FilePath);
        Assert.Equal("b.md", vm.DisplayName);
        Assert.False(vm.IsDirty);
    }

    [AvaloniaFact]
    public async Task Save_Unrepresentable_AsksUtf8_ThenSavesUtf8()
    {
        var path = WriteBytes("doc.md", Cp1252.GetBytes("café"));
        var vm = Open(path);
        Assert.Equal(TextEncodingKind.Windows1252, vm.Encoding.Kind);
        vm.Document.Insert(4, "漢");
        _dialogs.SaveAsUtf8Answers.Enqueue(true);

        Assert.True(await vm.SaveAsync());

        Assert.Equal(["AskSaveAsUtf8:doc.md:Windows-1252"], _dialogs.Calls);
        Assert.Equal(Encoding.UTF8.GetBytes("café漢"), File.ReadAllBytes(path));
        Assert.Equal(TextEncodingInfo.Utf8NoBom, vm.Encoding);
        Assert.False(vm.IsDirty);
    }

    [AvaloniaFact]
    public async Task Save_Unrepresentable_Declined_StaysDirtyFileUnchanged()
    {
        var bytes = Cp1252.GetBytes("café");
        var path = WriteBytes("doc.md", bytes);
        var vm = Open(path);
        vm.Document.Insert(4, "漢");
        _dialogs.SaveAsUtf8Answers.Enqueue(false);

        Assert.False(await vm.SaveAsync());

        Assert.True(vm.IsDirty);
        Assert.Equal(TextEncodingKind.Windows1252, vm.Encoding.Kind);
        Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [AvaloniaFact]
    public async Task Save_IoError_ShowsErrorStaysDirty()
    {
        // A read-only file alone is not enough: the atomic save renames over it. A read-only
        // directory prevents creating the temp file.
        var path = WriteText("doc.md", "hello");
        RestrictDirectoryOrSkip(UnixFileMode.UserRead | UnixFileMode.UserExecute);
        var vm = Open(path);
        vm.Document.Insert(5, "!");

        Assert.False(await vm.SaveAsync());

        var error = Assert.Single(_dialogs.Errors);
        Assert.StartsWith($"Could not save {path}: ", error);
        Assert.True(vm.IsDirty);
        Assert.Equal("hello", File.ReadAllText(path));
    }

    [AvaloniaFact]
    public async Task Save_PreservesMixedLineEndings()
    {
        var path = WriteText("doc.md", "a\r\nb\nc");
        var vm = Open(path);
        Assert.Equal(LineEndingStyle.Mixed, vm.LineEnding);

        vm.Document.Insert(0, "X");
        Assert.True(await vm.SaveAsync());

        Assert.Equal("Xa\r\nb\nc"u8.ToArray(), File.ReadAllBytes(path));
    }

    [AvaloniaFact]
    public void EnterUsesCaretLineNewline()
    {
        // AvaloniaEdit inserts the newline of the caret's line (accepted instead of the file's dominant
        // style): existing lines are never changed and mixed files keep their local style.
        var vm = Open(WriteText("doc.md", "a\r\nb\r\nc\nd"));
        var editor = new TextEditor { Document = vm.Document };
        var window = new Window { Content = editor };
        try
        {
            window.Show();
            editor.TextArea.Focus();

            editor.TextArea.Caret.Offset = vm.Document.Text.IndexOf('c') + 1; // end of "c", an LF line
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Assert.Equal("a\r\nb\r\nc\n\nd", vm.Document.Text);

            editor.TextArea.Caret.Offset = 1; // end of "a", a CRLF line
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Assert.Equal("a\r\n\r\nb\r\nc\n\nd", vm.Document.Text);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task SaveThenUndoThenEdit_StaysDirty()
    {
        var vm = Open(WriteText("doc.md", "hello"));
        vm.Document.Insert(5, "!");
        Assert.True(await vm.SaveAsync());

        vm.Document.UndoStack.Undo();
        vm.Document.Insert(5, "?");

        Assert.True(vm.IsDirty);
        Assert.Equal("doc.md *", vm.HeaderText);
    }

    [AvaloniaFact]
    public async Task SaveThenUndoThenEdit_ConfirmCloseAsks()
    {
        var vm = Open(WriteText("doc.md", "hello"));
        vm.Document.Insert(5, "!");
        Assert.True(await vm.SaveAsync());
        vm.Document.UndoStack.Undo();
        vm.Document.Insert(5, "?");
        _dialogs.SaveChoices.Enqueue(SaveChoice.Cancel);

        Assert.False(await vm.ConfirmCloseAsync());

        Assert.Equal(["AskSaveChanges:doc.md"], _dialogs.Calls);
    }

    [AvaloniaFact]
    public async Task SaveThenUndoThenEdit_ExternalChangeAsks()
    {
        var path = WriteText("doc.md", "hello");
        var vm = Open(path, uiDispatch: true);
        vm.Document.Insert(5, "!");
        Assert.True(await vm.SaveAsync());
        vm.Document.UndoStack.Undo();
        vm.Document.Insert(5, "?");

        File.WriteAllText(path, "changed on disk");
        WaitUntil(() => vm.HasExternalChangePending);

        Assert.Equal("hello?", vm.Document.Text);
    }

    [AvaloniaFact]
    public void UndoBackToSavedText_IsClean()
    {
        var vm = Open(WriteText("doc.md", "hello"));
        vm.Document.Insert(5, "!");
        vm.Document.Insert(6, "?");

        vm.Document.UndoStack.Undo();
        vm.Document.UndoStack.Undo();

        Assert.False(vm.IsDirty);
    }

    [AvaloniaFact]
    public void ExternalModify_Clean_ReloadsAndRaisesContentReplaced()
    {
        var path = WriteText("doc.md", "line one\nline two is long\n");
        var vm = Open(path, uiDispatch: true);
        var replaced = 0;
        vm.ContentReplaced += (_, _) => replaced++;
        vm.CaretLine = 2;
        vm.CaretColumn = 15;

        File.WriteAllText(path, "new\nshort\n");
        WaitUntil(() => replaced > 0);

        Assert.Equal("new\nshort\n", vm.Document.Text);
        Assert.False(vm.IsDirty);
        Assert.False(vm.HasExternalChangePending);
        Assert.Equal(2, vm.CaretLine);
        Assert.Equal(6, vm.CaretColumn); // clamped to the end of "short"
    }

    [AvaloniaFact]
    public void ExternalModify_Dirty_SetsPending_NoReload()
    {
        var path = WriteText("doc.md", "hello");
        var vm = Open(path, uiDispatch: true);
        var replaced = 0;
        vm.ContentReplaced += (_, _) => replaced++;
        vm.Document.Insert(5, "!");

        File.WriteAllText(path, "changed on disk");
        WaitUntil(() => vm.HasExternalChangePending);

        Assert.Equal("hello!", vm.Document.Text);
        Assert.True(vm.IsDirty);
        Assert.Equal(0, replaced);
    }

    [AvaloniaFact]
    public void ReloadFromDisk_ClearsPendingAndDirty()
    {
        var path = WriteText("doc.md", "hello");
        var vm = Open(path, uiDispatch: true);
        vm.Document.Insert(5, "!");
        File.WriteAllText(path, "changed on disk");
        WaitUntil(() => vm.HasExternalChangePending);

        vm.ReloadFromDisk();

        Assert.Equal("changed on disk", vm.Document.Text);
        Assert.False(vm.HasExternalChangePending);
        Assert.False(vm.IsDirty);
    }

    [AvaloniaFact]
    public void KeepMine_ClearsPendingKeepsDirty()
    {
        var path = WriteText("doc.md", "hello");
        var vm = Open(path, uiDispatch: true);
        vm.Document.Insert(5, "!");
        File.WriteAllText(path, "changed on disk");
        WaitUntil(() => vm.HasExternalChangePending);

        vm.KeepMine();

        Assert.False(vm.HasExternalChangePending);
        Assert.True(vm.IsDirty);
        Assert.Equal("hello!", vm.Document.Text);
    }

    [AvaloniaFact]
    public void ExternalDelete_SetsMissing()
    {
        var path = WriteText("doc.md", "hello");
        var vm = Open(path, uiDispatch: true);

        File.Delete(path);
        WaitUntil(() => vm.IsMissingOnDisk);

        Assert.Equal("hello", vm.Document.Text);
    }

    [AvaloniaFact]
    public void ExternalRecreate_AfterDelete_ClearsMissing()
    {
        var path = WriteText("doc.md", "hello");
        var vm = Open(path, uiDispatch: true);
        File.Delete(path);
        WaitUntil(() => vm.IsMissingOnDisk);

        File.WriteAllText(path, "back again");
        WaitUntil(() => !vm.IsMissingOnDisk);

        Assert.Equal("back again", vm.Document.Text);
    }

    [AvaloniaFact]
    public void Symlink_TargetModified_Clean_Reloads()
    {
        var (link, target) = SymlinkedDocOrSkip("hello");
        var vm = Open(link, uiDispatch: true);

        File.WriteAllText(target, "changed behind the link");
        WaitUntil(() => vm.Document.Text == "changed behind the link");

        Assert.False(vm.IsDirty);
        Assert.False(vm.HasExternalChangePending);
        Assert.Equal(link, vm.FilePath);
    }

    [AvaloniaFact]
    public void Symlink_TargetModified_Dirty_SetsPending()
    {
        var (link, target) = SymlinkedDocOrSkip("hello");
        var vm = Open(link, uiDispatch: true);
        vm.Document.Insert(5, "!");

        File.WriteAllText(target, "changed behind the link");
        WaitUntil(() => vm.HasExternalChangePending);

        Assert.Equal("hello!", vm.Document.Text);
    }

    [AvaloniaFact]
    public void Symlink_TargetDeleted_SetsMissing()
    {
        var (link, target) = SymlinkedDocOrSkip("hello");
        var vm = Open(link, uiDispatch: true);

        File.Delete(target);
        WaitUntil(() => vm.IsMissingOnDisk);

        Assert.Equal("hello", vm.Document.Text);
    }

    [AvaloniaFact]
    public async Task Symlink_SaveWritesThroughLink_NoExternalChange()
    {
        var (link, target) = SymlinkedDocOrSkip("hello");
        var vm = Open(link, uiDispatch: true);
        vm.Document.Insert(5, "!");

        Assert.True(await vm.SaveAsync());
        Pump(TimeSpan.FromMilliseconds(600));

        Assert.Equal("hello!", File.ReadAllText(target));
        Assert.NotNull(new FileInfo(link).LinkTarget);
        Assert.False(vm.HasExternalChangePending);
    }

    [AvaloniaFact]
    public async Task OwnSave_DoesNotRaiseExternalChange()
    {
        var path = WriteText("doc.md", "hello");
        var vm = Open(path, uiDispatch: true);
        var replaced = 0;
        vm.ContentReplaced += (_, _) => replaced++;
        vm.Document.Insert(5, "!");
        Assert.True(await vm.SaveAsync());
        vm.Document.Insert(6, "?");

        Pump(TimeSpan.FromMilliseconds(600));

        Assert.False(vm.HasExternalChangePending);
        Assert.Equal(0, replaced);
    }

    [AvaloniaFact]
    public async Task ConfirmClose_Clean_ReturnsTrueWithoutAsking()
    {
        var vm = Open(WriteText("doc.md", "hello"));

        Assert.True(await vm.ConfirmCloseAsync());

        Assert.Empty(_dialogs.Calls);
    }

    [AvaloniaFact]
    public async Task ConfirmClose_Dirty_Cancel_ReturnsFalse()
    {
        var vm = Open(WriteText("doc.md", "hello"));
        vm.Document.Insert(5, "!");
        _dialogs.SaveChoices.Enqueue(SaveChoice.Cancel);

        Assert.False(await vm.ConfirmCloseAsync());

        Assert.Equal(["AskSaveChanges:doc.md"], _dialogs.Calls);
        Assert.True(vm.IsDirty);
    }

    [AvaloniaFact]
    public async Task ConfirmClose_Dirty_DontSave_ReturnsTrue()
    {
        var path = WriteText("doc.md", "hello");
        var vm = Open(path);
        vm.Document.Insert(5, "!");
        _dialogs.SaveChoices.Enqueue(SaveChoice.DontSave);

        Assert.True(await vm.ConfirmCloseAsync());

        Assert.Equal("hello", File.ReadAllText(path));
    }

    [AvaloniaFact]
    public async Task ConfirmClose_Dirty_Save_SavesAndReturnsTrue()
    {
        var path = WriteText("doc.md", "hello");
        var vm = Open(path);
        vm.Document.Insert(5, "!");
        _dialogs.SaveChoices.Enqueue(SaveChoice.Save);

        Assert.True(await vm.ConfirmCloseAsync());

        Assert.Equal("hello!", File.ReadAllText(path));
    }

    [AvaloniaFact]
    public async Task ReopenWithEncoding_Latin1_ReplacesText()
    {
        var path = WriteBytes("doc.md", [0x80, (byte)'a', 0xE9]);
        var vm = Open(path);
        Assert.Equal("€aé", vm.Document.Text); // detected as Windows-1252
        var replaced = 0;
        vm.ContentReplaced += (_, _) => replaced++;
        _dialogs.Encodings.Enqueue(TextEncodingKind.Latin1);

        await vm.ReopenWithEncodingAsync();

        Assert.Equal(["PickEncoding:Windows1252"], _dialogs.Calls);
        Assert.Equal("\u0080aé", vm.Document.Text);
        Assert.Equal(new TextEncodingInfo(TextEncodingKind.Latin1, false), vm.Encoding);
        Assert.False(vm.IsDirty);
        Assert.Equal(1, replaced);
    }

    [AvaloniaFact]
    public async Task ReopenWithEncoding_Cancelled_KeepsText()
    {
        var vm = Open(WriteText("doc.md", "hello"));
        _dialogs.Encodings.Enqueue(null);

        await vm.ReopenWithEncodingAsync();

        Assert.Equal("hello", vm.Document.Text);
        Assert.Equal(TextEncodingInfo.Utf8NoBom, vm.Encoding);
    }

    [AvaloniaFact]
    public async Task ReopenWithEncoding_Dirty_CancelKeepsEdits()
    {
        var vm = Open(WriteText("doc.md", "hello"));
        vm.Document.Insert(5, "!");
        _dialogs.Encodings.Enqueue(TextEncodingKind.Latin1);
        _dialogs.SaveChoices.Enqueue(SaveChoice.Cancel);

        await vm.ReopenWithEncodingAsync();

        Assert.Equal(["PickEncoding:Utf8", "AskSaveChanges:doc.md"], _dialogs.Calls);
        Assert.Equal("hello!", vm.Document.Text);
        Assert.True(vm.IsDirty);
    }

    [AvaloniaFact]
    public async Task ReloadAfterReopen_KeepsForcedEncoding()
    {
        var path = WriteBytes("doc.md", [0x80, (byte)'a']);
        var vm = Open(path, uiDispatch: true);
        _dialogs.Encodings.Enqueue(TextEncodingKind.Latin1);
        await vm.ReopenWithEncodingAsync();
        var replaced = 0;
        vm.ContentReplaced += (_, _) => replaced++;

        File.WriteAllBytes(path, [0x80, (byte)'b', (byte)'c']);
        WaitUntil(() => replaced > 0);

        Assert.Equal("\u0080bc", vm.Document.Text);
        Assert.Equal(TextEncodingKind.Latin1, vm.Encoding.Kind);
    }

    [AvaloniaFact]
    public async Task Save_ClearsPendingExternalChange()
    {
        var path = WriteText("doc.md", "hello");
        var vm = Open(path, uiDispatch: true);
        vm.Document.Insert(5, "!");
        File.WriteAllText(path, "changed on disk");
        WaitUntil(() => vm.HasExternalChangePending);

        Assert.True(await vm.SaveAsync());

        Assert.False(vm.HasExternalChangePending);
        Assert.False(vm.IsDirty);
        Assert.Equal("hello!", File.ReadAllText(path));
    }

    [AvaloniaFact]
    public async Task Save_ClearsMissingOnDisk()
    {
        var path = WriteText("doc.md", "hello");
        var vm = Open(path, uiDispatch: true);
        File.Delete(path);
        WaitUntil(() => vm.IsMissingOnDisk);

        Assert.True(await vm.SaveAsync());

        Assert.False(vm.IsMissingOnDisk);
        Assert.Equal("hello", File.ReadAllText(path));
    }

    [AvaloniaFact]
    public async Task ReopenWithEncoding_Dirty_SaveSavesThenReopens()
    {
        var path = WriteText("doc.md", "hello");
        var vm = Open(path);
        vm.Document.Insert(5, "\u00e9");
        _dialogs.Encodings.Enqueue(TextEncodingKind.Latin1);
        _dialogs.SaveChoices.Enqueue(SaveChoice.Save);

        await vm.ReopenWithEncodingAsync();

        Assert.Equal("hello\u00c3\u00a9", vm.Document.Text); // UTF-8 bytes of "é" read as Latin-1
        Assert.Equal(TextEncodingKind.Latin1, vm.Encoding.Kind);
        Assert.False(vm.IsDirty);
    }

    [AvaloniaFact]
    public async Task ReopenWithEncoding_Dirty_DontSaveDiscardsEdits()
    {
        var path = WriteText("doc.md", "hello");
        var vm = Open(path);
        vm.Document.Insert(5, "!");
        _dialogs.Encodings.Enqueue(TextEncodingKind.Latin1);
        _dialogs.SaveChoices.Enqueue(SaveChoice.DontSave);

        await vm.ReopenWithEncodingAsync();

        Assert.Equal("hello", vm.Document.Text);
        Assert.Equal("hello", File.ReadAllText(path));
        Assert.False(vm.IsDirty);
    }

    [AvaloniaFact]
    public async Task MonitorCannotStart_DocumentStillWorks()
    {
        // Without read permission on the directory the watcher cannot start, but the file can still be
        // read and saved by name.
        var path = WriteText("doc.md", "hello");
        RestrictDirectoryOrSkip(UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        var vm = Open(path);
        vm.Document.Insert(5, "!");

        Assert.True(await vm.SaveAsync());
        Assert.False(vm.IsDirty);
        Assert.Equal("hello!", File.ReadAllText(path));
    }

    [AvaloniaFact]
    public void Dispose_StopsExternalChangeHandling()
    {
        var path = WriteText("doc.md", "hello");
        var vm = Open(path, uiDispatch: true);
        var replaced = 0;
        vm.ContentReplaced += (_, _) => replaced++;

        vm.Dispose();
        File.WriteAllText(path, "changed on disk");
        Pump(TimeSpan.FromMilliseconds(600));

        Assert.Equal(0, replaced);
        Assert.Equal("hello", vm.Document.Text);
    }

    [AvaloniaFact]
    public void CreateNew_LineEndingIsPlatformDefault()
    {
        var vm = New();

        Assert.Equal(OperatingSystem.IsWindows() ? LineEndingStyle.CrLf : LineEndingStyle.Lf, vm.LineEnding);
    }

    /// <summary>Creates real/doc.md and a symlink link.md to it; skips where symlinks cannot be created.</summary>
    private (string Link, string Target) SymlinkedDocOrSkip(string text)
    {
        var target = Path.Combine(Directory.CreateDirectory(Path.Combine(_dir, "real")).FullName, "doc.md");
        File.WriteAllText(target, text);
        var link = Path.Combine(_dir, "link.md");
        try
        {
            File.CreateSymbolicLink(link, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Skip("Symbolic links are not available: " + ex.Message);
        }

        return (link, target);
    }

    /// <summary>Applies a restrictive mode to the test directory; skips when it is not enforced (Windows, root).</summary>
    private void RestrictDirectoryOrSkip(UnixFileMode mode)
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Uses Unix permissions.");
            return;
        }

        File.SetUnixFileMode(_dir, mode);
        try
        {
            if (mode.HasFlag(UnixFileMode.UserWrite))
            {
                _ = Directory.GetFiles(_dir);
            }
            else
            {
                File.WriteAllText(Path.Combine(_dir, "probe"), "");
            }
        }
        catch (UnauthorizedAccessException)
        {
            return; // The restriction is enforced.
        }

        Assert.Skip("Directory permissions are not enforced for this user (root?).");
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

    private static void Pump(TimeSpan duration)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < duration)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
    }

    private DocumentServices Services(bool uiDispatch = false) => new(
        new DocumentFileService(),
        _dialogs,
        TimeSpan.FromMilliseconds(150),
        uiDispatch ? action => Dispatcher.UIThread.Post(action) : action => action());

    private DocumentViewModel New()
    {
        var vm = DocumentViewModel.CreateNew(Services());
        _created.Add(vm);
        return vm;
    }

    private DocumentViewModel Open(string path, bool uiDispatch = false)
    {
        var vm = DocumentViewModel.Open(path, Services(uiDispatch));
        _created.Add(vm);
        return vm;
    }

    private string WriteText(string name, string text) => WriteBytes(name, Encoding.UTF8.GetBytes(text));

    private string WriteBytes(string name, byte[] bytes)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
