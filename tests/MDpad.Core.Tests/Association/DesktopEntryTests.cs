using MDpad.Core.Association;

namespace MDpad.Core.Tests.Association;

public sealed class DesktopEntryTests
{
    private const string OddPath = "/opt/My \"Apps\"/$x/50%/mdpad";

    [Fact]
    public void DesktopEntry_ExecQuotesSpecialCharacters()
    {
        var text = DesktopEntry.Build(OddPath);

        Assert.Contains("Exec=\"/opt/My \\\"Apps\\\"/\\$x/50%%/mdpad\" %F\n", text);
        Assert.Equal(OddPath, DesktopEntry.ReadExecPath(text));
    }

    [Theory]
    [InlineData("/usr/local/bin/mdpad")]
    [InlineData("/home/u/My Apps/md`pad\\x")]
    [InlineData("/x/100%%/mdpad")]
    public void ReadExecPath_RoundTrips(string path) =>
        Assert.Equal(path, DesktopEntry.ReadExecPath(DesktopEntry.Build(path)));

    [Theory]
    [InlineData("[Desktop Entry]\nName=x\n")]
    [InlineData("[Desktop Entry]\nExec=\"/unterminated %F\n")]
    [InlineData("[Desktop Entry]\nExec=\n")]
    [InlineData("")]
    public void ReadExecPath_MissingOrInvalid_ReturnsNull(string text) =>
        Assert.Null(DesktopEntry.ReadExecPath(text));

    [Fact]
    public void ReadExecPath_UnquotedToken() =>
        Assert.Equal("/usr/bin/mdpad", DesktopEntry.ReadExecPath("[Desktop Entry]\nExec=/usr/bin/mdpad %F\n"));

    [Fact]
    public void Build_ContainsExactlyTheSpecifiedLinesInOrder()
    {
        var lines = DesktopEntry.Build("/usr/local/bin/mdpad").Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(
            [
                "[Desktop Entry]",
                "Type=Application",
                "Name=MDpad",
                "Exec=\"/usr/local/bin/mdpad\" %F",
                "Icon=io.github.mdpad.MDpad",
                "MimeType=text/markdown;text/x-markdown;",
                "Categories=Utility;TextEditor;",
                "Terminal=false",
            ],
            lines);
    }

    [Fact]
    public void FromEnvironment_UsesAbsoluteXdgValuesOnly()
    {
        var env = new Dictionary<string, string>
        {
            ["XDG_DATA_HOME"] = "relative/data",
            ["XDG_CONFIG_HOME"] = "/abs/config",
            ["XDG_CURRENT_DESKTOP"] = "ubuntu:GNOME",
            ["PATH"] = "/usr/bin:/bin",
        };

        var paths = LinuxDesktopPaths.FromEnvironment(k => env.GetValueOrDefault(k), "/home/u");

        Assert.Equal("/home/u/.local/share", paths.DataHome);
        Assert.Equal("/abs/config", paths.ConfigHome);
        Assert.Equal(["ubuntu", "GNOME"], paths.CurrentDesktops);
        Assert.Equal("/usr/bin:/bin", paths.SearchPath);
    }

    [Fact]
    public void FromEnvironment_Defaults()
    {
        var paths = LinuxDesktopPaths.FromEnvironment(_ => null, "/home/u");

        Assert.Equal("/home/u/.local/share", paths.DataHome);
        Assert.Equal("/home/u/.config", paths.ConfigHome);
        Assert.Empty(paths.CurrentDesktops);
        Assert.Null(paths.SearchPath);
    }
}
