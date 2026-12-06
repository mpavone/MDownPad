using MDownPad.Core.Association;

namespace MDownPad.Core.Tests.Association;

public sealed class MimeAppsListTests
{
    private const string Id = "io.github.mdownpad.MDownPad.desktop";

    [Fact]
    public void RoundTrip_PreservesUnrelatedContentExactly()
    {
        const string input =
            "# comment\r\n\r\n[Added Associations]\r\ntext/plain=gedit.desktop;\r\n" +
            "[Default Applications]\r\ntext/markdown=old.desktop\r\nimage/png=v.desktop\r\n" +
            "[Other Stuff]\r\nfoo = bar";

        var list = MimeAppsList.Parse(input);
        Assert.Equal(input, list.ToString());

        list.Set(MimeAppsList.DefaultSection, "text/markdown", "a.desktop");

        Assert.Equal(input.Replace("text/markdown=old.desktop", "text/markdown=a.desktop"), list.ToString());
        Assert.Equal("a.desktop", list.Get(MimeAppsList.DefaultSection, "text/markdown"));
    }

    [Fact]
    public void Set_MissingSection_AppendsSectionAtEnd()
    {
        var list = MimeAppsList.Parse("[Added Associations]\ntext/plain=g.desktop;");

        list.Set(MimeAppsList.DefaultSection, "text/markdown", "a.desktop");

        var text = list.ToString();
        Assert.StartsWith("[Added Associations]\ntext/plain=g.desktop;\n", text);
        Assert.EndsWith("\n[Default Applications]\ntext/markdown=a.desktop\n", text);
    }

    [Fact]
    public void Set_NewKeyInExistingSection_AppendsAfterLastEntry()
    {
        var list = MimeAppsList.Parse("[Default Applications]\na/b=x.desktop\n\n[Added Associations]\nc/d=y;\n");

        list.Set(MimeAppsList.DefaultSection, "text/markdown", "a.desktop");

        Assert.Equal(
            "[Default Applications]\na/b=x.desktop\ntext/markdown=a.desktop\n\n[Added Associations]\nc/d=y;\n",
            list.ToString());
    }

    [Fact]
    public void Get_DuplicateKeys_ReturnsFirst()
    {
        var list = MimeAppsList.Parse("[Default Applications]\nk=one\nk=two\n");

        Assert.Equal("one", list.Get(MimeAppsList.DefaultSection, "k"));
        Assert.Null(list.Get(MimeAppsList.AddedSection, "k"));
    }

    [Fact]
    public void Remove_RemovesAllDuplicates()
    {
        var list = MimeAppsList.Parse("[Default Applications]\nk=one\nm=keep\nk=two\n");

        list.Remove(MimeAppsList.DefaultSection, "k");

        Assert.Equal("[Default Applications]\nm=keep\n", list.ToString());
    }

    [Fact]
    public void RemoveDesktopId_KeepsOtherIds()
    {
        var list = MimeAppsList.Parse($"[Added Associations]\ntext/markdown=x.desktop;{Id};\n");

        list.RemoveDesktopId(MimeAppsList.AddedSection, "text/markdown", Id);

        Assert.Equal("[Added Associations]\ntext/markdown=x.desktop;\n", list.ToString());
    }

    [Fact]
    public void RemoveDesktopId_OnlyOurId_RemovesLine()
    {
        var list = MimeAppsList.Parse($"[Added Associations]\ntext/markdown={Id};\nother=z;\n");

        list.RemoveDesktopId(MimeAppsList.AddedSection, "text/markdown", Id);

        Assert.Equal("[Added Associations]\nother=z;\n", list.ToString());
    }

    [Fact]
    public void Parse_Empty_ThenSet_ProducesValidFile()
    {
        var list = MimeAppsList.Parse("");

        list.Set(MimeAppsList.DefaultSection, "text/markdown", "a.desktop");

        Assert.Equal("[Default Applications]\ntext/markdown=a.desktop\n", list.ToString());
    }
}
