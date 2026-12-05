using MDpad.Core.Association;

namespace MDpad.Core.Tests.Association;

/// <summary>Runs the real <c>xdg-mime</c> against temporary XDG homes; never touches the user's desktop.</summary>
public sealed class LinuxFileAssociationIntegrationTests : IDisposable
{
    private const string XdgMime = "/usr/bin/xdg-mime";
    private const string Exe = "/opt/mdpad-integration/mdpad";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "mdpad-linux-assoc-it-" + Guid.NewGuid().ToString("N"));

    private string DataHome => Path.Combine(_root, "data");

    private string ConfigHome => Path.Combine(_root, "config");

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void Enable_ThenDisable_WithRealXdgMime()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() && File.Exists(XdgMime), "xdg-mime is not installed.");

        Directory.CreateDirectory(DataHome);
        Directory.CreateDirectory(ConfigHome);
        var mimeApps = Path.Combine(ConfigHome, "mimeapps.list");
        const string original = "[Default Applications]\ntext/markdown=gedit.desktop\nimage/png=viewer.desktop\n\n" +
                                "[Added Associations]\ntext/plain=gedit.desktop;\n";
        File.WriteAllText(mimeApps, original);

        var runner = new ProcessRunner();
        var association = new LinuxFileAssociation(
            Exe, new LinuxDesktopPaths(DataHome, ConfigHome, [], "/usr/bin:/bin"), runner,
            p => p == Exe || File.Exists(p), () => [1, 2, 3]);

        Assert.Equal(AssociationOutcome.Enabled, association.Enable().Outcome);
        Assert.Equal(DesktopEntry.DesktopId, Query(runner));
        Assert.Equal(AssociationState.On, association.GetStatus().State);

        Assert.Equal(AssociationOutcome.Disabled, association.Disable().Outcome);
        Assert.Equal(original, File.ReadAllText(mimeApps));
        Assert.False(File.Exists(Path.Combine(DataHome, "applications", DesktopEntry.DesktopId)));
    }

    private string Query(ProcessRunner runner) =>
        runner.Run(
            XdgMime,
            ["query", "default", "text/markdown"],
            new Dictionary<string, string> { ["XDG_DATA_HOME"] = DataHome, ["XDG_CONFIG_HOME"] = ConfigHome },
            TimeSpan.FromSeconds(10)).StandardOutput.Trim();
}
