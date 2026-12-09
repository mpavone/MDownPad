using Avalonia;
using System.Diagnostics;
using System.Text;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.Highlighting;
using MDownPad.App.Editor;
using MDownPad.App.Preview;
using MDownPad.App.Services;
using MDownPad.App.Tests.Fakes;
using MDownPad.App.Tests.Preview;
using MDownPad.App.ViewModels;
using MDownPad.App.Views;
using MDownPad.Core.Files;
using MDownPad.Core.Markdown;
using MDownPad.Core.RemoteImages;
using MDownPad.Core.Settings;
using MDownPad.Core.Tests.Fakes;

namespace MDownPad.App.Tests.Views;

public sealed class DocumentViewTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mdownpad-docview-").FullName;
    private readonly FakeDialogService _dialogs = new();
    private readonly AppSettings _settings = new();
    private readonly List<ProcessStartInfo> _started = [];
    private readonly List<DocumentViewModel> _created = [];
    private readonly List<Window> _windows = [];
    private readonly FakeHttpHandler _http;
    private RemoteImageService _remoteImages;

    public DocumentViewTests()
    {
        var png = Path.Combine(_dir, "dot.png");
        RendererStructureTests.WritePng(png, 2, 2);
        _http = FakeHttpHandler.Bytes(File.ReadAllBytes(png));
        _remoteImages = new RemoteImageService(
            new RemoteImageCache(Path.Combine(_dir, "image-cache"), new RemoteImageFetcher(_http)));
    }

    public void Dispose()
    {
        foreach (var window in _windows)
        {
            window.Close();
        }

        foreach (var vm in _created)
        {
            vm.Dispose();
        }

        // Remote image downloads may still be writing their cache files under _dir.
        RemoteImageTests.DeleteDirectory(_dir);
    }

    // ---- EditorSetup ----

    [Fact]
    public void PickMonospaceFont_PrefersListOrder()
    {
        Assert.Equal("Cascadia Mono", EditorSetup.PickMonospaceFont(["Consolas", "Arial", "Cascadia Mono"]));
        Assert.Equal("Consolas", EditorSetup.PickMonospaceFont(["DejaVu Sans Mono", "Consolas"]));
        Assert.Equal("Menlo", EditorSetup.PickMonospaceFont(["Liberation Mono", "Menlo", "DejaVu Sans Mono"]));
        Assert.Equal("DejaVu Sans Mono", EditorSetup.PickMonospaceFont(["dejavu sans mono", "Liberation Mono"]));
    }

    [Fact]
    public void PickMonospaceFont_FallsBack()
    {
        Assert.Equal("monospace", EditorSetup.PickMonospaceFont([]));
        Assert.Equal("monospace", EditorSetup.PickMonospaceFont(["Arial", "Times New Roman"]));
    }

    [AvaloniaFact]
    public void Configure_AppliesEditorOptionsAndMarkdownHighlighting()
    {
        var editor = new TextEditor();
        EditorSetup.Configure(editor, new AppSettings { WordWrap = false });

        Assert.True(editor.ShowLineNumbers);
        Assert.True(editor.Options.HighlightCurrentLine);
        Assert.False(editor.WordWrap);
        Assert.NotNull(editor.SyntaxHighlighting);

        EditorSetup.Configure(editor, new AppSettings { WordWrap = true });
        Assert.True(editor.WordWrap);
    }

    [AvaloniaFact]
    public void Configure_LineNumbersFollowTheSetting()
    {
        var editor = new TextEditor();

        EditorSetup.Configure(editor, new AppSettings { ShowLineNumbers = false });
        Assert.False(editor.ShowLineNumbers);

        EditorSetup.Configure(editor, new AppSettings { ShowLineNumbers = true });
        Assert.True(editor.ShowLineNumbers);
    }

    [AvaloniaFact]
    public void MarkdownHighlighting_ColorsTheMainConstructs()
    {
        var editor = new TextEditor();
        EditorSetup.Configure(editor, _settings);
        editor.Document.Text = string.Join('\n',
            "# Heading",
            "Some *em* and **strong** text",
            "Inline `code` here",
            "```",
            "fenced",
            "```",
            "A [link](http://x.y) end",
            "- item",
            "1. first",
            "> quoted");
        var highlighter = new DocumentHighlighter(editor.Document, editor.SyntaxHighlighting!);

        string? ColorAt(int line, string fragment)
        {
            var text = editor.Document.GetText(editor.Document.GetLineByNumber(line));
            var offset = editor.Document.GetLineByNumber(line).Offset + text.IndexOf(fragment, StringComparison.Ordinal);
            return highlighter.HighlightLine(line).Sections
                .Where(s => s.Offset <= offset && offset < s.Offset + s.Length)
                .Select(s => s.Color.Name)
                .LastOrDefault();
        }

        Assert.Equal("Heading", ColorAt(1, "Heading"));
        Assert.Equal("Emphasis", ColorAt(2, "*em*"));
        Assert.Equal("StrongEmphasis", ColorAt(2, "**strong**"));
        Assert.Null(ColorAt(2, "text"));
        Assert.Equal("Code", ColorAt(3, "`code`"));
        Assert.Equal("Code", ColorAt(5, "fenced"));
        Assert.Equal("Link", ColorAt(7, "[link]"));
        Assert.Equal("ListMarker", ColorAt(8, "-"));
        Assert.Equal("ListMarker", ColorAt(9, "1."));
        Assert.Equal("Quote", ColorAt(10, "quoted"));
    }

    // ---- View modes ----

    [AvaloniaFact]
    public void ViewMode_Edit_HidesPreview()
    {
        var (view, vm) = ShowNew("text");
        vm.ViewMode = ViewMode.Edit;
        Dispatcher.UIThread.RunJobs();

        Assert.True(view.Editor.IsEffectivelyVisible);
        Assert.False(view.Preview.IsEffectivelyVisible);
        Assert.False(view.Splitter.IsEffectivelyVisible);
        Assert.True(view.Editor.Bounds.Width > 500);
    }

    [AvaloniaFact]
    public void ViewMode_Split_ShowsBoth()
    {
        _settings.SplitterRatio = 0.3;
        var (view, vm) = ShowNew("text");
        vm.ViewMode = ViewMode.Split;
        Dispatcher.UIThread.RunJobs();

        Assert.True(view.Editor.IsEffectivelyVisible);
        Assert.True(view.Preview.IsEffectivelyVisible);
        Assert.True(view.Splitter.IsEffectivelyVisible);
        var ratio = view.Editor.Bounds.Width / (view.Editor.Bounds.Width + view.Preview.Bounds.Width);
        Assert.InRange(ratio, 0.28, 0.32);
    }

    [AvaloniaFact]
    public void ViewMode_Preview_HidesEditor()
    {
        var (view, vm) = ShowNew("text");
        vm.ViewMode = ViewMode.Preview;
        Dispatcher.UIThread.RunJobs();

        Assert.False(view.Editor.IsEffectivelyVisible);
        Assert.False(view.Splitter.IsEffectivelyVisible);
        Assert.True(view.Preview.IsEffectivelyVisible);
        Assert.True(view.Preview.Bounds.Width > 500);
    }

    // ---- Always-in-sync preview ----

    [AvaloniaFact]
    public void TypingInEditor_UpdatesPreviewWithinHalfSecond()
    {
        var (view, vm) = ShowNew("Intro\n\n");
        vm.ViewMode = ViewMode.Split;
        // Warm up parsing and rendering so the measurement covers only the update path.
        WaitUntil(() => PreviewTexts(view).Contains("Intro"));
        view.Editor.TextArea.Focus();
        view.Editor.CaretOffset = vm.Document.TextLength;

        view.Editor.TextArea.PerformTextInput("# New");
        var watch = Stopwatch.StartNew();
        while (!Headings(view, 1).Contains("New") && watch.ElapsedMilliseconds <= 500)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }

        Assert.Contains("New", Headings(view, 1));
        Assert.True(watch.ElapsedMilliseconds <= 500, $"The preview took {watch.ElapsedMilliseconds} ms.");
    }

    [AvaloniaFact]
    public void TypingInEditor_SecondUpdateReusesUnchangedBlocks()
    {
        var (view, vm) = ShowNew("First\n\nSecond\n\nThird");
        vm.ViewMode = ViewMode.Split;
        WaitUntil(() => PreviewTexts(view).Contains("Third"));
        var before = Blocks(view);

        view.Editor.TextArea.Focus();
        view.Editor.CaretOffset = vm.Document.TextLength;
        view.Editor.TextArea.PerformTextInput(" more");
        WaitUntil(() => PreviewTexts(view).Contains("Third more"));
        view.Editor.TextArea.PerformTextInput("!");
        WaitUntil(() => PreviewTexts(view).Contains("Third more!"));
        var after = Blocks(view);

        Assert.Equal(3, after.Count);
        Assert.Same(before[0], after[0]);
        Assert.Same(before[1], after[1]);
        Assert.NotSame(before[2], after[2]);
    }

    [AvaloniaFact]
    public void PreviewOnlyMode_ExternalChange_UpdatesPreview()
    {
        var path = Write("doc.md", "# Before\n");
        var (view, vm) = ShowOpened(path);
        Assert.Equal(ViewMode.Preview, vm.ViewMode);
        WaitUntil(() => Headings(view, 1).Contains("Before"));

        File.WriteAllText(path, "# After\n");

        var watch = Stopwatch.StartNew();
        while (!Headings(view, 1).Contains("After") && watch.Elapsed < TimeSpan.FromSeconds(3))
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }

        Assert.Contains("After", Headings(view, 1));
    }

    [AvaloniaFact]
    public void UndoRedo_UpdatesPreview()
    {
        var path = Write("doc.md", "# Old\n");
        var (view, vm) = ShowOpened(path);
        vm.ViewMode = ViewMode.Split;
        WaitUntil(() => Headings(view, 1).Contains("Old"));

        vm.Document.Replace(2, 3, "Fresh");
        WaitUntil(() => Headings(view, 1).Contains("Fresh"));

        view.Editor.Undo();
        WaitUntil(() => Headings(view, 1).Contains("Old"));

        view.Editor.Redo();
        WaitUntil(() => Headings(view, 1).Contains("Fresh"));
    }

    [AvaloniaFact]
    public void Parsed_FollowsTextInEditMode()
    {
        var (_, vm) = ShowNew("");
        vm.ViewMode = ViewMode.Edit;

        vm.Document.Text = "# Hidden";

        WaitUntil(() => vm.Parsed?.Source == "# Hidden");
    }

    // ---- External change bar and missing banner ----

    [AvaloniaFact]
    public void ExternalChangeBar_ReloadButton_Reloads()
    {
        var path = Write("doc.md", "# Disk\n");
        var (view, vm) = ShowOpened(path);
        vm.Document.Insert(vm.Document.TextLength, "mine");
        Assert.False(view.ExternalChangeBar.IsVisible);

        File.WriteAllText(path, "# Changed\n");
        WaitUntil(() => view.ExternalChangeBar.IsEffectivelyVisible);
        Assert.Contains("This file changed on disk.", TextsIn(view.ExternalChangeBar));

        Click(view.ReloadButton);

        Assert.Equal("# Changed\n", vm.Document.Text);
        Assert.False(vm.IsDirty);
        Assert.False(view.ExternalChangeBar.IsVisible);
        WaitUntil(() => Headings(view, 1).Contains("Changed"));
    }

    [AvaloniaFact]
    public void ExternalChangeBar_KeepMineButton_KeepsEdits()
    {
        var path = Write("doc.md", "# Disk\n");
        var (view, vm) = ShowOpened(path);
        vm.Document.Insert(vm.Document.TextLength, "mine");

        File.WriteAllText(path, "# Changed\n");
        WaitUntil(() => view.ExternalChangeBar.IsEffectivelyVisible);
        Click(view.KeepMineButton);

        Assert.Equal("# Disk\nmine", vm.Document.Text);
        Assert.False(view.ExternalChangeBar.IsVisible);
    }

    [AvaloniaFact]
    public void DeletedFile_ShowsMissingBanner()
    {
        var path = Write("doc.md", "text");
        var (view, _) = ShowOpened(path);
        Assert.False(view.MissingBanner.IsVisible);

        File.Delete(path);

        WaitUntil(() => view.MissingBanner.IsEffectivelyVisible);
        Assert.Contains("This file no longer exists on disk.", TextsIn(view.MissingBanner));
    }

    [AvaloniaFact]
    public void ParseWarning_ShowsWarningBar()
    {
        var path = Write("doc.md", "text");
        var (view, vm) = ShowOpened(path);
        WaitUntil(() => vm.Parsed is not null);
        Assert.False(view.ParseWarningBar.IsVisible);

        vm.Document.Text = new string('>', 500) + " deep";

        WaitUntil(() => view.ParseWarningBar.IsEffectivelyVisible);
        Assert.Contains(ParsedDocument.NestedTooDeeplyWarning, TextsIn(view.ParseWarningBar));

        vm.Document.Text = "fine again";
        WaitUntil(() => !view.ParseWarningBar.IsVisible);
    }

    // ---- Remote images ----

    private const string RemoteImagesDocument =
        "![a](https://example.com/a.png) and ![again](https://example.com/a.png)\n\n"
        + "![b](https://example.com/b.png) ![local](dot.png) [a link](https://example.com/page)\n";

    [AvaloniaFact]
    public void RemoteImageBar_ShownWhenRemoteImagesAndNotAllowed()
    {
        var (view, vm) = ShowNew(RemoteImagesDocument);
        vm.ViewMode = ViewMode.Split;

        WaitUntil(() => view.RemoteImageBar.IsEffectivelyVisible);
        Assert.Equal(2, vm.RemoteImageCount);
        Assert.Contains(
            "This document has 2 remote images. They are not loaded, so their sites can't see you opened it.",
            TextsIn(view.RemoteImageBar));
        Assert.Equal("Load images", view.LoadRemoteImagesButton.Content);
        Assert.Contains("[image: a] https://example.com/a.png", string.Concat(PreviewTexts(view)));
        Pump(TimeSpan.FromMilliseconds(100));
        Assert.Equal(0, _http.RequestCount);
    }

    [AvaloniaFact]
    public void RemoteImageBar_LoadButton_AllowsTab_AndHidesBar()
    {
        var (view, vm) = ShowNew(RemoteImagesDocument);
        vm.ViewMode = ViewMode.Split;
        WaitUntil(() => view.RemoteImageBar.IsEffectivelyVisible);

        Click(view.LoadRemoteImagesButton);

        Assert.True(vm.RemoteImagesAllowed);
        Assert.False(view.RemoteImageBar.IsVisible);
        // Both downloads complete; the tab re-renders on its own (no edit needed).
        WaitUntil(() => PreviewImages(view).Count == 3);
        Assert.Equal(2, _http.RequestCount);
        Assert.False(_settings.LoadRemoteImages);
    }

    [AvaloniaFact]
    public void RemoteImageBar_HiddenWhenSettingOn()
    {
        _settings.LoadRemoteImages = true;
        var (view, vm) = ShowNew(RemoteImagesDocument);
        vm.ViewMode = ViewMode.Split;

        WaitUntil(() => vm.RemoteImageCount == 2);
        Dispatcher.UIThread.RunJobs();

        Assert.False(view.RemoteImageBar.IsVisible);
        Assert.True(vm.RemoteImagesAllowed);
        WaitUntil(() => PreviewImages(view).Count == 3);
    }

    [AvaloniaFact]
    public void RemoteImageBar_HiddenWithoutRemoteImages()
    {
        var (view, vm) = ShowNew("![local](dot.png) and [a link](https://example.com/page)");
        vm.ViewMode = ViewMode.Split;

        WaitUntil(() => vm.Parsed is not null);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(0, vm.RemoteImageCount);
        Assert.False(view.RemoteImageBar.IsVisible);
    }

    [AvaloniaFact]
    public void RemoteImageBar_SettingTurnedOff_KeepsImagesOfTabsThatLoaded()
    {
        _settings.LoadRemoteImages = true;
        var (view, vm) = ShowNew(RemoteImagesDocument);
        vm.ViewMode = ViewMode.Split;
        WaitUntil(() => PreviewImages(view).Count == 3);
        var (otherView, other) = ShowNew("No images yet.");
        other.ViewMode = ViewMode.Split;
        WaitUntil(() => other.Parsed is not null);

        _settings.LoadRemoteImages = false;
        view.ApplySettings();
        otherView.ApplySettings();
        Dispatcher.UIThread.RunJobs();

        Assert.True(vm.RemoteImagesAllowed);
        Assert.False(view.RemoteImageBar.IsVisible);
        Assert.Equal(3, PreviewImages(view).Count);
        // A tab that had no remote images was not allowed: one added now waits for the user.
        other.Document.Text = "![late](https://example.com/late.png)";
        WaitUntil(() => otherView.RemoteImageBar.IsEffectivelyVisible);
        Assert.False(other.RemoteImagesAllowed);
    }

    [AvaloniaFact]
    public void RemoteImages_TabClosedDuringDownload_UnsubscribesAndIsHarmless()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var png = File.ReadAllBytes(Path.Combine(_dir, "dot.png"));
        var http = new FakeHttpHandler(async (_, _) =>
        {
            await gate.Task;
            return FakeHttpHandler.Ok(png);
        });
        var service = new RemoteImageService(
            new RemoteImageCache(Path.Combine(_dir, "gated-cache"), new RemoteImageFetcher(http)));
        var vm = New(RemoteImagesDocument);
        vm.ViewMode = ViewMode.Split;
        vm.RemoteImagesAllowed = true;
        var view = new DocumentView { Settings = _settings, Launcher = Launcher(), RemoteImages = service, DataContext = vm };
        var window = new Window { Width = 800, Height = 600, Content = view };
        window.Show();
        WaitUntil(() => http.RequestCount == 2);
        Assert.Equal(1, service.ListenerCount);

        window.Close();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, service.ListenerCount);

        gate.SetResult();
        WaitUntil(() => service.GetState("https://example.com/b.png", out _) == RemoteImageState.Ready);
        Pump(TimeSpan.FromMilliseconds(200));
        Assert.Empty(view.Preview.GetLogicalDescendants().OfType<Image>());
    }

    [AvaloniaFact]
    public void RemoteImages_FailedUrl_RetriedWhenTabReopened()
    {
        var png = File.ReadAllBytes(Path.Combine(_dir, "dot.png"));
        var calls = 0;
        var http = new FakeHttpHandler((_, _) => Task.FromResult(Interlocked.Increment(ref calls) == 1
            ? new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable)
            : FakeHttpHandler.Ok(png)));
        _remoteImages = new RemoteImageService(
            new RemoteImageCache(Path.Combine(_dir, "retry-cache"), new RemoteImageFetcher(http)));
        const string markdown = "![a](https://example.com/a.png)";
        var (first, firstVm) = ShowNew(markdown);
        firstVm.ViewMode = ViewMode.Split;
        firstVm.RemoteImagesAllowed = true;
        WaitUntil(() => PreviewTexts(first).Any(t => t.Contains("not loaded: HTTP 503", StringComparison.Ordinal)));
        ((Window)first.Parent!).Close();
        Dispatcher.UIThread.RunJobs();

        var (second, secondVm) = ShowNew(markdown);
        secondVm.ViewMode = ViewMode.Split;
        secondVm.RemoteImagesAllowed = true;

        WaitUntil(() => PreviewImages(second).Count == 1);
        Assert.Equal(2, http.RequestCount);
    }

    // ---- Caret ----

    [AvaloniaFact]
    public void CaretMove_IsPushedToViewModel()
    {
        var (view, vm) = ShowNew("one\ntwo three");

        view.Editor.TextArea.Caret.Offset = "one\ntwo".Length;

        Assert.Equal(2, vm.CaretLine);
        Assert.Equal(4, vm.CaretColumn);
    }

    [AvaloniaFact]
    public void Reload_MovesEditorCaretToViewModelPosition()
    {
        var path = Write("doc.md", "line one\nline two\n");
        var (view, vm) = ShowOpened(path);
        vm.ViewMode = ViewMode.Split;
        view.Editor.TextArea.Caret.Offset = "line one\nline".Length;

        File.WriteAllText(path, "LINE ONE\nLINE TWO\nline three\n");
        WaitUntil(() => vm.Document.Text.StartsWith("LINE", StringComparison.Ordinal));

        Assert.Equal(2, view.Editor.TextArea.Caret.Line);
        Assert.Equal(5, view.Editor.TextArea.Caret.Column);
        Assert.Equal((2, 5), (vm.CaretLine, vm.CaretColumn));
    }

    // ---- Lifecycle ----

    [AvaloniaFact]
    public void DataContextSwitch_ShowsTheNewDocument()
    {
        var (view, first) = ShowNew("# First");
        first.ViewMode = ViewMode.Split;
        WaitUntil(() => Headings(view, 1).Contains("First"));
        var second = New("# Second");
        second.ViewMode = ViewMode.Preview;

        view.DataContext = second;
        WaitUntil(() => Headings(view, 1).Contains("Second"));

        Assert.Same(second.Document, view.Editor.Document);
        Assert.False(view.Editor.IsVisible);
        Assert.DoesNotContain("First", Headings(view, 1));

        // The previous document no longer drives this view.
        first.Document.Text = "# Changed first";
        Pump(TimeSpan.FromMilliseconds(400));
        Assert.Equal(["Second"], Headings(view, 1));
    }

    [AvaloniaFact]
    public void Detach_ReleasesPreviewAndReattachRendersAgain()
    {
        var (view, vm) = ShowNew("# Title");
        vm.ViewMode = ViewMode.Split;
        WaitUntil(() => Headings(view, 1).Contains("Title"));
        var window = _windows[^1];

        window.Content = null;
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(Blocks(view));

        window.Content = view;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("Title", Headings(view, 1));
    }

    // ---- Links (security boundary) ----

    [AvaloniaFact]
    public void Link_LocalFile_IsNeverOpenedOnlyOfferedForReveal()
    {
        var (view, _) = ShowNew("text");
        var target = Path.Combine(_dir, "tool.sh");

        view.ActivateLink(new LinkTarget.LocalFile(target));
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(_started);
        Assert.True(view.LinkNotice.IsEffectivelyVisible);
        Assert.Contains(TextsIn(view.LinkNotice), t => t.Contains(target, StringComparison.Ordinal));

        Click(view.RevealButton);

        var start = Assert.Single(_started);
        Assert.Equal(PlatformLauncher.FallbackXdgOpen, start.FileName);
        Assert.Equal([_dir], start.ArgumentList);
        Assert.False(view.LinkNotice.IsVisible);
    }

    [AvaloniaFact]
    public void Link_LocalFileNotice_DismissHidesIt()
    {
        var (view, _) = ShowNew("text");
        view.ActivateLink(new LinkTarget.LocalFile(Path.Combine(_dir, "a.pdf")));

        Click(view.DismissNoticeButton);

        Assert.False(view.LinkNotice.IsVisible);
        Assert.Empty(_started);
    }

    [AvaloniaFact]
    public void Link_External_OpensUri()
    {
        var (view, _) = ShowNew("text");

        view.ActivateLink(new LinkTarget.External(new Uri("https://example.com/page")));

        var start = Assert.Single(_started);
        Assert.Equal(PlatformLauncher.FallbackXdgOpen, start.FileName);
        Assert.Equal(["https://example.com/page"], start.ArgumentList);
        Assert.False(view.LinkNotice.IsVisible);
    }

    [AvaloniaFact]
    public void Link_Unsupported_IsIgnored()
    {
        var (view, _) = ShowNew("text");

        view.ActivateLink(new LinkTarget.Unsupported("javascript:alert(1)"));

        Assert.Empty(_started);
        Assert.False(view.LinkNotice.IsVisible);
    }

    [AvaloniaFact]
    public void Link_Anchor_ScrollsPreview()
    {
        var (view, vm) = ShowNew(LongDocument("Target"));
        vm.ViewMode = ViewMode.Preview;
        WaitUntil(() => Headings(view, 2).Contains("Target"));

        view.ActivateLink(new LinkTarget.Anchor("target"));

        Assert.True(Scroller(view).Offset.Y > 100);
    }

    [AvaloniaFact]
    public void Link_RenderedLinkClick_UsesTheViewRouting()
    {
        var (view, vm) = ShowNew("[site](https://example.com/)");
        vm.ViewMode = ViewMode.Preview;
        WaitUntil(() => PreviewTexts(view).Contains("site"));
        var text = view.Preview.GetLogicalDescendants().OfType<MarkdownTextBlock>().Single();

        text.LinkActivated!(text.Links[0].Target);

        Assert.Equal(["https://example.com/"], Assert.Single(_started).ArgumentList);
    }

    [AvaloniaFact]
    public void Link_MarkdownFile_OpensInWorkspaceThenScrollsToAnchor()
    {
        var other = Write("other.md", LongDocument("End"));
        var workspace = new Workspace(Services(), _settings);
        var window = workspace.CreateWindow();
        var (view, vm) = ShowNew("text", workspace);
        window.Tabs.Add(vm);
        workspace.LastActiveWindow = window;

        view.ActivateLink(new LinkTarget.MarkdownFile(other, "end"));

        var found = workspace.FindOpen(other);
        Assert.NotNull(found);
        var opened = found.Value.Document;
        _created.Add(opened);
        Assert.Same(opened, window.ActiveTab);
        Assert.Equal("end", opened.PendingAnchor);

        var otherView = Show(opened, workspace);
        WaitUntil(() => opened.PendingAnchor is null);
        Assert.True(Scroller(otherView).Offset.Y > 100);
    }

    // ---- Task 19b: edit-mode preview, pending anchors, detached editor, splitter ----

    [AvaloniaFact]
    public void EditMode_DoesNotUpdatePreview_UntilShown()
    {
        var (view, vm) = ShowNew("# One");
        vm.ViewMode = ViewMode.Preview;
        WaitUntil(() => Headings(view, 1).SequenceEqual(["One"]));

        vm.ViewMode = ViewMode.Edit;
        Dispatcher.UIThread.RunJobs();
        vm.Document.Text = "# Two";
        WaitUntil(() => vm.Parsed?.Source == "# Two");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["One"], Headings(view, 1));

        vm.ViewMode = ViewMode.Preview;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["Two"], Headings(view, 1));
    }

    [AvaloniaFact]
    public void PendingAnchor_InEditMode_AppliedWhenPreviewShown()
    {
        var (view, vm) = ShowNew(LongDocument("End"));
        WaitUntil(() => vm.Parsed is not null);
        Assert.Equal(ViewMode.Edit, vm.ViewMode);

        vm.PendingAnchor = "end";
        Pump(TimeSpan.FromMilliseconds(100));
        Assert.Equal("end", vm.PendingAnchor);

        vm.ViewMode = ViewMode.Preview;
        WaitUntil(() => vm.PendingAnchor is null);
        Dispatcher.UIThread.RunJobs(); // the scroll survives the next layout pass
        Assert.True(Scroller(view).Offset.Y > 100);
    }

    [AvaloniaFact]
    public void PendingAnchor_Unknown_StaysPending()
    {
        var (_, vm) = ShowNew(LongDocument("End"));
        vm.ViewMode = ViewMode.Preview;
        WaitUntil(() => vm.Parsed is not null);

        vm.PendingAnchor = "not-there";
        Pump(TimeSpan.FromMilliseconds(100));

        Assert.Equal("not-there", vm.PendingAnchor);
    }

    [AvaloniaFact]
    public void NullDataContext_DetachesEditor()
    {
        var (view, vm) = ShowNew("text");
        Assert.Same(vm.Document, view.Editor.Document);

        view.DataContext = null;
        Dispatcher.UIThread.RunJobs();

        Assert.NotSame(vm.Document, view.Editor.Document);
        Assert.True(view.Editor.IsReadOnly);
        Assert.Equal(string.Empty, view.Editor.Document.Text);

        view.DataContext = vm;
        Dispatcher.UIThread.RunJobs();
        Assert.Same(vm.Document, view.Editor.Document);
        Assert.False(view.Editor.IsReadOnly);
    }

    [AvaloniaFact]
    public void SplitterDrag_ResizesOnCompletionAndStoresTheShownRatio()
    {
        _settings.SplitterRatio = 0.5;
        var (view, vm) = ShowNew("text");
        vm.ViewMode = ViewMode.Split;
        Dispatcher.UIThread.RunJobs();
        var window = (Window)TopLevel.GetTopLevel(view)!;
        var start = view.Splitter.TranslatePoint(new Avalonia.Point(2, 50), window)!.Value;
        var editorWidth = view.Editor.Bounds.Width;

        window.MouseDown(start, Avalonia.Input.MouseButton.Left);
        window.MouseMove(start.WithX(start.X - 200));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(editorWidth, view.Editor.Bounds.Width, 0.5); // only the drag preview moves meanwhile
        window.MouseUp(start.WithX(start.X - 200), Avalonia.Input.MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        var shown = view.Editor.Bounds.Width / (view.Editor.Bounds.Width + view.Preview.Bounds.Width);
        Assert.InRange(view.Editor.Bounds.Width, editorWidth - 205, editorWidth - 195);
        Assert.Equal(shown, _settings.SplitterRatio, 0.01);

        // Dragged past the minimum: the shown and the stored ratio both stop at 0.1.
        start = view.Splitter.TranslatePoint(new Avalonia.Point(2, 50), window)!.Value;
        window.MouseDown(start, Avalonia.Input.MouseButton.Left);
        window.MouseMove(start.WithX(1));
        window.MouseUp(start.WithX(1), Avalonia.Input.MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        shown = view.Editor.Bounds.Width / (view.Editor.Bounds.Width + view.Preview.Bounds.Width);
        Assert.Equal(0.1, shown, 0.01);
        Assert.Equal(0.1, _settings.SplitterRatio, 0.01);
    }

    // ---- helpers ----

    private static string LongDocument(string lastHeading) =>
        string.Join("\n\n", Enumerable.Range(0, 60).Select(i => $"Paragraph {i} " + string.Join(' ', Enumerable.Repeat("lorem", 30))))
        + $"\n\n## {lastHeading}\n\nTail.";

    private DocumentServices Services() => new(
        new DocumentFileService(),
        _dialogs,
        TimeSpan.FromMilliseconds(150),
        action => Dispatcher.UIThread.Post(action));

    private PlatformLauncher Launcher() => new(
        _started.Add,
        HostOs.Linux,
        "",
        () => "",
        path => path == PlatformLauncher.FallbackXdgOpen);

    private DocumentViewModel New(string text)
    {
        var vm = DocumentViewModel.CreateNew(Services());
        _created.Add(vm);
        vm.Document.Text = text;
        return vm;
    }

    private (DocumentView View, DocumentViewModel Vm) ShowNew(string text, Workspace? workspace = null)
    {
        var vm = New(text);
        return (Show(vm, workspace), vm);
    }

    private (DocumentView View, DocumentViewModel Vm) ShowOpened(string path)
    {
        var vm = DocumentViewModel.Open(path, Services());
        _created.Add(vm);
        return (Show(vm), vm);
    }

    private DocumentView Show(DocumentViewModel vm, Workspace? workspace = null)
    {
        var view = new DocumentView
        {
            Settings = _settings,
            Launcher = Launcher(),
            RemoteImages = _remoteImages,
            Workspace = workspace,
            DataContext = vm,
        };
        var window = new Window { Width = 800, Height = 600, Content = view };
        _windows.Add(window);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return view;
    }

    private string Write(string name, string text)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }

    private static List<Control> Blocks(DocumentView view) =>
        view.Preview.GetLogicalDescendants().OfType<StackPanel>().First(p => p.Classes.Contains("md-preview-blocks"))
            .Children.Select(slot => ((Decorator)slot).Child).OfType<Control>().ToList();

    private static ScrollViewer Scroller(DocumentView view) =>
        view.Preview.GetVisualDescendants().OfType<ScrollViewer>().First();

    private static List<string> Headings(DocumentView view, int level) =>
        Blocks(view).Where(b => b.Classes.Contains("md-h" + level))
            .SelectMany(b => new[] { b }.Concat(b.GetLogicalDescendants()).OfType<TextBlock>())
            .Select(TextOf)
            .ToList();

    private static List<string> PreviewTexts(DocumentView view) =>
        Blocks(view).SelectMany(b => new[] { b }.Concat(b.GetLogicalDescendants()).OfType<TextBlock>())
            .Select(TextOf)
            .ToList();

    private static List<Image> PreviewImages(DocumentView view) =>
        Blocks(view).SelectMany(b => new[] { b }.Concat(b.GetLogicalDescendants()).OfType<TextBlock>())
            .SelectMany(t => t.Inlines ?? [])
            .OfType<InlineUIContainer>()
            .Select(c => c.Child)
            .OfType<Image>()
            .ToList();

    private static List<string> TextsIn(Control root) =>
        root.GetLogicalDescendants().OfType<TextBlock>().Select(TextOf).ToList();

    private static string TextOf(TextBlock block) =>
        block.Inlines is { Count: > 0 } inlines
            ? string.Concat(inlines.Select(i => i switch
            {
                Run run => run.Text,
                LineBreak => "\n",
                _ => string.Empty,
            }))
            : block.Text ?? string.Empty;

    private static void Click(Button button)
    {
        Assert.True(button.IsEffectivelyVisible);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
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
}
