using Markdig;
using Markdig.Extensions.AutoIdentifiers;

namespace MDpad.Core.Markdown;

public static class MarkdownPipelineFactory
{
    private static readonly MarkdownPipeline Cached = new MarkdownPipelineBuilder()
        .UsePipeTables()
        .UseTaskLists()
        .UseEmphasisExtras()
        .UseAutoLinks()
        .UseFootnotes()
        .UseDefinitionLists()
        .UseYamlFrontMatter()
        .UseMathematics()
        .UseAutoIdentifiers(AutoIdentifierOptions.GitHub)
        .UsePreciseSourceLocation()
        .Build();

    /// <summary>Returns the shared, immutable pipeline (safe to reuse across threads).</summary>
    public static MarkdownPipeline Create() => Cached;
}
