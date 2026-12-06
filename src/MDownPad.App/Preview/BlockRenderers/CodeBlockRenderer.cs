using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Markdig.Syntax;
using MDownPad.Core.Highlighting;

namespace MDownPad.App.Preview.BlockRenderers;

/// <summary>Fenced and indented code: verbatim monospace text in a horizontally scrollable box.</summary>
internal static class CodeBlockRenderer
{
    public const string MermaidCaption = "Mermaid diagram — open in browser to view";

    public static Control Render(CodeBlock block, ICodeTokenizer tokenizer)
    {
        var panel = new StackPanel();
        var language = (block as FencedCodeBlock)?.Info?.Trim();
        if (!string.IsNullOrEmpty(language))
        {
            var label = new TextBlock { Text = language };
            label.Classes.Add("md-code-lang");
            panel.Children.Add(label);
        }

        var code = block.Lines.ToString();
        var text = MarkdownRenderer.CreateMonospaceText(code);
        if (tokenizer.Tokenize(language, code) is { } tokens)
        {
            text.Text = null;
            text.Inlines!.AddRange(BuildRuns(code, tokens));
        }

        panel.Children.Add(new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = text,
        });

        if (string.Equals(language, "mermaid", StringComparison.OrdinalIgnoreCase))
        {
            var caption = new TextBlock { Text = MermaidCaption };
            caption.Classes.Add("md-mermaid-caption");
            panel.Children.Add(caption);
        }

        var border = new Border { Child = panel };
        border.Classes.Add("md-code");
        return border;
    }

    /// <summary>Runs that together spell exactly <paramref name="code"/>: a classed run per token, plain runs for
    /// the text between them.</summary>
    private static IEnumerable<Run> BuildRuns(string code, IReadOnlyList<CodeToken> tokens)
    {
        var position = 0;
        foreach (var token in tokens)
        {
            if (token.Start > position)
            {
                yield return new Run(code[position..token.Start]);
            }

            var run = new Run(code.Substring(token.Start, token.Length));
            run.Classes.Add("md-tok-" + token.Kind.ToString().ToLowerInvariant());
            yield return run;
            position = token.Start + token.Length;
        }

        if (position < code.Length)
        {
            yield return new Run(code[position..]);
        }
    }
}
