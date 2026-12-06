using Avalonia.Controls;
using Markdig.Extensions.Yaml;

namespace MDownPad.App.Preview.BlockRenderers;

/// <summary>YAML front matter: the raw YAML (without the <c>---</c> fences) in a muted monospace box.</summary>
internal static class FrontMatterRenderer
{
    public static Control Render(YamlFrontMatterBlock block)
    {
        var border = new Border { Child = MarkdownRenderer.CreateMonospaceText(block.Lines.ToString()) };
        border.Classes.Add("md-frontmatter");
        return border;
    }
}
