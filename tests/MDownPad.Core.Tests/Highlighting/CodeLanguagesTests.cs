using MDownPad.Core.Highlighting;

namespace MDownPad.Core.Tests.Highlighting;

public class CodeLanguagesTests
{
    [Theory]
    [InlineData("cs", "C#")]
    [InlineData("csharp", "C#")]
    [InlineData("c#", "C#")]
    [InlineData("js", "JavaScript")]
    [InlineData("javascript", "JavaScript")]
    [InlineData("ts", "JavaScript")]
    [InlineData("typescript", "JavaScript")]
    [InlineData("jsx", "JavaScript")]
    [InlineData("tsx", "JavaScript")]
    [InlineData("py", "Python")]
    [InlineData("python", "Python")]
    [InlineData("sh", "Shell")]
    [InlineData("bash", "Shell")]
    [InlineData("shell", "Shell")]
    [InlineData("zsh", "Shell")]
    [InlineData("console", "Shell")]
    [InlineData("yml", "YAML")]
    [InlineData("yaml", "YAML")]
    [InlineData("ps1", "PowerShell")]
    [InlineData("powershell", "PowerShell")]
    [InlineData("pwsh", "PowerShell")]
    [InlineData("sql", "TSQL")]
    [InlineData("tsql", "TSQL")]
    [InlineData("xml", "XML")]
    [InlineData("xaml", "XML")]
    [InlineData("axaml", "XML")]
    [InlineData("csproj", "XML")]
    [InlineData("svg", "XML")]
    [InlineData("html", "HTML")]
    [InlineData("htm", "HTML")]
    [InlineData("css", "CSS")]
    [InlineData("json", "Json")]
    [InlineData("jsonc", "Json")]
    [InlineData("diff", "Patch")]
    [InlineData("patch", "Patch")]
    [InlineData("c", "C++")]
    [InlineData("cpp", "C++")]
    [InlineData("c++", "C++")]
    [InlineData("h", "C++")]
    [InlineData("hpp", "C++")]
    [InlineData("java", "Java")]
    [InlineData("php", "PHP")]
    [InlineData("vb", "VB")]
    [InlineData("vbnet", "VB")]
    [InlineData("tex", "TeX")]
    [InlineData("latex", "TeX")]
    [InlineData("CSharp", "C#")]
    [InlineData("  PY  ", "Python")]
    public void Resolve_MapsAliases(string info, string expected) =>
        Assert.Equal(expected, CodeLanguages.Resolve(info));

    [Theory]
    [InlineData("rust")]
    [InlineData("Mermaid")]
    [InlineData("")]
    [InlineData(null)]
    public void Resolve_UnknownMermaidOrMissing_IsNull(string? info) =>
        Assert.Null(CodeLanguages.Resolve(info));

    [Fact]
    public void Resolve_UsesFirstWordOnly() =>
        Assert.Equal("Python", CodeLanguages.Resolve("python title=x"));

    [Theory]
    [InlineData("Comment", TokenKind.Comment)]
    [InlineData("DocComment", TokenKind.Comment)]
    [InlineData("String", TokenKind.String)]
    [InlineData("XmlString", TokenKind.String)]
    [InlineData("Char", TokenKind.String)]
    [InlineData("Character", TokenKind.String)]
    [InlineData("Digits", TokenKind.Number)]
    [InlineData("NumberLiteral", TokenKind.Number)]
    [InlineData("Number", TokenKind.Number)]
    [InlineData("Keywords", TokenKind.Keyword)]
    [InlineData("Modifiers", TokenKind.Keyword)]
    [InlineData("Visibility", TokenKind.Keyword)]
    [InlineData("ControlStatements", TokenKind.Keyword)]
    [InlineData("TrueFalse", TokenKind.Keyword)]
    [InlineData("Types", TokenKind.Type)]
    [InlineData("ReferenceTypes", TokenKind.Type)]
    [InlineData("ValueTypeKeywords", TokenKind.Type)]
    [InlineData("Preprocessor", TokenKind.Preprocessor)]
    [InlineData("XmlTag", TokenKind.Tag)]
    [InlineData("HtmlTag", TokenKind.Tag)]
    [InlineData("Attribute", TokenKind.Attribute)]
    [InlineData("AttributeName", TokenKind.Attribute)]
    [InlineData("Punctuation", TokenKind.None)]
    [InlineData("Unknown", TokenKind.None)]
    [InlineData("", TokenKind.None)]
    [InlineData(null, TokenKind.None)]
    public void KindFromColorName_FollowsSpecRules(string? name, TokenKind expected) =>
        Assert.Equal(expected, CodeLanguages.KindFromColorName(name));

    [Fact]
    public void Limits_AreSpecified()
    {
        Assert.Equal(2000, CodeLanguages.MaxLines);
        Assert.Equal(100_000, CodeLanguages.MaxChars);
    }
}
