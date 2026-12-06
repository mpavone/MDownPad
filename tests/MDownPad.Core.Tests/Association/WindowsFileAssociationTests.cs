using MDownPad.Core.Association;
using MDownPad.Core.Tests.Association.Fakes;

namespace MDownPad.Core.Tests.Association;

public sealed class WindowsFileAssociationTests
{
    private const string ExeA = @"C:\Apps\mdownpad.exe";
    private const string ExeB = @"D:\Portable\MDownPad 0.2\mdownpad.exe";
    private const string OtherApp = @"C:\Program Files\Editor\editor.exe";
    private const string Classes = @"Software\Classes";
    private const string Record = @"Software\MDownPad\Association";

    // Mutating registry calls made by Enable with no merged defaults: 3 ProgID + 3x2 extension + 5 Capabilities
    // + 1 RegisteredApplications + 2 record values.
    private const int EnableWriteCount = 17;

    private readonly FakeUserRegistry _registry = new();
    private readonly FakeWindowsShell _shell;
    private readonly HashSet<string> _existing = new(StringComparer.OrdinalIgnoreCase) { ExeA, ExeB, OtherApp };

    public WindowsFileAssociationTests()
    {
        _shell = new FakeWindowsShell(_registry);
    }

    public static TheoryData<int> EnableWrites => new(Enumerable.Range(1, EnableWriteCount));

    private WindowsFileAssociation Create(string exe = ExeA) => new(exe, _registry, _shell, _existing.Contains);

    // Unrelated values another app or Windows owns.
    private void SeedUnrelated()
    {
        _registry.SetString(@"Software\Classes\.md\OpenWithProgids", "Other.md", "");
        _registry.SetString(@"Software\Classes\.txt", "", "txtfile");
        _registry.SetString(@"Software\RegisteredApplications", "Foo", @"Software\Foo\Capabilities");
    }

    private static string[] ExpectedAfterEnable(string exe) =>
    [
        @"Software\Classes\.markdown | @ = MDownPad.Markdown",
        @"Software\Classes\.markdown\OpenWithProgids | MDownPad.Markdown = ",
        @"Software\Classes\.md | @ = MDownPad.Markdown",
        @"Software\Classes\.md\OpenWithProgids | MDownPad.Markdown = ",
        @"Software\Classes\.mdown | @ = MDownPad.Markdown",
        @"Software\Classes\.mdown\OpenWithProgids | MDownPad.Markdown = ",
        @"Software\Classes\MDownPad.Markdown | @ = Markdown document",
        $@"Software\Classes\MDownPad.Markdown\DefaultIcon | @ = ""{exe}"",0",
        $@"Software\Classes\MDownPad.Markdown\shell\open\command | @ = ""{exe}"" ""%1""",
        @"Software\MDownPad\Association | DefaultSetFor = .md;.markdown;.mdown",
        $@"Software\MDownPad\Association | ExePath = {exe}",
        @"Software\MDownPad\Capabilities | ApplicationDescription = Markdown viewer and editor",
        @"Software\MDownPad\Capabilities | ApplicationName = MDownPad",
        @"Software\MDownPad\Capabilities\FileAssociations | .markdown = MDownPad.Markdown",
        @"Software\MDownPad\Capabilities\FileAssociations | .md = MDownPad.Markdown",
        @"Software\MDownPad\Capabilities\FileAssociations | .mdown = MDownPad.Markdown",
        @"Software\RegisteredApplications | MDownPad = Software\MDownPad\Capabilities",
    ];

    [Fact]
    public void IsAvailable_True() => Assert.True(Create().IsAvailable);

    [Fact]
    public void Enable_WritesExactlyTheDocumentedKeys()
    {
        Create(ExeA).Enable();

        Assert.Equal(ExpectedAfterEnable(ExeA).Order(StringComparer.OrdinalIgnoreCase), _registry.Snapshot());
    }

    [Fact]
    public void Enable_CommandQuotesPathWithSpaces()
    {
        Create(@"C:\My Apps\mdownpad 0.1.exe").Enable();

        Assert.Equal(@"""C:\My Apps\mdownpad 0.1.exe"" ""%1""",
            _registry.GetString(@"Software\Classes\MDownPad.Markdown\shell\open\command", ""));
        Assert.Equal(@"""C:\My Apps\mdownpad 0.1.exe"",0",
            _registry.GetString(@"Software\Classes\MDownPad.Markdown\DefaultIcon", ""));
    }

    [Fact]
    public void Enable_MergedDefaultExists_DoesNotSetExtensionDefault()
    {
        _shell.MachineDefaults[".md"] = "VSCode.md";

        Create().Enable();

        Assert.Null(_registry.GetString(@"Software\Classes\.md", ""));
        Assert.Equal("", _registry.GetString(@"Software\Classes\.md\OpenWithProgids", "MDownPad.Markdown"));
        Assert.Equal(".markdown;.mdown", _registry.GetString(Record, "DefaultSetFor"));
    }

    [Fact]
    public void Enable_ReadsAllMergedDefaultsBeforeAnyWrite()
    {
        var writesAtRead = new List<(string Extension, int Writes)>();
        var before = _registry.TotalWrites;
        _shell.OnGetMergedClassDefault = ext => writesAtRead.Add((ext, _registry.TotalWrites - before));

        Create().Enable();

        Assert.Equal(MarkdownTypes.Extensions, writesAtRead.Select(r => r.Extension));
        Assert.All(writesAtRead, r => Assert.Equal(0, r.Writes));
    }

    [Fact]
    public void Enable_UserDefaultFromOtherApp_NotOverwritten()
    {
        _registry.SetString(@"Software\Classes\.md", "", "Other.md");

        Create().Enable();

        Assert.Equal("Other.md", _registry.GetString(@"Software\Classes\.md", ""));
        Assert.DoesNotContain(".md;", _registry.GetString(Record, "DefaultSetFor") + ";");
    }

    [Fact]
    public void Enable_NeverCreatesApplicationsKeyOrUserChoice()
    {
        Create().Enable();

        Assert.DoesNotContain(_registry.Snapshot(), l =>
            l.StartsWith(@"Software\Classes\Applications", StringComparison.OrdinalIgnoreCase)
            || l.Contains("UserChoice", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Enable_DefaultIsUs_ReturnsEnabled()
    {
        _shell.DefaultExecutable = ExeA;

        var result = Create().Enable();

        Assert.Equal(new AssociationResult(AssociationOutcome.Enabled), result);
        Assert.Equal(1, _shell.NotifyCount);
    }

    [Fact]
    public void Enable_DefaultIsUsWithOtherCaseAndSlashes_ReturnsEnabled()
    {
        _shell.DefaultExecutable = "c:/apps/MDOWNPAD.EXE";

        Assert.Equal(AssociationOutcome.Enabled, Create().Enable().Outcome);
    }

    [Fact]
    public void Enable_DefaultIsOther_ReturnsNeedsConfirmation()
    {
        _shell.DefaultExecutable = OtherApp;

        var result = Create().Enable();

        Assert.Equal(new AssociationResult(AssociationOutcome.NeedsConfirmation), result);
        Assert.Equal(1, _shell.NotifyCount);
        // Enable itself never opens the chooser; the App does that on NeedsConfirmation.
        Assert.Empty(_shell.OpenedUris);
        Assert.Empty(_shell.OpenWithCalls);
    }

    [Fact]
    public void Enable_RegistryThrows_FailsWithoutRecord()
    {
        _registry.ThrowOnNthWrite(1);

        var result = Create().Enable();

        Assert.Equal(AssociationOutcome.Failed, result.Outcome);
        Assert.False(string.IsNullOrEmpty(result.Error));
        Assert.Empty(_registry.GetValueNames(Record));
        Assert.Equal(AssociationState.Off, Create().GetStatus().State);
    }

    [Theory]
    [MemberData(nameof(EnableWrites))]
    public void Enable_FailsPartWayWithoutPriorRecord_LeavesRegistryAsBefore(int failingWrite)
    {
        SeedUnrelated();
        var before = _registry.Snapshot();
        _registry.ThrowOnNthWrite(failingWrite);

        var result = Create().Enable();

        Assert.Equal(AssociationOutcome.Failed, result.Outcome);
        Assert.Equal(before, _registry.Snapshot());
    }

    [Fact]
    public void Enable_FailsWithPriorRecord_KeepsOldRecord()
    {
        Create(ExeA).Enable();
        _registry.ThrowOnNthWrite(2);

        var result = Create(ExeB).Enable();

        Assert.Equal(AssociationOutcome.Failed, result.Outcome);
        Assert.Equal(ExeA, _registry.GetString(Record, "ExePath"));
        Assert.Equal(".md;.markdown;.mdown", _registry.GetString(Record, "DefaultSetFor"));
        // Nothing is rolled back: the old record still describes what is ours.
        Assert.NotNull(_registry.GetString(@"Software\Classes\MDownPad.Markdown", ""));
    }

    [Fact]
    public void Enable_FromSecondCopy_OverwritesPathsNoStaleKeys()
    {
        Create(ExeA).Enable();
        var first = _registry.Snapshot();

        Create(ExeB).Enable();

        Assert.Equal(first.Select(l => l.Replace(ExeA, ExeB, StringComparison.Ordinal)), _registry.Snapshot());
        Assert.Equal(ExpectedAfterEnable(ExeB).Order(StringComparer.OrdinalIgnoreCase), _registry.Snapshot());
    }

    [Fact]
    public void Enable_Again_KeepsEarlierDefaultSetFor()
    {
        Create().Enable();
        // The user later points .md at another ProgID in HKCU.
        _registry.SetString(@"Software\Classes\.md", "", "Other.md");

        Create().Enable();

        Assert.Equal("Other.md", _registry.GetString(@"Software\Classes\.md", ""));
        Assert.Equal(".md;.markdown;.mdown", _registry.GetString(Record, "DefaultSetFor"));
    }

    [Fact]
    public void OpenDefaultAppChooser_Build22631_OpensSettingsDeepLink()
    {
        _shell.OsBuild = 22631;

        Create().OpenDefaultAppChooser(42);

        Assert.Equal(["ms-settings:defaultapps?registeredAppUser=MDownPad"], _shell.OpenedUris);
        Assert.Empty(_shell.OpenWithCalls);
    }

    [Fact]
    public void OpenDefaultAppChooser_Build19045_ShowsOpenWith()
    {
        _shell.OsBuild = 19045;

        Create().OpenDefaultAppChooser(42);

        Assert.Equal([((nint)42, ".md")], _shell.OpenWithCalls);
        Assert.Empty(_shell.OpenedUris);
    }

    [Fact]
    public void OpenDefaultAppChooser_ShellThrows_Swallowed()
    {
        var association = new WindowsFileAssociation(ExeA, _registry, new ThrowingShell(), _existing.Contains);

        association.OpenDefaultAppChooser(0);
    }

    [Fact]
    public void Disable_RestoresRegistryToPreEnableSnapshot()
    {
        SeedUnrelated();
        var before = _registry.Snapshot();
        Create().Enable();

        var result = Create().Disable();

        Assert.Equal(new AssociationResult(AssociationOutcome.Disabled), result);
        Assert.Equal(before, _registry.Snapshot());
        Assert.Equal(2, _shell.NotifyCount);
    }

    [Fact]
    public void Disable_FromAnotherCopy_RemovesEverything()
    {
        SeedUnrelated();
        var before = _registry.Snapshot();
        Create(ExeA).Enable();

        Assert.Equal(AssociationOutcome.Disabled, Create(ExeB).Disable().Outcome);

        Assert.Equal(before, _registry.Snapshot());
    }

    [Fact]
    public void Disable_ExtensionDefaultChangedByOtherApp_LeftAlone()
    {
        Create().Enable();
        _registry.SetString(@"Software\Classes\.md", "", "Other.md");

        Create().Disable();

        Assert.Equal("Other.md", _registry.GetString(@"Software\Classes\.md", ""));
        Assert.Empty(_registry.GetValueNames(@"Software\Classes\.md\OpenWithProgids"));
        Assert.Null(_registry.GetString(@"Software\Classes\.markdown", ""));
    }

    [Fact]
    public void Disable_DefaultNotSetByUs_LeftAlone()
    {
        // Enabled while an HKLM default existed, then that default moved into HKCU with our ProgID by hand.
        _shell.MachineDefaults[".md"] = "VSCode.md";
        Create().Enable();
        _registry.SetString(@"Software\Classes\.md", "", "MDownPad.Markdown");

        Create().Disable();

        Assert.Equal("MDownPad.Markdown", _registry.GetString(@"Software\Classes\.md", ""));
    }

    [Fact]
    public void Disable_NoRecord_TouchesNothing()
    {
        SeedUnrelated();
        var before = _registry.Snapshot();

        Assert.Equal(AssociationOutcome.Disabled, Create().Disable().Outcome);

        Assert.Equal(before, _registry.Snapshot());
    }

    [Fact]
    public void Disable_RegistryThrows_Fails()
    {
        Create().Enable();
        _registry.ThrowOnNthWrite(1);

        Assert.Equal(AssociationOutcome.Failed, Create().Disable().Outcome);
    }

    [Fact]
    public void Status_States()
    {
        Assert.Equal(new AssociationStatus(AssociationState.Off), Create().GetStatus());

        _shell.DefaultExecutable = ExeA;
        Create(ExeA).Enable();
        Assert.Equal(new AssociationStatus(AssociationState.On), Create(ExeA).GetStatus());

        // Another app is the default now.
        _shell.DefaultExecutable = OtherApp;
        Assert.Equal(new AssociationStatus(AssociationState.NotDefault), Create(ExeA).GetStatus());

        // Recorded copy exists and differs.
        Assert.Equal(new AssociationStatus(AssociationState.OtherCopy, ExeA), Create(ExeB).GetStatus());

        // Recorded copy missing (moved): registered but not usable until repaired.
        _existing.Remove(ExeA);
        Assert.Equal(new AssociationStatus(AssociationState.NotDefault), Create(ExeB).GetStatus());
    }

    [Fact]
    public void Status_RecordedPathDiffersOnlyInCase_IsThisCopy()
    {
        _shell.DefaultExecutable = ExeA;
        Create(ExeA).Enable();

        Assert.Equal(AssociationState.On, Create(@"c:\apps\MDOWNPAD.exe").GetStatus().State);
    }

    [Fact]
    public void Status_RegistryThrows_IsOff()
    {
        Create().Enable();
        _registry.ThrowOnRead = true;

        Assert.Equal(AssociationState.Off, Create().GetStatus().State);
    }

    [Fact]
    public void Repair_MovedExe_Repoints()
    {
        Create(ExeA).Enable();
        _existing.Remove(ExeA);
        var notifies = _shell.NotifyCount;

        Assert.True(Create(ExeB).Repair());

        Assert.Equal(ExpectedAfterEnable(ExeB).Order(StringComparer.OrdinalIgnoreCase), _registry.Snapshot());
        Assert.Equal(notifies + 1, _shell.NotifyCount);
        _shell.DefaultExecutable = ExeB;
        Assert.Equal(AssociationState.On, Create(ExeB).GetStatus().State);
    }

    [Fact]
    public void Repair_OtherCopyExists_DoesNothing()
    {
        Create(ExeA).Enable();
        var before = _registry.Snapshot();
        var notifies = _shell.NotifyCount;

        Assert.False(Create(ExeB).Repair());

        Assert.Equal(before, _registry.Snapshot());
        Assert.Equal(notifies, _shell.NotifyCount);
    }

    [Fact]
    public void Repair_NoRecord_DoesNothing()
    {
        SeedUnrelated();
        var before = _registry.Snapshot();

        Assert.False(Create().Repair());

        Assert.Equal(before, _registry.Snapshot());
    }

    [Fact]
    public void Repair_NeverTouchesExtensionDefaultsOrOpensChooser()
    {
        _shell.MachineDefaults[".md"] = "VSCode.md";
        Create(ExeA).Enable();
        // The user later picked another app for .markdown; .mdown lost its default value.
        _registry.SetString(@"Software\Classes\.markdown", "", "Other.markdown");
        _registry.DeleteValue(@"Software\Classes\.mdown", "");
        _existing.Remove(ExeA);
        _shell.OsBuild = 19045;

        Assert.True(Create(ExeB).Repair());

        Assert.Null(_registry.GetString(@"Software\Classes\.md", ""));
        Assert.Equal("Other.markdown", _registry.GetString(@"Software\Classes\.markdown", ""));
        Assert.Null(_registry.GetString(@"Software\Classes\.mdown", ""));
        Assert.Empty(_shell.OpenedUris);
        Assert.Empty(_shell.OpenWithCalls);
    }

    [Fact]
    public void Repair_RegistryThrows_ReturnsFalse()
    {
        Create(ExeA).Enable();
        _existing.Remove(ExeA);
        _registry.ThrowOnNthWrite(1);

        Assert.False(Create(ExeB).Repair());
    }

    private sealed class ThrowingShell : IWindowsShell
    {
        public int OsBuild => throw new InvalidOperationException();

        public string? GetMergedClassDefault(string extension) => throw new InvalidOperationException();

        public string? GetDefaultExecutable(string extension) => throw new InvalidOperationException();

        public void NotifyAssociationsChanged() => throw new InvalidOperationException();

        public void OpenUri(string uri) => throw new InvalidOperationException();

        public void ShowOpenWithDialog(nint owner, string extension) => throw new InvalidOperationException();
    }
}
