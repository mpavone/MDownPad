using System.Text;
using Markdig.Extensions.Mathematics;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Extensions.Yaml;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace MDownPad.Core.Markdown;

public static class PlainTextExtractor
{
    public static string Extract(ParsedDocument doc) =>
        doc.ParseWarning is null ? Join(doc.Ast, "\n\n") : doc.Source;

    private static string Join(ContainerBlock container, string separator)
    {
        var parts = new List<string>();
        foreach (var block in container)
        {
            var text = Render(block);
            if (text is not null)
            {
                parts.Add(text);
            }
        }

        return string.Join(separator, parts);
    }

    private static string? Render(Block block) => block switch
    {
        YamlFrontMatterBlock or LinkReferenceDefinitionGroup or LinkReferenceDefinition or ThematicBreakBlock => null,
        MathBlock math => "$$\n" + math.Lines + "\n$$",
        LeafBlock { Inline: not null } leaf => RenderInlines(leaf.Inline),
        CodeBlock code => code.Lines.ToString(),
        HtmlBlock html => html.Lines.ToString(),
        ListBlock list => RenderList(list),
        Table table => RenderTable(table),
        ContainerBlock container => Join(container, "\n"),
        LeafBlock leaf => leaf.Lines.ToString(),
        _ => null,
    };

    private static string RenderList(ListBlock list)
    {
        var lines = new List<string>();
        var number = int.TryParse(list.OrderedStart, out var start) ? start : 1;
        foreach (var item in list.OfType<ListItemBlock>())
        {
            var body = Join(item, "\n");
            var itemNumber = number++;

            // A task marker is rendered inline as "[ ] " / "[x] " and replaces the bullet.
            var isTask = item.FirstOrDefault() is ParagraphBlock { Inline.FirstChild: TaskList };
            var prefix = isTask ? string.Empty : list.IsOrdered ? $"{itemNumber}. " : "• ";
            var indent = new string(' ', prefix.Length);
            lines.Add(prefix + body.Replace("\n", "\n" + indent));
        }

        return string.Join("\n", lines);
    }

    private static string RenderTable(Table table)
    {
        var rows = new List<string>();
        foreach (var row in table.OfType<TableRow>())
        {
            rows.Add(string.Join("\t", row.OfType<TableCell>().Select(c => Join(c, " "))));
        }

        return string.Join("\n", rows);
    }

    private static string RenderInlines(ContainerInline container)
    {
        var sb = new StringBuilder();
        AppendInlines(sb, container);
        return sb.ToString();
    }

    private static void AppendInlines(StringBuilder sb, ContainerInline container)
    {
        for (var inline = container.FirstChild; inline is not null; inline = inline.NextSibling)
        {
            switch (inline)
            {
                case LiteralInline literal:
                    sb.Append(literal.Content.ToString());
                    break;
                case CodeInline code:
                    sb.Append(code.Content);
                    break;
                case MathInline math:
                    var fence = new string('$', math.DelimiterCount);
                    sb.Append(fence).Append(math.Content.ToString()).Append(fence);
                    break;
                case LinkDelimiterInline unmatched: // a '[' that opens no link
                    sb.Append(unmatched.ToLiteral());
                    AppendInlines(sb, unmatched);
                    break;
                case LineBreakInline:
                    sb.Append('\n');
                    break;
                case TaskList task:
                    sb.Append(task.Checked ? "[x]" : "[ ]"); // the following literal already starts with a space
                    break;
                case AutolinkInline auto:
                    sb.Append(auto.Url);
                    break;
                case HtmlEntityInline entity:
                    sb.Append(entity.Transcoded.ToString());
                    break;
                case ContainerInline child: // links, images (alt text), emphasis, ...
                    AppendInlines(sb, child);
                    break;
            }
        }
    }
}
