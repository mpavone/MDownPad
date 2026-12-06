using System.Text;
using System.Text.Json;

namespace MDownPad.Core.Association;

/// <summary>
/// Per-user Markdown association on Linux: MDownPad's own desktop entry and icon under <c>$XDG_DATA_HOME</c>, the
/// default set with <c>xdg-mime</c>, and a record of the user's own <c>[Default Applications]</c> entries so
/// that Disable can put them back exactly. No member throws.
/// </summary>
public sealed class LinuxFileAssociation(
    string exePath,
    LinuxDesktopPaths paths,
    IProcessRunner runner,
    Func<string, bool> fileExists,
    Func<byte[]> iconPng) : IFileAssociation
{
    private static readonly TimeSpan HelperTimeout = TimeSpan.FromSeconds(10);
    private const string MainListName = "mimeapps.list";

    private const string NotSetError = "The default application for Markdown files could not be set.";

    private string ApplicationsDir => Path.Combine(paths.DataHome, "applications");

    private string DesktopFilePath => Path.Combine(ApplicationsDir, DesktopEntry.DesktopId);

    private string HicolorDir => Path.Combine(paths.DataHome, "icons", "hicolor");

    private string IconPath =>
        Path.Combine(paths.DataHome, "icons", "hicolor", "256x256", "apps", DesktopEntry.IconName + ".png");

    private string RecordDir => Path.Combine(paths.DataHome, "mdownpad");

    private string RecordPath => Path.Combine(RecordDir, "association.json");

    private string MainList => Path.Combine(paths.ConfigHome, MainListName);

    private Dictionary<string, string> HelperEnvironment => new()
    {
        ["XDG_DATA_HOME"] = paths.DataHome,
        ["XDG_CONFIG_HOME"] = paths.ConfigHome,
    };

    /// <inheritdoc />
    public bool IsAvailable => true;

    /// <inheritdoc />
    public AssociationStatus GetStatus()
    {
        try
        {
            var record = ReadRecord();
            if (record is null)
            {
                return new AssociationStatus(AssociationState.Off);
            }

            if (record.ExePath != exePath && fileExists(record.ExePath))
            {
                return new AssociationStatus(AssociationState.OtherCopy, record.ExePath);
            }

            var exec = File.Exists(DesktopFilePath) ? DesktopEntry.ReadExecPath(File.ReadAllText(DesktopFilePath)) : null;
            return EffectiveDefault() == DesktopEntry.DesktopId && exec == exePath
                ? new AssociationStatus(AssociationState.On)
                : new AssociationStatus(AssociationState.NotDefault);
        }
        catch (Exception)
        {
            // The contract is "never throws": any failure reads as not associated.
            return new AssociationStatus(AssociationState.Off);
        }
    }

    /// <inheritdoc />
    public AssociationResult Enable()
    {
        var createdIcon = false;
        var createdDesktop = false;
        Dictionary<string, byte[]?>? listBytes = null;
        try
        {
            // 1. Snapshot the user's own entries. A record from an earlier enable keeps its values while they
            // still point to MDownPad; an entry the user has since set to another app replaces the old value, so
            // Disable puts back their latest choice. ListFileExisted always comes from the first enable.
            // The raw bytes (null = absent) let a failed enable put every list file back as it was.
            var lists = ListFiles();
            listBytes = lists.ToDictionary(l => l, l => File.Exists(l) ? File.ReadAllBytes(l) : null);
            var snapshot = ReadRecord()?.Snapshot ?? [];
            foreach (var list in lists)
            {
                var parsed = MimeAppsList.Parse(ReadList(list).Text);
                foreach (var mime in MarkdownTypes.MimeTypes)
                {
                    var current = parsed.Get(MimeAppsList.DefaultSection, mime);
                    var earlier = snapshot.FirstOrDefault(s => s.ListFile == list && s.MimeType == mime);
                    if (earlier is not null)
                    {
                        if (current is not null && !IsOurs(current))
                        {
                            earlier.PreviousValue = current;
                        }

                        continue;
                    }

                    snapshot.Add(new MimeEntrySnapshot
                    {
                        ListFile = list,
                        MimeType = mime,
                        PreviousValue = IsOurs(current) ? null : current,
                        ListFileExisted = listBytes[list] is not null,
                    });
                }
            }

            // 2. Icon, then desktop file.
            var icon = iconPng();
            Directory.CreateDirectory(Path.GetDirectoryName(IconPath)!);
            createdIcon = !File.Exists(IconPath);
            File.WriteAllBytes(IconPath, icon);
            Directory.CreateDirectory(ApplicationsDir);
            createdDesktop = !File.Exists(DesktopFilePath);
            WriteAtomic(DesktopFilePath, DesktopEntry.Build(exePath));

            // 3. xdg-mime. Whatever it did (or if it is missing or fails), step 4 makes sure mimeapps.list
            // names MDownPad.
            var xdgMime = Tool("xdg-mime");
            if (xdgMime is not null)
            {
                runner.Run(
                    xdgMime, ["default", DesktopEntry.DesktopId, .. MarkdownTypes.MimeTypes], HelperEnvironment, HelperTimeout);
            }

            // 4. mimeapps.list always names MDownPad; a desktop-specific entry that would still override it is
            // updated too.
            foreach (var list in lists)
            {
                var force = list == MainList;
                var (text, bom) = ReadList(list);
                var parsed = MimeAppsList.Parse(text);
                foreach (var mime in MarkdownTypes.MimeTypes)
                {
                    var current = parsed.Get(MimeAppsList.DefaultSection, mime);
                    if ((current is not null || force) && !IsOurs(current))
                    {
                        parsed.Set(MimeAppsList.DefaultSection, mime, DesktopEntry.DesktopId + ";");
                    }
                }

                WriteListIfChanged(list, text, parsed.ToString(), bom);
            }

            UpdateDesktopDatabase();
            RefreshIconCache();

            // 5. Verify (§5.5 step 8) from the user's lists, which take precedence over every system default.
            // xdg-mime query is not asked: on KDE and LXQt it reads a desktop cache that is rebuilt later, so
            // right after an enable it can still name the previous app.
            if (MarkdownTypes.MimeTypes.Any(m => UserListDefault(m) != DesktopEntry.DesktopId))
            {
                RollBack(listBytes, createdDesktop, createdIcon);
                return new AssociationResult(AssociationOutcome.Failed, NotSetError);
            }

            // 6. Record last: it exists only when the association is complete.
            WriteRecord(new LinuxAssociationRecord { ExePath = exePath, Snapshot = snapshot });
            return new AssociationResult(AssociationOutcome.Enabled);
        }
        catch (Exception e)
        {
            RollBack(listBytes, createdDesktop, createdIcon);
            return new AssociationResult(AssociationOutcome.Failed, e.Message);
        }
    }

    // Undoes a failed enable: every list file back to its bytes, and the files this call created removed.
    private void RollBack(Dictionary<string, byte[]?>? listBytes, bool createdDesktop, bool createdIcon)
    {
        if (listBytes is not null)
        {
            RestoreLists(listBytes);
        }

        if (createdDesktop)
        {
            TryDelete(DesktopFilePath);
        }

        if (createdIcon)
        {
            TryDelete(IconPath);
        }
    }

    /// <inheritdoc />
    public AssociationResult Disable()
    {
        try
        {
            if (!File.Exists(RecordPath))
            {
                return new AssociationResult(AssociationOutcome.Disabled);
            }

            // A corrupt record still lets us remove our files and our [Added Associations] ids.
            var snapshot = ReadRecord()?.Snapshot ?? [];
            var lists = ListFiles()
                .Concat(snapshot.Select(s => s.ListFile).Where(IsOwnListFile))
                .Distinct(StringComparer.Ordinal)
                .Where(File.Exists);
            foreach (var list in lists)
            {
                var (text, bom) = ReadList(list);
                var parsed = MimeAppsList.Parse(text);
                foreach (var entry in snapshot.Where(s => s.ListFile == list))
                {
                    // Only entries that still point to MDownPad: a later choice by the user is kept.
                    if (!IsOurs(parsed.Get(MimeAppsList.DefaultSection, entry.MimeType)))
                    {
                        continue;
                    }

                    if (entry.PreviousValue is null)
                    {
                        parsed.Remove(MimeAppsList.DefaultSection, entry.MimeType);
                    }
                    else
                    {
                        parsed.Set(MimeAppsList.DefaultSection, entry.MimeType, entry.PreviousValue);
                    }
                }

                foreach (var mime in MarkdownTypes.MimeTypes)
                {
                    parsed.RemoveDesktopId(MimeAppsList.AddedSection, mime, DesktopEntry.DesktopId);
                }

                var after = parsed.ToString();
                var createdByUs = snapshot.Any(s => s.ListFile == list)
                                  && snapshot.Where(s => s.ListFile == list).All(s => !s.ListFileExisted);
                if (createdByUs && OnlyEmptySections(after))
                {
                    File.Delete(list);
                }
                else
                {
                    WriteListIfChanged(list, text, after, bom);
                }
            }

            DeleteIfExists(DesktopFilePath);
            DeleteIfExists(IconPath);
            UpdateDesktopDatabase();
            RefreshIconCache();
            File.Delete(RecordPath);
            if (!Directory.EnumerateFileSystemEntries(RecordDir).Any())
            {
                Directory.Delete(RecordDir);
            }

            return new AssociationResult(AssociationOutcome.Disabled);
        }
        catch (Exception e)
        {
            return new AssociationResult(AssociationOutcome.Failed, e.Message);
        }
    }

    /// <inheritdoc />
    public bool Repair()
    {
        try
        {
            var record = ReadRecord();
            if (record is null)
            {
                return false;
            }

            if (fileExists(record.ExePath))
            {
                // Same copy, but its desktop file was written by an older MDownPad (e.g. without StartupWMClass):
                // bring MDownPad's own file up to date. Defaults are untouched; a missing file is left to Enable.
                if (record.ExePath != exePath || !File.Exists(DesktopFilePath)
                    || File.ReadAllText(DesktopFilePath) == DesktopEntry.Build(exePath))
                {
                    return false;
                }

                WriteAtomic(DesktopFilePath, DesktopEntry.Build(exePath));
                RefreshIconCache();
                return true;
            }

            // Re-point only MDownPad's own registration; defaults are never taken back (§5.7a).
            Directory.CreateDirectory(ApplicationsDir);
            WriteAtomic(DesktopFilePath, DesktopEntry.Build(exePath));
            record.ExePath = exePath;
            WriteRecord(record);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public void OpenDefaultAppChooser(nint ownerWindow)
    {
    }

    private static bool IsOurs(string? value) =>
        value is not null
        && value.Split(';', StringSplitOptions.TrimEntries).FirstOrDefault() == DesktopEntry.DesktopId;

    // Nothing but blank lines and section headers, e.g. what xdg-mime leaves once our entries are removed.
    private static bool OnlyEmptySections(string text) =>
        text.Split('\n').Select(l => l.Trim()).All(l => l.Length == 0 || (l.StartsWith('[') && l.EndsWith(']')));

    // Best effort: puts each list file back to its bytes before this enable, or deletes it if it was absent.
    private static void RestoreLists(Dictionary<string, byte[]?> listBytes)
    {
        foreach (var (path, before) in listBytes)
        {
            try
            {
                if (before is null)
                {
                    DeleteIfExists(path);
                }
                else if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(before))
                {
                    File.WriteAllBytes(path, before);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Nothing more can be done; the enable is reported as failed.
            }
        }
    }

    // A record is plain JSON in the user's data dir: only lists Enable itself could have written are trusted,
    // i.e. mimeapps.list or <desktop>-mimeapps.list directly in $XDG_CONFIG_HOME.
    private bool IsOwnListFile(string path)
    {
        if (!Path.IsPathFullyQualified(path)
            || Path.GetDirectoryName(path) is not { } dir
            || !string.Equals(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir)),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(paths.ConfigHome)),
                StringComparison.Ordinal))
        {
            return false;
        }

        var name = Path.GetFileName(path);
        if (name == MainListName)
        {
            return true;
        }

        var suffix = "-" + MainListName;
        var desktop = name.EndsWith(suffix, StringComparison.Ordinal) ? name[..^suffix.Length] : "";
        return desktop.Length > 0 && !desktop.StartsWith('.');
    }

    private string? Tool(string name) => ToolLocator.Find(name, paths.SearchPath, fileExists);

    // A user-level icon-theme.cache (often left by another app) hides icons added after it was built: GTK and
    // GNOME Shell trust it while it is not older than the theme directory, and the dock then shows a generic icon.
    // Rebuild it; without the tool, mark it out of date so it is ignored. Best effort.
    private void RefreshIconCache()
    {
        try
        {
            if (!File.Exists(Path.Combine(HicolorDir, "icon-theme.cache")))
            {
                return;
            }

            var tool = Tool("gtk-update-icon-cache");
            if (tool is not null && runner.Run(tool, ["-f", "-t", HicolorDir], HelperEnvironment, HelperTimeout).ExitCode == 0)
            {
                return;
            }

            Directory.SetLastWriteTimeUtc(HicolorDir, DateTime.UtcNow);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void UpdateDesktopDatabase()
    {
        var tool = Tool("update-desktop-database");
        if (tool is not null)
        {
            // Best effort: the cache only speeds up lookups.
            runner.Run(tool, [ApplicationsDir], HelperEnvironment, HelperTimeout);
        }
    }

    // mimeapps.list always, then the desktop-specific lists that exist, in $XDG_CURRENT_DESKTOP order.
    private List<string> ListFiles()
    {
        var result = new List<string> { MainList };
        foreach (var desktop in paths.CurrentDesktops)
        {
            if (desktop.Length == 0 || desktop.Contains('/') || desktop.StartsWith('.'))
            {
                continue;
            }

            var list = Path.Combine(paths.ConfigHome, desktop.ToLowerInvariant() + "-" + MainListName);
            if (File.Exists(list) && !result.Contains(list))
            {
                result.Add(list);
            }
        }

        return result;
    }

    // The user's lists decide; xdg-mime query only reveals a system default when none of them has an entry
    // (it may read a stale desktop cache, see Enable step 5).
    private string? EffectiveDefault()
    {
        var mime = MarkdownTypes.MimeTypes[0];
        var fromLists = UserListDefault(mime);
        if (fromLists is not null)
        {
            return fromLists;
        }

        var xdgMime = Tool("xdg-mime");
        if (xdgMime is not null)
        {
            var result = runner.Run(xdgMime, ["query", "default", mime], HelperEnvironment, HelperTimeout);
            if (result.ExitCode == 0)
            {
                return result.StandardOutput.Trim();
            }
        }

        return null;
    }

    // The first id of the first non-empty [Default Applications] entry in the user's lists, desktop-specific
    // lists first, as they take precedence over mimeapps.list.
    private string? UserListDefault(string mime)
    {
        var lists = ListFiles();
        foreach (var list in lists.Skip(1).Append(lists[0]))
        {
            var value = MimeAppsList.Parse(ReadList(list).Text).Get(MimeAppsList.DefaultSection, mime);
            var first = value?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
            if (!string.IsNullOrEmpty(first))
            {
                return first;
            }
        }

        return null;
    }

    private LinuxAssociationRecord? ReadRecord()
    {
        if (!File.Exists(RecordPath))
        {
            return null;
        }

        try
        {
            var record = JsonSerializer.Deserialize(File.ReadAllText(RecordPath), LinuxAssociationJsonContext.Default.LinuxAssociationRecord);
            return record is null || string.IsNullOrEmpty(record.ExePath) ? null : record;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private void WriteRecord(LinuxAssociationRecord record)
    {
        Directory.CreateDirectory(RecordDir);
        WriteAtomic(RecordPath, JsonSerializer.Serialize(record, LinuxAssociationJsonContext.Default.LinuxAssociationRecord));
    }

    // Decoded without a leading BOM; a missing file reads as empty.
    private static (string Text, bool Bom) ReadList(string path)
    {
        if (!File.Exists(path))
        {
            return (string.Empty, false);
        }

        var bytes = File.ReadAllBytes(path);
        var bom = bytes is [0xEF, 0xBB, 0xBF, ..];
        return (Encoding.UTF8.GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0)), bom);
    }

    // Written in place (a symlinked list stays a symlink), only when the content changed.
    private static void WriteListIfChanged(string path, string before, string after, bool bom)
    {
        if (before == after)
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, after, new UTF8Encoding(encoderShouldEmitUTF8Identifier: bom));
    }

    private static void WriteAtomic(string path, string content)
    {
        var temp = Path.Combine(Path.GetDirectoryName(path)!, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temp, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            TryDelete(temp);
        }
    }

    // File.Delete throws when the parent directory is gone.
    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Best effort cleanup.
        }
    }
}
