using System.Text.Json;
using System.Xml.Linq;
using MDownPad.Core.Association;

namespace MDownPad.Core.Tests.Store;

/// <summary>Checks the MSIX manifest template and logos in build/store, copied to the test output as store/.</summary>
public sealed class StorePackageTests
{
    private static readonly string StoreDir = Path.Combine(AppContext.BaseDirectory, "store");
    private static readonly XNamespace Foundation = "http://schemas.microsoft.com/appx/manifest/foundation/windows10";
    private static readonly XNamespace Uap = "http://schemas.microsoft.com/appx/manifest/uap/windows10";
    private static readonly XNamespace Rescap =
        "http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities";

    private static string Filled() =>
        File.ReadAllText(Path.Combine(StoreDir, "AppxManifest.xml"))
            .Replace("{{IdentityName}}", "MDownPad.Dev")
            .Replace("{{Publisher}}", "CN=MDownPad-Dev")
            .Replace("{{PublisherDisplayName}}", "MDownPad (development)")
            .Replace("{{Version}}", "0.2.0.0")
            .Replace("{{Architecture}}", "x64");

    private static XDocument Manifest() => XDocument.Parse(Filled());

    [Fact]
    public void Manifest_IsWellFormed_WithOnlyKnownTokens()
    {
        var text = Filled();

        Assert.DoesNotContain("{{", text);
        Assert.Equal("MDownPad.Dev", Manifest().Root!.Element(Foundation + "Identity")!.Attribute("Name")!.Value);
    }

    [Fact]
    public void Manifest_FileTypes_MatchMarkdownTypes() =>
        Assert.Equal(
            MarkdownTypes.Extensions,
            Manifest().Descendants(Uap + "FileType").Select(e => e.Value).ToList());

    [Fact]
    public void Manifest_ReferencedLogosExist()
    {
        var doc = Manifest();
        var logos = doc.Descendants().Attributes().Where(a => a.Name.LocalName.EndsWith("Logo", StringComparison.Ordinal))
            .Select(a => a.Value)
            .Append(doc.Root!.Element(Foundation + "Properties")!.Element(Foundation + "Logo")!.Value)
            .ToList();

        Assert.Contains("Assets\\Square44x44Logo.png", logos);
        Assert.All(logos, logo => Assert.True(
            File.Exists(Path.Combine(StoreDir, logo.Replace('\\', Path.DirectorySeparatorChar))), $"missing {logo}"));
    }

    [Fact]
    public void Square44Logo_HasTheTargetSizeVariants()
    {
        foreach (var size in new[] { 16, 24, 32, 48, 256 })
        {
            Assert.True(File.Exists(Path.Combine(StoreDir, "Assets", $"Square44x44Logo.targetsize-{size}.png")));
            Assert.True(File.Exists(
                Path.Combine(StoreDir, "Assets", $"Square44x44Logo.targetsize-{size}_altform-unplated.png")));
        }
    }

    [Fact]
    public void Manifest_IsAFullTrustDesktopApp()
    {
        var doc = Manifest();
        var app = Assert.Single(doc.Descendants(Foundation + "Application"));

        Assert.Equal("Windows.FullTrustApplication", app.Attribute("EntryPoint")!.Value);
        Assert.Equal("mdownpad.exe", app.Attribute("Executable")!.Value);
        Assert.Contains(doc.Descendants(Rescap + "Capability"), c => c.Attribute("Name")!.Value == "runFullTrust");
        var family = Assert.Single(doc.Descendants(Foundation + "TargetDeviceFamily"));
        Assert.Equal("Windows.Desktop", family.Attribute("Name")!.Value);
        Assert.Equal("10.0.17763.0", family.Attribute("MinVersion")!.Value);
        Assert.DoesNotContain(doc.Descendants(), e => e.Name.LocalName == "AppExecutionAlias");
    }

    [Fact]
    public void Identity_HasThePartnerCenterValues()
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(StoreDir, "identity.json")));
        var root = json.RootElement;

        Assert.Equal("MartinoPavone.MDownPad", root.GetProperty("IdentityName").GetString());
        Assert.Equal("CN=B8B676CE-3B29-45B7-A081-541E39772392", root.GetProperty("Publisher").GetString());
        Assert.Equal("Martino Pavone", root.GetProperty("PublisherDisplayName").GetString());
    }
}
