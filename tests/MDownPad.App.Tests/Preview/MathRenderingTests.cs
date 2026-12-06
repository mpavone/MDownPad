using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using CSharpMath.Avalonia;
using MDownPad.App.Preview;
using MDownPad.App.Preview.BlockRenderers;
using MDownPad.Core.Markdown;

namespace MDownPad.App.Tests.Preview;

public sealed class MathRenderingTests
{
    private static string DocPath => Path.Combine(Path.GetTempPath(), "doc.md");

    private static Control Render(string markdown)
    {
        var doc = ParsedDocument.Parse(markdown);
        var ctx = new RenderContext(DocPath, _ => { }) { Source = markdown };
        return new MarkdownRenderer().RenderBlock(doc.Ast[0], ctx);
    }

    private static IEnumerable<T> Descendants<T>(Control root) =>
        new[] { root }.Concat(root.GetLogicalDescendants()).OfType<T>();

    private static Control? InlineChild(Control paragraph, string className) =>
        Assert.IsType<MarkdownTextBlock>(paragraph).Inlines!.OfType<InlineUIContainer>()
            .Select(c => c.Child).SingleOrDefault(c => c.Classes.Contains(className));

    private static Window Show(Control content)
    {
        var window = new Window { Width = 600, Height = 400, Content = content };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    [AvaloniaFact]
    public void InlineMath_IsEmbeddedControl()
    {
        var paragraph = Render("a $x^2$ b");

        var math = Assert.IsAssignableFrom<MathView>(InlineChild(paragraph, "md-math-inline"));
        Assert.Equal("x^2", math.LaTeX);
        Assert.DoesNotContain(Descendants<Run>(paragraph), r => r.Text?.Contains("x^2") == true);
    }

    [AvaloniaFact]
    public void InlineMath_CountsAsOneCharacterForLinks()
    {
        var text = Assert.IsType<MarkdownTextBlock>(Render("$x$ [go](#target)"));

        var link = Assert.Single(text.Links);
        Assert.Equal(2, link.Start);
        Assert.Equal(2, link.Length);
    }

    [AvaloniaFact]
    public void DisplayMath_IsMathBlock()
    {
        var block = Render("$$\nE=mc^2\n$$");

        var scroller = Assert.IsType<ScrollViewer>(Assert.Single(Descendants<Control>(block), c => c.Classes.Contains("md-math-block")));
        var math = Assert.IsAssignableFrom<MathView>(scroller.Content);
        Assert.Equal("E=mc^2", math.LaTeX);
        Assert.Equal(HorizontalAlignment.Center, math.HorizontalAlignment);
        Assert.DoesNotContain(Descendants<Control>(block), c => c.Classes.Contains("md-code"));
    }

    [AvaloniaFact]
    public void DisplayMath_IsCentredInTheWindow()
    {
        var block = Render("$$\nx\n$$");
        var window = Show(block);
        try
        {
            var math = Descendants<MathView>(block).Single();
            var left = math.TranslatePoint(default, window)!.Value.X;
            var right = window.Bounds.Width - (left + math.Bounds.Width);
            Assert.True(left > 100, $"left margin {left}");
            Assert.True(Math.Abs(left - right) < 2, $"left {left}, right {right}");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData("$$\\frac{$$")]
    [InlineData("$$\n\\frac{\n$$")]
    [InlineData("a $\\frac{$ b")]
    public void BadLatex_ShowsSourceWithErrorClass(string markdown)
    {
        var root = Render(markdown);

        var error = Assert.Single(Descendants<TextBlock>(root).Concat(
                Descendants<MarkdownTextBlock>(root).SelectMany(t => t.Inlines!.OfType<InlineUIContainer>())
                    .Select(c => c.Child).OfType<TextBlock>()).Distinct(),
            t => t.Classes.Contains("md-math-error"));
        Assert.Contains("\\frac{", error.Text);
        Assert.False(string.IsNullOrWhiteSpace(ToolTip.GetTip(error) as string));
        Assert.Empty(Descendants<MathView>(root));
    }

    [AvaloniaFact]
    public void UnexpectedFailure_ShowsSourceWithErrorClass()
    {
        foreach (var control in new[]
                 {
                     MathRenderer.CreateInline("x", _ => throw new InvalidOperationException("boom")),
                     MathRenderer.CreateBlock("x", _ => throw new InvalidOperationException("boom")),
                 })
        {
            var error = Assert.IsType<TextBlock>(control);
            Assert.Contains("md-math-error", error.Classes);
            Assert.Equal("x", error.Text);
            Assert.Equal("boom", ToolTip.GetTip(error));
        }
    }

    [AvaloniaFact]
    public void DarkTheme_MathUsesThemeForeground()
    {
        var paragraph = Render("a $x^2$ b");
        var block = Render("$$\nx\n$$");
        var window = Show(new StackPanel { Children = { paragraph, block } });
        try
        {
            Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
            Dispatcher.UIThread.RunJobs();

            var textColor = Assert.IsAssignableFrom<ISolidColorBrush>(((TextBlock)paragraph).Foreground).Color;
            Assert.NotEqual(Colors.Black, textColor);
            Assert.Equal(textColor, Assert.IsAssignableFrom<MathView>(InlineChild(paragraph, "md-math-inline")).TextColor);
            Assert.Equal(textColor, Descendants<MathView>(block).Single().TextColor);

            Application.Current.RequestedThemeVariant = ThemeVariant.Light;
            Dispatcher.UIThread.RunJobs();

            var lightColor = Assert.IsAssignableFrom<ISolidColorBrush>(((TextBlock)paragraph).Foreground).Color;
            Assert.NotEqual(textColor, lightColor);
            Assert.Equal(lightColor, Descendants<MathView>(block).Single().TextColor);
        }
        finally
        {
            Application.Current!.RequestedThemeVariant = ThemeVariant.Default;
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Math_FollowsPreviewZoom()
    {
        var panel = new PreviewPanel();
        var window = Show(panel);
        try
        {
            panel.Update(ParsedDocument.Parse("a $x$ b"), new RenderContext(DocPath, _ => { }));
            Dispatcher.UIThread.RunJobs();
            panel.FontScale = 2;
            Dispatcher.UIThread.RunJobs();

            var math = panel.GetLogicalDescendants().OfType<MarkdownTextBlock>()
                .SelectMany(t => t.Inlines!.OfType<InlineUIContainer>()).Select(c => c.Child).OfType<MathView>().Single();
            Assert.Equal(PreviewPanel.BaseFontSize * 2, math.FontSize);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void CopyRenderedText_ContainsLatexSource()
    {
        var panel = new PreviewPanel();
        var window = Show(panel);
        try
        {
            panel.Update(ParsedDocument.Parse("a $x^2$ b\n\n$$\nE=mc^2\n$$\n"), new RenderContext(DocPath, _ => { }));
            Dispatcher.UIThread.RunJobs();

            var text = panel.GetPlainText();
            Assert.Contains("a $x^2$ b", text);
            Assert.Contains("$$\nE=mc^2\n$$", text);
        }
        finally
        {
            window.Close();
        }
    }
}
