using MDownPad.Core.Files;

namespace MDownPad.Core.Tests.Files;

public sealed class PathIdentityTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mdownpad-ident-").FullName;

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
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only.");
        var target = Path.Combine(_dir, "t.md");
        var link = Path.Combine(_dir, "l.md");
        File.WriteAllText(target, "x");
        File.CreateSymbolicLink(link, target);

        Assert.True(PathIdentity.AreSame(link, target));
    }

    [Fact]
    public void PathIdentity_AncestorDirectorySymlink_IsSame()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only.");
        var deep = Path.Combine(_dir, "a", "b", "c");
        Directory.CreateDirectory(deep);
        File.WriteAllText(Path.Combine(deep, "f.md"), "x");
        var link = Path.Combine(_dir, "link");
        Directory.CreateSymbolicLink(link, Path.Combine(_dir, "a", "b"));

        Assert.True(PathIdentity.AreSame(Path.Combine(link, "c", "f.md"), Path.Combine(deep, "f.md")));
    }

    [Fact]
    public void PathIdentity_FileLinkIntoLinkedDir_IsSame()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only.");
        var real = Path.Combine(_dir, "real");
        Directory.CreateDirectory(real);
        File.WriteAllText(Path.Combine(real, "f.md"), "x");
        var dirLink = Path.Combine(_dir, "dirlink");
        Directory.CreateSymbolicLink(dirLink, real);
        var fileLink = Path.Combine(_dir, "file.md");
        File.CreateSymbolicLink(fileLink, Path.Combine("dirlink", "f.md"));

        Assert.True(PathIdentity.AreSame(fileLink, Path.Combine(real, "f.md")));
    }

    [Fact]
    public void PathIdentity_NonexistentPath_ReturnsFullPath()
    {
        var path = Path.Combine(_dir, "missing.md");
        var full = Path.GetFullPath(path);
        // Key is upper-invariant on Windows (see PathIdentity_CaseInsensitiveOnWindows).
        Assert.Equal(OperatingSystem.IsWindows() ? full.ToUpperInvariant() : full, PathIdentity.Key(path));
    }

    [Fact]
    public void PathIdentity_CaseInsensitiveOnWindows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        Assert.True(PathIdentity.AreSame(@"C:\Temp\A.md", @"c:\temp\a.MD"));
    }
}
