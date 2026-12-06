using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Markdig.Extensions.DefinitionLists;
using Markdig.Syntax;

namespace MDownPad.App.Preview.BlockRenderers;

/// <summary>Definition lists: each term in bold, each definition indented below it.</summary>
internal static class DefinitionListRenderer
{
    private static readonly Thickness DefinitionIndent = new(24, 0, 0, 0);

    public static Control Render(DefinitionList list, RenderContext ctx, MarkdownRenderer renderer)
    {
        var panel = new StackPanel();
        panel.Classes.Add("md-deflist");
        var nested = ctx.Nested();
        foreach (var item in list)
        {
            foreach (var child in MarkdownRenderer.ChildrenOf(item))
            {
                panel.Children.Add(child is DefinitionTerm term ? CreateTerm(term, ctx) : CreateDefinition(child, nested, renderer));
            }
        }

        return panel;
    }

    private static MarkdownTextBlock CreateTerm(DefinitionTerm term, RenderContext ctx)
    {
        var text = new MarkdownTextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.Bold };
        text.Classes.Add("md-deflist-term");
        InlineBuilder.Build(term.Inline, text, ctx);
        return text;
    }

    private static Border CreateDefinition(Block block, RenderContext ctx, MarkdownRenderer renderer)
    {
        var border = new Border { Padding = DefinitionIndent, Child = renderer.RenderBlock(block, ctx) };
        border.Classes.Add("md-deflist-definition");
        return border;
    }
}
