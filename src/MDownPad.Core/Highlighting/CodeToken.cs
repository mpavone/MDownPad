namespace MDownPad.Core.Highlighting;

/// <summary>The category of a highlighted span of code; the preview and the export colour each one by theme.</summary>
public enum TokenKind
{
    None,
    Keyword,
    Type,
    String,
    Comment,
    Number,
    Preprocessor,
    Tag,
    Attribute,
}

/// <summary>A highlighted span of the code: <paramref name="Length"/> characters from <paramref name="Start"/>.</summary>
public readonly record struct CodeToken(int Start, int Length, TokenKind Kind);

/// <summary>Splits code into highlighted spans. A pure function of the language and the text.</summary>
/// <remarks>Implementations may require being called on the thread that created them (the app's AvaloniaEdit
/// tokenizer is UI-thread-affine). Callers, such as the HTML exporter, call it synchronously on their own thread and
/// never move the call to a background thread.</remarks>
public interface ICodeTokenizer
{
    /// <summary>The tokens of <paramref name="code"/>, ordered and non-overlapping, covering only the highlighted
    /// parts. Null when the block stays plain: unknown language, Mermaid, or over the size limits.</summary>
    IReadOnlyList<CodeToken>? Tokenize(string? info, string code);
}
