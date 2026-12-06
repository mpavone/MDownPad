using MDownPad.Core.Association;

namespace MDownPad.Core.Tests.Association;

/// <summary>
/// Runs the real <c>xdg-mime</c> against temporary XDG homes. Every helper run goes through
/// <see cref="IsolatingRunner"/>, which also points HOME, the cache and the system XDG dirs at temp
/// directories and forces the generic desktop with no session bus, so no desktop-specific tool
/// (kbuildsycoca, qtxdg-mat, gio) can reach the user's real files or session.
/// </summary>
public sealed class LinuxFileAssociationIntegrationTests : IDisposable
{
    private const string XdgMime = "/usr/bin/xdg-mime";
    private const string Exe = "/opt/mdownpad-integration/mdownpad";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "mdownpad-linux-assoc-it-" + Guid.NewGuid().ToString("N"));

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

        var runner = new IsolatingRunner(new ProcessRunner(), _root);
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

    private string Query(IProcessRunner runner) =>
        runner.Run(
            XdgMime,
            ["query", "default", "text/markdown"],
            new Dictionary<string, string> { ["XDG_DATA_HOME"] = DataHome, ["XDG_CONFIG_HOME"] = ConfigHome },
            TimeSpan.FromSeconds(10)).StandardOutput.Trim();

    /// <summary>Adds a generic, temp-only environment on top of the overrides the association passes.</summary>
    private sealed class IsolatingRunner(IProcessRunner inner, string root) : IProcessRunner
    {
        public ProcessResult Run(
            string fileName,
            IReadOnlyList<string> arguments,
            IReadOnlyDictionary<string, string>? environment,
            TimeSpan timeout)
        {
            var env = new Dictionary<string, string>
            {
                ["HOME"] = Dir("home"),
                ["XDG_CACHE_HOME"] = Dir("cache"),
                ["XDG_CONFIG_DIRS"] = Dir("etc-xdg"),
                ["XDG_DATA_DIRS"] = Dir("usr-share"),
                ["XDG_CURRENT_DESKTOP"] = "X-Generic",
                ["KDE_SESSION_VERSION"] = string.Empty,
                ["KDE_FULL_SESSION"] = string.Empty,
                ["GNOME_DESKTOP_SESSION_ID"] = string.Empty,
                ["DESKTOP_SESSION"] = string.Empty,
                ["DBUS_SESSION_BUS_ADDRESS"] = string.Empty,
            };
            foreach (var (key, value) in environment ?? new Dictionary<string, string>())
            {
                env[key] = value;
            }

            return inner.Run(fileName, arguments, env, timeout);
        }

        private string Dir(string name)
        {
            var path = Path.Combine(root, name);
            Directory.CreateDirectory(path);
            return path;
        }
    }
}
