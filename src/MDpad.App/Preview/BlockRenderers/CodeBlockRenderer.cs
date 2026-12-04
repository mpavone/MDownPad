using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Markdig.Syntax;

namespace MDpad.App.Preview.BlockRenderers;

/// <summary>Fenced and indented code: verbatim monospace text in a horizontally scrollable box.</summary>
internal static class CodeBlockRenderer
{
    public const string MermaidCaption = "Mermaid diagram — open in browser to view";

    public static Control Render(CodeBlock block)
    {
        var panel = new StackPanel();
        var language = (block as FencedCodeBlock)?.Info?.Trim();
        if (!string.IsNullOrEmpty(language))
        {
            var label = new TextBlock { Text = language };
            label.Classes.Add("md-code-lang");
            panel.Children.Add(label);
        }

        panel.Children.Add(new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = MarkdownRenderer.CreateMonospaceText(block.Lines.ToString()),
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
}
