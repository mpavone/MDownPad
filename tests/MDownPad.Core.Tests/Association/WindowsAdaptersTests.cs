using System.Runtime.Versioning;
using MDownPad.Core.Association.Windows;

namespace MDownPad.Core.Tests.Association;

/// <summary>
/// Round trips against the real registry and shell; Windows only, every test skips elsewhere. The class-level
/// attribute satisfies CA1416; only the test runner calls these members, and each one skips before any Windows call.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsAdaptersTests : IDisposable
{
    private const string TestsRoot = @"Software\MDownPad.Tests";
    private readonly string _key = TestsRoot + @"\" + Guid.NewGuid().ToString("N");

    public void Dispose()
    {
        if (OperatingSystem.IsWindows())
        {
            var registry = new RegistryUserRegistry();
            registry.DeleteTree(_key);
            registry.DeleteKeyIfEmpty(TestsRoot);
        }
    }

    [Fact]
    public void Registry_SetGetAndValueNames_RoundTrip()
    {
        RequireWindows();
        var registry = new RegistryUserRegistry();

        registry.SetString(_key + @"\Sub\Leaf", "", "default");
        registry.SetString(_key + @"\Sub\Leaf", "Named", "value");

        Assert.Equal("default", registry.GetString(_key + @"\Sub\Leaf", ""));
        Assert.Equal("value", registry.GetString(_key + @"\Sub\Leaf", "Named"));
        Assert.Null(registry.GetString(_key + @"\Sub\Leaf", "Missing"));
        Assert.Null(registry.GetString(_key + @"\Missing", ""));
        Assert.Equal(["", "Named"], registry.GetValueNames(_key + @"\Sub\Leaf").Order());
        Assert.Empty(registry.GetValueNames(_key + @"\Missing"));
        Assert.Equal(["Leaf"], registry.GetSubKeyNames(_key + @"\Sub"));
        Assert.Empty(registry.GetSubKeyNames(_key + @"\Missing"));
    }

    [Fact]
    public void Registry_DeleteValueAndDeleteKeyIfEmpty()
    {
        RequireWindows();
        var registry = new RegistryUserRegistry();
        var leaf = _key + @"\Leaf";
        registry.SetString(leaf, "", "default");
        registry.SetString(leaf, "Named", "value");

        registry.DeleteValue(leaf, "Named");
        registry.DeleteValue(leaf, "Named");
        registry.DeleteValue(_key + @"\Missing", "Named");
        Assert.Equal([""], registry.GetValueNames(leaf));

        registry.DeleteKeyIfEmpty(leaf);
        Assert.Equal(["Leaf"], registry.GetSubKeyNames(_key));

        registry.DeleteValue(leaf, "");
        registry.DeleteKeyIfEmpty(_key);
        Assert.Equal(["Leaf"], registry.GetSubKeyNames(_key));

        registry.DeleteKeyIfEmpty(leaf);
        registry.DeleteKeyIfEmpty(_key + @"\Missing");
        Assert.Empty(registry.GetSubKeyNames(_key));
    }

    [Fact]
    public void Registry_DeleteTree_RemovesSubkeys()
    {
        RequireWindows();
        var registry = new RegistryUserRegistry();
        registry.SetString(_key + @"\A\B", "X", "1");

        registry.DeleteTree(_key + @"\A");
        registry.DeleteTree(_key + @"\A");

        Assert.Empty(registry.GetSubKeyNames(_key));
        Assert.Null(registry.GetString(_key + @"\A\B", "X"));
    }

    [Fact]
    public void Shell_UnknownExtension_HasNoDefaultExecutableOrClass()
    {
        RequireWindows();
        var shell = new WindowsShell();

        Assert.Null(shell.GetDefaultExecutable(".nonexistent-mdownpad-test"));
        Assert.Null(shell.GetMergedClassDefault(".nonexistent-mdownpad-test"));
        Assert.True(shell.OsBuild > 0);
    }

    [Fact]
    public void Shell_CanonicalPath_StripsLongPathPrefix()
    {
        RequireWindows();
        var exe = Environment.ProcessPath!;

        Assert.Equal(@"C:\does-not-exist\x.exe", WindowsShell.CanonicalPath(@"\\?\C:\does-not-exist\x.exe"));
        Assert.Equal(@"\\server\share\x.exe", WindowsShell.CanonicalPath(@"\\?\UNC\server\share\x.exe"));
        Assert.Equal(exe, WindowsShell.CanonicalPath(@"\\?\" + exe), StringComparer.OrdinalIgnoreCase);
    }

    private static void RequireWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Uses the Windows registry and shell.");
        }
    }
}
