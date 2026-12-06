namespace MDownPad.Core.Highlighting;

/// <summary>Maps a fence's info string to a highlighting definition name, and highlighting colour names to
/// <see cref="TokenKind"/>s.</summary>
public static class CodeLanguages
{
    /// <summary>Blocks with more lines than this are not highlighted.</summary>
    public const int MaxLines = 2000;

    /// <summary>Blocks with more characters than this are not highlighted.</summary>
    public const int MaxChars = 100_000;

    private static readonly Dictionary<string, string> s_aliases = Build(
        ("C#", ["cs", "csharp", "c#"]),
        ("JavaScript", ["js", "javascript", "ts", "typescript", "jsx", "tsx"]),
        ("Python", ["py", "python"]),
        ("Shell", ["sh", "bash", "shell", "zsh", "console"]),
        ("YAML", ["yml", "yaml"]),
        ("PowerShell", ["ps1", "powershell", "pwsh"]),
        ("TSQL", ["sql", "tsql"]),
        ("XML", ["xml", "xaml", "axaml", "csproj", "svg"]),
        ("HTML", ["html", "htm"]),
        ("CSS", ["css"]),
        ("Json", ["json", "jsonc"]),
        ("Patch", ["diff", "patch"]),
        ("C++", ["c", "cpp", "c++", "h", "hpp"]),
        ("Java", ["java"]),
        ("PHP", ["php"]),
        ("VB", ["vb", "vbnet"]),
        ("TeX", ["tex", "latex"]));

    private static Dictionary<string, string> Build(params (string Name, string[] Aliases)[] rows)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, aliases) in rows)
        {
            foreach (var alias in aliases)
            {
                map[alias] = name;
            }
        }

        return map;
    }

    /// <summary>The definition name for the first word of <paramref name="info"/> (case-insensitive), or null for
    /// an unknown or missing language, and for Mermaid.</summary>
    public static string? Resolve(string? info)
    {
        if (string.IsNullOrWhiteSpace(info))
        {
            return null;
        }

        var trimmed = info.AsSpan().Trim();
        var end = trimmed.IndexOfAny(' ', '\t');
        var word = (end < 0 ? trimmed : trimmed[..end]).ToString();
        return s_aliases.GetValueOrDefault(word);
    }

    /// <summary>The token kind for a highlighting colour name (the definitions' own colours are never used).
    /// Names that match nothing give <see cref="TokenKind.None"/>.</summary>
    public static TokenKind KindFromColorName(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return TokenKind.None;
        }

        static bool Has(string name, string part) => name.Contains(part, StringComparison.OrdinalIgnoreCase);
        static bool Ends(string name, string part) => name.EndsWith(part, StringComparison.OrdinalIgnoreCase);

        if (Has(name, "Preprocessor"))
        {
            return TokenKind.Preprocessor;
        }

        if (Has(name, "Comment"))
        {
            // CommentTags highlights markers inside a comment, so it is not a comment of its own.
            return Ends(name, "Tags") ? TokenKind.None : TokenKind.Comment;
        }

        if (Has(name, "String") || name.Equals("Char", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Character", StringComparison.OrdinalIgnoreCase) || name.Equals("AttributeValue", StringComparison.OrdinalIgnoreCase))
        {
            return TokenKind.String;
        }

        if (Has(name, "Digits") || Has(name, "Number"))
        {
            return TokenKind.Number;
        }

        if (Ends(name, "Tag"))
        {
            return TokenKind.Tag;
        }

        if (Has(name, "Attribute"))
        {
            return TokenKind.Attribute;
        }

        if (Ends(name, "Types") || Ends(name, "TypeKeywords") || name.Equals("Class", StringComparison.OrdinalIgnoreCase))
        {
            return TokenKind.Type;
        }

        return Ends(name, "Keywords") || Ends(name, "Keyword") || Ends(name, "Modifiers") || Ends(name, "Statements")
               || Ends(name, "Visibility") || Ends(name, "ControlFlow") || Ends(name, "ExceptionHandling")
               || name is "TrueFalse" or "Null" or "Bool" or "BooleanConstants" or "Void" or "This"
                   or "ThisOrBaseReference" or "Friend" or "Namespace" or "Package" or "Constants" or "Literals"
                   or "GetSetAddRemove"
            ? TokenKind.Keyword
            : TokenKind.None;
    }
}
