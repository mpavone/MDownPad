using MDownPad.Core.Association;

namespace MDownPad.Core.Tests.Association;

public sealed class ToolLocatorTests
{
    [Fact]
    public void Skips_relative_and_empty_entries()
    {
        var found = ToolLocator.Find("tool", ":rel/bin:/a/", p => p is "rel/bin/tool" or "/tool" or "/a/tool");

        Assert.Equal("/a/tool", found);
    }

    [Fact]
    public void Returns_first_absolute_hit()
    {
        var found = ToolLocator.Find("tool", "/a:/b", _ => true);

        Assert.Equal("/a/tool", found);
    }

    [Fact]
    public void Falls_back_to_usr_bin()
    {
        Assert.Equal("/usr/bin/tool", ToolLocator.Find("tool", "/a", p => p == "/usr/bin/tool"));
        Assert.Equal("/usr/bin/tool", ToolLocator.Find("tool", null, p => p == "/usr/bin/tool"));
    }

    [Fact]
    public void Returns_null_when_nothing_exists() =>
        Assert.Null(ToolLocator.Find("tool", "/a:/b", _ => false));
}
