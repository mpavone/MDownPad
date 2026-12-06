using System.IO.Compression;
using System.Text;

namespace MDownPad.Core.Export;

/// <summary>The libraries inlined into HTML exports (see build/vendor.sh). They are embedded gzipped and decompressed
/// on first use only, so documents without math or diagrams never pay for them.</summary>
internal static class VendorAssets
{
    private const string Prefix = "MDownPad.Core.Export.";

    private static readonly Lazy<string> s_mermaidJs = new(() => Read("mermaid.min.js.gz"));
    private static readonly Lazy<string> s_katexJs = new(() => Read("katex.min.js.gz"));
    private static readonly Lazy<string> s_katexCss = new(() => Read("katex.css.gz"));
    private static readonly Lazy<string> s_exportCss = new(() => Read("export.css"));

    /// <summary>Mermaid's browser bundle.</summary>
    public static string MermaidJs => s_mermaidJs.Value;

    /// <summary>KaTeX's browser bundle.</summary>
    public static string KatexJs => s_katexJs.Value;

    /// <summary>KaTeX's stylesheet with its woff2 fonts inlined as <c>data:</c> URIs.</summary>
    public static string KatexCss => s_katexCss.Value;

    /// <summary>MDownPad's own stylesheet for exported pages (not vendored; embedded alongside).</summary>
    public static string ExportCss => s_exportCss.Value;

    /// <summary>The UTF-8 text of embedded resource <c>MDownPad.Core.Export.&lt;file&gt;</c>, gunzipped when the name ends
    /// in <c>.gz</c>.</summary>
    private static string Read(string file)
    {
        using var resource = typeof(VendorAssets).Assembly.GetManifestResourceStream(Prefix + file)
            ?? throw new InvalidOperationException($"Missing embedded resource {Prefix}{file}.");
        using var stream = file.EndsWith(".gz", StringComparison.Ordinal)
            ? new GZipStream(resource, CompressionMode.Decompress)
            : resource;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
