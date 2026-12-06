using Markdig;
using Markdig.Extensions.AutoIdentifiers;

namespace MDownPad.Core.Markdown;

public static class MarkdownPipelineFactory
{
    private static readonly MarkdownPipeline Cached = CreateBuilder().Build();

    /// <summary>Returns the shared, immutable pipeline (safe to reuse across threads).</summary>
    public static MarkdownPipeline Create() => Cached;

    /// <summary>A new builder with the extensions of the shared pipeline, for pipelines that must parse the same
    /// Markdown with extra options (the HTML export adds <c>DisableHtml()</c>). Every extension is listed here only,
    /// so the variants cannot drift apart.</summary>
    public static MarkdownPipelineBuilder CreateBuilder() => new MarkdownPipelineBuilder()
        .UsePipeTables()
        .UseTaskLists()
        .UseEmphasisExtras()
        .UseAutoLinks()
        .UseFootnotes()
        .UseDefinitionLists()
        .UseYamlFrontMatter()
        .UseMathematics()
        .UseAutoIdentifiers(AutoIdentifierOptions.GitHub)
        .UsePreciseSourceLocation();
}
