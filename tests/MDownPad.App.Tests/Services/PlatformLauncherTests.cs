using System.Diagnostics;
using MDownPad.App.Services;
using MDownPad.Core.Settings;

namespace MDownPad.App.Tests.Services;

public class PlatformLauncherTests
{
    private static readonly string FakeWindowsDir = Path.Combine(Path.GetTempPath(), "FakeWindows");

    private readonly List<ProcessStartInfo> _started = [];
    private readonly HashSet<string> _existingFiles = ["/opt/tools/xdg-open", PlatformLauncher.FallbackXdgOpen];
    private string? _searchPath = "/opt/tools:/usr/bin";

    private PlatformLauncher Launcher(HostOs os) =>
        new(_started.Add, os, FakeWindowsDir, () => _searchPath, _existingFiles.Contains);

    [Theory]
    [InlineData("https://example.com/a?b=c")]
    [InlineData("http://example.com")]
    [InlineData("mailto:someone@example.com")]
    public void OpenUri_Windows_AllowedScheme_StartsWithShellExecute(string uri)
    {
        Launcher(HostOs.Windows).OpenUri(new Uri(uri));

        var info = Assert.Single(_started);
        Assert.True(info.UseShellExecute);
        Assert.Equal(new Uri(uri).AbsoluteUri, info.FileName);
    }

    [Theory]
    [InlineData("https://example.com/a?b=c&d=$(id)")]
    [InlineData("http://example.com")]
    [InlineData("mailto:someone@example.com")]
    public void OpenUri_Linux_AllowedScheme_StartsAbsoluteXdgOpenWithArgumentList(string uri)
    {
        Launcher(HostOs.Linux).OpenUri(new Uri(uri));

        var info = Assert.Single(_started);
        Assert.False(info.UseShellExecute);
        Assert.Equal("/opt/tools/xdg-open", info.FileName);
        Assert.Equal([new Uri(uri).AbsoluteUri], info.ArgumentList);
        Assert.Equal(string.Empty, info.Arguments);
    }

    [Fact]
    public void OpenUri_Linux_XdgOpenMissing_DoesNothing()
    {
        _existingFiles.Clear();
        _searchPath = "bin";

        Launcher(HostOs.Linux).OpenUri(new Uri("https://example.com"));

        Assert.Empty(_started);
    }

    [Theory]
    [InlineData("file:///etc/passwd")]
    [InlineData("javascript:alert(1)")]
    [InlineData("ftp://example.com/x")]
    [InlineData("smb://server/share")]
    public void OpenUri_OtherScheme_Ignored(string uri)
    {
        Launcher(HostOs.Windows).OpenUri(new Uri(uri));

        Assert.Empty(_started);
    }

    [Fact]
    public void OpenUri_RelativeUri_Ignored()
    {
        Launcher(HostOs.Linux).OpenUri(new Uri("docs/readme.md", UriKind.Relative));

        Assert.Empty(_started);
    }

    [Fact]
    public void RevealInFileManager_Linux_OpensContainingDirectoryWithArgumentList()
    {
        var path = Path.Combine(Path.GetTempPath(), "dir with space", "a file.txt");

        Launcher(HostOs.Linux).RevealInFileManager(path);

        var info = Assert.Single(_started);
        Assert.False(info.UseShellExecute);
        Assert.Equal("/opt/tools/xdg-open", info.FileName);
        Assert.Empty(info.Arguments);
        Assert.Equal([Path.GetDirectoryName(Path.GetFullPath(path))!], info.ArgumentList);
    }

    [Fact]
    public void RevealInFileManager_Windows_SelectsFileInExplorer()
    {
        var path = Path.Combine(Path.GetTempPath(), "x.txt");

        Launcher(HostOs.Windows).RevealInFileManager(path);

        var info = Assert.Single(_started);
        Assert.False(info.UseShellExecute);
        Assert.Equal(Path.Combine(FakeWindowsDir, "explorer.exe"), info.FileName);
        Assert.True(Path.IsPathRooted(info.FileName));
        Assert.Equal(["/select," + Path.GetFullPath(path)], info.ArgumentList);
    }

    [Theory]
    [InlineData("relative.html")]
    [InlineData("/tmp/program.sh")]
    [InlineData("/tmp/evil.html\n")]
    [InlineData("//server/share/x.html")]
    public void OpenFile_NotAnAbsoluteHtmlFile_Ignored(string path)
    {
        Assert.False(Launcher(HostOs.Linux).OpenFile(path));

        Assert.Empty(_started);
    }

    [Fact]
    public void OpenFile_Linux_XdgOpenMissing_ReturnsFalse()
    {
        _existingFiles.Clear();
        _searchPath = "bin";

        Assert.False(Launcher(HostOs.Linux).OpenFile("/tmp/a.html"));
        Assert.Empty(_started);
    }

    [Fact]
    public void OpenFile_StartThrows_ReturnsFalse()
    {
        var launcher = new PlatformLauncher(
            _ => throw new System.ComponentModel.Win32Exception("no browser"), HostOs.Linux, FakeWindowsDir,
            () => _searchPath, _existingFiles.Contains);

        Assert.False(launcher.OpenFile("/tmp/a.html"));
    }

    [Fact]
    public void OpenFile_Linux_PassesPathAsSingleArgument()
    {
        // A real path of the host, as the app passes (the preview cache file); a Unix literal is not fully
        // qualified when the tests run on Windows.
        var path = Path.Combine(Path.GetTempPath(), "my preview", "a.html");

        Assert.True(Launcher(HostOs.Linux).OpenFile(path));

        var info = Assert.Single(_started);
        Assert.False(info.UseShellExecute);
        Assert.Equal([path], info.ArgumentList);
    }

    [Fact]
    public void RevealInFileManager_Windows_NoWindowsDirectory_Ignored()
    {
        var launcher = new PlatformLauncher(_started.Add, HostOs.Windows, string.Empty, () => null, _ => true);

        launcher.RevealInFileManager(Path.Combine(Path.GetTempPath(), "x.txt"));

        Assert.Empty(_started);
    }

    [Fact]
    public void RevealInFileManager_MacOS_UsesAbsoluteOpenWithRevealFlag()
    {
        var path = Path.Combine(Path.GetTempPath(), "x y.txt");

        Launcher(HostOs.MacOS).RevealInFileManager(path);

        var info = Assert.Single(_started);
        Assert.False(info.UseShellExecute);
        Assert.Equal("/usr/bin/open", info.FileName);
        Assert.Equal(["-R", Path.GetFullPath(path)], info.ArgumentList);
    }

    [Fact]
    public void RevealInFileManager_Linux_SkipsEmptyAndRelativePathEntries()
    {
        _existingFiles.Add("bin/xdg-open");
        _existingFiles.Add("xdg-open");
        _searchPath = ":bin:.:./tools:/opt/tools";

        Launcher(HostOs.Linux).RevealInFileManager(Path.Combine(Path.GetTempPath(), "x.txt"));

        Assert.Equal("/opt/tools/xdg-open", Assert.Single(_started).FileName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("bin:.")]
    public void RevealInFileManager_Linux_NotOnAbsolutePath_FallsBackToUsrBin(string? searchPath)
    {
        _existingFiles.Add("bin/xdg-open");
        _searchPath = searchPath;

        Launcher(HostOs.Linux).RevealInFileManager(Path.Combine(Path.GetTempPath(), "x.txt"));

        Assert.Equal(PlatformLauncher.FallbackXdgOpen, Assert.Single(_started).FileName);
    }

    [Fact]
    public void RevealInFileManager_Linux_XdgOpenMissing_DoesNothing()
    {
        _existingFiles.Clear();
        _existingFiles.Add("bin/xdg-open");
        _searchPath = "bin:/opt/tools";

        Launcher(HostOs.Linux).RevealInFileManager(Path.Combine(Path.GetTempPath(), "x.txt"));

        Assert.Empty(_started);
    }

    [Theory]
    [InlineData("")]
    [InlineData("relative/file.txt")]
    [InlineData("/tmp/bad\nname")]
    [InlineData("//server/share/file.txt")]
    public void RevealInFileManager_InvalidPath_Ignored(string path)
    {
        Launcher(HostOs.Linux).RevealInFileManager(path);

        Assert.Empty(_started);
    }

    [Fact]
    public void Start_Failure_IsSwallowed()
    {
        var launcher = new PlatformLauncher(
            _ => throw new System.ComponentModel.Win32Exception(), HostOs.Linux, FakeWindowsDir, () => "/usr/bin", _ => true);

        launcher.OpenUri(new Uri("https://example.com"));
        launcher.RevealInFileManager(Path.Combine(Path.GetTempPath(), "x.txt"));
    }
}
