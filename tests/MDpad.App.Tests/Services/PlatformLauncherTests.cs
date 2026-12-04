using System.Diagnostics;
using MDpad.App.Services;
using MDpad.Core.Settings;

namespace MDpad.App.Tests.Services;

public class PlatformLauncherTests
{
    private readonly List<ProcessStartInfo> _started = [];

    private PlatformLauncher Launcher(HostOs os) => new(_started.Add, os);

    [Theory]
    [InlineData("https://example.com/a?b=c")]
    [InlineData("http://example.com")]
    [InlineData("mailto:someone@example.com")]
    public void OpenUri_AllowedScheme_StartsWithShellExecute(string uri)
    {
        Launcher(HostOs.Linux).OpenUri(new Uri(uri));

        var info = Assert.Single(_started);
        Assert.True(info.UseShellExecute);
        Assert.Equal(new Uri(uri).AbsoluteUri, info.FileName);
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
        Assert.Equal("xdg-open", info.FileName);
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
        Assert.Equal("explorer.exe", info.FileName);
        Assert.Equal(["/select," + Path.GetFullPath(path)], info.ArgumentList);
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
        var launcher = new PlatformLauncher(_ => throw new System.ComponentModel.Win32Exception(), HostOs.Linux);

        launcher.OpenUri(new Uri("https://example.com"));
        launcher.RevealInFileManager(Path.Combine(Path.GetTempPath(), "x.txt"));
    }
}
