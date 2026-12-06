namespace MDownPad.Core.Association;

/// <summary>
/// Per-user Markdown association on Windows (spec §5.4): MDownPad's ProgID, <c>OpenWithProgids</c> entries and
/// Default Apps capabilities under <c>HKEY_CURRENT_USER</c>, plus a record under
/// <c>Software\MDownPad\Association</c> of what Disable may remove. Windows asks the user to confirm the default
/// itself, so MDownPad never writes <c>UserChoice</c>. Plain logic behind <see cref="IUserRegistry"/> and
/// <see cref="IWindowsShell"/>, so it runs on any OS. No member throws.
/// </summary>
public sealed class WindowsFileAssociation(
    string exePath,
    IUserRegistry registry,
    IWindowsShell shell,
    Func<string, bool> fileExists) : IFileAssociation
{
    /// <summary>The ProgID MDownPad registers.</summary>
    public const string ProgId = "MDownPad.Markdown";

    /// <summary>First Windows build whose Settings app opens the Default Apps page of a registered app.</summary>
    public const int SettingsDeepLinkMinBuild = 22631;

    private const string ClassesKey = @"Software\Classes";
    private const string ProgIdKey = ClassesKey + @"\" + ProgId;
    private const string AppKey = @"Software\MDownPad";
    private const string CapabilitiesKey = AppKey + @"\Capabilities";
    private const string RecordKey = AppKey + @"\Association";
    private const string RegisteredApplicationsKey = @"Software\RegisteredApplications";
    private const string AppName = "MDownPad";
    private const string ExePathValue = "ExePath";
    private const string DefaultSetForValue = "DefaultSetFor";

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

            if (!IsThisExe(record.Value.ExePath) && fileExists(record.Value.ExePath))
            {
                return new AssociationStatus(AssociationState.OtherCopy, record.Value.ExePath);
            }

            return IsThisExe(shell.GetDefaultExecutable(MarkdownTypes.Extensions[0]))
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
        var hadRecord = true;
        var setNow = new List<string>();
        try
        {
            var earlier = ReadRecord();
            hadRecord = earlier is not null;

            // Read every merged default before the first write: writing creates HKCU keys, which could change
            // what the merged HKCR view reports.
            var mergedDefaults = MarkdownTypes.Extensions.Select(shell.GetMergedClassDefault).ToList();

            WriteProgIdPaths(includeName: true);
            for (var i = 0; i < MarkdownTypes.Extensions.Count; i++)
            {
                var ext = MarkdownTypes.Extensions[i];
                registry.SetString(ExtensionKey(ext) + @"\OpenWithProgids", ProgId, "");

                // Never shadow a default another app has (HKCU or HKLM); our own ProgID counts as ours.
                var merged = mergedDefaults[i];
                if (string.IsNullOrEmpty(merged) || string.Equals(merged, ProgId, StringComparison.OrdinalIgnoreCase))
                {
                    registry.SetString(ExtensionKey(ext), "", ProgId);
                    setNow.Add(ext);
                }
            }

            registry.SetString(CapabilitiesKey, "ApplicationName", AppName);
            registry.SetString(CapabilitiesKey, "ApplicationDescription", "Markdown viewer and editor");
            foreach (var ext in MarkdownTypes.Extensions)
            {
                registry.SetString(CapabilitiesKey + @"\FileAssociations", ext, ProgId);
            }

            registry.SetString(RegisteredApplicationsKey, AppName, CapabilitiesKey);

            // Record last. DefaultSetFor first: a superset of the old list still describes only what is ours,
            // so if writing ExePath fails the earlier record stays valid.
            var defaultSetFor = MarkdownTypes.Extensions
                .Where(e => setNow.Contains(e) || (earlier?.DefaultSetFor.Contains(e, StringComparer.OrdinalIgnoreCase) ?? false));
            registry.SetString(RecordKey, DefaultSetForValue, string.Join(';', defaultSetFor));
            registry.SetString(RecordKey, ExePathValue, exePath);
        }
        catch (Exception e)
        {
            if (!hadRecord)
            {
                // No record describes what this call wrote: take it all back, so nothing is orphaned.
                try
                {
                    RemoveRegistration(setNow);
                }
                catch (Exception)
                {
                    // Best effort; the enable is reported as failed.
                }
            }

            return new AssociationResult(AssociationOutcome.Failed, e.Message);
        }

        try
        {
            shell.NotifyAssociationsChanged();
            return IsThisExe(shell.GetDefaultExecutable(MarkdownTypes.Extensions[0]))
                ? new AssociationResult(AssociationOutcome.Enabled)
                : new AssociationResult(AssociationOutcome.NeedsConfirmation);
        }
        catch (Exception)
        {
            // The registration is complete; Windows can still be asked to confirm it.
            return new AssociationResult(AssociationOutcome.NeedsConfirmation);
        }
    }

    /// <inheritdoc />
    public AssociationResult Disable()
    {
        try
        {
            var record = ReadRecord();
            if (record is null && registry.GetValueNames(RecordKey).Count == 0)
            {
                return new AssociationResult(AssociationOutcome.Disabled);
            }

            // A record without a usable ExePath still lets us remove our own keys.
            RemoveRegistration(record?.DefaultSetFor ?? []);
            shell.NotifyAssociationsChanged();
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
            if (record is null || fileExists(record.Value.ExePath))
            {
                return false;
            }

            // Re-point only MDownPad's own registration; extension defaults are never touched (§5.7a).
            WriteProgIdPaths(includeName: false);
            registry.SetString(RecordKey, ExePathValue, exePath);
            shell.NotifyAssociationsChanged();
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
        try
        {
            if (shell.OsBuild >= SettingsDeepLinkMinBuild)
            {
                shell.OpenUri("ms-settings:defaultapps?registeredAppUser=" + AppName);
            }
            else
            {
                shell.ShowOpenWithDialog(ownerWindow, MarkdownTypes.Extensions[0]);
            }
        }
        catch (Exception)
        {
            // Nothing useful to report; the menu shows the real state next time.
        }
    }

    /// <summary>
    /// Compares two Windows paths on any OS: <c>/</c> and <c>\</c> are equal and case is ignored, as on NTFS.
    /// <see cref="Path.GetFullPath(string)"/> is not used because it does not understand Windows paths on Linux.
    /// </summary>
    internal static bool SameWindowsPath(string? a, string? b) =>
        a is not null && b is not null
        && string.Equals(NormalizeWindowsPath(a), NormalizeWindowsPath(b), StringComparison.OrdinalIgnoreCase);

    private static string NormalizeWindowsPath(string path) => path.Trim().Trim('"').Replace('/', '\\');

    private static string ExtensionKey(string ext) => ClassesKey + @"\" + ext;

    private bool IsThisExe(string? path) => SameWindowsPath(path, exePath);

    private void WriteProgIdPaths(bool includeName)
    {
        if (includeName)
        {
            registry.SetString(ProgIdKey, "", "Markdown document");
        }

        registry.SetString(ProgIdKey + @"\DefaultIcon", "", $"\"{exePath}\",0");
        registry.SetString(ProgIdKey + @"\shell\open\command", "", $"\"{exePath}\" \"%1\"");
    }

    // Deletes only MDownPad's own keys and values; an extension default is removed only when MDownPad set it and it
    // still names MDownPad's ProgID (§5.7a).
    private void RemoveRegistration(IReadOnlyCollection<string> defaultSetFor)
    {
        registry.DeleteTree(ProgIdKey);
        foreach (var ext in MarkdownTypes.Extensions)
        {
            var openWith = ExtensionKey(ext) + @"\OpenWithProgids";
            registry.DeleteValue(openWith, ProgId);
            registry.DeleteKeyIfEmpty(openWith);
            if (defaultSetFor.Contains(ext, StringComparer.OrdinalIgnoreCase)
                && string.Equals(registry.GetString(ExtensionKey(ext), ""), ProgId, StringComparison.OrdinalIgnoreCase))
            {
                registry.DeleteValue(ExtensionKey(ext), "");
            }

            registry.DeleteKeyIfEmpty(ExtensionKey(ext));
        }

        registry.DeleteTree(CapabilitiesKey);
        registry.DeleteValue(RegisteredApplicationsKey, AppName);
        registry.DeleteTree(RecordKey);
        registry.DeleteKeyIfEmpty(AppKey);
    }

    private (string ExePath, IReadOnlyList<string> DefaultSetFor)? ReadRecord()
    {
        var path = registry.GetString(RecordKey, ExePathValue);
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var list = (registry.GetString(RecordKey, DefaultSetForValue) ?? "")
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(e => MarkdownTypes.Extensions.Contains(e, StringComparer.OrdinalIgnoreCase))
            .ToList();
        return (path, list);
    }
}
