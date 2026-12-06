using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Markdig.Syntax;
using MDownPad.App.Preview;
using MDownPad.Core.Markdown;

namespace MDownPad.App.Tests.Preview;

public sealed class RendererStructureTests : IDisposable
{
    private readonly string _docDir = Directory.CreateTempSubdirectory("mdownpad-render-structure-").FullName;
    private readonly List<LinkTarget> _activated = [];

    private string DocPath => Path.Combine(_docDir, "doc.md");

    public void Dispose() => Directory.Delete(_docDir, recursive: true);

    private List<Control> RenderAll(string markdown, string? docPath = null)
    {
        var doc = ParsedDocument.Parse(markdown);
        var ctx = new RenderContext(docPath ?? DocPath, _activated.Add) { Source = markdown };
        var renderer = new MarkdownRenderer();
        return doc.Ast.Select(block => renderer.RenderBlock(block, ctx)).ToList();
    }

    private Control Render(string markdown) => RenderAll(markdown)[0];

    private static IEnumerable<T> Descendants<T>(Control root) =>
        new[] { root }.Concat(root.GetLogicalDescendants()).OfType<T>();

    private static IEnumerable<Control> WithClass(Control root, string className) =>
        Descendants<Control>(root).Where(c => c.Classes.Contains(className));

    private static string TextOf(TextBlock block) =>
        block.Inlines is { Count: > 0 } inlines
            ? string.Concat(inlines.Select(i => i switch
            {
                Run run => run.Text,
                LineBreak => "\n",
                _ => string.Empty,
            }))
            : block.Text ?? string.Empty;

    /// <summary>The markers of the direct item rows of a <c>md-list</c>.</summary>
    private static List<string?> Markers(Control list) =>
        ((Panel)list).Children
            .Select(item => ((Grid)item).Children.OfType<TextBlock>().SingleOrDefault(t => t.Classes.Contains("md-list-marker"))?.Text)
            .ToList();

    [AvaloniaFact]
    public void BulletList_NestedMarkersByDepth()
    {
        var control = Render("- one\n  - two\n    - three\n      - four\n- five\n");

        Assert.Contains("md-list", control.Classes);
        Assert.Contains("md-block", control.Classes);
        Assert.Equal(["•", "•"], Markers(control));
        var lists = WithClass(control, "md-list").ToList();
        Assert.Equal(4, lists.Count);
        Assert.Equal(["◦"], Markers(lists[1]));
        Assert.Equal(["▪"], Markers(lists[2]));
        Assert.Equal(["•"], Markers(lists[3]));
        var first = Assert.IsType<MarkdownTextBlock>(
            Descendants<MarkdownTextBlock>(((Panel)control).Children[0]).First());
        Assert.Equal("one", TextOf(first));
    }

    [AvaloniaFact]
    public void OrderedList_HonorsStartNumber()
    {
        Assert.Equal(["7.", "8.", "9."], Markers(Render("7. a\n8. b\n9. c\n")));
        Assert.Equal(["1)", "2)"], Markers(Render("1) a\n1) b\n")));
    }

    [AvaloniaFact]
    public void TaskList_ShowsDisabledCheckBoxes()
    {
        var control = Render("- [ ] todo\n- [x] done\n- plain\n");

        var boxes = Descendants<CheckBox>(control).ToList();
        Assert.Equal(2, boxes.Count);
        Assert.All(boxes, b => Assert.False(b.IsEnabled));
        Assert.False(boxes[0].IsChecked);
        Assert.True(boxes[1].IsChecked);
        Assert.Equal([null, null, "•"], Markers(control));
        var texts = Descendants<MarkdownTextBlock>(control).Select(TextOf).ToList();
        Assert.Equal(["todo", "done", "plain"], texts);
    }

    [AvaloniaFact]
    public void Table_GridHasHeaderAndAlignment()
    {
        var control = Render("|a|b|\n|:-|-:|\n|1|2|\n");

        Assert.Contains("md-table", control.Classes);
        Assert.IsType<ScrollViewer>(control);
        var grid = Assert.Single(Descendants<Grid>(control));
        Assert.Equal(2, grid.ColumnDefinitions.Count);
        Assert.Equal(2, grid.RowDefinitions.Count);

        var cells = grid.Children.Cast<Control>().ToList();
        Assert.Equal(4, cells.Count);
        var header = cells.Where(c => c.Classes.Contains("md-table-header")).ToList();
        Assert.Equal(2, header.Count);
        Assert.All(header, c => Assert.Equal(0, Grid.GetRow(c)));

        TextBlock Cell(int row, int column) =>
            Assert.Single(Descendants<MarkdownTextBlock>(cells.Single(c => Grid.GetRow(c) == row && Grid.GetColumn(c) == column)));

        Assert.Equal("a", TextOf(Cell(0, 0)));
        Assert.Equal("2", TextOf(Cell(1, 1)));
        Assert.Equal(TextAlignment.Left, Cell(1, 0).TextAlignment);
        Assert.Equal(TextAlignment.Right, Cell(0, 1).TextAlignment);
        Assert.Equal(TextAlignment.Right, Cell(1, 1).TextAlignment);
    }

    [AvaloniaFact]
    public void Table_TenThousandColumns_RendersWithoutThrowing()
    {
        const int columns = 10_000;
        var builder = new StringBuilder();
        builder.Append('|').AppendJoin('|', Enumerable.Range(0, columns).Select(i => "h" + i)).Append("|\n");
        builder.Append('|').AppendJoin('|', Enumerable.Repeat("-", columns)).Append("|\n");
        builder.Append('|').AppendJoin('|', Enumerable.Range(0, columns).Select(i => "v" + i)).Append("|\n");

        var stopwatch = Stopwatch.StartNew();
        var control = Render(builder.ToString());
        stopwatch.Stop();

        Assert.Contains("md-table", control.Classes);
        Assert.Equal(columns, Assert.Single(Descendants<Grid>(control)).ColumnDefinitions.Count);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5), $"took {stopwatch.Elapsed}");
    }

    private static Control? InlineChild(Control paragraph) =>
        Assert.IsType<MarkdownTextBlock>(paragraph).Inlines!.OfType<InlineUIContainer>().SingleOrDefault()?.Child;

    [AvaloniaFact]
    public void Image_LocalPng_Rendered()
    {
        WritePng(Path.Combine(_docDir, "img", "dot.png"), 2, 2);

        var paragraph = Render("before ![a dot](img/dot.png) after");

        var image = Assert.IsType<Image>(InlineChild(paragraph));
        Assert.Contains("md-image", image.Classes);
        var bitmap = Assert.IsType<Bitmap>(image.Source);
        Assert.Equal(2, bitmap.PixelSize.Width);
        Assert.Equal("before  after", TextOf((TextBlock)paragraph));
    }

    [AvaloniaFact]
    public void Image_InlineContainer_KeepsLinkOffsetsAfterIt()
    {
        WritePng(Path.Combine(_docDir, "dot.png"), 2, 2);

        var text = Assert.IsType<MarkdownTextBlock>(Render("![x](dot.png) [go](#target)"));

        var link = Assert.Single(text.Links);
        // The embedded image occupies one position in the text layout, followed by the space.
        Assert.Equal(2, link.Start);
        Assert.Equal(2, link.Length);
        // Same layout length as with a one-character stand-in for the image.
        var reference = Assert.IsType<MarkdownTextBlock>(Render("x [go](#target)"));
        text.Measure(Size.Infinity);
        reference.Measure(Size.Infinity);
        Assert.Equal(
            reference.TextLayout.TextLines.Sum(line => line.Length),
            text.TextLayout.TextLines.Sum(line => line.Length));
    }

    [AvaloniaFact]
    public void Image_Invalid_ShowsPlaceholder()
    {
        File.WriteAllText(Path.Combine(_docDir, "x.png"), "this is not an image");

        foreach (var markdown in new[] { "![bad](x.png)", "![gone](missing.png)" })
        {
            var paragraph = Render(markdown);

            Assert.Null(InlineChild(paragraph));
            var placeholder = Assert.Single(((TextBlock)paragraph).Inlines!.OfType<Run>(), r => r.Classes.Contains("md-image-placeholder"));
            var url = markdown[(markdown.IndexOf('(') + 1)..^1];
            var alt = markdown[2..markdown.IndexOf(']')];
            Assert.Equal($"[image: {alt}] {url}", placeholder.Text);
        }
    }

    [AvaloniaFact]
    public void Image_Huge_DecodedToBoundedWidth()
    {
        WritePng(Path.Combine(_docDir, "wide.png"), 6000, 10);

        var image = Assert.IsType<Image>(InlineChild(Render("![wide](wide.png)")));

        var bitmap = Assert.IsType<Bitmap>(image.Source);
        Assert.InRange(bitmap.PixelSize.Width, 1, 2048);
    }

    [AvaloniaFact]
    public void Image_WiderThanView_ShrinksToAvailableWidth()
    {
        WritePng(Path.Combine(_docDir, "banner.png"), 1500, 4);
        var paragraph = Render("![banner](banner.png)");
        var image = Assert.IsType<Image>(InlineChild(paragraph));
        var window = new Window { Width = 400, Height = 300, Content = paragraph };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.InRange(image.Bounds.Width, 1, paragraph.Bounds.Width);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Image_TooManyPixels_ShowsPlaceholder()
    {
        // A 20000×20000 PNG would need a 1.6 GB intermediate bitmap (PNG cannot be decoded at a reduced scale).
        // Only the first row of pixel data is written: the header alone must be enough to refuse it.
        WritePng(Path.Combine(_docDir, "huge.png"), 20_000, 20_000, rowsOfData: 1);

        var paragraph = Render("![huge](huge.png)");

        Assert.Null(InlineChild(paragraph));
        Assert.Contains(((TextBlock)paragraph).Inlines!.OfType<Run>(), r => r.Classes.Contains("md-image-placeholder"));
    }

    [AvaloniaFact]
    public void Image_Remote_ShowsPlaceholderWithUrl()
    {
        var paragraph = Render("![logo](https://example.com/logo.png)");

        Assert.Null(InlineChild(paragraph));
        var placeholder = Assert.Single(((TextBlock)paragraph).Inlines!.OfType<Run>(), r => r.Classes.Contains("md-image-placeholder"));
        Assert.Equal("[image: logo] https://example.com/logo.png", placeholder.Text);
    }

    [AvaloniaFact]
    public void Footnotes_RenderedAtEndWithBackLinks()
    {
        var controls = RenderAll("Claim[^n] and again[^n].\n\n[^n]: The note.\n\nAfter.\n");

        var paragraph = Assert.IsType<MarkdownTextBlock>(controls[0]);
        Assert.Equal("Claim1 and again1.", TextOf(paragraph));
        var reference = Assert.IsType<Run>(paragraph.Inlines!.OfType<Run>().First(r => r.Text == "1"));
        Assert.Equal(BaselineAlignment.Superscript, reference.BaselineAlignment);
        Assert.Contains("md-link", reference.Classes);
        Assert.Equal(2, paragraph.Links.Count);
        Assert.True(paragraph.ActivateLinkAt("Claim".Length));
        Assert.Equal(new LinkTarget.Anchor("fn:1"), _activated[^1]);
        var refAnchors = paragraph.Inlines!.OfType<InlineUIContainer>()
            .Select(c => PreviewProperties.GetAnchorId(c.Child!)).ToList();
        Assert.Equal(["fnref:1", "fnref:2"], refAnchors);

        var footnotes = controls[^1];
        Assert.Contains("md-footnotes", footnotes.Classes);
        Assert.Contains("md-block", footnotes.Classes);
        Assert.Single(WithClass(footnotes, "md-footnotes-separator"));
        var item = Assert.Single(Descendants<Control>(footnotes), c => PreviewProperties.GetAnchorId(c) == "fn:1");
        Assert.Contains("1.", Descendants<TextBlock>(item).Select(t => t.Text));
        var note = Assert.Single(Descendants<MarkdownTextBlock>(item));
        Assert.Equal("The note. ↩ ↩", TextOf(note));
        Assert.Equal(2, note.Links.Count);
        Assert.True(note.ActivateLinkAt(TextOf(note).IndexOf('↩')));
        Assert.Equal(new LinkTarget.Anchor("fnref:1"), _activated[^1]);
        Assert.True(note.ActivateLinkAt(TextOf(note).LastIndexOf('↩')));
        Assert.Equal(new LinkTarget.Anchor("fnref:2"), _activated[^1]);
    }

    [AvaloniaFact]
    public void DefinitionList_TermBoldDefinitionIndented()
    {
        var control = Render("Term\n:   The definition.\n");

        Assert.Contains("md-deflist", control.Classes);
        var term = Assert.IsType<MarkdownTextBlock>(Assert.Single(WithClass(control, "md-deflist-term")));
        Assert.Equal("Term", TextOf(term));
        Assert.Equal(FontWeight.Bold, term.FontWeight);
        var definition = Assert.IsType<Border>(Assert.Single(WithClass(control, "md-deflist-definition")));
        Assert.True(definition.Padding.Left > 0);
        Assert.Equal("The definition.", TextOf(Assert.Single(Descendants<MarkdownTextBlock>(definition))));
    }

    [AvaloniaFact]
    public void FrontMatter_ShownAsMonospaceBox()
    {
        var control = Render("---\ntitle: Hello\ntags: [a]\n---\n\nBody\n");

        Assert.Contains("md-frontmatter", control.Classes);
        Assert.DoesNotContain("md-code", control.Classes);
        Assert.Equal(typeof(Markdig.Extensions.Yaml.YamlFrontMatterBlock), control.Tag);
        var text = Assert.Single(Descendants<SelectableTextBlock>(control));
        Assert.Equal("title: Hello\ntags: [a]", text.Text);
        Assert.Equal(MarkdownRenderer.MonospaceFont, text.FontFamily);
    }

    [AvaloniaFact]
    public void LinkReferenceDefinitions_RenderNothingButKeepIndices()
    {
        var markdown = "[x]: https://example.com\n\nText [x].\n";
        var doc = ParsedDocument.Parse(markdown);
        var controls = RenderAll(markdown);

        Assert.Equal(doc.Blocks.Count, controls.Count);
        var group = Assert.Single(controls, c => Equals(c.Tag, typeof(LinkReferenceDefinitionGroup)));
        Assert.IsType<Panel>(group);
        Assert.Contains("md-block", group.Classes);
        Assert.Equal(0, group.Height);
        Assert.Equal(default, group.Margin);
    }

    [AvaloniaFact]
    public void Render_NestingBeyond32_FallsBackToPlainText()
    {
        var markdown = new string('>', 40) + " deep\n";

        var control = Render(markdown);

        Assert.Empty(WithClass(control, "md-error"));
        var quotes = WithClass(control, "md-quote").Count();
        Assert.Equal(33, quotes);
        var fallback = Assert.Single(Descendants<MarkdownTextBlock>(control));
        Assert.Contains("md-paragraph", fallback.Classes);
        Assert.Equal(new string('>', 7) + " deep", fallback.Text);
    }

    [AvaloniaFact]
    public void AllElementsSample_RendersWithoutErrorBoxes()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "samples", "all-elements.md");
        var markdown = File.ReadAllText(path);
        var doc = ParsedDocument.Parse(markdown);

        var controls = RenderAll(markdown, path);

        Assert.Null(doc.ParseWarning);
        Assert.Equal(doc.Blocks.Count, controls.Count);
        Assert.All(controls, c => Assert.Empty(WithClass(c, "md-error")));
        foreach (var className in new[]
                 {
                     "md-h1", "md-h6", "md-paragraph", "md-list", "md-quote", "md-code", "md-table", "md-hr",
                     "md-html", "md-footnotes", "md-deflist", "md-frontmatter", "md-image", "md-image-placeholder",
                 })
        {
            Assert.True(
                controls.Any(c => WithClass(c, className).Any()
                    || Descendants<TextBlock>(c).Any(t => t.Inlines?.Any(i => i.Classes.Contains(className)
                        || (i as InlineUIContainer)?.Child?.Classes.Contains(className) == true) == true)),
                $"sample has no {className}");
        }

        Assert.Contains(controls, c => Descendants<CheckBox>(c).Any());

        // Lays out with the app styles applied.
        var panel = new StackPanel();
        panel.Children.AddRange(controls);
        var window = new Window { Width = 800, Height = 600, Content = new ScrollViewer { Content = panel } };
        try
        {
            window.Show();
            Assert.True(panel.Bounds.Height > 0);
            var image = controls.SelectMany(Descendants<TextBlock>)
                .SelectMany(t => t.Inlines?.OfType<InlineUIContainer>() ?? [])
                .Select(c => c.Child).OfType<Image>().Single();
            Assert.True(image.Bounds.Width > 0);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// Writes an RGB PNG of the given size (solid grey), without any imaging library. With
    /// <paramref name="rowsOfData"/> only that many rows of pixel data are written (a truncated image).
    /// </summary>
    internal static void WritePng(string path, int width, int height, int? rowsOfData = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var rows = rowsOfData ?? height;
        var raw = new byte[rows * (1 + width * 3)];
        for (var y = 0; y < rows; y++)
        {
            Array.Fill(raw, (byte)0x80, y * (1 + width * 3) + 1, width * 3);
        }

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            zlib.Write(raw);
        }

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8; // bit depth
        header[9] = 2; // colour type RGB

        using var file = File.Create(path);
        file.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        WriteChunk(file, "IHDR", header);
        WriteChunk(file, "IDAT", compressed.ToArray());
        WriteChunk(file, "IEND", []);
    }

    private static void WriteChunk(Stream stream, string type, byte[] data)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buffer, data.Length);
        stream.Write(buffer);
        var typeBytes = Encoding.ASCII.GetBytes(type);
        stream.Write(typeBytes);
        stream.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(buffer, Crc32(typeBytes.Concat(data)));
        stream.Write(buffer);
    }

    private static uint Crc32(IEnumerable<byte> bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return ~crc;
    }
}
