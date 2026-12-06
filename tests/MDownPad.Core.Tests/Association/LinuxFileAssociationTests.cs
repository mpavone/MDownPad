using System.Text;
using MDownPad.Core.Association;
using MDownPad.Core.Tests.Association.Fakes;

namespace MDownPad.Core.Tests.Association;

public sealed class LinuxFileAssociationTests : IDisposable
{
    private const string Id = "io.github.mdownpad.MDownPad.desktop";
    private const string ExeA = "/opt/copy-a/mdownpad";
    private const string ExeB = "/opt/copy-b/mdownpad";
    private const string Bin = "/fake/bin";
    private const string XdgMime = Bin + "/xdg-mime";
    private const string UpdateDb = Bin + "/update-desktop-database";
    private const string IconCacheTool = Bin + "/gtk-update-icon-cache";
    private static readonly byte[] Icon = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3];

    private readonly string _root = Path.Combine(Path.GetTempPath(), "mdownpad-linux-assoc-" + Guid.NewGuid().ToString("N"));
    private readonly HashSet<string> _existing = [XdgMime, UpdateDb, ExeA, ExeB];
    private readonly FakeProcessRunner _runner = new() { EmulateXdgMime = true };

    public LinuxFileAssociationTests()
    {
        Directory.CreateDirectory(DataHome);
        Directory.CreateDirectory(ConfigHome);
    }

    private string DataHome => Path.Combine(_root, "data");

    private string ConfigHome => Path.Combine(_root, "config");

    private string MimeApps => Path.Combine(ConfigHome, "mimeapps.list");

    private string DesktopFile => Path.Combine(DataHome, "applications", Id);

    private string IconFile => Path.Combine(DataHome, "icons", "hicolor", "256x256", "apps", "io.github.mdownpad.MDownPad.png");

    private string RecordFile => Path.Combine(DataHome, "mdownpad", "association.json");

    private string Hicolor => Path.Combine(DataHome, "icons", "hicolor");

    // An icon-theme.cache left by another app, as valid as GTK sees it (not older than the theme directory).
    private string CreateStaleIconCache()
    {
        Directory.CreateDirectory(Path.Combine(Hicolor, "256x256"));
        var cache = Path.Combine(Hicolor, "icon-theme.cache");
        File.WriteAllBytes(cache, [0, 1]);
        var past = DateTime.UtcNow.AddDays(-2);
        File.SetLastWriteTimeUtc(cache, past);
        Directory.SetLastWriteTimeUtc(Hicolor, past);
        return cache;
    }

    public void Dispose()
    {
        try
        {
            if (File.Exists(DataHome))
            {
                File.Delete(DataHome);
            }

            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private LinuxFileAssociation Create(string exe = ExeA, params string[] desktops) =>
        new(exe, new LinuxDesktopPaths(DataHome, ConfigHome, desktops, Bin), _runner, _existing.Contains, () => Icon);

    private string? DefaultIn(string listFile, string mime) =>
        MimeAppsList.Parse(File.ReadAllText(listFile)).Get(MimeAppsList.DefaultSection, mime);

    private LinuxAssociationRecord ReadRecord() =>
        System.Text.Json.JsonSerializer.Deserialize(
            File.ReadAllText(RecordFile), LinuxAssociationJsonContext.Default.LinuxAssociationRecord)!;

    [Fact]
    public void IsAvailable_True() => Assert.True(Create().IsAvailable);

    [Fact]
    public void Enable_WritesDesktopFileIconAndRecord_RunsXdgMime()
    {
        var result = Create().Enable();

        Assert.Equal(AssociationOutcome.Enabled, result.Outcome);
        Assert.Equal(DesktopEntry.Build(ExeA), File.ReadAllText(DesktopFile));
        Assert.Equal(Icon, File.ReadAllBytes(IconFile));
        Assert.Equal(ExeA, ReadRecord().ExePath);

        var xdg = Assert.Single(_runner.Calls, c => c.FileName == XdgMime && c.Arguments[0] == "default");
        Assert.Equal(["default", Id, "text/markdown", "text/x-markdown"], xdg.Arguments);
        Assert.Equal(TimeSpan.FromSeconds(10), xdg.Timeout);
        Assert.NotNull(xdg.Environment);
        Assert.Equal(DataHome, xdg.Environment["XDG_DATA_HOME"]);
        Assert.Equal(ConfigHome, xdg.Environment["XDG_CONFIG_HOME"]);

        var db = Assert.Single(_runner.Calls, c => c.FileName == UpdateDb);
        Assert.Equal([Path.Combine(DataHome, "applications")], db.Arguments);
        Assert.Equal(DataHome, db.Environment!["XDG_DATA_HOME"]);
        Assert.Equal(ConfigHome, db.Environment["XDG_CONFIG_HOME"]);

        // xdg-mime runs after the desktop file exists, the record is written last. The result is verified from
        // the user's lists: xdg-mime query may read a desktop cache that is not rebuilt yet (KDE, LXQt).
        Assert.True(_runner.Calls.IndexOf(xdg) < _runner.Calls.IndexOf(db));
        Assert.DoesNotContain(_runner.Calls, c => c.FileName == XdgMime && c.Arguments[0] == "query");
        Assert.Equal(Id, DefaultIn(MimeApps, "text/markdown"));
        Assert.Equal(Id, DefaultIn(MimeApps, "text/x-markdown"));
    }

    [Fact]
    public void Enable_RecordsUserEntriesNotEffectiveDefault()
    {
        File.WriteAllText(MimeApps, "[Default Applications]\ntext/markdown=gedit.desktop\n");

        Create().Enable();

        var snapshot = ReadRecord().Snapshot;
        Assert.Equal(2, snapshot.Count);
        Assert.All(snapshot, s => Assert.Equal(MimeApps, s.ListFile));
        Assert.Equal("gedit.desktop", snapshot.Single(s => s.MimeType == "text/markdown").PreviousValue);
        Assert.Null(snapshot.Single(s => s.MimeType == "text/x-markdown").PreviousValue);
    }

    [Fact]
    public void Enable_DesktopSpecificListOverrides_UpdatedToo()
    {
        var gnome = Path.Combine(ConfigHome, "gnome-mimeapps.list");
        File.WriteAllText(gnome, "[Default Applications]\ntext/markdown=x.desktop\n");

        var result = Create(ExeA, "GNOME").Enable();

        Assert.Equal(AssociationOutcome.Enabled, result.Outcome);
        Assert.StartsWith(Id, DefaultIn(gnome, "text/markdown"));
        Assert.Null(DefaultIn(gnome, "text/x-markdown"));
        var entry = ReadRecord().Snapshot.Single(s => s.ListFile == gnome && s.MimeType == "text/markdown");
        Assert.Equal("x.desktop", entry.PreviousValue);
    }

    [Fact]
    public void Enable_NoXdgMime_WritesMimeAppsListDirectly()
    {
        _existing.Remove(XdgMime);
        File.WriteAllText(MimeApps, "[Added Associations]\nimage/png=v.desktop;\n");

        var result = Create().Enable();

        Assert.Equal(AssociationOutcome.Enabled, result.Outcome);
        Assert.DoesNotContain(_runner.Calls, c => c.FileName == XdgMime);
        Assert.StartsWith(Id, DefaultIn(MimeApps, "text/markdown"));
        Assert.StartsWith(Id, DefaultIn(MimeApps, "text/x-markdown"));
        Assert.StartsWith("[Added Associations]\nimage/png=v.desktop;\n", File.ReadAllText(MimeApps));
    }

    [Fact]
    public void Enable_DataHomeUnwritable_FailsWithoutRecord()
    {
        Directory.Delete(DataHome);
        File.WriteAllText(DataHome, "not a directory");

        var result = Create().Enable();

        Assert.Equal(AssociationOutcome.Failed, result.Outcome);
        Assert.False(string.IsNullOrEmpty(result.Error));
        Assert.False(File.Exists(RecordFile));
        Assert.Equal(AssociationState.Off, Create().GetStatus().State);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Enable_RecordUnwritable_RemovesCreatedFilesAndRestoresLists(bool listExisted)
    {
        var gnome = Path.Combine(ConfigHome, "gnome-mimeapps.list");
        var gnomeBytes = Encoding.UTF8.GetBytes("[Default Applications]\ntext/markdown=x.desktop\n");
        File.WriteAllBytes(gnome, gnomeBytes);
        var mainBytes = Encoding.UTF8.GetBytes("# mine\n[Default Applications]\ntext/markdown=gedit.desktop\n");
        if (listExisted)
        {
            File.WriteAllBytes(MimeApps, mainBytes);
        }

        // A directory where the record file should go makes only the last step fail.
        Directory.CreateDirectory(RecordFile);

        var result = Create(ExeA, "GNOME").Enable();

        Assert.Equal(AssociationOutcome.Failed, result.Outcome);
        Assert.False(File.Exists(DesktopFile));
        Assert.False(File.Exists(IconFile));
        Assert.Equal(gnomeBytes, File.ReadAllBytes(gnome));
        if (listExisted)
        {
            Assert.Equal(mainBytes, File.ReadAllBytes(MimeApps));
        }
        else
        {
            Assert.False(File.Exists(MimeApps));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Disable_ListCreatedByEnable_IsDeleted(bool hasXdgMime)
    {
        if (!hasXdgMime)
        {
            _existing.Remove(XdgMime);
        }

        Create().Enable();
        Assert.True(File.Exists(MimeApps));

        Assert.Equal(AssociationOutcome.Disabled, Create().Disable().Outcome);
        Assert.False(File.Exists(MimeApps));
    }

    [Fact]
    public void Disable_ListCreatedByEnable_KeptWhenUserAddedEntries()
    {
        Create().Enable();
        File.AppendAllText(MimeApps, "image/png=viewer.desktop\n");

        Create().Disable();

        Assert.Equal("viewer.desktop", DefaultIn(MimeApps, "image/png"));
    }

    [Fact]
    public void ReEnable_KeepsListExistedFlag()
    {
        Create(ExeA).Enable();
        Create(ExeB).Enable();

        Create(ExeB).Disable();

        Assert.False(File.Exists(MimeApps));
    }

    [Fact]
    public void Enable_XdgMimeTimesOut_StillSetsListDirectly()
    {
        _runner.XdgMimeExitCode = -1;

        var result = Create().Enable();

        Assert.Equal(AssociationOutcome.Enabled, result.Outcome);
        Assert.StartsWith(Id, DefaultIn(MimeApps, "text/markdown"));
        Assert.StartsWith(Id, DefaultIn(MimeApps, "text/x-markdown"));
    }

    [Fact]
    public void Enable_HandMadeMdownpadDesktop_NotTouched()
    {
        var handMade = Path.Combine(DataHome, "applications", "mdownpad.desktop");
        Directory.CreateDirectory(Path.GetDirectoryName(handMade)!);
        var bytes = Encoding.UTF8.GetBytes("[Desktop Entry]\nType=Application\nName=mdownpad\nExec=/x/mdownpad %f\n");
        File.WriteAllBytes(handMade, bytes);

        Create().Enable();
        Assert.Equal(bytes, File.ReadAllBytes(handMade));

        Create().Disable();
        Assert.Equal(bytes, File.ReadAllBytes(handMade));
    }

    [Fact]
    public void Disable_RestoresPreviousAndRemovesOurFiles()
    {
        const string original = "# mine\n[Default Applications]\ntext/markdown=gedit.desktop\nimage/png=v.desktop\n\n" +
                                "[Added Associations]\ntext/markdown=gedit.desktop;\n";
        File.WriteAllText(MimeApps, original);
        Create().Enable();
        // gio on GNOME also adds us to [Added Associations].
        File.WriteAllText(MimeApps, File.ReadAllText(MimeApps).Replace(
            "[Added Associations]\ntext/markdown=gedit.desktop;\n",
            $"[Added Associations]\ntext/markdown=gedit.desktop;{Id};\ntext/x-markdown={Id};\n"));

        var result = Create().Disable();

        Assert.Equal(AssociationOutcome.Disabled, result.Outcome);
        Assert.Equal(original, File.ReadAllText(MimeApps));
        Assert.False(File.Exists(DesktopFile));
        Assert.False(File.Exists(IconFile));
        Assert.False(File.Exists(RecordFile));
        Assert.False(Directory.Exists(Path.Combine(DataHome, "mdownpad")));
        Assert.Contains(_runner.Calls, c => c.FileName == UpdateDb && c.Arguments.Count == 1);
        Assert.Equal(AssociationState.Off, Create().GetStatus().State);
    }

    [Fact]
    public void Disable_DesktopSpecificList_Restored()
    {
        var gnome = Path.Combine(ConfigHome, "gnome-mimeapps.list");
        const string original = "[Default Applications]\ntext/markdown=x.desktop\n";
        File.WriteAllText(gnome, original);
        Create(ExeA, "GNOME").Enable();

        Create(ExeA, "GNOME").Disable();

        Assert.Equal(original, File.ReadAllText(gnome));
    }

    [Fact]
    public void Disable_UserChoseAnotherAppMeanwhile_KeepsTheirChoice()
    {
        File.WriteAllText(MimeApps, "[Default Applications]\ntext/markdown=gedit.desktop\n");
        Create().Enable();
        var list = MimeAppsList.Parse(File.ReadAllText(MimeApps));
        list.Set(MimeAppsList.DefaultSection, "text/markdown", "typora.desktop");
        File.WriteAllText(MimeApps, list.ToString());

        Create().Disable();

        Assert.Equal("typora.desktop", DefaultIn(MimeApps, "text/markdown"));
        Assert.Null(DefaultIn(MimeApps, "text/x-markdown"));
    }

    [Fact]
    public void Disable_FromAnotherCopy_RemovesEverything()
    {
        const string original = "[Default Applications]\ntext/markdown=gedit.desktop\n";
        File.WriteAllText(MimeApps, original);
        Create(ExeA).Enable();

        var result = Create(ExeB).Disable();

        Assert.Equal(AssociationOutcome.Disabled, result.Outcome);
        Assert.Equal(original, File.ReadAllText(MimeApps));
        Assert.False(File.Exists(DesktopFile));
        Assert.False(File.Exists(IconFile));
        Assert.False(File.Exists(RecordFile));
    }

    [Fact]
    public void Disable_OurFilesAlreadyGone_StillDisables()
    {
        Create().Enable();
        Directory.Delete(Path.Combine(DataHome, "applications"), recursive: true);
        Directory.Delete(Path.Combine(DataHome, "icons"), recursive: true);

        Assert.Equal(AssociationOutcome.Disabled, Create().Disable().Outcome);
        Assert.False(File.Exists(RecordFile));
    }

    [Fact]
    public void Disable_NoRecord_ReturnsDisabled()
    {
        Assert.Equal(AssociationOutcome.Disabled, Create().Disable().Outcome);
        Assert.Empty(_runner.Calls);
    }

    [Fact]
    public void ReEnable_KeepsOriginalSnapshot()
    {
        const string original = "[Default Applications]\ntext/markdown=gedit.desktop\n";
        File.WriteAllText(MimeApps, original);
        Create(ExeA).Enable();

        Assert.Equal(AssociationOutcome.Enabled, Create(ExeB).Enable().Outcome);
        Assert.Equal(ExeB, ReadRecord().ExePath);
        Assert.Equal(ExeB, DesktopEntry.ReadExecPath(File.ReadAllText(DesktopFile)));
        Assert.Equal("gedit.desktop", ReadRecord().Snapshot.Single(s => s.MimeType == "text/markdown").PreviousValue);

        Create(ExeB).Disable();
        Assert.Equal(original, File.ReadAllText(MimeApps));
    }

    [Fact]
    public void ReEnable_AfterUserChoseAnotherApp_DisableRestoresThatChoice()
    {
        File.WriteAllText(MimeApps, "[Default Applications]\ntext/markdown=gedit.desktop\n");
        Create().Enable();
        var list = MimeAppsList.Parse(File.ReadAllText(MimeApps));
        list.Set(MimeAppsList.DefaultSection, "text/markdown", "typora.desktop");
        File.WriteAllText(MimeApps, list.ToString());
        Assert.Equal(AssociationState.NotDefault, Create().GetStatus().State);

        Assert.Equal(AssociationOutcome.Enabled, Create().Enable().Outcome);
        Assert.Equal("typora.desktop", ReadRecord().Snapshot.Single(s => s.MimeType == "text/markdown").PreviousValue);
        // Re-enabling does not change whether the list existed before the first enable.
        Assert.All(ReadRecord().Snapshot, s => Assert.True(s.ListFileExisted));

        Create().Disable();
        Assert.Equal("typora.desktop", DefaultIn(MimeApps, "text/markdown"));
        Assert.Null(DefaultIn(MimeApps, "text/x-markdown"));
    }

    [Fact]
    public void Enable_XdgMimeSucceedsButLeavesListUnchanged_WritesListDirectly()
    {
        _runner.XdgMimeDefaultWritesNothing = true;
        File.WriteAllText(MimeApps, "[Default Applications]\nimage/png=v.desktop\n");

        var result = Create().Enable();

        Assert.Equal(AssociationOutcome.Enabled, result.Outcome);
        Assert.StartsWith(Id, DefaultIn(MimeApps, "text/markdown"));
        Assert.StartsWith(Id, DefaultIn(MimeApps, "text/x-markdown"));
        Assert.Equal("v.desktop", DefaultIn(MimeApps, "image/png"));
        Assert.Equal(AssociationState.On, Create().GetStatus().State);
    }

    [Fact]
    public void Enable_QueryDisagreesButListsNameMdownpad_EnabledWithoutRollback()
    {
        // KDE: xdg-mime query reads the ksycoca cache, which kded rebuilds later.
        var gnome = Path.Combine(ConfigHome, "gnome-mimeapps.list");
        File.WriteAllText(gnome, "[Default Applications]\ntext/markdown=x.desktop\n");
        File.WriteAllText(MimeApps, "[Default Applications]\ntext/markdown=gedit.desktop\n");
        _runner.XdgMimeQueryOverride = "gedit.desktop";

        var result = Create(ExeA, "GNOME").Enable();

        Assert.Equal(AssociationOutcome.Enabled, result.Outcome);
        Assert.Equal(ExeA, ReadRecord().ExePath);
        Assert.True(File.Exists(DesktopFile));
        Assert.StartsWith(Id, DefaultIn(gnome, "text/markdown"));
        Assert.StartsWith(Id, DefaultIn(MimeApps, "text/markdown"));
        Assert.StartsWith(Id, DefaultIn(MimeApps, "text/x-markdown"));
    }

    [Theory]
    [InlineData("text/markdown")]
    [InlineData("text/x-markdown")]
    public void Enable_ListNoLongerNamesMdownpadAtVerify_RollsBackAndFails(string mime)
    {
        var gnome = Path.Combine(ConfigHome, "gnome-mimeapps.list");
        var gnomeBytes = Encoding.UTF8.GetBytes("[Default Applications]\ntext/markdown=x.desktop\n");
        File.WriteAllBytes(gnome, gnomeBytes);
        var mainBytes = Encoding.UTF8.GetBytes("[Default Applications]\ntext/markdown=gedit.desktop\n");
        File.WriteAllBytes(MimeApps, mainBytes);
        // Another program sets the desktop-specific entry while the helpers run (after MDownPad's list writes).
        _runner.BeforeRun = call =>
        {
            if (call.FileName == UpdateDb)
            {
                var list = MimeAppsList.Parse(File.ReadAllText(gnome));
                list.Set(MimeAppsList.DefaultSection, mime, "typora.desktop;");
                File.WriteAllText(gnome, list.ToString());
            }
        };

        var result = Create(ExeA, "GNOME").Enable();

        Assert.Equal(AssociationOutcome.Failed, result.Outcome);
        Assert.Equal("The default application for Markdown files could not be set.", result.Error);
        Assert.Equal(mainBytes, File.ReadAllBytes(MimeApps));
        Assert.Equal(gnomeBytes, File.ReadAllBytes(gnome));
        Assert.False(File.Exists(DesktopFile));
        Assert.False(File.Exists(IconFile));
        Assert.False(File.Exists(RecordFile));
        Assert.Equal(AssociationState.Off, Create(ExeA, "GNOME").GetStatus().State);
    }

    [Fact]
    public void Status_QueryDisagreesButListsNameMdownpad_IsOn()
    {
        Create(ExeA, "GNOME").Enable();
        _runner.XdgMimeQueryOverride = "gedit.desktop";

        Assert.Equal(AssociationState.On, Create(ExeA, "GNOME").GetStatus().State);
    }

    [Fact]
    public void Status_NoUserListEntry_FallsBackToXdgMimeQuery()
    {
        Create(ExeA).Enable();
        File.WriteAllText(MimeApps, "[Default Applications]\nimage/png=v.desktop\n");

        _runner.XdgMimeQueryOverride = "gedit.desktop";
        Assert.Equal(AssociationState.NotDefault, Create(ExeA).GetStatus().State);

        _runner.XdgMimeQueryOverride = Id;
        Assert.Equal(AssociationState.On, Create(ExeA).GetStatus().State);
    }

    [Fact]
    public void Disable_TamperedRecordListOutsideConfigHome_IsNotTouched()
    {
        Create().Enable();
        var outsideDir = Path.Combine(_root, "elsewhere");
        Directory.CreateDirectory(outsideDir);
        var outside = Path.Combine(outsideDir, "mimeapps.list");
        var outsideBytes = Encoding.UTF8.GetBytes($"[Default Applications]\ntext/markdown={Id};\n");
        File.WriteAllBytes(outside, outsideBytes);
        // In ConfigHome, a name other than mimeapps.list or <desktop>-mimeapps.list, or a subdirectory, is ignored too.
        var oddName = Path.Combine(ConfigHome, "notes.mimeapps.list");
        File.WriteAllBytes(oddName, outsideBytes);
        var nested = Path.Combine(ConfigHome, "sub", "mimeapps.list");
        Directory.CreateDirectory(Path.GetDirectoryName(nested)!);
        File.WriteAllBytes(nested, outsideBytes);

        var record = ReadRecord();
        foreach (var path in new[] { outside, oddName, nested })
        {
            record.Snapshot.Add(new MimeEntrySnapshot
            {
                ListFile = path, MimeType = "text/markdown", PreviousValue = null, ListFileExisted = false,
            });
        }

        File.WriteAllText(RecordFile, System.Text.Json.JsonSerializer.Serialize(
            record, LinuxAssociationJsonContext.Default.LinuxAssociationRecord));

        Assert.Equal(AssociationOutcome.Disabled, Create().Disable().Outcome);

        Assert.Equal(outsideBytes, File.ReadAllBytes(outside));
        Assert.Equal(outsideBytes, File.ReadAllBytes(oddName));
        Assert.Equal(outsideBytes, File.ReadAllBytes(nested));
        Assert.False(File.Exists(MimeApps));
    }

    [Fact]
    public void Status_States()
    {
        Assert.Equal(new AssociationStatus(AssociationState.Off), Create().GetStatus());

        Create(ExeA).Enable();
        Assert.Equal(new AssociationStatus(AssociationState.On), Create(ExeA).GetStatus());

        // Another app is the default now.
        var list = MimeAppsList.Parse(File.ReadAllText(MimeApps));
        list.Set(MimeAppsList.DefaultSection, "text/markdown", "gedit.desktop");
        File.WriteAllText(MimeApps, list.ToString());
        Assert.Equal(new AssociationStatus(AssociationState.NotDefault), Create(ExeA).GetStatus());

        // Recorded copy exists and differs.
        Assert.Equal(new AssociationStatus(AssociationState.OtherCopy, ExeA), Create(ExeB).GetStatus());

        // Recorded copy missing (moved): registered but not usable until repaired.
        Create(ExeA).Enable();
        _existing.Remove(ExeA);
        Assert.Equal(new AssociationStatus(AssociationState.NotDefault), Create(ExeB).GetStatus());
    }

    [Fact]
    public void Status_NoXdgMime_ReadsListsDesktopSpecificFirst()
    {
        Create(ExeA, "GNOME").Enable();
        _existing.Remove(XdgMime);
        Assert.Equal(AssociationState.On, Create(ExeA, "GNOME").GetStatus().State);

        File.WriteAllText(Path.Combine(ConfigHome, "gnome-mimeapps.list"), "[Default Applications]\ntext/markdown=x.desktop;\n");
        Assert.Equal(AssociationState.NotDefault, Create(ExeA, "GNOME").GetStatus().State);
    }

    [Fact]
    public void Status_CorruptRecord_IsOff()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(RecordFile)!);
        File.WriteAllText(RecordFile, "{ not json");

        Assert.Equal(AssociationState.Off, Create().GetStatus().State);
    }

    [Fact]
    public void Repair_MovedExe_RepointsExecAndRecord()
    {
        Create(ExeA).Enable();
        _existing.Remove(ExeA);

        Assert.True(Create(ExeB).Repair());

        Assert.Equal(ExeB, DesktopEntry.ReadExecPath(File.ReadAllText(DesktopFile)));
        Assert.Equal(ExeB, ReadRecord().ExePath);
        Assert.Equal(AssociationState.On, Create(ExeB).GetStatus().State);
    }

    [Fact]
    public void Repair_DesktopFileFromOlderVersion_IsRewrittenForThisExe()
    {
        Create(ExeA).Enable();
        // An older MDownPad wrote the file without the lines this version adds (e.g. StartupWMClass).
        File.WriteAllText(DesktopFile, DesktopEntry.Build(ExeA).Replace("StartupWMClass=mdownpad\n", ""));
        var list = File.ReadAllBytes(MimeApps);
        var record = File.ReadAllBytes(RecordFile);

        Assert.True(Create(ExeA).Repair());

        Assert.Equal(DesktopEntry.Build(ExeA), File.ReadAllText(DesktopFile));
        Assert.Equal(list, File.ReadAllBytes(MimeApps));
        Assert.Equal(record, File.ReadAllBytes(RecordFile));
    }

    [Fact]
    public void Repair_DesktopFileCurrent_DoesNothing()
    {
        Create(ExeA).Enable();
        var stamp = File.GetLastWriteTimeUtc(DesktopFile);

        Assert.False(Create(ExeA).Repair());

        Assert.Equal(stamp, File.GetLastWriteTimeUtc(DesktopFile));
    }

    [Fact]
    public void Repair_DesktopFileMissing_IsNotRecreated()
    {
        // A missing desktop file is not refreshed: re-creating it is Enable's job, done only on a user click.
        Create(ExeA).Enable();
        File.Delete(DesktopFile);

        Assert.False(Create(ExeA).Repair());

        Assert.False(File.Exists(DesktopFile));
    }

    [Fact]
    public void Enable_StaleIconCache_IsRebuilt()
    {
        CreateStaleIconCache();
        _existing.Add(IconCacheTool);

        Assert.Equal(AssociationOutcome.Enabled, Create().Enable().Outcome);

        Assert.Contains(_runner.Calls, c => c.FileName == IconCacheTool && c.Arguments.SequenceEqual(["-f", "-t", Hicolor]));
    }

    [Fact]
    public void Enable_StaleIconCache_NoTool_CacheMarkedOutOfDate()
    {
        var cache = CreateStaleIconCache();

        Assert.Equal(AssociationOutcome.Enabled, Create().Enable().Outcome);

        // GTK ignores a cache older than its theme directory, so the new icon is found by scanning.
        Assert.True(Directory.GetLastWriteTimeUtc(Hicolor) > File.GetLastWriteTimeUtc(cache));
    }

    [Fact]
    public void Enable_NoIconCache_RunsNoIconCacheTool()
    {
        _existing.Add(IconCacheTool);

        Create().Enable();

        Assert.DoesNotContain(_runner.Calls, c => c.FileName == IconCacheTool);
    }

    [Fact]
    public void Disable_StaleIconCache_IsRebuilt()
    {
        Create().Enable();
        CreateStaleIconCache();
        _existing.Add(IconCacheTool);
        _runner.Calls.Clear();

        Assert.Equal(AssociationOutcome.Disabled, Create().Disable().Outcome);

        Assert.Contains(_runner.Calls, c => c.FileName == IconCacheTool);
    }

    [Fact]
    public void Repair_OlderDesktopFile_AlsoRefreshesStaleIconCache()
    {
        Create(ExeA).Enable();
        File.WriteAllText(DesktopFile, DesktopEntry.Build(ExeA).Replace("StartupWMClass=mdownpad\n", ""));
        CreateStaleIconCache();
        _existing.Add(IconCacheTool);
        _runner.Calls.Clear();

        Assert.True(Create(ExeA).Repair());

        Assert.Contains(_runner.Calls, c => c.FileName == IconCacheTool);
    }

    [Fact]
    public void Repair_OtherCopyExists_DoesNothing()
    {
        Create(ExeA).Enable();
        var desktop = File.ReadAllBytes(DesktopFile);
        var record = File.ReadAllBytes(RecordFile);

        Assert.False(Create(ExeB).Repair());

        Assert.Equal(desktop, File.ReadAllBytes(DesktopFile));
        Assert.Equal(record, File.ReadAllBytes(RecordFile));
    }

    [Fact]
    public void Repair_NoRecord_ReturnsFalse()
    {
        Assert.False(Create().Repair());
        Assert.False(File.Exists(DesktopFile));
    }

    [Fact]
    public void Repair_OtherAppIsDefault_DefaultsUntouched()
    {
        Create(ExeA).Enable();
        var list = MimeAppsList.Parse(File.ReadAllText(MimeApps));
        list.Set(MimeAppsList.DefaultSection, "text/markdown", "gedit.desktop");
        list.Set(MimeAppsList.DefaultSection, "text/x-markdown", "gedit.desktop");
        File.WriteAllText(MimeApps, list.ToString());
        var before = File.ReadAllBytes(MimeApps);
        _existing.Remove(ExeA);
        _runner.Calls.Clear();

        Assert.True(Create(ExeB).Repair());

        Assert.Equal(ExeB, DesktopEntry.ReadExecPath(File.ReadAllText(DesktopFile)));
        Assert.Equal(before, File.ReadAllBytes(MimeApps));
        Assert.DoesNotContain(_runner.Calls, c => c.FileName == XdgMime && c.Arguments[0] == "default");
    }

    [Fact]
    public void Enable_ListWithBom_SnapshotHasNoBomAndFileStaysParseable()
    {
        File.WriteAllBytes(MimeApps, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("[Default Applications]\ntext/markdown=gedit.desktop\n")]);
        _existing.Remove(XdgMime);

        Create().Enable();

        Assert.Equal("gedit.desktop", ReadRecord().Snapshot.Single(s => s.MimeType == "text/markdown").PreviousValue);
        Assert.StartsWith(Id, DefaultIn(MimeApps, "text/markdown"));
    }
}
