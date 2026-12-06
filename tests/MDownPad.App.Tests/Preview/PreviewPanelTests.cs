using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Markdig.Syntax;
using MDownPad.App.Preview;
using MDownPad.App.Tests.Fakes;
using MDownPad.Core.Markdown;

namespace MDownPad.App.Tests.Preview;

public sealed class PreviewPanelTests : IDisposable
{
    private readonly string _docDir = Directory.CreateTempSubdirectory("mdownpad-preview-panel-").FullName;

    private string DocPath => Path.Combine(_docDir, "doc.md");

    public void Dispose() => Directory.Delete(_docDir, recursive: true);

    private readonly List<LinkTarget> _activated = [];
    private readonly Action<LinkTarget> _onLink;

    public PreviewPanelTests() => _onLink = _activated.Add;

    private RenderContext Context(string? path = null) => new(path ?? DocPath, _onLink);

    /// <summary>Paragraphs long enough to wrap over several lines in the test window.</summary>
    private static string Paragraphs(int count, int wordsEach = 40) =>
        string.Join("\n\n", Enumerable.Range(0, count).Select(i => Paragraph(i, wordsEach)));

    private static string Paragraph(int index, int words = 40) =>
        $"Paragraph {index}: " + string.Join(' ', Enumerable.Repeat("lorem", words));

    private static Window Show(PreviewPanel panel, double height = 400)
    {
        var window = new Window { Width = 600, Height = height, Content = panel };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static Controls Children(PreviewPanel panel) =>
        panel.GetVisualDescendants().OfType<StackPanel>().First(p => p.Classes.Contains("md-preview-blocks")).Children;

    /// <summary>The rendered control of top-level block <paramref name="index"/> (each sits in a slot of the stack).</summary>
    private static Control Block(PreviewPanel panel, int index) => ((Decorator)Children(panel)[index]).Child!;

    private static ScrollViewer Scroller(PreviewPanel panel) => panel.GetVisualDescendants().OfType<ScrollViewer>().First();

    /// <summary>The y of <paramref name="control"/>'s top edge in the scroll viewer's viewport.</summary>
    private static double ViewportY(Control control, PreviewPanel panel) =>
        control.TranslatePoint(default, Scroller(panel))!.Value.Y;

    [AvaloniaFact]
    public void Update_ChangeOneParagraph_OnlyThatControlReplaced()
    {
        var panel = new PreviewPanel();
        var window = Show(panel);
        try
        {
            var paragraphs = Enumerable.Range(0, 5).Select(i => Paragraph(i, 3)).ToArray();
            panel.Update(ParsedDocument.Parse(string.Join("\n\n", paragraphs)), Context());
            var before = Children(panel).ToList();

            paragraphs[2] = "Changed paragraph.";
            panel.Update(ParsedDocument.Parse(string.Join("\n\n", paragraphs)), Context());
            var after = Children(panel).ToList();

            Assert.Equal(5, after.Count);
            foreach (var i in new[] { 0, 1, 3, 4 })
            {
                Assert.Same(before[i], after[i]);
            }

            Assert.NotSame(before[2], after[2]);
            Assert.DoesNotContain(after[2], before);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Update_ReusedControls_DoNotKeepOldSyntaxTreesAlive()
    {
        var panel = new PreviewPanel();
        var window = Show(panel);
        try
        {
            var paragraphs = Enumerable.Range(0, 5).Select(i => Paragraph(i, 3)).ToArray();
            var oldTrees = new List<WeakReference>();
            for (var edit = 0; edit < 10; edit++)
            {
                paragraphs[edit % paragraphs.Length] = $"Edit {edit}.";
                oldTrees.Add(UpdateAndTrackTree(panel, string.Join("\n\n", paragraphs)));
                Dispatcher.UIThread.RunJobs();
            }

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            // Only the document currently shown may stay alive.
            var alive = oldTrees.Take(oldTrees.Count - 1).Count(r => r.IsAlive);
            Assert.Equal(0, alive);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Kept out of line so no local of the caller roots the parsed document.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private WeakReference UpdateAndTrackTree(PreviewPanel panel, string source)
    {
        var doc = ParsedDocument.Parse(source);
        panel.Update(doc, Context());
        return new WeakReference(doc.Ast);
    }

    [AvaloniaFact]
    public void Update_LargeDocument_OnlyChangedBlockRebuilt()
    {
        var panel = new PreviewPanel();
        var window = Show(panel);
        try
        {
            // 3,000 paragraphs of about 330 characters: about 1 MB of Markdown.
            var paragraphs = Enumerable.Range(0, 3000).Select(i => Paragraph(i, 52)).ToArray();
            var source = string.Join("\n\n", paragraphs);
            Assert.InRange(source.Length, 950_000, 1_100_000);
            panel.Update(ParsedDocument.Parse(source), Context());
            Dispatcher.UIThread.RunJobs();
            var before = Children(panel).ToList();

            paragraphs[1500] = "An edited paragraph.";
            var edited = ParsedDocument.Parse(string.Join("\n\n", paragraphs));

            // Only the second Update is measured (parsing happens off the UI thread in the app), together with the
            // layout pass it causes, which is what makes the change visible.
            var stopwatch = Stopwatch.StartNew();
            panel.Update(edited, Context());
            panel.UpdateLayout();
            stopwatch.Stop();

            var after = Children(panel).ToList();
            Assert.Equal(3000, after.Count);
            Assert.Single(after.Where((c, i) => !ReferenceEquals(c, before[i])));
            Assert.NotSame(before[1500], after[1500]);
            Assert.True(stopwatch.ElapsedMilliseconds < 500, $"Update took {stopwatch.ElapsedMilliseconds} ms");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Update_InsertBlockAbove_KeepsTopBlockAnchored()
    {
        var panel = new PreviewPanel();
        var window = Show(panel);
        try
        {
            var source = Paragraphs(200);
            panel.Update(ParsedDocument.Parse(source), Context());
            panel.ScrollToPosition(50, 0.5);
            Dispatcher.UIThread.RunJobs();
            var top = Children(panel)[50];
            var (index, fraction) = panel.GetTopPosition();
            Assert.Equal(50, index);
            var yBefore = ViewportY(top, panel);

            panel.Update(ParsedDocument.Parse("# A new heading\n\n" + Paragraph(999) + "\n\n" + source), Context());
            Dispatcher.UIThread.RunJobs();

            var (newIndex, newFraction) = panel.GetTopPosition();
            Assert.Equal(52, newIndex);
            Assert.Same(top, Children(panel)[52]);
            Assert.Equal(fraction, newFraction, 0.01);
            Assert.Equal(yBefore, ViewportY(top, panel), 1.0);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Update_RemoveTopVisibleBlockAndGrowOneAbove_KeepsNextBlockInPlace()
    {
        var panel = new PreviewPanel();
        var window = Show(panel);
        try
        {
            var paragraphs = Enumerable.Range(0, 100).Select(i => Paragraph(i)).ToList();
            panel.Update(ParsedDocument.Parse(string.Join("\n\n", paragraphs)), Context());
            panel.ScrollToPosition(30, 0);
            Dispatcher.UIThread.RunJobs();
            var next = Children(panel)[31];

            paragraphs.RemoveAt(30);
            paragraphs[10] = Paragraph(10, 400);
            panel.Update(ParsedDocument.Parse(string.Join("\n\n", paragraphs)), Context());
            Dispatcher.UIThread.RunJobs();

            Assert.Equal((30, 0.0), panel.GetTopPosition());
            Assert.Same(next, Children(panel)[30]);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Update_WhileHidden_RestoresAnchorWhenShownAgain()
    {
        var panel = new PreviewPanel();
        var window = Show(panel);
        try
        {
            var source = Paragraphs(100);
            panel.Update(ParsedDocument.Parse(source), Context());
            panel.ScrollToPosition(40, 0.25);
            Dispatcher.UIThread.RunJobs();
            var top = Children(panel)[40];
            var raised = 0;
            panel.UserScrolled += (_, _) => raised++;

            panel.IsVisible = false;
            Dispatcher.UIThread.RunJobs();
            panel.Update(ParsedDocument.Parse(Paragraphs(3) + "\n\n" + source), Context());
            Dispatcher.UIThread.RunJobs();
            panel.IsVisible = true;
            Dispatcher.UIThread.RunJobs();

            var (index, fraction) = panel.GetTopPosition();
            Assert.Equal(43, index);
            Assert.Same(top, Children(panel)[43]);
            Assert.Equal(0.25, fraction, 0.01);
            Assert.Equal(0, raised);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Update_DocumentPathChanged_RebuildsEverything()
    {
        var panel = new PreviewPanel();
        var window = Show(panel);
        try
        {
            var doc = ParsedDocument.Parse(Paragraphs(3));
            panel.Update(doc, Context());
            var before = Children(panel).ToList();

            panel.Update(doc, Context(Path.Combine(_docDir, "other.md")));

            var after = Children(panel).ToList();
            Assert.Equal(3, after.Count);
            Assert.All(after, c => Assert.DoesNotContain(c, before));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Update_AlwaysRendersWithDocumentSource()
    {
        var sources = new List<string?>();
        var panel = new PreviewPanel
        {
            Renderer = new MarkdownRenderer { BlockRendererOverride = (_, ctx) => { sources.Add(ctx.Source); return null; } },
        };
        var source = Paragraphs(2);

        panel.Update(ParsedDocument.Parse(source), Context());

        Assert.Equal([source, source], sources);
    }

    [AvaloniaFact]
    public void Update_FailingBlock_ShowsErrorBoxAndNeverThrows()
    {
        var panel = new PreviewPanel
        {
            Renderer = new MarkdownRenderer
            {
                BlockRendererOverride = (block, _) =>
                    block is ParagraphBlock { Line: 2 } ? throw new InvalidOperationException("boom") : null,
            },
        };
        var window = Show(panel);
        try
        {
            panel.Update(ParsedDocument.Parse("First.\n\nBroken *block*.\n\nLast."), Context());

            var children = Children(panel);
            Assert.Equal(3, children.Count);
            var error = Block(panel, 1);
            Assert.Contains("md-error", error.Classes);
            var sourceBox = error.GetLogicalDescendants().OfType<SelectableTextBlock>().Last();
            Assert.Equal("Broken *block*.", sourceBox.Text);

            // Nesting too deep for Markdig: the parse falls back to a source block; the panel shows it.
            var deep = ParsedDocument.Parse(new string('>', 5000) + " deep");
            panel.Update(deep, Context());
            panel.Update(ParsedDocument.Parse(string.Empty), Context());
            Assert.Empty(Children(panel));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ScrollToPosition_ThenGetTopPosition_RoundTrips()
    {
        var panel = new PreviewPanel();
        var window = Show(panel);
        try
        {
            panel.Update(ParsedDocument.Parse(Paragraphs(100)), Context());

            foreach (var (block, fraction) in new[] { (37, 0.4), (0, 0.0), (12, 0.75), (60, 0.1) })
            {
                panel.ScrollToPosition(block, fraction);
                Dispatcher.UIThread.RunJobs();
                var (index, actual) = panel.GetTopPosition();
                Assert.Equal(block, index);
                Assert.Equal(fraction, actual, 0.05);
            }
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ScrollToPosition_DoesNotRaiseUserScrolled()
    {
        var panel = new PreviewPanel();
        var window = Show(panel);
        try
        {
            var source = Paragraphs(100);
            panel.Update(ParsedDocument.Parse(source), Context());
            Dispatcher.UIThread.RunJobs();
            var raised = 0;
            panel.UserScrolled += (_, _) => raised++;

            panel.ScrollToPosition(20, 0.5);
            Dispatcher.UIThread.RunJobs();
            panel.ScrollToPosition(20, 0.5); // no movement: must not leave a stale suppression behind
            Dispatcher.UIThread.RunJobs();
            panel.Update(ParsedDocument.Parse(Paragraph(500) + "\n\n" + source), Context());
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0, raised);

            // A scroll the panel did not cause (the user dragging, the mouse wheel) is reported.
            var scroller = Scroller(panel);
            scroller.Offset = scroller.Offset.WithY(scroller.Offset.Y + 100);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, raised);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ScrollToAnchor_HeadingId_ScrollsToHeading()
    {
        var panel = new PreviewPanel();
        var window = Show(panel);
        try
        {
            panel.Update(ParsedDocument.Parse(Paragraphs(60) + "\n\n## Target Here\n\n" + Paragraphs(60)), Context());

            Assert.True(panel.ScrollToAnchor("target-here"));
            Dispatcher.UIThread.RunJobs();

            var heading = Block(panel, 60);
            Assert.Equal("target-here", PreviewProperties.GetAnchorId(heading));
            Assert.Equal((60, 0.0), panel.GetTopPosition());
            Assert.False(panel.ScrollToAnchor("no-such-heading"));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ScrollToAnchor_FootnoteIds_ScrollToNoteAndBackToReference()
    {
        var panel = new PreviewPanel();
        var window = Show(panel);
        try
        {
            panel.Update(
                ParsedDocument.Parse(Paragraphs(30) + "\n\nA claim[^1] here.\n\n" + Paragraphs(60) + "\n\n[^1]: The note."),
                Context());
            var viewport = Scroller(panel).Viewport.Height;

            Assert.True(panel.ScrollToAnchor("fn:1"));
            Dispatcher.UIThread.RunJobs();
            var note = panel.GetLogicalDescendants().OfType<Control>()
                .Single(c => PreviewProperties.GetAnchorId(c) == "fn:1");
            Assert.InRange(ViewportY(note, panel), 0, viewport - 1);

            Assert.True(panel.ScrollToAnchor("fnref:1"));
            Dispatcher.UIThread.RunJobs();
            var claim = Children(panel)[30];
            Assert.Equal(30, panel.GetTopPosition().BlockIndex);
            Assert.InRange(ViewportY(claim, panel), -claim.Bounds.Height, 1);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void CtrlA_CopiesPlainTextOfWholeDocument()
    {
        var clipboard = new FakeClipboard();
        var panel = new PreviewPanel { Clipboard = clipboard };
        var window = Show(panel);
        try
        {
            var doc = ParsedDocument.Parse("# Title\n\nSome *text* here.\n\n- one\n- two\n");
            panel.Update(doc, Context());
            Dispatcher.UIThread.RunJobs();
            var paragraph = Children(panel)[1].GetSelfAndLogicalDescendants().OfType<MarkdownTextBlock>().First();
            paragraph.Focus();

            window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(PlainTextExtractor.Extract(doc), panel.GetPlainText());
            Assert.Equal([panel.GetPlainText()], clipboard.Texts);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Update_ImageInChangedBlock_ReusesDecodedBitmap()
    {
        File.Copy(Path.Combine(AppContext.BaseDirectory, "samples", "images", "sample.png"), Path.Combine(_docDir, "pic.png"));
        var panel = new PreviewPanel();
        var window = Show(panel);
        try
        {
            panel.Update(ParsedDocument.Parse("Intro.\n\n![pic](pic.png) one"), Context());
            var first = ImageIn(Children(panel)[1]);

            panel.Update(ParsedDocument.Parse("Intro.\n\n![pic](pic.png) two"), Context());
            var second = ImageIn(Children(panel)[1]);

            Assert.NotSame(first, second);
            Assert.NotNull(first.Source);
            Assert.Same(first.Source, second.Source);
        }
        finally
        {
            window.Close();
        }
    }

    private static string TextOf(Control block) =>
        string.Concat(block.GetSelfAndLogicalDescendants().OfType<TextBlock>()
            .SelectMany(t => t.Inlines ?? [])
            .Select(i => i is Run run ? run.Text : string.Empty));

    private static List<LinkTarget> LinksOf(Control block) =>
        block.GetSelfAndLogicalDescendants().OfType<MarkdownTextBlock>().SelectMany(t => t.Links.Select(l => l.Target)).ToList();

    [AvaloniaFact]
    public void Update_ReferenceDefinitionChanged_RerendersOnlyParagraphsThatUseIt()
    {
        var panel = new PreviewPanel();
        var window = Show(panel);
        try
        {
            panel.Update(ParsedDocument.Parse("Intro.\n\nSee [foo].\n\nOther.\n\n[foo]: http://a.example/"), Context());
            var before = Children(panel).ToList();

            panel.Update(ParsedDocument.Parse("Intro.\n\nSee [foo].\n\nOther.\n\n[foo]: http://b.example/"), Context());

            var after = Children(panel).ToList();
            Assert.Same(before[0], after[0]);
            Assert.NotSame(before[1], after[1]);
            Assert.Same(before[2], after[2]);
            Assert.Equal([new LinkTarget.External(new Uri("http://b.example/"))], LinksOf(Block(panel, 1)));

            panel.Update(ParsedDocument.Parse("Intro.\n\nSee [foo].\n\nOther."), Context());
            Assert.Empty(LinksOf(Block(panel, 1)));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Update_EarlierFootnoteReferenceInserted_RenumbersLaterParagraph()
    {
        var panel = new PreviewPanel();
        var window = Show(panel);
        try
        {
            panel.Update(ParsedDocument.Parse("First.\n\nLater[^b].\n\n[^b]: Note b."), Context());
            Assert.Equal("Later1.", TextOf(Block(panel, 1)));

            panel.Update(ParsedDocument.Parse("First[^a].\n\nLater[^b].\n\n[^a]: Note a.\n[^b]: Note b."), Context());

            Assert.Equal("First1.", TextOf(Block(panel, 0)));
            Assert.Equal("Later2.", TextOf(Block(panel, 1)));
            Assert.Contains(LinksOf(Block(panel, 1)), t => t == new LinkTarget.Anchor("fn:2"));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Update_DuplicateHeadingInsertedAbove_OriginalHeadingGetsSuffixedId()
    {
        var panel = new PreviewPanel();
        var window = Show(panel);
        try
        {
            var original = "# Intro\n\n" + Paragraphs(60);
            panel.Update(ParsedDocument.Parse(original), Context());

            // "Intro!" also gets the id "intro", so the unchanged original heading becomes "intro-1".
            panel.Update(ParsedDocument.Parse("# Intro!\n\nInserted.\n\n" + original), Context());

            Assert.Equal("intro", PreviewProperties.GetAnchorId(Block(panel, 0)));
            Assert.Equal("intro-1", PreviewProperties.GetAnchorId(Block(panel, 2)));
            Assert.True(panel.ScrollToAnchor("intro-1"));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal((2, 0.0), panel.GetTopPosition());
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Update_LinkCallbackChanged_RebuildsEverything()
    {
        var panel = new PreviewPanel();
        var window = Show(panel);
        try
        {
            var doc = ParsedDocument.Parse("Intro.\n\nSee [x](#y).");
            panel.Update(doc, Context());
            var before = Children(panel).ToList();
            var activated = new List<LinkTarget>();

            panel.Update(doc, new RenderContext(DocPath, activated.Add));

            Assert.All(Children(panel), c => Assert.DoesNotContain(c, before));
            var link = Block(panel, 1).GetSelfAndLogicalDescendants().OfType<MarkdownTextBlock>().Single();
            link.ActivateLinkAt(link.Links[0].Start);
            Assert.Equal([new LinkTarget.Anchor("y")], activated);
            Assert.Empty(_activated);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ReleaseAll_ClearsBlocksAndDisposesEveryBitmap()
    {
        File.Copy(Path.Combine(AppContext.BaseDirectory, "samples", "images", "sample.png"), Path.Combine(_docDir, "pic.png"));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "samples", "images", "sample.png"), Path.Combine(_docDir, "old.png"));
        var disposed = new List<Avalonia.Media.Imaging.Bitmap>();
        var panel = new PreviewPanel { ImageCache = new DecodedImageCache(ImageDecode, disposed.Add) };
        var window = Show(panel);
        try
        {
            panel.Update(ParsedDocument.Parse("![old](old.png)"), Context());
            var unused = ImageIn(Block(panel, 0)).Source;
            panel.Update(ParsedDocument.Parse("![pic](pic.png)\n\nText."), Context());
            var shown = ImageIn(Block(panel, 0)).Source;
            Assert.Empty(disposed);

            panel.ReleaseAll();

            Assert.Empty(Children(panel));
            Assert.Equal(0, panel.ImageCache.Count);
            Assert.Equal(2, disposed.Count);
            Assert.Contains(unused, disposed);
            Assert.Contains(shown, disposed);
            Assert.Equal(string.Empty, panel.GetPlainText());

            // Still usable afterwards (rebuilds from scratch).
            panel.Update(ParsedDocument.Parse("Again."), Context());
            Assert.Single(Children(panel));
        }
        finally
        {
            window.Close();
        }
    }

    private static Avalonia.Media.Imaging.Bitmap? ImageDecode(string path) => new(path);

    [AvaloniaFact]
    public void ScrollToPosition_WhileHidden_AppliedWhenShown()
    {
        var panel = new PreviewPanel();
        var window = Show(panel);
        try
        {
            panel.Update(ParsedDocument.Parse(Paragraphs(100)), Context());
            Dispatcher.UIThread.RunJobs();
            var raised = 0;
            panel.UserScrolled += (_, _) => raised++;

            panel.IsVisible = false;
            Dispatcher.UIThread.RunJobs();
            panel.ScrollToPosition(40, 0.25);
            Dispatcher.UIThread.RunJobs();
            panel.IsVisible = true;
            Dispatcher.UIThread.RunJobs();

            var (index, fraction) = panel.GetTopPosition();
            Assert.Equal(40, index);
            Assert.Equal(0.25, fraction, 0.05);
            Assert.Equal(0, raised);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ScrollToPosition_BeforeFirstLayout_AppliedWhenShown()
    {
        var panel = new PreviewPanel();
        panel.Update(ParsedDocument.Parse(Paragraphs(100)), Context());
        panel.ScrollToPosition(30, 0.5);

        var window = Show(panel);
        try
        {
            var (index, fraction) = panel.GetTopPosition();
            Assert.Equal(30, index);
            Assert.Equal(0.5, fraction, 0.05);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void CtrlA_ClipboardFails_IsTracedNotThrown()
    {
        var listener = new RecordingTraceListener();
        Trace.Listeners.Add(listener);
        var panel = new PreviewPanel { Clipboard = new FailingClipboard() };
        var window = Show(panel);
        try
        {
            panel.Update(ParsedDocument.Parse("Some text."), Context());
            Dispatcher.UIThread.RunJobs();
            panel.Focus();

            window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
            Dispatcher.UIThread.RunJobs();

            Assert.Contains(listener.Messages, m => m.Contains("clipboard", StringComparison.OrdinalIgnoreCase)
                                                   && m.Contains("no clipboard here", StringComparison.Ordinal));
        }
        finally
        {
            window.Close();
            Trace.Listeners.Remove(listener);
        }
    }

    private sealed class FailingClipboard : MDownPad.App.Services.IClipboardService
    {
        public Task SetTextAsync(string text) => Task.FromException(new InvalidOperationException("no clipboard here"));
    }

    private sealed class RecordingTraceListener : TraceListener
    {
        public List<string> Messages { get; } = [];

        public override void Write(string? message) => Messages.Add(message ?? string.Empty);

        public override void WriteLine(string? message) => Messages.Add(message ?? string.Empty);
    }

    // ---- Progressive rendering of large documents ----

    /// <summary>About 1 MB of Markdown: 3,000 paragraphs of about 330 characters.</summary>
    private static string[] LargeParagraphs(string prefix = "Paragraph") =>
        Enumerable.Range(0, 3000).Select(i => $"{prefix} {i}: " + string.Join(' ', Enumerable.Repeat("lorem", 52))).ToArray();

    private static int RenderedCount(PreviewPanel panel) => Children(panel).Count(slot => ((Decorator)slot).Child is not null);

    /// <summary>Pumps the dispatcher until the panel has rendered every block (no sleeping: the work is queued).</summary>
    private static void CompleteRender(PreviewPanel panel)
    {
        var watch = Stopwatch.StartNew();
        while (!panel.IsRenderComplete)
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(60), "Progressive rendering did not complete.");
            Dispatcher.UIThread.RunJobs();
        }
    }

    /// <summary>The first words of every block's text, in child order.</summary>
    private static List<string> BlockPrefixes(PreviewPanel panel) =>
        Children(panel).Select(slot => TextOf(((Decorator)slot).Child!).Split(':')[0]).ToList();

    [AvaloniaFact]
    public void Update_LargeDocument_FirstRenderReturnsQuicklyAndCompletesProgressively()
    {
        var panel = new PreviewPanel();
        var window = Show(panel);
        try
        {
            var paragraphs = LargeParagraphs();
            var doc = ParsedDocument.Parse(string.Join("\n\n", paragraphs));
            Assert.InRange(doc.Source.Length, 950_000, 1_100_000);
            var raised = 0;
            panel.UserScrolled += (_, _) => raised++;

            var stopwatch = Stopwatch.StartNew();
            panel.Update(doc, Context());
            panel.UpdateLayout();
            stopwatch.Stop();

            Assert.True(stopwatch.ElapsedMilliseconds < 500, $"First render took {stopwatch.ElapsedMilliseconds} ms");
            Assert.False(panel.IsRenderComplete);
            Assert.Equal(3000, Children(panel).Count);
            Assert.InRange(RenderedCount(panel), 1, 300);
            var viewport = Scroller(panel).Viewport.Height;
            Assert.All(Children(panel).Where(slot => ViewportY(slot, panel) < viewport),
                slot => Assert.NotNull(((Decorator)slot).Child));

            CompleteRender(panel);

            Assert.Equal(paragraphs.Select((_, i) => $"Paragraph {i}"), BlockPrefixes(panel));
            Assert.Equal((0, 0.0), panel.GetTopPosition());
            Assert.Equal(0, raised);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Update_DuringProgressiveRender_SupersedesOldWork()
    {
        var panel = new PreviewPanel();
        var window = Show(panel);
        try
        {
            panel.Update(ParsedDocument.Parse(string.Join("\n\n", LargeParagraphs())), Context());
            Assert.False(panel.IsRenderComplete);

            var other = LargeParagraphs("Other").Take(2000).ToArray();
            panel.Update(ParsedDocument.Parse(string.Join("\n\n", other)), Context());
            CompleteRender(panel);

            Assert.Equal(other.Select((_, i) => $"Other {i}"), BlockPrefixes(panel));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ScrollToAnchor_TargetNotYetRendered_StillScrollsToIt()
    {
        var panel = new PreviewPanel();
        var window = Show(panel);
        try
        {
            var paragraphs = LargeParagraphs().ToList();
            paragraphs.Insert(2500, "## Far Target");
            paragraphs.Insert(2800, "A late claim[^n].");
            paragraphs.Add("[^n]: The note.");
            panel.Update(ParsedDocument.Parse(string.Join("\n\n", paragraphs)), Context());
            Assert.Null(((Decorator)Children(panel)[2500]).Child);

            Assert.True(panel.ScrollToAnchor("far-target"));
            Assert.Equal((2500, 0.0), panel.GetTopPosition());
            Assert.Equal("far-target", PreviewProperties.GetAnchorId(Block(panel, 2500)));

            CompleteRender(panel);
            Assert.Equal((2500, 0.0), panel.GetTopPosition());

            Assert.True(panel.ScrollToAnchor("fnref:1"));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2800, panel.GetTopPosition().BlockIndex);
            Assert.False(panel.ScrollToAnchor("no-such-anchor"));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ScrollToPosition_TargetNotYetRendered_IsExactAndStaysPut()
    {
        var panel = new PreviewPanel();
        var window = Show(panel);
        try
        {
            panel.Update(ParsedDocument.Parse(string.Join("\n\n", LargeParagraphs())), Context());
            var raised = 0;
            panel.UserScrolled += (_, _) => raised++;

            panel.ScrollToPosition(2000, 0.5);
            var (index, fraction) = panel.GetTopPosition();
            Assert.Equal(2000, index);
            Assert.Equal(0.5, fraction, 0.05);
            Assert.NotNull(((Decorator)Children(panel)[2000]).Child);

            CompleteRender(panel);
            (index, fraction) = panel.GetTopPosition();
            Assert.Equal(2000, index);
            Assert.Equal(0.5, fraction, 0.05);
            Assert.Equal(0, raised);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ReleaseAll_DuringProgressiveRender_StopsWork()
    {
        var panel = new PreviewPanel();
        var window = Show(panel);
        try
        {
            panel.Update(ParsedDocument.Parse(string.Join("\n\n", LargeParagraphs())), Context());
            Assert.False(panel.IsRenderComplete);

            panel.ReleaseAll();
            Assert.True(panel.IsRenderComplete);
            Assert.Empty(Children(panel));

            // The old document's queued chunks must not touch the next one.
            panel.Update(ParsedDocument.Parse("Small one: a.\n\nSmall two: b."), Context());
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);
            Dispatcher.UIThread.RunJobs();

            Assert.True(panel.IsRenderComplete);
            Assert.Equal(["Small one", "Small two"], BlockPrefixes(panel));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Update_DuringProgressiveRender_ReusedPlaceholdersRenderFromTheLatestDocument()
    {
        // Every fenced block fails to render, so its error box shows its source, cut from the document by the
        // block's span: a placeholder kept from the previous document must render with the latest AST's spans.
        var panel = new PreviewPanel
        {
            Renderer = new MarkdownRenderer
            {
                BlockRendererOverride = (block, _) => block is FencedCodeBlock ? throw new InvalidOperationException("boom") : null,
            },
        };
        var window = Show(panel);
        try
        {
            var sections = Enumerable.Range(0, 400)
                .Select(i => $"Paragraph {i}: text.\n\n```\ncode {i}\n```")
                .ToList();
            panel.Update(ParsedDocument.Parse(string.Join("\n\n", sections)), Context());
            Assert.False(panel.IsRenderComplete);
            Assert.Null(((Decorator)Children(panel)[701]).Child);

            panel.Update(ParsedDocument.Parse("# Inserted at the top\n\n" + string.Join("\n\n", sections)), Context());
            CompleteRender(panel);

            for (var i = 0; i < 400; i++)
            {
                var box = Block(panel, 2 + 2 * i);
                Assert.Contains("md-error", box.Classes);
                Assert.Equal($"```\ncode {i}\n```", box.GetLogicalDescendants().OfType<SelectableTextBlock>().Last().Text);
            }
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Update_WhileHidden_DefersProgressiveWorkUntilShown()
    {
        var panel = new PreviewPanel();
        var window = Show(panel);
        try
        {
            panel.IsVisible = false;
            Dispatcher.UIThread.RunJobs();
            panel.Update(ParsedDocument.Parse(string.Join("\n\n", LargeParagraphs())), Context());
            Dispatcher.UIThread.RunJobs();

            // Nothing is built for a panel nobody sees (it would all be laid out at once when shown).
            Assert.Equal(0, RenderedCount(panel));

            panel.IsVisible = true;
            panel.UpdateLayout();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Normal);
            var viewport = Scroller(panel).Viewport.Height;
            Assert.All(Children(panel).Where(slot => ViewportY(slot, panel) < viewport),
                slot => Assert.NotNull(((Decorator)slot).Child));

            CompleteRender(panel);
            Assert.Equal(3000, RenderedCount(panel));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void UserScroll_IntoUnrenderedRegion_RendersIt()
    {
        var panel = new PreviewPanel();
        var window = Show(panel);
        try
        {
            panel.Update(ParsedDocument.Parse(string.Join("\n\n", LargeParagraphs())), Context());
            var scroller = Scroller(panel);

            scroller.Offset = scroller.Offset.WithY(scroller.Extent.Height / 2);
            panel.UpdateLayout();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Normal);

            var viewport = scroller.Viewport.Height;
            var visible = Children(panel)
                .Where(slot => ViewportY(slot, panel) is var y && y < viewport && y + slot.Bounds.Height > 0)
                .ToList();
            Assert.NotEmpty(visible);
            Assert.All(visible, slot => Assert.NotNull(((Decorator)slot).Child));
            Assert.False(panel.IsRenderComplete);
        }
        finally
        {
            window.Close();
        }
    }

    private static Image ImageIn(Control block) =>
        block.GetSelfAndLogicalDescendants().OfType<TextBlock>()
            .SelectMany(t => t.Inlines ?? [])
            .OfType<InlineUIContainer>()
            .Select(c => c.Child)
            .OfType<Image>()
            .Single();
}
