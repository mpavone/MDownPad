using MDownPad.Core.Highlighting;

namespace MDownPad.Core.Export;

/// <summary>How <see cref="HtmlExporter"/> exports one document.</summary>
/// <param name="DocumentPath">The document's file, used to resolve local images and as the title fallback; null for an
/// unsaved document.</param>
/// <param name="RemoteImagesAllowed">The tab's remote-image state: true keeps http(s) images as links to the web (and
/// allows them in the CSP), false turns them into placeholder text.</param>
/// <param name="Tokenizer">Highlights code blocks; null leaves them plain. It is called on the caller's thread.</param>
/// <param name="BaseHref">When set, a <c>&lt;base href&gt;</c> so relative links resolve against it.</param>
public sealed record HtmlExportOptions(string? DocumentPath, bool RemoteImagesAllowed, ICodeTokenizer? Tokenizer, string? BaseHref = null);
