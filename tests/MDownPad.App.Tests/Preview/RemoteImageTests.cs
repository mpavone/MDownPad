using System.Diagnostics;
using System.Net;
using System.Text;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MDownPad.App.Preview;
using MDownPad.Core.Markdown;
using MDownPad.Core.RemoteImages;
using MDownPad.Core.Tests.Fakes;

namespace MDownPad.App.Tests.Preview;

/// <summary>Remote images in the preview: placeholders per state, downloads on request, incremental re-rendering.</summary>
public sealed class RemoteImageTests : IDisposable
{
    private const string UrlA = "https://example.com/a.png";
    private const string UrlB = "https://example.com/b.png";

    private readonly string _dir = Directory.CreateTempSubdirectory("mdownpad-remote-images-").FullName;
    private readonly byte[] _png;
    private readonly Dictionary<string, byte[]> _bodies = [];
    private readonly Dictionary<string, TaskCompletionSource> _gates = [];
    private readonly FakeHttpHandler _handler;
    private readonly RemoteImageService _service;
    private readonly List<Window> _windows = [];

    public RemoteImageTests()
    {
        var pngPath = Path.Combine(_dir, "dot.png");
        RendererStructureTests.WritePng(pngPath, 2, 2);
        _png = File.ReadAllBytes(pngPath);
        _handler = new FakeHttpHandler(RespondAsync);
        _service = new RemoteImageService(
            new RemoteImageCache(Path.Combine(_dir, "cache"), new RemoteImageFetcher(_handler)));
    }

    public void Dispose()
    {
        foreach (var gate in _gates.Values)
        {
            gate.TrySetResult();
        }

        foreach (var window in _windows)
        {
            window.Close();
        }

        // Downloads run on the thread pool and write into _dir: let them end before deleting it.
        var watch = Stopwatch.StartNew();
        while ((_service.GetState(UrlA, out _) == RemoteImageState.Loading
                || _service.GetState(UrlB, out _) == RemoteImageState.Loading)
               && watch.Elapsed < TimeSpan.FromSeconds(5))
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }

        DeleteDirectory(_dir);
    }

    /// <summary>Deletes <paramref name="path"/>, retrying while a background cache write or invalidation ends.</summary>
    internal static void DeleteDirectory(string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Delete(path, recursive: true);
                return;
            }
            catch (IOException) when (attempt < 20)
            {
                Thread.Sleep(50);
            }
        }
    }

    [AvaloniaFact]
    public void NotAllowed_ShowsV1Placeholder_AndMakesNoRequest()
    {
        var panel = Show();

        panel.Update(ParsedDocument.Parse($"![alt]({UrlA})"), Context(allowed: false));
        Pump(TimeSpan.FromMilliseconds(100));

        Assert.Equal($"[image: alt] {UrlA}", TextOf(Block(panel, 0)));
        Assert.Equal(0, _handler.RequestCount);
        Assert.Equal(RemoteImageState.NotRequested, _service.GetState(UrlA, out _));
    }

    [AvaloniaFact]
    public void Allowed_ShowsLoading_ThenImage()
    {
        var gate = Gate(UrlA);
        var panel = Show();
        var markdown = $"![alt]({UrlA})";

        panel.Update(ParsedDocument.Parse(markdown), Context());
        Assert.Equal("[image: alt] loading…", TextOf(Block(panel, 0)));

        gate.SetResult();
        WaitUntil(() => _service.GetState(UrlA, out _) == RemoteImageState.Ready);
        panel.Update(ParsedDocument.Parse(markdown), Context());

        Assert.Contains("md-image", ImageIn(Block(panel, 0)).Classes);
        Assert.Equal(1, _handler.RequestCount);
    }

    [AvaloniaFact]
    public void Allowed_HtmlBody_ShowsNotAnImage()
    {
        _bodies[UrlA] = Encoding.UTF8.GetBytes("<!DOCTYPE html><html><body>Captive portal</body></html>");
        var panel = Show();
        var markdown = $"![alt]({UrlA})";

        panel.Update(ParsedDocument.Parse(markdown), Context());
        WaitUntil(() => _service.GetState(UrlA, out _) != RemoteImageState.Loading);
        panel.Update(ParsedDocument.Parse(markdown), Context());

        Assert.Equal($"[image: alt] {UrlA} — not loaded: not an image", TextOf(Block(panel, 0)));
        Assert.Equal(RemoteImageState.Failed, _service.GetState(UrlA, out var reason));
        Assert.Equal("not an image", reason);
        Assert.Empty(ImagesIn(Block(panel, 0)));
    }

    [AvaloniaFact]
    public void Allowed_SameUrlInTwoBlocks_OneRequest_BothShowImage()
    {
        var panel = Show();
        var markdown = $"![one]({UrlA})\n\nBetween.\n\n![two]({UrlA})";

        panel.Update(ParsedDocument.Parse(markdown), Context());
        WaitUntil(() => _service.GetState(UrlA, out _) == RemoteImageState.Ready);
        panel.Update(ParsedDocument.Parse(markdown), Context());

        Assert.Single(ImagesIn(Block(panel, 0)));
        Assert.Single(ImagesIn(Block(panel, 2)));
        Assert.Equal(1, _handler.RequestCount);
    }

    [AvaloniaFact]
    public void DownloadCompletes_OnlyBlocksWithThatImageRebuild()
    {
        var gateA = Gate(UrlA);
        Gate(UrlB); // never completes during the test
        var panel = Show();
        var markdown = $"![a]({UrlA})\n\nPlain text.\n\n![b]({UrlB})";
        panel.Update(ParsedDocument.Parse(markdown), Context());
        var before = Enumerable.Range(0, 3).Select(i => Block(panel, i)).ToList();

        gateA.SetResult();
        WaitUntil(() => _service.GetState(UrlA, out _) == RemoteImageState.Ready);
        panel.Update(ParsedDocument.Parse(markdown), Context());

        Assert.NotSame(before[0], Block(panel, 0));
        Assert.Single(ImagesIn(Block(panel, 0)));
        Assert.Same(before[1], Block(panel, 1));
        Assert.Same(before[2], Block(panel, 2));
        Assert.Equal("[image: b] loading…", TextOf(Block(panel, 2)));
    }

    [AvaloniaFact]
    public void PanelReleasedDuringDownload_NoException()
    {
        var gate = Gate(UrlA);
        var panel = Show();
        var changed = new List<string>();
        _service.Changed += changed.Add;
        panel.Update(ParsedDocument.Parse($"![alt]({UrlA})"), Context());

        panel.ReleaseAll();
        _windows[0].Close();
        gate.SetResult();
        WaitUntil(() => _service.GetState(UrlA, out _) == RemoteImageState.Ready);

        Assert.Equal([UrlA], changed);
        Assert.Empty(Children(panel));
    }

    [AvaloniaFact]
    public void AllowedFlagChange_RebuildsEveryBlock()
    {
        var panel = Show();
        var doc = ParsedDocument.Parse($"Plain text.\n\n![alt]({UrlA})");
        panel.Update(doc, Context(allowed: false));
        var plain = Block(panel, 0);

        panel.Update(doc, Context());

        Assert.NotSame(plain, Block(panel, 0));
        Assert.Equal("[image: alt] loading…", TextOf(Block(panel, 1)));
    }

    [AvaloniaFact]
    public void ForgetFailures_FailedUrlIsRequestedAgain()
    {
        _bodies[UrlA] = Encoding.UTF8.GetBytes("<html></html>");
        var panel = Show();
        panel.Update(ParsedDocument.Parse($"![alt]({UrlA})"), Context());
        WaitUntil(() => _service.GetState(UrlA, out _) == RemoteImageState.Ready);
        panel.Update(ParsedDocument.Parse($"![alt]({UrlA}) "), Context());
        Assert.Equal(RemoteImageState.Failed, _service.GetState(UrlA, out _));

        _service.ForgetFailures([UrlA]);

        Assert.Equal(RemoteImageState.NotRequested, _service.GetState(UrlA, out _));
        _service.Request(UrlA);
        WaitUntil(() => _service.GetState(UrlA, out _) == RemoteImageState.Ready);
        Assert.Equal(2, _handler.RequestCount);
    }

    [AvaloniaFact]
    public void ReadyFileDeleted_BlockReRendered_DownloadsAgain_NotFailed()
    {
        var panel = Show();
        panel.Update(ParsedDocument.Parse($"![alt]({UrlA})"), Context());
        WaitUntil(() => _service.GetState(UrlA, out _) == RemoteImageState.Ready);
        panel.Update(ParsedDocument.Parse($"![alt]({UrlA})"), Context());
        Assert.Single(ImagesIn(Block(panel, 0)));
        _service.GetState(UrlA, out var file);

        File.Delete(file!); // evicted by the cache cap or a cache cleaner
        panel.Update(ParsedDocument.Parse($"![alt]({UrlA}) edited"), Context());

        Assert.NotEqual(RemoteImageState.Failed, _service.GetState(UrlA, out _));
        WaitUntil(() => _service.GetState(UrlA, out _) == RemoteImageState.Ready);
        panel.Update(ParsedDocument.Parse($"![alt]({UrlA}) edited"), Context());
        Assert.Single(ImagesIn(Block(panel, 0)));
        Assert.Equal(2, _handler.RequestCount);
    }

    [AvaloniaFact]
    public void ReadyFileDeletedAgain_NoSecondRefetch_FailsCacheFull_UntilForgotten()
    {
        var panel = Show();
        panel.Update(ParsedDocument.Parse($"![alt]({UrlA})"), Context());
        WaitUntil(() => _service.GetState(UrlA, out _) == RemoteImageState.Ready);
        _service.GetState(UrlA, out var file);
        File.Delete(file!);
        panel.Update(ParsedDocument.Parse($"![alt]({UrlA}) one"), Context());
        WaitUntil(() => _service.GetState(UrlA, out _) == RemoteImageState.Ready);
        _service.GetState(UrlA, out file);
        File.Delete(file!);

        panel.Update(ParsedDocument.Parse($"![alt]({UrlA}) two"), Context());

        Assert.Equal(RemoteImageState.Failed, _service.GetState(UrlA, out var reason));
        Assert.Equal("cache full", reason);
        Assert.Equal(2, _handler.RequestCount);

        _service.ForgetFailures([UrlA]);
        panel.Update(ParsedDocument.Parse($"![alt]({UrlA}) three"), Context());
        Assert.NotEqual(RemoteImageState.Failed, _service.GetState(UrlA, out _));
    }

    [AvaloniaFact]
    public void Download_RunsOffTheUiThread()
    {
        bool? onUiThread = null;
        var handler = new FakeHttpHandler((_, _) =>
        {
            onUiThread = Dispatcher.UIThread.CheckAccess();
            return Task.FromResult(FakeHttpHandler.Ok(_png));
        });
        var service = new RemoteImageService(
            new RemoteImageCache(Path.Combine(_dir, "thread-cache"), new RemoteImageFetcher(handler)));

        service.Request(UrlA);
        WaitUntil(() => service.GetState(UrlA, out _) == RemoteImageState.Ready);

        Assert.False(onUiThread);
    }

    [AvaloniaFact]
    public void Allowed_OverPixelLimit_ShowsTooLarge()
    {
        var huge = Path.Combine(_dir, "huge.png");
        RendererStructureTests.WritePng(huge, 20_000, 20_000, rowsOfData: 1);
        _bodies[UrlA] = File.ReadAllBytes(huge);

        Assert.Equal($"[image: alt] {UrlA} — not loaded: too large", LoadAndRender($"![alt]({UrlA})"));
    }

    [AvaloniaFact]
    public void Allowed_ImageFormatSkiaCannotDecode_ShowsUnsupportedFormat()
    {
        // A TIFF header (little-endian): a recognisable image that Skia has no codec for.
        _bodies[UrlA] = [(byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

        Assert.Equal($"[image: alt] {UrlA} — not loaded: unsupported format", LoadAndRender($"![alt]({UrlA})"));
    }

    /// <summary>Renders, waits for the download, renders again; the text of the first block.</summary>
    private string LoadAndRender(string markdown)
    {
        var panel = Show();
        panel.Update(ParsedDocument.Parse(markdown), Context());
        WaitUntil(() => _service.GetState(UrlA, out _) != RemoteImageState.Loading);
        panel.Update(ParsedDocument.Parse(markdown), Context());
        return TextOf(Block(panel, 0));
    }

    // ---- helpers ----

    private async Task<HttpResponseMessage> RespondAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var url = request.RequestUri!.ToString();
        if (_gates.TryGetValue(url, out var gate))
        {
            await gate.Task;
        }

        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(_bodies.TryGetValue(url, out var body) ? body : _png),
        };
    }

    private TaskCompletionSource Gate(string url)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _gates[url] = gate;
        return gate;
    }

    private RenderContext Context(bool allowed = true) =>
        new(Path.Combine(_dir, "doc.md"), _ => { }) { RemoteImagesAllowed = allowed, RemoteImages = _service };

    private PreviewPanel Show()
    {
        var panel = new PreviewPanel();
        var window = new Window { Width = 600, Height = 400, Content = panel };
        _windows.Add(window);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return panel;
    }

    private static Controls Children(PreviewPanel panel) =>
        panel.GetVisualDescendants().OfType<StackPanel>().First(p => p.Classes.Contains("md-preview-blocks")).Children;

    private static Control Block(PreviewPanel panel, int index) => ((Decorator)Children(panel)[index]).Child!;

    private static string TextOf(Control block) =>
        string.Concat(block.GetSelfAndLogicalDescendants().OfType<TextBlock>()
            .SelectMany(t => t.Inlines ?? [])
            .Select(i => i is Run run ? run.Text : string.Empty));

    private static List<Image> ImagesIn(Control block) =>
        block.GetSelfAndLogicalDescendants().OfType<TextBlock>()
            .SelectMany(t => t.Inlines ?? [])
            .OfType<InlineUIContainer>()
            .Select(c => c.Child)
            .OfType<Image>()
            .ToList();

    private static Image ImageIn(Control block) => Assert.Single(ImagesIn(block));

    private static void WaitUntil(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), "Timed out waiting for the condition.");
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
    }

    private static void Pump(TimeSpan duration)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < duration)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
    }
}
