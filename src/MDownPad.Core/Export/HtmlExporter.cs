using System.Text;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Extensions.Mathematics;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Renderers.Html.Inlines;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MDownPad.Core.Highlighting;
using MDownPad.Core.Markdown;

namespace MDownPad.Core.Export;

/// <summary>Turns a document into one self-contained HTML page: embedded CSS, local images as <c>data:</c> URIs, and
/// KaTeX and Mermaid inlined only when the document needs them. Raw HTML in the Markdown is escaped, and a
/// Content-Security-Policy stops the page from loading anything else.</summary>
public static partial class HtmlExporter
{
    /// <summary>Local images larger than this become placeholder text.</summary>
    public const long MaxImageBytes = 20L * 1024 * 1024;

    /// <summary>Embedded local images may add up to this many bytes per export; later ones become placeholder text.</summary>
    public const long MaxTotalImageBytes = 100L * 1024 * 1024;

    /// <summary>The page's Content-Security-Policy when remote images are not allowed.</summary>
    public const string ContentSecurityPolicy =
        "default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; font-src data:; img-src data:";

    private const string UntitledTitle = "Untitled";

    // Renders .math elements with KaTeX and pre.mermaid blocks with Mermaid, each only if its library is on the page.
    private const string InitScript = """
        (function () {
          var dark = window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches;
          if (window.katex) {
            document.querySelectorAll('.math').forEach(function (el) {
              var tex = el.textContent.trim();
              var display = el.tagName === 'DIV';
              if (tex.length >= 4 && (tex.indexOf('\\(') === 0 || tex.indexOf('\\[') === 0)) {
                tex = tex.slice(2, -2);
              }
              try {
                katex.render(tex, el, { displayMode: display, throwOnError: false, trust: false });
              } catch (e) {
                el.classList.add('math-error');
                el.title = String(e);
              }
            });
          }
          if (window.mermaid) {
            mermaid.initialize({ startOnLoad: false, securityLevel: 'strict', theme: dark ? 'dark' : 'default' });
            mermaid.run({ querySelector: 'pre.mermaid' });
          }
        })();
        """;

    private static readonly MarkdownPipeline s_pipeline = MarkdownPipelineFactory.CreateBuilder().DisableHtml().Build();

    private static readonly Dictionary<string, string> s_imageTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
        [".bmp"] = "image/bmp",
        [".ico"] = "image/x-icon",
        [".svg"] = "image/svg+xml",
        [".avif"] = "image/avif",
    };

    [GeneratedRegex(@"^([A-Za-z][A-Za-z0-9+.\-]*):")]
    private static partial Regex SchemeRegex();

    /// <summary>The HTML page for <paramref name="doc"/>. Runs synchronously on the caller's thread, which is also
    /// where <see cref="HtmlExportOptions.Tokenizer"/> is called.</summary>
    public static string Export(ParsedDocument doc, HtmlExportOptions options) =>
        Export(doc, options, MaxTotalImageBytes);

    internal static string Export(ParsedDocument doc, HtmlExportOptions options, long imageBudget)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(options);

        MarkdownDocument? ast = null;
        var warning = doc.ParseWarning;
        if (warning is null)
        {
            try
            {
                ast = Markdig.Markdown.Parse(doc.Source, s_pipeline);
            }
            // As in ParsedDocument.Parse: Markdig's depth-limit error is an ArgumentException, and nothing else may
            // make the export fail either.
            catch (ArgumentException)
            {
                warning = ParsedDocument.NestedTooDeeplyWarning;
            }
            catch (Exception)
            {
                warning = ParsedDocument.ParseFailedWarning;
            }
        }

        var body = new StringWriter();
        string? heading = null;
        var hasMath = false;
        var hasMermaid = false;
        if (ast is null)
        {
            body.Write("<div class=\"parse-warning\">");
            body.Write(Escape(warning ?? string.Empty));
            body.Write("</div>\n<pre>");
            body.Write(Escape(doc.Source));
            body.Write("</pre>\n");
        }
        else
        {
            heading = ast.Descendants<HeadingBlock>().FirstOrDefault() is { Inline: { } inline } ? PlainText(inline) : null;
            hasMath = ast.Descendants<MathBlock>().Any() || ast.Descendants<MathInline>().Any();
            hasMermaid = ast.Descendants<FencedCodeBlock>().Any(b => b is not MathBlock && IsMermaid(b.Info));
            RenderBody(ast, options, imageBudget, body);
        }

        var title = !string.IsNullOrWhiteSpace(heading) ? heading.Trim()
            : options.DocumentPath is { } path && Path.GetFileName(path) is { Length: > 0 } name ? name
            : UntitledTitle;

        var csp = options.RemoteImagesAllowed ? ContentSecurityPolicy + " http: https:" : ContentSecurityPolicy;
        var page = new StringBuilder(body.GetStringBuilder().Length + 4096);
        page.Append("<!DOCTYPE html>\n<html>\n<head>\n<meta charset=\"utf-8\">\n");
        page.Append("<meta http-equiv=\"Content-Security-Policy\" content=\"").Append(Escape(csp)).Append("\">\n");
        page.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
        page.Append("<meta name=\"color-scheme\" content=\"light dark\">\n");
        if (!string.IsNullOrEmpty(options.BaseHref))
        {
            page.Append("<base href=\"").Append(Escape(options.BaseHref)).Append("\">\n");
        }

        page.Append("<title>").Append(Escape(title)).Append("</title>\n");
        page.Append("<style>\n").Append(EscapeStyle(VendorAssets.ExportCss));
        if (hasMath)
        {
            page.Append('\n').Append(EscapeStyle(VendorAssets.KatexCss));
        }

        page.Append("\n</style>\n</head>\n<body>\n<main class=\"markdown-body\">\n");
        page.Append(body.GetStringBuilder());
        page.Append("</main>\n");
        if (hasMath)
        {
            AppendScript(page, VendorAssets.KatexJs);
        }

        if (hasMermaid)
        {
            AppendScript(page, VendorAssets.MermaidJs);
        }

        if (hasMath || hasMermaid)
        {
            AppendScript(page, InitScript);
        }

        page.Append("</body>\n</html>\n");
        return page.ToString();
    }

    /// <summary>Script text that cannot end or derail its <c>&lt;script&gt;</c> element: <c>&lt;/script</c> (any case)
    /// becomes <c>&lt;\/script</c> and <c>&lt;!--</c> becomes <c>\x3C!--</c>, the only sequences the HTML parser acts on
    /// inside a script. Both rewrites mean the same characters in a JavaScript string, template or regular expression,
    /// which is where they occur in the bundles. Every other <c>&lt;/</c> is left alone on purpose: rewriting a bare
    /// <c>&lt;/</c> breaks regular expression literals such as <c>/&lt;/g</c>, which Mermaid's bundle contains.</summary>
    internal static string EscapeScript(string script) =>
        ScriptEndRegex().Replace(script.Replace("<!--", "\\x3C!--", StringComparison.Ordinal), "<\\/$1");

    [GeneratedRegex("</(script)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ScriptEndRegex();

    /// <summary>Style text that cannot close its <c>&lt;style&gt;</c> element (<c>&lt;/</c> becomes <c>&lt;\/</c>).</summary>
    internal static string EscapeStyle(string css) => css.Replace("</", "<\\/", StringComparison.Ordinal);

    private static void AppendScript(StringBuilder page, string script) =>
        page.Append("<script>").Append(EscapeScript(script)).Append("</script>\n");

    private static void RenderBody(MarkdownDocument ast, HtmlExportOptions options, long imageBudget, TextWriter writer)
    {
        var renderer = new HtmlRenderer(writer);
        s_pipeline.Setup(renderer);
        var renderers = renderer.ObjectRenderers;
        var mathBlockRenderer = renderers.Find<HtmlMathBlockRenderer>();
        renderers.Replace<CodeBlockRenderer>(new ExportCodeBlockRenderer(options.Tokenizer, mathBlockRenderer));
        renderers.Replace<LinkInlineRenderer>(new ExportLinkRenderer(options, imageBudget));
        renderers.Replace<AutolinkInlineRenderer>(new ExportAutolinkRenderer());
        renderer.Render(ast);
        writer.Flush();
    }

    private static bool IsMermaid(string? info)
    {
        var trimmed = info.AsSpan().Trim();
        var end = trimmed.IndexOfAny(' ', '\t');
        return (end < 0 ? trimmed : trimmed[..end]).Equals("mermaid", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True for relative URLs, in-page anchors, and http, https and mailto links. Others (javascript:,
    /// data:, file:, …) must not become a clickable href: the page's CSP allows inline script, which would include a
    /// javascript: URL. Browsers drop tabs, newlines and leading controls from URLs, so the check does too.</summary>
    private static bool IsSafeLink(string? url)
    {
        if (string.IsNullOrEmpty(url))
        {
            return true;
        }

        var normalized = string.Concat(url.Where(c => c > ' '));
        // Network paths (//host, \\host, and mixes): under a file: base they would resolve to file://host/… (SMB on
        // Windows). The preview rejects them too (LinkResolver.Resolve).
        if (normalized.Length >= 2 && normalized[0] is ('/' or '\\') && normalized[1] is ('/' or '\\'))
        {
            return false;
        }

        var match = SchemeRegex().Match(normalized);
        return !match.Success || match.Groups[1].Value.ToLowerInvariant() is "http" or "https" or "mailto";
    }

    /// <summary>The text of an inline container (alt text, title): literal text, code, math source and entities.</summary>
    private static string PlainText(ContainerInline container)
    {
        var builder = new StringBuilder();
        AppendPlainText(container, builder);
        return builder.ToString();
    }

    private static void AppendPlainText(ContainerInline container, StringBuilder builder)
    {
        for (var child = container.FirstChild; child is not null; child = child.NextSibling)
        {
            switch (child)
            {
                case LiteralInline literal:
                    builder.Append(literal.Content.AsSpan());
                    break;
                case CodeInline code:
                    builder.Append(code.Content);
                    break;
                case MathInline math:
                    var fence = new string('$', math.DelimiterCount);
                    builder.Append(fence).Append(math.Content.AsSpan()).Append(fence);
                    break;
                case HtmlEntityInline entity:
                    builder.Append(entity.Transcoded.AsSpan());
                    break;
                case LineBreakInline:
                    builder.Append(' ');
                    break;
                case ContainerInline nested:
                    AppendPlainText(nested, builder);
                    break;
            }
        }
    }

    /// <summary>HTML-escapes text for element content and double-quoted attribute values.</summary>
    private static string Escape(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            builder.Append(c switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '"' => "&quot;",
                _ => null,
            });
            if (c is not ('&' or '<' or '>' or '"'))
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    /// <summary>Code blocks: Mermaid as <c>&lt;pre class="mermaid"&gt;</c>, others with the tokenizer's spans.</summary>
    private sealed class ExportCodeBlockRenderer(ICodeTokenizer? tokenizer, HtmlMathBlockRenderer? mathRenderer)
        : HtmlObjectRenderer<CodeBlock>
    {
        protected override void Write(HtmlRenderer renderer, CodeBlock obj)
        {
            // MathBlock derives from FencedCodeBlock: it keeps Markdig's math output for KaTeX.
            if (obj is MathBlock && mathRenderer is not null)
            {
                mathRenderer.Write(renderer, obj);
                return;
            }

            renderer.EnsureLine();
            var info = (obj as FencedCodeBlock)?.Info?.Trim();
            var code = obj.Lines.ToString();
            if (IsMermaid(info))
            {
                renderer.Write("<pre class=\"mermaid\">").Write(Escape(code)).WriteLine("</pre>");
                return;
            }

            renderer.Write("<pre><code");
            var language = string.IsNullOrEmpty(info) ? null : info.Split([' ', '\t'], 2)[0];
            if (!string.IsNullOrEmpty(language))
            {
                renderer.Write(" class=\"language-").Write(Escape(language)).Write("\"");
            }

            renderer.Write(">");
            WriteTokens(renderer, code, Tokenize(info, code));
            renderer.WriteLine("</code></pre>");
        }

        /// <summary>The tokenizer's tokens; null (plain code) when there is none or it throws.</summary>
        private IReadOnlyList<CodeToken>? Tokenize(string? info, string code)
        {
            try
            {
                return tokenizer?.Tokenize(info, code);
            }
            // A failing highlighter must not fail the export: that block is written plain.
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>The code, escaped, with a <c>tok-…</c> span per valid token. Tokens that overlap, fall outside
        /// the code or have no kind are written as plain text.</summary>
        private static void WriteTokens(HtmlRenderer renderer, string code, IReadOnlyList<CodeToken>? tokens)
        {
            var position = 0;
            foreach (var token in tokens ?? [])
            {
                if (token.Kind == TokenKind.None || token.Length <= 0 || token.Start < position
                    || token.Start > code.Length - token.Length)
                {
                    continue;
                }

                renderer.Write(Escape(code[position..token.Start]));
                renderer.Write("<span class=\"tok-").Write(token.Kind.ToString().ToLowerInvariant()).Write("\">");
                renderer.Write(Escape(code.Substring(token.Start, token.Length))).Write("</span>");
                position = token.Start + token.Length;
            }

            renderer.Write(Escape(code[position..]));
            if (code.Length > 0 && code[^1] != '\n')
            {
                renderer.Write("\n");
            }
        }
    }

    /// <summary>Links keep their href only when safe; images become data: URIs, allowed remote images or placeholder
    /// text.</summary>
    private sealed class ExportLinkRenderer(HtmlExportOptions options, long imageBudget) : LinkInlineRenderer
    {
        // One renderer serves one export: each resolved file is read once, and the total stays within the budget.
        private readonly Dictionary<string, string?> _embedded = new(StringComparer.Ordinal);
        private long _embeddedBytes;

        protected override void Write(HtmlRenderer renderer, LinkInline link)
        {
            var url = link.GetDynamicUrl?.Invoke() ?? link.Url ?? string.Empty;
            if (!link.IsImage)
            {
                if (IsSafeLink(url))
                {
                    base.Write(renderer, link);
                }
                else
                {
                    renderer.WriteChildren(link);
                }

                return;
            }

            var alt = PlainText(link);
            var src = ImageSource(url);
            if (src is null)
            {
                renderer.Write("<span class=\"image-placeholder\">")
                    .Write(Escape($"[image: {alt}] {url}"))
                    .Write("</span>");
                return;
            }

            renderer.Write("<img src=\"").Write(Escape(src)).Write("\" alt=\"").Write(Escape(alt)).Write("\"");
            if (!string.IsNullOrEmpty(link.Title))
            {
                renderer.Write(" title=\"").Write(Escape(link.Title)).Write("\"");
            }

            renderer.WriteAttributes(link);
            renderer.Write(">");
        }

        /// <summary>The src to embed, or null for the placeholder.</summary>
        private string? ImageSource(string url)
        {
            var trimmed = url.Trim();
            if (LinkResolver.IsRemote(trimmed))
            {
                return options.RemoteImagesAllowed ? trimmed : null;
            }

            if (trimmed.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
            {
                return trimmed;
            }

            var path = LinkResolver.ResolveLocalImage(trimmed, options.DocumentPath);
            if (path is null || !s_imageTypes.TryGetValue(Path.GetExtension(path), out var mediaType))
            {
                return null;
            }

            var fullPath = Path.GetFullPath(path);
            if (_embedded.TryGetValue(fullPath, out var cached))
            {
                return cached;
            }

            var uri = Embed(fullPath, mediaType);
            _embedded[fullPath] = uri;
            return uri;
        }

        private string? Embed(string path, string mediaType)
        {
            try
            {
                var file = new FileInfo(path);
                if (!file.Exists || file.Length > MaxImageBytes || _embeddedBytes + file.Length > imageBudget)
                {
                    return null;
                }

                var bytes = File.ReadAllBytes(path);
                if (_embeddedBytes + bytes.Length > imageBudget)
                {
                    return null;
                }

                _embeddedBytes += bytes.Length;
                return $"data:{mediaType};base64,{Convert.ToBase64String(bytes)}";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException
                                          or ArgumentException or System.Security.SecurityException)
            {
                return null;
            }
        }
    }

    /// <summary>Autolinks (<c>&lt;scheme:…&gt;</c>) with an unsafe scheme become plain text.</summary>
    private sealed class ExportAutolinkRenderer : AutolinkInlineRenderer
    {
        protected override void Write(HtmlRenderer renderer, AutolinkInline obj)
        {
            if (obj.IsEmail || IsSafeLink(obj.Url))
            {
                base.Write(renderer, obj);
            }
            else
            {
                renderer.Write(Escape(obj.Url));
            }
        }
    }
}
