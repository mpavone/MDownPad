using MDownPad.Core.Markdown;

namespace MDownPad.Core.Tests.Markdown;

public class LinkResolverTests
{
    private static readonly string Doc = Path.GetFullPath(Path.Combine(Path.DirectorySeparatorChar.ToString(), "d", "readme.md"));
    private static readonly string Dir = Path.GetDirectoryName(Doc)!;

    [Theory]
    [InlineData("https://x.y/a")]
    [InlineData("HTTP://x.y/a")]
    [InlineData("mailto:a@b.c")]
    public void Resolve_ExternalSchemes(string url)
    {
        Assert.IsType<LinkTarget.External>(LinkResolver.Resolve(url, Doc));
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///etc/passwd")]
    [InlineData("ftp://x")]
    [InlineData("data:text/html,hi")]
    [InlineData("vbscript:x")]
    [InlineData("custom-app:open")]
    [InlineData("//evil.example/x")]
    [InlineData("")]
    [InlineData("   ")]
    public void Resolve_OtherSchemesAndEmpty_AreUnsupported(string url)
    {
        Assert.IsType<LinkTarget.Unsupported>(LinkResolver.Resolve(url, Doc));
    }

    [Fact]
    public void Resolve_Anchor()
    {
        Assert.Equal(new LinkTarget.Anchor("intro"), LinkResolver.Resolve("#intro", Doc));
    }

    [Fact]
    public void Resolve_MarkdownFileWithAnchor()
    {
        Assert.Equal(
            new LinkTarget.MarkdownFile(Path.GetFullPath(Path.Combine(Dir, "docs", "guide.md")), "setup"),
            LinkResolver.Resolve("docs/guide.md#setup", Doc));
    }

    [Theory]
    [InlineData("a.markdown")]
    [InlineData("a.mdown")]
    [InlineData("a.MD")]
    public void Resolve_OtherMarkdownExtensions(string url)
    {
        Assert.Equal(
            new LinkTarget.MarkdownFile(Path.GetFullPath(Path.Combine(Dir, url)), null),
            LinkResolver.Resolve(url, Doc));
    }

    [Fact]
    public void Resolve_DecodesUrlAndStripsQuery()
    {
        Assert.Equal(
            new LinkTarget.MarkdownFile(Path.GetFullPath(Path.Combine(Dir, "my file.md")), null),
            LinkResolver.Resolve("my%20file.md?x=1", Doc));
    }

    [Fact]
    public void Resolve_NonMarkdownIsLocalFile()
    {
        Assert.Equal(
            new LinkTarget.LocalFile(Path.GetFullPath(Path.Combine(Dir, "img", "a.png"))),
            LinkResolver.Resolve("img/a.png", Doc));
    }

    [Fact]
    public void Resolve_RelativeWithoutDocument_IsUnsupported()
    {
        Assert.IsType<LinkTarget.Unsupported>(LinkResolver.Resolve("img/a.png", null));
    }

    [Fact]
    public void Resolve_AbsolutePath_IsLocal()
    {
        var abs = Path.GetFullPath(Path.Combine(Path.DirectorySeparatorChar.ToString(), "etc", "x.md"));
        Assert.Equal(new LinkTarget.MarkdownFile(abs, null), LinkResolver.Resolve(abs, Doc));
    }

    [Theory]
    [InlineData(@"C:\x.md")]
    [InlineData("C:/x.md")]
    public void Resolve_WindowsDrivePath_IsNotAScheme(string url)
    {
        Assert.Equal(new LinkTarget.MarkdownFile(url, null), LinkResolver.Resolve(url, null));
    }

    [Fact]
    public void ResolveLocalImage_Relative()
    {
        Assert.Equal(Path.GetFullPath(Path.Combine(Dir, "img", "a.png")), LinkResolver.ResolveLocalImage("img/a.png", Doc));
    }

    [Theory]
    [InlineData("https://x.y/a.png")]
    [InlineData("data:image/png;base64,AAAA")]
    [InlineData("file:///etc/a.png")]
    public void ResolveLocalImage_NonLocal_IsNull(string url)
    {
        Assert.Null(LinkResolver.ResolveLocalImage(url, Doc));
    }

    [Fact]
    public void ResolveLocalImage_RelativeWithoutDocument_IsNull()
    {
        Assert.Null(LinkResolver.ResolveLocalImage("img/a.png", null));
    }

    [Theory]
    [InlineData("http://a/b.png", true)]
    [InlineData("HTTPS://a/b.png", true)]
    [InlineData("img/a.png", false)]
    [InlineData("mailto:a@b.c", false)]
    public void IsRemote(string url, bool expected)
    {
        Assert.Equal(expected, LinkResolver.IsRemote(url));
    }

    [Fact]
    public void Resolve_External_KeepsUri()
    {
        var result = Assert.IsType<LinkTarget.External>(LinkResolver.Resolve("https://x.y/a?b=1", Doc));
        Assert.Equal("https", result.Uri.Scheme);
        Assert.Equal("https://x.y/a?b=1", result.Uri.AbsoluteUri);
    }

    [Fact]
    public void Resolve_LoneHash_IsUnsupported()
    {
        Assert.IsType<LinkTarget.Unsupported>(LinkResolver.Resolve("#", Doc));
    }

    [Fact]
    public void Resolve_EmptyFragment_HasNullAnchor()
    {
        var result = Assert.IsType<LinkTarget.MarkdownFile>(LinkResolver.Resolve("docs/x.md#", Doc));
        Assert.Null(result.Anchor);
    }

    [Fact]
    public void Resolve_NulCharacter_IsUnsupported()
    {
        Assert.IsType<LinkTarget.Unsupported>(LinkResolver.Resolve("a%00.md", Doc));
    }

    [Fact]
    public void Resolve_ControlCharacter_IsUnsupported()
    {
        Assert.IsType<LinkTarget.Unsupported>(LinkResolver.Resolve("java\tscript:alert(1)", Doc));
    }

    [Fact]
    public void Resolve_OverlongPath_IsUnsupported()
    {
        Assert.IsType<LinkTarget.Unsupported>(LinkResolver.Resolve(new string('a', 5000) + ".md", Doc));
    }

    [Theory]
    [InlineData(@"\\server\share\x.md")]
    [InlineData("%5C%5Cserver%5Cshare%5Cx.md")]
    [InlineData("/\\server/share/x.md")]
    public void Resolve_BackslashUnc_IsUnsupported(string url)
    {
        Assert.IsType<LinkTarget.Unsupported>(LinkResolver.Resolve(url, Doc));
    }

    [Fact]
    public void ResolveLocalImage_NulCharacter_IsNull()
    {
        Assert.Null(LinkResolver.ResolveLocalImage("a%00.png", Doc));
    }

    [Theory]
    [InlineData(@"\\server\share\a.png")]
    [InlineData("%5C%5Cserver%5Cshare%5Ca.png")]
    [InlineData("//server/share/a.png")]
    public void ResolveLocalImage_Unc_IsNull(string url)
    {
        Assert.Null(LinkResolver.ResolveLocalImage(url, Doc));
    }

    [Fact]
    public void ResolveLocalImage_DecodesAndStripsQueryAndFragment()
    {
        Assert.Equal(
            Path.GetFullPath(Path.Combine(Dir, "my img.png")),
            LinkResolver.ResolveLocalImage("my%20img.png?v=2#frag", Doc));
    }
}
