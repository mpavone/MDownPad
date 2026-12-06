using MDownPad.Core.Association;

namespace MDownPad.Core.Tests.Association;

public sealed class DesktopEntryTests
{
    private const string OddPath = "/opt/My \"Apps\"/$x/50%/mdownpad";

    [Fact]
    public void DesktopEntry_ExecQuotesSpecialCharacters()
    {
        var text = DesktopEntry.Build(OddPath);

        // Two levels: the Exec quoting rule (\" \$), then the string-value rule doubles every backslash.
        Assert.Contains("Exec=\"/opt/My \\\\\"Apps\\\\\"/\\\\$x/50%%/mdownpad\" %F\n", text);
        Assert.Equal(OddPath, DesktopEntry.ReadExecPath(text));
    }

    [Fact]
    public void QuoteExec_ExactBytes_BacktickAndBackslash() =>
        Assert.Equal("\"/a\\\\`b\\\\\\\\c\"", DesktopEntry.QuoteExec("/a`b\\c"));

    [Fact]
    public void ReadExecPath_AppliesStringUnescapeFirst()
    {
        // \s is a string-value escape for a space (inside quotes it stays in the path);
        // \\\\ becomes \\ at the string level, then the quoting rule leaves \.
        Assert.Equal("/my apps/mdownpad", DesktopEntry.ReadExecPath("[Desktop Entry]\nExec=\"/my\\sapps/mdownpad\" %F\n"));
        Assert.Equal("/a\\b", DesktopEntry.ReadExecPath("[Desktop Entry]\nExec=\"/a\\\\\\\\b\" %F\n"));
    }

    [Theory]
    [InlineData("/usr/local/bin/mdownpad")]
    [InlineData("/home/u/My Apps/md`pad\\x")]
    [InlineData("/x/100%%/mdownpad")]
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
        Assert.Equal("/usr/bin/mdownpad", DesktopEntry.ReadExecPath("[Desktop Entry]\nExec=/usr/bin/mdownpad %F\n"));

    [Fact]
    public void Build_ContainsExactlyTheSpecifiedLinesInOrder()
    {
        var lines = DesktopEntry.Build("/usr/local/bin/mdownpad").Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(
            [
                "[Desktop Entry]",
                "Type=Application",
                "Name=MDownPad",
                "Exec=\"/usr/local/bin/mdownpad\" %F",
                "Icon=io.github.mdownpad.MDownPad",
                "MimeType=text/markdown;text/x-markdown;",
                "Categories=Utility;TextEditor;",
                "Terminal=false",
                "StartupWMClass=mdownpad",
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
