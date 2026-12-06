using System.Text;
using MDownPad.Core.Files;
using MDownPad.Core.Text;

namespace MDownPad.Core.Tests.Files;

public sealed class DocumentFileServiceTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mdownpad-files-").FullName;
    private readonly DocumentFileService _service = new();

    public void Dispose()
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(_dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Directory.Delete(_dir, recursive: true);
    }

    private string P(string name) => Path.Combine(_dir, name);

    [Fact]
    public void Load_ReturnsTextEncodingAndStamp()
    {
        var path = P("a.md");
        File.WriteAllBytes(path, new byte[] { 0xEF, 0xBB, 0xBF, 0x68, 0x69 });

        var loaded = _service.Load(path);

        Assert.Equal(path, loaded.Path);
        Assert.Equal("hi", loaded.Text);
        Assert.Equal(new TextEncodingInfo(TextEncodingKind.Utf8, true), loaded.Encoding);
        Assert.Equal(5, loaded.Stamp.Length);
        Assert.Equal(DocumentFileService.GetStamp(path), loaded.Stamp);
    }

    [Fact]
    public void Save_ThenLoad_RoundTripsBytes()
    {
        var path = P("a.md");
        var text = "one\r\ntwo\nthree\rfour";
        var encoding = new TextEncodingInfo(TextEncodingKind.Utf8, true);

        var stamp = _service.Save(path, text, encoding);

        var expected = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes(text)).ToArray();
        Assert.Equal(expected, File.ReadAllBytes(path));
        Assert.Equal(expected.Length, stamp.Length);
        var loaded = _service.Load(path);
        Assert.Equal(text, loaded.Text);
        Assert.Equal(encoding, loaded.Encoding);
    }

    [Fact]
    public void Save_LeavesNoTempFiles()
    {
        var path = P("a.md");
        _service.Save(path, "x", TextEncodingInfo.Utf8NoBom);
        _service.Save(path, "y", TextEncodingInfo.Utf8NoBom);

        Assert.Equal(new[] { path }, Directory.GetFileSystemEntries(_dir));
    }

    [Fact]
    public void Save_Unrepresentable_ThrowsAndKeepsOriginal()
    {
        var path = P("a.md");
        var original = new byte[] { 0x63, 0x61, 0x66, 0xE9 };
        File.WriteAllBytes(path, original);

        Assert.Throws<UnrepresentableTextException>(
            () => _service.Save(path, "漢", new TextEncodingInfo(TextEncodingKind.Windows1252, false)));

        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Single(Directory.GetFileSystemEntries(_dir));
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void Save_PreservesUnixMode()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix only.");
        var path = P("a.md");
        File.WriteAllText(path, "old");
        var mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead;
        File.SetUnixFileMode(path, mode);

        _service.Save(path, "new", TextEncodingInfo.Utf8NoBom);

        Assert.Equal(mode, File.GetUnixFileMode(path));
        Assert.Equal("new", File.ReadAllText(path));
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void Save_PrivateFile_StaysPrivate()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix only.");
        var path = P("a.md");
        File.WriteAllText(path, "old");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);

        _service.Save(path, "new", TextEncodingInfo.Utf8NoBom);

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void GetStamp_Symlink_DescribesTarget()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix only.");
        var target = P("target.md");
        var link = P("link.md");
        File.WriteAllText(target, "a longer target content");
        File.CreateSymbolicLink(link, target);
        File.SetLastWriteTimeUtc(target, new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc));

        Assert.Equal(DocumentFileService.GetStamp(target), DocumentFileService.GetStamp(link));
        Assert.Equal(DocumentFileService.GetStamp(target), _service.Load(link).Stamp);

        File.Delete(target);
        Assert.Null(DocumentFileService.GetStamp(link));
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void Save_DanglingSymlink_CreatesTargetKeepsLink()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix only.");
        var target = P("target.md");
        var link = P("link.md");
        File.CreateSymbolicLink(link, "target.md");

        _service.Save(link, "new", TextEncodingInfo.Utf8NoBom);

        Assert.NotNull(new FileInfo(link).LinkTarget);
        Assert.Equal("new", File.ReadAllText(target));
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void Save_ThroughSymlink_WritesTargetKeepsLink()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix only.");
        var target = P("target.md");
        var link = P("link.md");
        File.WriteAllText(target, "old");
        File.CreateSymbolicLink(link, target);

        _service.Save(link, "new", TextEncodingInfo.Utf8NoBom);

        Assert.NotNull(new FileInfo(link).LinkTarget);
        Assert.Equal("new", File.ReadAllText(target));
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void Save_ReadOnlyDirectory_ThrowsIOExceptionOrUnauthorized()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only.");
        Assert.SkipWhen(Environment.UserName == "root", "Permissions are not enforced for root.");
        var path = P("a.md");
        File.WriteAllText(path, "old");
        File.SetUnixFileMode(_dir, UnixFileMode.UserRead | UnixFileMode.UserExecute);

        var ex = Record.Exception(() => _service.Save(path, "new", TextEncodingInfo.Utf8NoBom));

        Assert.True(ex is IOException or UnauthorizedAccessException, ex?.ToString());
        Assert.Equal("old", File.ReadAllText(path));
    }
}
