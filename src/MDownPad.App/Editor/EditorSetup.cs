using System.Xml;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Highlighting.Xshd;
using MDownPad.Core.Settings;

namespace MDownPad.App.Editor;

/// <summary>Applies MDownPad's editor look and behaviour: Markdown highlighting, line numbers, current-line
/// highlight, word wrap and a monospace font scaled by the zoom.</summary>
public static class EditorSetup
{
    /// <summary>Preferred monospace fonts, in order (Windows, macOS, Linux).</summary>
    private static readonly string[] MonospaceFonts =
        ["Cascadia Mono", "Consolas", "SF Mono", "Menlo", "DejaVu Sans Mono", "Liberation Mono"];

    /// <summary>The editor's font size at zoom 1.</summary>
    public const double BaseFontSize = 14;

    private const string FallbackFont = "monospace";

    private static readonly Lazy<IHighlightingDefinition> s_markdown = new(LoadMarkdownHighlighting);

    private static readonly Lazy<string> s_font = new(() =>
        PickMonospaceFont(FontManager.Current.SystemFonts.Select(f => f.Name).ToList()));

    public static void Configure(TextEditor editor, AppSettings settings)
    {
        editor.SyntaxHighlighting = s_markdown.Value;
        editor.ShowLineNumbers = settings.ShowLineNumbers;
        editor.Options.HighlightCurrentLine = true;
        editor.WordWrap = settings.WordWrap;
        editor.FontFamily = new FontFamily(s_font.Value);
        editor.FontSize = BaseFontSize * Math.Clamp(settings.Zoom, AppSettings.MinZoom, AppSettings.MaxZoom);
    }

    /// <summary>The first of the preferred monospace fonts that is installed (names compared ignoring case), else
    /// the platform's generic monospace family.</summary>
    public static string PickMonospaceFont(IReadOnlyCollection<string> installed)
    {
        var names = new HashSet<string>(installed, StringComparer.OrdinalIgnoreCase);
        return MonospaceFonts.FirstOrDefault(names.Contains) ?? FallbackFont;
    }

    private static IHighlightingDefinition LoadMarkdownHighlighting()
    {
        using var stream = typeof(EditorSetup).Assembly.GetManifestResourceStream("MDownPad.App.Assets.Markdown.xshd")
                           ?? throw new InvalidOperationException("The Markdown highlighting resource is missing.");
        using var reader = XmlReader.Create(stream);
        return HighlightingLoader.Load(reader, HighlightingManager.Instance);
    }
}
