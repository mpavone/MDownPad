using System.Security.Cryptography;
using System.Text;
using Markdig.Syntax;

namespace MDpad.Core.Markdown;

/// <summary>A top-level block's identity key and 0-based, inclusive source line range.</summary>
public sealed record BlockInfo(string Key, int StartLine, int EndLine);

public sealed class ParsedDocument
{
    public const string NestedTooDeeplyWarning = "This document is nested too deeply to render; showing its source.";

    private ParsedDocument(string source, MarkdownDocument ast, IReadOnlyList<BlockInfo> blocks, string? parseWarning)
    {
        Source = source;
        Ast = ast;
        Blocks = blocks;
        ParseWarning = parseWarning;
    }

    public string Source { get; }

    public MarkdownDocument Ast { get; }

    /// <summary><c>Blocks[i]</c> describes <c>Ast[i]</c>.</summary>
    public IReadOnlyList<BlockInfo> Blocks { get; }

    /// <summary>Null normally; set when parsing fell back to showing the raw source as a code block.</summary>
    public string? ParseWarning { get; }

    /// <summary>Parses <paramref name="source"/>; never throws for Markdig's nesting-depth limit.</summary>
    public static ParsedDocument Parse(string source)
    {
        var lineStarts = ComputeLineStarts(source);
        MarkdownDocument ast;
        try
        {
            ast = Markdig.Markdown.Parse(source, MarkdownPipelineFactory.Create());
        }
        // Intentionally falls back for any ArgumentException from Markdig (its depth-limit error is one),
        // because a parse must never crash the app.
        catch (ArgumentException)
        {
            return Fallback(source, lineStarts);
        }

        var blocks = new List<BlockInfo>(ast.Count);
        foreach (var block in ast)
        {
            var (start, end) = GetRange(block, source.Length);
            var text = start <= end ? source.Substring(start, end - start + 1) : string.Empty;
            var key = KeyOf(block.GetType().Name, text);
            blocks.Add(new BlockInfo(key, LineOf(lineStarts, start), LineOf(lineStarts, Math.Max(start, end))));
        }

        return new ParsedDocument(source, ast, blocks, null);
    }

    private static ParsedDocument Fallback(string source, int[] lineStarts)
    {
        var longestRun = 0;
        var run = 0;
        foreach (var c in source)
        {
            run = c == '`' ? run + 1 : 0;
            longestRun = Math.Max(longestRun, run);
        }

        var fence = new string('`', Math.Max(3, longestRun + 1));
        var ast = Markdig.Markdown.Parse(fence + "\n" + source + "\n" + fence, MarkdownPipelineFactory.Create());
        var info = new BlockInfo(KeyOf(nameof(FencedCodeBlock), source), 0, lineStarts.Length - 1);
        return new ParsedDocument(source, ast, [info], NestedTooDeeplyWarning);
    }

    private static string KeyOf(string typeName, string text) =>
        typeName + ":" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16].ToLowerInvariant();

    private static int[] ComputeLineStarts(string source)
    {
        var starts = new List<int> { 0 };
        for (var i = 0; i < source.Length; i++)
        {
            if (source[i] == '\n')
            {
                starts.Add(i + 1);
            }
        }

        return starts.ToArray();
    }

    private static int LineOf(int[] lineStarts, int offset)
    {
        var index = Array.BinarySearch(lineStarts, Math.Max(0, offset));
        return index >= 0 ? index : ~index - 1;
    }

    /// <summary>Inclusive source offset range; falls back to children when the block's own span is unusable.</summary>
    private static (int Start, int End) GetRange(Block block, int length)
    {
        if (block.Span.Start >= 0 && block.Span.End >= block.Span.Start && block.Span.End < length)
        {
            var end = block.Span.End;
            if (block is LeafBlock { Lines.Count: > 0 } leaf)
            {
                // An unclosed fenced code block's span stops at its opening line; its content lines go further.
                var last = leaf.Lines.Lines[leaf.Lines.Count - 1].Slice;
                end = Math.Min(length - 1, Math.Max(end, last.End));
            }

            return (block.Span.Start, end);
        }

        var min = int.MaxValue;
        var max = -1;
        if (block is ContainerBlock container)
        {
            foreach (var child in container)
            {
                var (s, e) = GetRange(child, length);
                if (e >= s && s >= 0)
                {
                    min = Math.Min(min, s);
                    max = Math.Max(max, e);
                }
            }
        }

        return max >= 0 ? (min, max) : (0, -1);
    }
}
