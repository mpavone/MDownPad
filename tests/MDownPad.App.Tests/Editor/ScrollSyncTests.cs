using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using MDownPad.App.Editor;
using MDownPad.App.Preview;
using MDownPad.App.Services;
using MDownPad.App.Tests.Fakes;
using MDownPad.App.ViewModels;
using MDownPad.App.Views;
using MDownPad.Core.Files;
using MDownPad.Core.Markdown;
using MDownPad.Core.Settings;

namespace MDownPad.App.Tests.Editor;

public sealed class ScrollSyncTests : IDisposable
{
    private const int ParagraphCount = 200;

    private readonly List<Window> _windows = [];
    private readonly List<IDisposable> _disposables = [];

    public void Dispose()
    {
        foreach (var disposable in _disposables)
        {
            disposable.Dispose();
        }

        foreach (var window in _windows)
        {
            window.Close();
        }
    }

    /// <summary>Paragraph <c>i</c> occupies source line <c>2i</c> (0-based); the lines in between are blank.</summary>
    private static string Paragraphs(int count, string prefix = "Paragraph") =>
        string.Join("\n\n", Enumerable.Range(0, count).Select(i => $"{prefix} {i}: " + string.Join(' ', Enumerable.Repeat("lorem", 40))));

    // ---- controller ----

    [AvaloniaFact]
    public void Off_EditorScroll_DoesNotMovePreview()
    {
        var f = Setup(ScrollSyncMode.Off);

        f.ScrollEditorToLine(201);

        Assert.Equal(0, f.PreviewScrolls);
        Assert.Equal((0, 0.0), f.Preview.GetTopPosition());
    }

    [AvaloniaFact]
    public void EditorToPreview_EditorScroll_MovesPreviewToMatchingBlock()
    {
        var f = Setup(ScrollSyncMode.EditorToPreview);

        f.ScrollEditorToLine(201); // paragraph 100

        var (block, fraction) = f.Preview.GetTopPosition();
        Assert.Equal(100, block);
        Assert.InRange(fraction, 0, 0.02);

        // Halfway into a wrapped paragraph: the preview starts about halfway into the matching block. The line is
        // shown first, so the editor knows its wrapped height.
        f.ScrollEditorToLine(121);
        f.ScrollEditorTo(f.EditorLineTop(121) + (f.EditorLineTop(122) - f.EditorLineTop(121)) / 2);
        (block, fraction) = f.Preview.GetTopPosition();
        Assert.Equal(60, block);
        Assert.InRange(fraction, 0.4, 0.6);
    }

    [AvaloniaFact]
    public void EditorToPreview_CaretMoveWithoutScroll_DoesNotMovePreview()
    {
        var f = Setup(ScrollSyncMode.EditorToPreview);
        f.ScrollEditorToLine(201);
        var before = f.Preview.GetTopPosition();
        f.ResetCounts();

        f.Editor.TextArea.Caret.Line = 203; // the next paragraph, inside the viewport
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(0, f.EditorScrolls);
        Assert.Equal(0, f.PreviewScrolls);
        Assert.Equal(before, f.Preview.GetTopPosition());
    }

    [AvaloniaFact]
    public void EditorToPreview_CaretMoveThatScrollsEditor_SyncsFromTopLine()
    {
        var f = Setup(ScrollSyncMode.EditorToPreview);

        f.Editor.TextArea.Caret.Line = 301; // paragraph 150, far below the viewport
        f.Editor.TextArea.Caret.BringCaretToView();
        Dispatcher.UIThread.RunJobs();

        // The caret ends up at the bottom of the viewport, so the top line belongs to an earlier paragraph.
        var top = f.EditorTopLine();
        Assert.True(top < 301, $"The editor did not scroll the caret into view from the top (top line {top}).");
        Assert.Equal(top / 2, f.Preview.GetTopPosition().BlockIndex);
        Assert.NotEqual(150, f.Preview.GetTopPosition().BlockIndex);
    }

    [AvaloniaFact]
    public void EditorToPreview_PreviewScroll_DoesNotMoveEditor()
    {
        var f = Setup(ScrollSyncMode.EditorToPreview);

        f.UserScrollPreviewToBlock(50);

        Assert.Equal(50, f.Preview.GetTopPosition().BlockIndex);
        Assert.Equal(0, f.EditorScrolls);
        Assert.Equal(1, f.EditorTopLine());
    }

    [AvaloniaFact]
    public void Both_PreviewScroll_MovesEditor()
    {
        var f = Setup(ScrollSyncMode.Both);

        f.UserScrollPreviewToBlock(50);

        Assert.Equal(101, f.EditorTopLine());
    }

    [AvaloniaFact]
    public void Both_NoFeedbackLoop()
    {
        var f = Setup(ScrollSyncMode.Both);

        f.ScrollEditorToLine(201);
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
        }

        Assert.Equal(1, f.EditorScrolls); // the user's own scroll only
        Assert.Equal(1, f.PreviewScrolls); // exactly one sync
        Assert.Equal(0, f.PreviewUserScrolls);
        Assert.Equal(100, f.Preview.GetTopPosition().BlockIndex);
        Assert.Equal(201, f.EditorTopLine());

        // And the other way round.
        f.ResetCounts();
        f.UserScrollPreviewToBlock(30);
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
        }

        Assert.Equal(1, f.PreviewScrolls); // the user's own scroll only
        Assert.Equal(1, f.EditorScrolls); // exactly one sync
        Assert.Equal(61, f.EditorTopLine());
        Assert.Equal(30, f.Preview.GetTopPosition().BlockIndex);
    }

    [AvaloniaFact]
    public void EditorScrolls_WithinOneFrame_SyncOnce()
    {
        var f = Setup(ScrollSyncMode.EditorToPreview);

        f.ScrollEditorTo(f.EditorLineTop(41) + 0.5, runJobs: false);
        f.ScrollEditorTo(f.EditorLineTop(81) + 0.5, runJobs: false);
        f.ScrollEditorTo(f.EditorLineTop(161) + 0.5, runJobs: false);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(3, f.EditorScrolls);
        Assert.Equal(1, f.PreviewScrolls);
        Assert.Equal(80, f.Preview.GetTopPosition().BlockIndex);
    }

    [AvaloniaFact]
    public void ModeChangedAtRuntime_TakesEffectImmediately()
    {
        var f = Setup(ScrollSyncMode.Off);
        f.ScrollEditorToLine(201);
        Assert.Equal(0, f.Preview.GetTopPosition().BlockIndex);

        f.Mode = ScrollSyncMode.EditorToPreview;
        f.ScrollEditorToLine(301);
        Assert.Equal(150, f.Preview.GetTopPosition().BlockIndex);

        f.Mode = ScrollSyncMode.Both;
        f.UserScrollPreviewToBlock(20);
        Assert.Equal(41, f.EditorTopLine());

        f.Mode = ScrollSyncMode.EditorToPreview;
        f.UserScrollPreviewToBlock(30);
        Assert.Equal(41, f.EditorTopLine());

        // Only Split mode syncs.
        f.Mode = ScrollSyncMode.Both;
        f.View = ViewMode.Preview;
        f.UserScrollPreviewToBlock(70);
        Assert.Equal(41, f.EditorTopLine());
        f.View = ViewMode.Edit;
        f.ScrollEditorToLine(101);
        Assert.Equal(70, f.Preview.GetTopPosition().BlockIndex);

        f.View = ViewMode.Split;
        f.ScrollEditorToLine(181);
        Assert.Equal(90, f.Preview.GetTopPosition().BlockIndex);
    }

    [AvaloniaFact]
    public void RequestSync_AppliesTheCurrentEditorPosition()
    {
        var f = Setup(ScrollSyncMode.Off);
        f.ScrollEditorToLine(201);

        f.Mode = ScrollSyncMode.EditorToPreview;
        f.Controller.RequestSync();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(100, f.Preview.GetTopPosition().BlockIndex);
    }

    [AvaloniaFact]
    public void OnParsed_MapsWithTheNewDocument()
    {
        var f = Setup(ScrollSyncMode.EditorToPreview);

        // Ten extra lines above every paragraph: paragraph i now starts at source line 2i + 10.
        var text = string.Concat(Enumerable.Repeat("x\n", 9)) + "\n" + Paragraphs(ParagraphCount);
        f.Editor.Document.Text = text;
        var doc = ParsedDocument.Parse(text);
        f.Preview.Update(doc, f.Context);
        f.Controller.OnParsed(doc);
        CompleteRender(f.Preview);

        f.ScrollEditorToLine(211); // paragraph 100 is block 101 (block 0 is the "x" paragraph)

        Assert.Equal(101, f.Preview.GetTopPosition().BlockIndex);
    }

    [AvaloniaFact]
    public void OnParsed_Later_DoesNotSnapBackAnIndependentlyScrolledPreview()
    {
        var f = Setup(ScrollSyncMode.EditorToPreview);
        f.UserScrollPreviewToBlock(50);

        f.Editor.Document.Insert(f.Editor.Document.TextLength, "\n\nOne more paragraph.");
        var doc = ParsedDocument.Parse(f.Editor.Document.Text);
        f.Preview.Update(doc, f.Context);
        f.Controller.OnParsed(doc);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(50, f.Preview.GetTopPosition().BlockIndex);
    }

    [AvaloniaFact]
    public void Both_WhileRenderingProgressively_NoFeedbackLoop()
    {
        var f = Setup(ScrollSyncMode.Both, paragraphs: 2000, completeRender: false);
        Assert.False(f.Preview.IsRenderComplete);

        // The sync runs at render priority, before the background chunks: placeholders are still there.
        f.ScrollEditorTo(f.EditorLineTop(2001) + 0.5, runJobs: false); // paragraph 1000
        CompleteRender(f.Preview);

        Assert.Equal(1, f.EditorScrolls); // the user's own scroll only
        Assert.Equal(0, f.PreviewUserScrolls);
        Assert.Equal(1000, f.Preview.GetTopPosition().BlockIndex);
    }

    [AvaloniaFact]
    public void Dispose_StopsSyncing()
    {
        var f = Setup(ScrollSyncMode.Both);
        f.Controller.Dispose();

        f.ScrollEditorToLine(201);
        Assert.Equal(0, f.Preview.GetTopPosition().BlockIndex);

        f.UserScrollPreviewToBlock(50);
        Assert.Equal(201, f.EditorTopLine());
    }

    // ---- DocumentView ----

    [AvaloniaFact]
    public void DocumentView_Split_EditorScrollMovesPreview_FollowingTheSetting()
    {
        var settings = new AppSettings();
        var (view, vm) = ShowDocument(settings, Paragraphs(ParagraphCount));
        vm.ViewMode = ViewMode.Split;
        WaitUntil(() => vm.Parsed is not null);
        Dispatcher.UIThread.RunJobs();

        ScrollEditor(view.Editor, view.Editor.TextArea.TextView.GetVisualTopByDocumentLine(201) + 0.5);
        Assert.Equal(100, view.Preview.GetTopPosition().BlockIndex);

        settings.ScrollSync = ScrollSyncMode.Off;
        ScrollEditor(view.Editor, view.Editor.TextArea.TextView.GetVisualTopByDocumentLine(301) + 0.5);
        Assert.Equal(100, view.Preview.GetTopPosition().BlockIndex);
    }

    [AvaloniaFact]
    public void DocumentView_OtherDocument_SyncsWithItsOwnMap()
    {
        var settings = new AppSettings();
        var (view, first) = ShowDocument(settings, Paragraphs(ParagraphCount));
        first.ViewMode = ViewMode.Split;
        WaitUntil(() => first.Parsed is not null);

        // The second document has one extra block before the paragraphs, so the maps differ by one block.
        var second = NewDocument("# Title\n\n" + Paragraphs(ParagraphCount, "Second"));
        second.ViewMode = ViewMode.Split;
        WaitUntil(() => second.Parsed is not null);
        view.DataContext = second;
        Dispatcher.UIThread.RunJobs();

        ScrollEditor(view.Editor, view.Editor.TextArea.TextView.GetVisualTopByDocumentLine(203) + 0.5); // "Second 100"
        Assert.Equal(101, view.Preview.GetTopPosition().BlockIndex);
    }

    [AvaloniaFact]
    public void DocumentView_PendingAnchor_IsNotUndoneByAQueuedSync()
    {
        var settings = new AppSettings { ScrollSync = ScrollSyncMode.EditorToPreview };
        var (view, vm) = ShowDocument(settings, Paragraphs(60) + "\n\n## End\n\n" + Paragraphs(60, "Tail"));
        vm.ViewMode = ViewMode.Split;
        vm.PendingAnchor = "end";
        WaitUntil(() => vm.Parsed is not null && vm.PendingAnchor is null);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(60, view.Preview.GetTopPosition().BlockIndex);
    }

    // ---- helpers ----

    private Fixture Setup(ScrollSyncMode mode, int paragraphs = ParagraphCount, bool completeRender = true)
    {
        var f = new Fixture(Paragraphs(paragraphs), completeRender) { Mode = mode };
        _windows.Add(f.Window);
        _disposables.Add(f.Controller);
        return f;
    }

    private (DocumentView View, DocumentViewModel Vm) ShowDocument(AppSettings settings, string text)
    {
        var vm = NewDocument(text);
        var view = new DocumentView { Settings = settings, DataContext = vm };
        var window = new Window { Width = 1000, Height = 500, Content = view };
        _windows.Add(window);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (view, vm);
    }

    private DocumentViewModel NewDocument(string text)
    {
        var services = new DocumentServices(
            new DocumentFileService(),
            new FakeDialogService(),
            TimeSpan.FromMilliseconds(10),
            action => Dispatcher.UIThread.Post(action));
        var vm = DocumentViewModel.CreateNew(services);
        _disposables.Add(vm);
        vm.Document.Text = text;
        return vm;
    }

    private static ScrollViewer EditorScroller(TextEditor editor) =>
        editor.GetVisualDescendants().OfType<ScrollViewer>().First();

    /// <summary>Scrolls the editor the way the mouse wheel does, then lets one frame run.</summary>
    private static void ScrollEditor(TextEditor editor, double y, bool runJobs = true)
    {
        var scroller = EditorScroller(editor);
        scroller.Offset = scroller.Offset.WithY(y);
        if (runJobs)
        {
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static void CompleteRender(PreviewPanel panel)
    {
        var watch = Stopwatch.StartNew();
        while (!panel.IsRenderComplete)
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(60), "Progressive rendering did not complete.");
            Dispatcher.UIThread.RunJobs();
        }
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

    /// <summary>An editor and a preview side by side, both showing the same document, wired to a controller.</summary>
    private sealed class Fixture
    {
        private readonly ScrollViewer _previewScroller;

        public Fixture(string text, bool completeRender)
        {
            Editor = new TextEditor { WordWrap = true };
            Editor.Document.Text = text;
            Preview = new PreviewPanel();
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
            Grid.SetColumn(Preview, 1);
            grid.Children.Add(Editor);
            grid.Children.Add(Preview);
            Window = new Window { Width = 800, Height = 400, Content = grid };
            Window.Show();
            Dispatcher.UIThread.RunJobs();

            var doc = ParsedDocument.Parse(text);
            Preview.Update(doc, Context);
            if (completeRender)
            {
                CompleteRender(Preview);
            }

            Controller = new ScrollSyncController(Editor, Preview, () => Mode, () => View);
            Controller.OnParsed(doc);
            if (completeRender)
            {
                Dispatcher.UIThread.RunJobs();
            }

            _previewScroller = Preview.GetVisualDescendants().OfType<ScrollViewer>().First();
            Editor.TextArea.TextView.ScrollOffsetChanged += (_, _) => EditorScrolls++;
            _previewScroller.ScrollChanged += (_, e) =>
            {
                if (e.OffsetDelta.Y != 0)
                {
                    PreviewScrolls++;
                }
            };
            Preview.UserScrolled += (_, _) => PreviewUserScrolls++;
        }

        public TextEditor Editor { get; }

        /// <summary>One instance for all updates: a new link callback makes the preview rebuild every block.</summary>
        public RenderContext Context { get; } = new(null, _ => { });

        public PreviewPanel Preview { get; }

        public Window Window { get; }

        public ScrollSyncController Controller { get; }

        public ScrollSyncMode Mode { get; set; }

        public ViewMode View { get; set; } = ViewMode.Split;

        public int EditorScrolls { get; private set; }

        public int PreviewScrolls { get; private set; }

        public int PreviewUserScrolls { get; private set; }

        public void ResetCounts() => EditorScrolls = PreviewScrolls = PreviewUserScrolls = 0;

        public double EditorLineTop(int lineNumber) => Editor.TextArea.TextView.GetVisualTopByDocumentLine(lineNumber);

        /// <summary>1-based number of the document line at the top of the editor's viewport.</summary>
        public int EditorTopLine()
        {
            var textView = Editor.TextArea.TextView;
            return textView.GetDocumentLineByVisualTop(textView.ScrollOffset.Y).LineNumber;
        }

        public void ScrollEditorTo(double y, bool runJobs = true) => ScrollEditor(Editor, y, runJobs);

        /// <summary>Scrolls the editor to just below the top of a line (exactly at the top, rounding can pick the
        /// line above).</summary>
        public void ScrollEditorToLine(int lineNumber) => ScrollEditorTo(EditorLineTop(lineNumber) + 0.5);

        /// <summary>Scrolls the preview the way the mouse wheel does, so the top of block <paramref name="index"/> is
        /// at the top of the viewport, then lets one frame run.</summary>
        public void UserScrollPreviewToBlock(int index)
        {
            var blocks = Preview.GetVisualDescendants().OfType<StackPanel>().First(p => p.Classes.Contains("md-preview-blocks"));
            _previewScroller.Offset = _previewScroller.Offset.WithY(blocks.Margin.Top + blocks.Children[index].Bounds.Top);
            Dispatcher.UIThread.RunJobs();
        }
    }
}
