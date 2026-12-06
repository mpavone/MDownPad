using System.Xml;
using AvaloniaEdit.Document;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Highlighting.Xshd;
using MDownPad.Core.Highlighting;

namespace MDownPad.App.Preview;

/// <summary>Tokenizes code with AvaloniaEdit's highlighting engine and definitions. Only the names of the
/// definitions' colours are used (see <see cref="CodeLanguages.KindFromColorName"/>), never the colours.</summary>
public sealed class AvaloniaEditTokenizer : ICodeTokenizer
{
    public static AvaloniaEditTokenizer Instance { get; } = new();

    private static readonly object s_registerLock = new();
    private static bool s_registered;

    private AvaloniaEditTokenizer()
    {
    }

    public IReadOnlyList<CodeToken>? Tokenize(string? info, string code) =>
        Tokenize(info, code, name =>
        {
            EnsureRegistered();
            return HighlightingManager.Instance.GetDefinition(name);
        });

    /// <summary>Test seam: <paramref name="getDefinition"/> looks the language's definition up. Any failure (a
    /// broken xshd, ...) leaves the block plain.</summary>
    internal IReadOnlyList<CodeToken>? Tokenize(string? info, string code, Func<string, IHighlightingDefinition?> getDefinition)
    {
        try
        {
            return TokenizeCore(info, code, getDefinition);
        }
        // Deliberately catches everything: highlighting must never turn a code block into an error box.
        catch (Exception)
        {
            return null;
        }
    }

    private static IReadOnlyList<CodeToken>? TokenizeCore(
        string? info, string code, Func<string, IHighlightingDefinition?> getDefinition)
    {
        var language = CodeLanguages.Resolve(info);
        if (language is null || code.Length > CodeLanguages.MaxChars)
        {
            return null;
        }

        var document = new TextDocument(code);
        if (document.LineCount > CodeLanguages.MaxLines)
        {
            return null;
        }

        var definition = getDefinition(language);
        if (definition is null)
        {
            return null;
        }

        return Tokenize(definition, document);
    }

    /// <summary>Tokens of <paramref name="code"/> under <paramref name="definition"/>, or null when highlighting
    /// fails for any reason (the block then stays plain).</summary>
    internal static IReadOnlyList<CodeToken>? Tokenize(IHighlightingDefinition definition, string code) =>
        Tokenize(definition, new TextDocument(code));

    private static IReadOnlyList<CodeToken>? Tokenize(IHighlightingDefinition definition, TextDocument document)
    {
        try
        {
            return Highlight(new DocumentHighlighter(document, definition), document);
        }
        // Deliberately catches everything (an invalid definition such as AvaloniaEdit's own TeX one, which has no
        // main rule set, a regex timeout, ...): highlighting must never break the preview.
        catch (Exception)
        {
            return null;
        }
    }

    private static List<CodeToken> Highlight(DocumentHighlighter highlighter, TextDocument document)
    {
        var code = document.Text;
        var kinds = new TokenKind[code.Length];
        for (var lineNumber = 1; lineNumber <= document.LineCount; lineNumber++)
        {
            // Sections are listed outer before inner, so painting in order lets the innermost colour win.
            foreach (var section in highlighter.HighlightLine(lineNumber).Sections)
            {
                if (section.Color?.Name is not { } name)
                {
                    continue;
                }

                var kind = CodeLanguages.KindFromColorName(name);
                var start = Math.Clamp(section.Offset, 0, code.Length);
                var end = Math.Clamp(section.Offset + section.Length, start, code.Length);
                Array.Fill(kinds, kind, start, end - start);
            }
        }

        var tokens = new List<CodeToken>();
        for (var i = 0; i < kinds.Length;)
        {
            var kind = kinds[i];
            var start = i;
            while (i < kinds.Length && kinds[i] == kind)
            {
                i++;
            }

            if (kind != TokenKind.None)
            {
                tokens.Add(new CodeToken(start, i - start, kind));
            }
        }

        return tokens;
    }

    private static void EnsureRegistered()
    {
        lock (s_registerLock)
        {
            if (s_registered)
            {
                return;
            }

            Register("Shell");
            Register("YAML");
            s_registered = true;
        }
    }

    private static void Register(string name)
    {
        var resource = $"MDownPad.App.Assets.{(name == "YAML" ? "Yaml" : name)}.xshd";
        using var stream = typeof(AvaloniaEditTokenizer).Assembly.GetManifestResourceStream(resource)
                           ?? throw new InvalidOperationException($"The {name} highlighting resource is missing.");
        using var reader = XmlReader.Create(stream);
        var definition = HighlightingLoader.Load(reader, HighlightingManager.Instance);
        HighlightingManager.Instance.RegisterHighlighting(name, [], definition);
    }
}
