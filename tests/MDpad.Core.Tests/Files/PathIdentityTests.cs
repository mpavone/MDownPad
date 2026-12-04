using MDpad.Core.Files;

namespace MDpad.Core.Tests.Files;

public sealed class PathIdentityTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mdpad-ident-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void PathIdentity_RelativeAndAbsolute_AreSame()
    {
        var abs = Path.Combine(_dir, "a.md");
        File.WriteAllText(abs, "x");
        var rel = Path.GetRelativePath(Directory.GetCurrentDirectory(), abs);

        Assert.True(PathIdentity.AreSame(rel, abs));
        Assert.Equal(PathIdentity.Key(abs), PathIdentity.Key(Path.Combine(_dir, ".", "sub", "..", "a.md")));
    }

    [Fact]
    public void PathIdentity_SymlinkAndTarget_AreSame()
    {
        if (!OperatingSystem.IsLinux()) return;
        var target = Path.Combine(_dir, "t.md");
        var link = Path.Combine(_dir, "l.md");
        File.WriteAllText(target, "x");
        File.CreateSymbolicLink(link, target);

        Assert.True(PathIdentity.AreSame(link, target));
    }

    [Fact]
    public void PathIdentity_NonexistentPath_ReturnsFullPath()
    {
        var path = Path.Combine(_dir, "missing.md");
        Assert.Equal(Path.GetFullPath(path), PathIdentity.Key(path));
    }

    [Fact]
    public void PathIdentity_CaseInsensitiveOnWindows()
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.True(PathIdentity.AreSame(@"C:\Temp\A.md", @"c:\temp\a.MD"));
    }
}
