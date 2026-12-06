using System.Text.RegularExpressions;
using MDownPad.Core.Export;
using MDownPad.Core.Highlighting;
using MDownPad.Core.Markdown;

namespace MDownPad.Core.Tests.Export;

public sealed class HtmlExporterTests : IDisposable
{
    private const string Csp =
        "default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; font-src data:; img-src data:";

    private static readonly byte[] PngBytes =
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52];

    private readonly string _dir = Directory.CreateTempSubdirectory("mdownpad-export-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static string Export(string markdown, string? path = null, bool remote = false, ICodeTokenizer? tokenizer = null,
        string? baseHref = null) =>
        HtmlExporter.Export(ParsedDocument.Parse(markdown), new HtmlExportOptions(path, remote, tokenizer, baseHref));

    private string DocPath => Path.Combine(_dir, "notes.md");

    [Fact]
    public void Export_IsFullDocument_WithTitleFromFirstHeading()
    {
        var html = Export("Some text\n\n# Intro\n\n## Later\n");

        Assert.StartsWith("<!DOCTYPE html>", html);
        Assert.Contains("<title>Intro</title>", html);
        Assert.Contains("<meta charset=\"utf-8\">", html);
        Assert.EndsWith("</html>\n", html);
    }

    [Fact]
    public void Export_TitleIsEscaped()
    {
        var html = Export("# a </title><script>x</script> & `b`\n");

        Assert.Contains("<title>a &lt;/title&gt;&lt;script&gt;x&lt;/script&gt; &amp; b</title>", html);
    }

    [Fact]
    public void Export_TitleFallsBackToFileName()
    {
        Assert.Contains("<title>notes.md</title>", Export("no heading", DocPath));
        Assert.Contains("<title>Untitled</title>", Export("no heading"));
    }

    [Fact]
    public void Export_RawHtml_IsEscaped()
    {
        var html = Export("<script>alert(1)</script>\n\nInline <b onclick=\"x()\">bold</b>\n");

        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html);
        Assert.Contains("&lt;b onclick=&quot;x()&quot;&gt;", html);
        Assert.DoesNotContain("<b onclick", html);
    }

    [Fact]
    public void Export_HasCsp_WithoutRemoteImages()
    {
        var html = Export("text");

        Assert.Contains($"<meta http-equiv=\"Content-Security-Policy\" content=\"{Csp}\">", html);
    }

    [Fact]
    public void Export_CspAllowsHttpImages_WhenAllowed()
    {
        var html = Export("text", remote: true);

        Assert.Contains($"<meta http-equiv=\"Content-Security-Policy\" content=\"{Csp} http: https:\">", html);
    }

    [Fact]
    public void Export_LocalImage_IsDataUri()
    {
        File.WriteAllBytes(Path.Combine(_dir, "pic.png"), PngBytes);

        var html = Export("![A pic](pic.png)", DocPath);

        Assert.Contains($"<img src=\"data:image/png;base64,{Convert.ToBase64String(PngBytes)}\" alt=\"A pic\"", html);
        Assert.DoesNotContain("pic.png", html);
    }

    [Fact]
    public void Export_LocalImageOver20MiB_IsPlaceholder()
    {
        using (var stream = File.Create(Path.Combine(_dir, "big.png")))
        {
            stream.SetLength((20L * 1024 * 1024) + 1);
        }

        var html = Export("![Big](big.png)", DocPath);

        Assert.Contains("[image: Big] big.png", html);
        Assert.DoesNotContain("<img", html);
    }

    [Fact]
    public void Export_MissingLocalImage_IsPlaceholder()
    {
        var html = Export("![Gone](missing.png)", DocPath);

        Assert.Contains("[image: Gone] missing.png", html);
        Assert.DoesNotContain("<img", html);
    }

    [Fact]
    public void Export_RemoteImageNotAllowed_IsPlaceholderText_NoImgTag()
    {
        var html = Export("![Logo](https://example.com/a.png?x=1&y=2)");

        Assert.Contains("[image: Logo] https://example.com/a.png?x=1&amp;y=2", html);
        Assert.DoesNotContain("<img", html);
    }

    [Fact]
    public void Export_RemoteImageAllowed_KeepsUrl()
    {
        var html = Export("![Logo](https://example.com/a.png)", remote: true);

        Assert.Contains("<img src=\"https://example.com/a.png\" alt=\"Logo\"", html);
    }

    [Fact]
    public void Export_UnsafeLinkSchemes_LoseTheirHref()
    {
        var html = Export("[x](javascript:alert(1)) <javascript:alert(2)> [ok](https://example.com) [rel](other.md#a)");

        Assert.DoesNotContain("href=\"javascript:", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("href=\"https://example.com\"", html);
        Assert.Contains("href=\"other.md#a\"", html);
    }

    [Theory]
    [InlineData("//host/path")]
    [InlineData("\\\\host\\share")]
    [InlineData("/\\host/x")]
    [InlineData("\\/host/x")]
    [InlineData("/ /host/x")]
    public void Export_NetworkPathLinks_LoseTheirHref(string url)
    {
        var html = Export($"[x](<{url.Replace("\\", "\\\\")}>)");

        Assert.DoesNotContain("href=", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Export_CodeTokens_BecomeSpans()
    {
        var tokenizer = new FakeTokenizer();

        var html = Export("```cs\nvar x = \"<a>\";\n```\n", tokenizer: tokenizer);

        Assert.Equal(("cs", "var x = \"<a>\";"), tokenizer.Calls.Single());
        Assert.Contains(
            "<span class=\"tok-keyword\">var</span> x = <span class=\"tok-string\">&quot;&lt;a&gt;&quot;</span>;", html);
    }

    [Fact]
    public void Export_InvalidTokens_AreIgnored()
    {
        var tokenizer = new FakeTokenizer([new CodeToken(2, 100, TokenKind.Keyword), new CodeToken(-1, 2, TokenKind.Type)]);

        var html = Export("```cs\nabc\n```\n", tokenizer: tokenizer);

        Assert.Contains("abc", html);
        Assert.DoesNotContain("tok-", Body(html));
    }

    [Fact]
    public void Export_Mermaid_BecomesPreMermaid_AndInlinesLibrary()
    {
        var tokenizer = new FakeTokenizer();

        var html = Export("```mermaid\ngraph TD; A-->B;\n```\n", tokenizer: tokenizer);

        Assert.Contains("<pre class=\"mermaid\">graph TD; A--&gt;B;</pre>", html);
        Assert.Empty(tokenizer.Calls);
        Assert.Contains(HtmlExporter.EscapeScript(VendorAssets.MermaidJs)[..2000], html);
        Assert.Contains("mermaid.initialize", html);
    }

    [Fact]
    public void Export_NoMermaid_NoMermaidLibrary()
    {
        var html = Export("```js\nlet a;\n```\n");

        Assert.DoesNotContain(HtmlExporter.EscapeScript(VendorAssets.MermaidJs)[..2000], html);
        Assert.DoesNotContain("mermaid.initialize", html);
    }

    [Fact]
    public void Export_Math_InlinesKatex()
    {
        var html = Export("Inline $x^2$ and\n\n$$\n\\frac{a}{b}\n$$\n");

        Assert.Contains("<span class=\"math\">", html);
        Assert.Contains("<div class=\"math\">", html);
        Assert.Contains(HtmlExporter.EscapeScript(VendorAssets.KatexJs)[..2000], html);
        Assert.Contains(HtmlExporter.EscapeStyle(VendorAssets.KatexCss)[..2000], html);
        Assert.Contains("katex.render", html);
    }

    [Fact]
    public void Export_NoMath_NoKatex()
    {
        var html = Export("costs $5 and $10\n\n`$HOME`\n");

        Assert.DoesNotContain("katex.render", html);
        Assert.DoesNotContain("KaTeX_AMS", html);
        Assert.DoesNotContain("<script", html);
    }

    [Fact]
    public void Export_InlinedScripts_NeverContainClosingScriptTag()
    {
        var html = Export("# T\n\n$x$\n\n```mermaid\ngraph TD; A[\"</script><script>alert(1)</script>\"]-->B;\n```\n\n"
                          + "```html\n</script><!--<script>\n```\n");

        // Mermaid's bundle has "<!-->" in strings; with a later "<script" that puts the HTML parser in a state where
        // "</script>" no longer ends the element. The document's own "</script>" is HTML-escaped text.
        Assert.Contains("<!--", VendorAssets.MermaidJs);
        var opens = Regex.Matches(html, "<script", RegexOptions.IgnoreCase).Count;
        var closes = Regex.Matches(html, "</script", RegexOptions.IgnoreCase).Count;
        Assert.Equal(3, opens);
        Assert.Equal(3, closes);
        foreach (Match match in Regex.Matches(html, "<script>(.*?)</script>", RegexOptions.Singleline | RegexOptions.IgnoreCase))
        {
            Assert.DoesNotContain("</script", match.Groups[1].Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("<!--", match.Groups[1].Value);
        }

        Assert.Single(Regex.Matches(html, "</style", RegexOptions.IgnoreCase));
    }

    [Fact]
    public void EscapeScript_EscapesEndTagsAndCommentOpeners()
    {
        Assert.Equal("a=\"<\\/script>\";c=\"<\\/SCRIPT \";b=\"\\x3C!--\"",
            HtmlExporter.EscapeScript("a=\"</script>\";c=\"</SCRIPT \";b=\"<!--\""));
        Assert.Equal("x{content:\"<\\/style>\"}", HtmlExporter.EscapeStyle("x{content:\"</style>\"}"));
    }

    [Fact]
    public void EscapeScript_KeepsRegexLiterals()
    {
        // Mermaid's bundle has t.replace(/</g,"&lt;"): turning that "</" into "<\/" would escape the closing slash
        // and break the whole bundle with a syntax error.
        const string script = "t=t.replace(/</g,\"&lt;\");u=\"</span>\"";

        Assert.Equal(script, HtmlExporter.EscapeScript(script));
        Assert.Contains("(/</g,", VendorAssets.MermaidJs);
        Assert.Contains("(/</g,", HtmlExporter.EscapeScript(VendorAssets.MermaidJs));
    }

    [Fact]
    public void Export_BaseHref_WhenGiven()
    {
        var html = Export("[a](b.md)", baseHref: "file:///home/u/my docs/");

        Assert.Contains("<base href=\"file:///home/u/my docs/\">", html);
        Assert.DoesNotContain("<base", Export("[a](b.md)"));
    }

    [Fact]
    public void Export_ParseFallback_ShowsWarningAndSource()
    {
        var source = new string('>', 500) + " deep <b>";

        var doc = ParsedDocument.Parse(source);
        var html = HtmlExporter.Export(doc, new HtmlExportOptions(null, false, null));

        Assert.NotNull(doc.ParseWarning);
        Assert.Contains(doc.ParseWarning, html);
        Assert.Contains("<pre>&gt;&gt;&gt;", html);
        Assert.Contains("deep &lt;b&gt;</pre>", html);
    }

    [Fact]
    public void VendorAssets_AreDecompressed()
    {
        Assert.Contains("mermaid", VendorAssets.MermaidJs);
        Assert.Contains("katex", VendorAssets.KatexJs);
        Assert.Contains("@font-face", VendorAssets.KatexCss);
        Assert.DoesNotContain("url(fonts/", VendorAssets.KatexCss);
        Assert.Same(VendorAssets.KatexJs, VendorAssets.KatexJs);
    }

    [Fact]
    public void Export_KatexRender_DisablesTrust()
    {
        Assert.Contains("trust: false", Export("$x$"));
    }

    [Fact]
    public void Export_ThrowingTokenizer_WritesBlockPlain()
    {
        var html = Export("```cs\nvar x;\n```\n\n```cs\nvar y;\n```\n", tokenizer: new ThrowingTokenizer());

        Assert.Contains("<code class=\"language-cs\">var x;\n</code>", html);
        Assert.Contains("<code class=\"language-cs\">var y;\n</code>", html);
        Assert.DoesNotContain("tok-", Body(html));
    }

    [Fact]
    public void Export_ImagesOverTotalBudget_BecomePlaceholders()
    {
        var doc = WriteImages(3, 100);

        var html = HtmlExporter.Export(ParsedDocument.Parse("![a](i0.png) ![b](i1.png) ![c](i2.png)"),
            new HtmlExportOptions(doc, false, null), imageBudget: 250);

        Assert.Contains("<img src=\"data:image/png;base64,", html);
        Assert.Equal(2, Regex.Matches(html, "<img src=").Count);
        Assert.Contains("[image: c] i2.png", html);
    }

    [Fact]
    public void Export_SameImageTwice_CountsOnceAgainstBudget()
    {
        var doc = WriteImages(1, 100);

        var html = HtmlExporter.Export(ParsedDocument.Parse("![a](i0.png) ![b](./i0.png) ![c](i0.png)"),
            new HtmlExportOptions(doc, false, null), imageBudget: 150);

        Assert.Equal(3, Regex.Matches(html, "<img src=").Count);
        Assert.DoesNotContain("image-placeholder\">", Body(html));
    }

    private string WriteImages(int count, int size)
    {
        for (var i = 0; i < count; i++)
        {
            File.WriteAllBytes(Path.Combine(_dir, $"i{i}.png"), new byte[size]);
        }

        return DocPath;
    }

    private sealed class ThrowingTokenizer : ICodeTokenizer
    {
        public IReadOnlyList<CodeToken>? Tokenize(string? info, string code) => throw new InvalidOperationException("boom");
    }

    private static string Body(string html) => html[html.IndexOf("<body>", StringComparison.Ordinal)..];

    private sealed class FakeTokenizer(IReadOnlyList<CodeToken>? fixedTokens = null) : ICodeTokenizer
    {
        public List<(string? Info, string Code)> Calls { get; } = [];

        public IReadOnlyList<CodeToken>? Tokenize(string? info, string code)
        {
            Calls.Add((info, code));
            return fixedTokens ?? [new CodeToken(0, 3, TokenKind.Keyword), new CodeToken(8, 5, TokenKind.String)];
        }
    }
}
