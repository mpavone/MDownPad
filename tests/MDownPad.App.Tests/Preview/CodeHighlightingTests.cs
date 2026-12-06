using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using AvaloniaEdit.Highlighting;
using MDownPad.App.Preview;
using MDownPad.Core.Markdown;

namespace MDownPad.App.Tests.Preview;

public sealed class CodeHighlightingTests
{
    private static Control Render(string markdown)
    {
        var doc = ParsedDocument.Parse(markdown);
        var ctx = new RenderContext(Path.Combine(Path.GetTempPath(), "doc.md"), _ => { }) { Source = markdown };
        return new MarkdownRenderer().RenderBlock(doc.Ast[0], ctx);
    }

    private static SelectableTextBlock CodeText(Control root) =>
        Assert.Single(new[] { root }.Concat(root.GetLogicalDescendants()).OfType<SelectableTextBlock>());

    private static List<Run> Runs(Control root) =>
        (CodeText(root).Inlines ?? []).OfType<Run>().ToList();

    private static Run RunWith(Control root, string text) =>
        Assert.Single(Runs(root), r => r.Text == text);

    [Fact]
    public void Tokenize_DefinitionLookupThrows_ReturnsNull()
    {
        var tokens = AvaloniaEditTokenizer.Instance.Tokenize(
            "cs", "var x;", _ => throw new InvalidOperationException("bad xshd"));

        Assert.Null(tokens);
    }

    [AvaloniaFact]
    public void CSharpBlock_HasKeywordAndStringRuns()
    {
        var block = Render("```cs\nvar s = \"x\"; // c\n```");

        Assert.Contains("md-tok-keyword", RunWith(block, "var").Classes);
        Assert.Contains("md-tok-string", RunWith(block, "\"x\"").Classes);
        Assert.Contains("md-tok-comment", RunWith(block, "// c").Classes);
    }

    [AvaloniaFact]
    public void ShellBlock_CommentAndString()
    {
        var block = Render("```bash\n# note\necho \"hi\"\nif true; then\nfi\n```");

        Assert.Contains("md-tok-comment", RunWith(block, "# note").Classes);
        Assert.Contains("md-tok-string", RunWith(block, "\"hi\"").Classes);
        Assert.Contains("md-tok-keyword", RunWith(block, "if").Classes);
    }

    [AvaloniaFact]
    public void YamlBlock_KeyHighlighted()
    {
        var block = Render("```yaml\nname: mdownpad\n# c\ncount: 3\n```");

        Assert.Contains(Runs(block), r => r.Classes.Contains("md-tok-keyword") && r.Text!.StartsWith("name:"));
        Assert.Contains("md-tok-comment", RunWith(block, "# c").Classes);
    }

    [AvaloniaFact]
    public void UnknownLanguage_StaysPlainText()
    {
        var block = Render("```rust\nfn main() {}\n```");

        var text = CodeText(block);
        Assert.Equal("fn main() {}", text.Text);
        Assert.True(text.Inlines is null or { Count: 0 });
    }

    [AvaloniaFact]
    public void MermaidBlock_StaysPlain_WithCaption()
    {
        var block = Render("```mermaid\ngraph TD; A-->B\n```");

        Assert.True(CodeText(block).Inlines is null or { Count: 0 });
        Assert.Single(new[] { block }.Concat(block.GetLogicalDescendants()).OfType<Control>(),
            c => c.Classes.Contains("md-mermaid-caption"));
    }

    [AvaloniaFact]
    public void BlockOver2000Lines_StaysPlain()
    {
        var code = string.Join("\n", Enumerable.Repeat("var a = 1;", 2001));
        var block = Render("```cs\n" + code + "\n```");

        Assert.True(CodeText(block).Inlines is null or { Count: 0 });
        Assert.Equal(code, CodeText(block).Text);
    }

    [AvaloniaFact]
    public void HighlightedText_EqualsSource()
    {
        const string code = "using System;\n\n  public class A // x\n{\n\tstring s = \"a\\\"b\";\n}";
        var block = Render("```csharp\n" + code + "\n```");

        var runs = Runs(block);
        Assert.NotEmpty(runs);
        Assert.Contains(runs, r => r.Classes.Any(c => c.StartsWith("md-tok-")));
        Assert.Equal(code, string.Concat(runs.Select(r => r.Text)));
    }

    [AvaloniaFact]
    public void ThemeSwitch_KeepsTokenClasses()
    {
        var block = Render("```cs\nvar s = 1;\n```");
        var window = new Window { Content = block };
        try
        {
            window.Show();
            var before = Runs(block).Select(r => string.Join(' ', r.Classes)).ToList();

            Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
            Application.Current.RequestedThemeVariant = ThemeVariant.Light;

            Assert.Equal(before, Runs(block).Select(r => string.Join(' ', r.Classes)).ToList());
            Assert.Contains("md-tok-keyword", RunWith(block, "var").Classes);
        }
        finally
        {
            Application.Current!.RequestedThemeVariant = ThemeVariant.Default;
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData("cs")]
    [InlineData("js")]
    [InlineData("py")]
    [InlineData("sh")]
    [InlineData("yml")]
    [InlineData("ps1")]
    [InlineData("sql")]
    [InlineData("xml")]
    [InlineData("html")]
    [InlineData("css")]
    [InlineData("json")]
    [InlineData("diff")]
    [InlineData("cpp")]
    [InlineData("java")]
    [InlineData("php")]
    [InlineData("vb")]
    public void EveryLanguage_HasADefinition(string info) =>
        Assert.NotNull(AvaloniaEditTokenizer.Instance.Tokenize(info, "x"));

    [AvaloniaFact]
    public void TeX_NeverThrows() =>
        Assert.Null(Record.Exception(() => AvaloniaEditTokenizer.Instance.Tokenize("tex", "\\section{x}")));

    [AvaloniaFact]
    public void HighlightingFailure_StaysPlain()
    {
        // A rule whose regex times out while a line is highlighted (any exception from the engine).
        var ruleSet = new HighlightingRuleSet();
        ruleSet.Rules.Add(new HighlightingRule
        {
            Regex = new Regex("(a+)+$", RegexOptions.None, TimeSpan.FromMilliseconds(1)),
            Color = new HighlightingColor { Name = "Keyword" },
        });
        var code = new string('a', 40) + "!";

        Assert.Null(AvaloniaEditTokenizer.Tokenize(new FakeDefinition(ruleSet), code));
    }

    private sealed class FakeDefinition(HighlightingRuleSet mainRuleSet) : IHighlightingDefinition
    {
        public string Name => "fake";
        public HighlightingRuleSet MainRuleSet => mainRuleSet;
        public IEnumerable<HighlightingColor> NamedHighlightingColors => [];
        public IDictionary<string, string> Properties { get; } = new Dictionary<string, string>();
        public HighlightingRuleSet? GetNamedRuleSet(string name) => null;
        public HighlightingColor? GetNamedColor(string name) => null;
    }
}
