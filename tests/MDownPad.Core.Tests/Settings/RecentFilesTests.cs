using MDownPad.Core.Settings;

namespace MDownPad.Core.Tests.Settings;

public sealed class RecentFilesTests
{
    private static string P(string name) => Path.Combine(Path.GetTempPath(), "mdownpad-recent-nonexistent", name);

    [Fact]
    public void RecentFiles_Add_MovesDuplicateToTop()
    {
        var list = new List<string> { P("a.md"), P("b.md"), P("c.md") };
        var sameAsC = Path.Combine(Path.GetTempPath(), "mdownpad-recent-nonexistent", ".", "c.md");

        RecentFiles.Add(list, sameAsC);

        Assert.Equal(3, list.Count);
        Assert.Equal(sameAsC, list[0]);
        Assert.Equal(P("a.md"), list[1]);
        Assert.Equal(P("b.md"), list[2]);
    }

    [Fact]
    public void RecentFiles_Add_TrimsToTen()
    {
        var list = new List<string>();
        for (var i = 0; i < 12; i++)
        {
            RecentFiles.Add(list, P($"{i}.md"));
        }

        Assert.Equal(RecentFiles.Max, list.Count);
        Assert.Equal(P("11.md"), list[0]);
        Assert.Equal(P("2.md"), list[^1]);
    }

    [Fact]
    public void RecentFiles_Remove()
    {
        var list = new List<string> { P("a.md"), P("b.md") };

        RecentFiles.Remove(list, P("a.md"));

        Assert.Equal([P("b.md")], list);
    }
}
