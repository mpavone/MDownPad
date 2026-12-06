# Optional `.md` File Association Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Let the user turn on and off, from File → "Open .md Files with MDownPad", the per-user association of Markdown files with the running MDownPad executable. On Linux this is fully automatic. On Windows it registers officially, then opens Windows' own UI to confirm.

**Architecture:**
- **`MDownPad.Core/Association/`** holds all the logic behind seams, so it is unit-tested on Linux with fakes:
  - `IFileAssociation`, with three implementations: Linux, Windows and Unavailable.
  - Helpers: a `mimeapps.list` editor, a process runner, a registry abstraction and a Windows shell abstraction.
  - The real Windows adapters (`Microsoft.Win32.Registry` and P/Invoke) are thin and Windows-only.
- **`MDownPad.App`** adds:
  - a `FileAssociationController`, tested with fakes, that maps states to menu, dialog and notification behaviour;
  - the menu item;
  - a confirmation dialog;
  - `ShowInfo`;
  - a startup repair call.

**Tech Stack:** .NET 10, C#, Avalonia 12, xunit.v3 on Microsoft.Testing.Platform, System.Text.Json source generation, `Microsoft.Win32.Registry` (shared framework), `[LibraryImport]` P/Invoke.

**Spec:** `docs/superpowers/specs/2026-12-05-file-association-design.md`. Read it first; § references point to it. It extends `docs/superpowers/specs/2026-12-04-mdownpad-design.md`.

## Global Constraints

- **SDK:** use `$HOME/.dotnet/dotnet` (SDK 10.0.404). The `dotnet` on PATH is 8.0 and must never be used.
- **Code:**
  - `TreatWarningsAsErrors=true`, nullable enabled.
  - Trimmed single-file publish must stay free of warnings.
  - JSON uses source generation only.
  - `MDownPad.Core` must not reference Avalonia.
- **Dependencies:** no new NuGet packages, no new native dependencies.
- **Language:** English for all code, comments, UI strings and docs.
- **Commits:** every commit message ends with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. Use the repo-local git identity that is already configured.
- **Tests:**
  - Run with `$HOME/.dotnet/dotnet test --project tests/<Project> -- --filter-class "<Fully.Qualified.ClassName>"`.
  - The full suite is `$HOME/.dotnet/dotnet test`.
- **Never touch the real desktop or registry in tests:**
  - Linux tests use temporary `XDG_DATA_HOME`/`XDG_CONFIG_HOME` directories.
  - Windows logic tests use the fake registry and fake shell.
- **Fixed names, copied from the spec:**
  - Extensions `.md`, `.markdown`, `.mdown`.
  - MIME types `text/markdown`, `text/x-markdown`.
  - Windows ProgID `MDownPad.Markdown`, RegisteredApplications value name `MDownPad`, Capabilities key `Software\MDownPad\Capabilities`, record key `Software\MDownPad\Association`.
  - Linux desktop id `io.github.mdownpad.MDownPad.desktop`, icon name `io.github.mdownpad.MDownPad`, record file `$XDG_DATA_HOME/mdownpad/association.json`.
- **Ownership:**
  - MDownPad never writes `UserChoice` or `UserChoiceLatest`, and never creates `HKCU\Software\Classes\Applications\<exe>`.
  - It never overwrites or deletes a file or key it did not create.
- **Helpers:** helper programs are started by absolute path with `ArgumentList` only. They are looked up in the absolute PATH entries, then in `/usr/bin`.
- **UI strings:** user-visible text is exactly as written in Task 6.

### Decisions made while planning (not in the spec)
- **Windows 11 deep link:** `ms-settings:defaultapps?registeredAppUser=MDownPad` is used when the OS build is **≥ 22631**. On older builds MDownPad uses `SHOpenWithDialog`.
- **State model:** `Off` / `On` / `NotDefault` / `OtherCopy`.
  - `NotDefault` = the record says this copy (or a missing exe) is registered, but the effective default is another app. This happens when Windows is still waiting for confirmation, or when the user later picked another app.
  - Only `On` shows the checkmark. Clicking in any other state runs Enable.
- **Another app chosen later (user decision, spec §5.7a):** MDownPad never takes the default back on its own, on either OS.
- **Linux restore rule:** on Disable, a `[Default Applications]` entry is restored only if its current value still begins with MDownPad's desktop id. If the user has since chosen another app, that choice is kept.
- **Availability:** the feature is unavailable when the process file name (without extension) is `dotnet` or `testhost` (case-insensitive), when `Environment.ProcessPath` is null, when the path contains a control character, or when the OS is neither Windows nor Linux.
- **Helper timeout:** helper processes (`xdg-mime`, `update-desktop-database`) are killed after 10 s and count as failed.

## Review Focus

1. **Executable path with spaces, `"`, `` ` ``, `$`, `\`, `%` or non-ASCII characters.** The desktop `Exec` line and the Windows command must start exactly that file. A path with a newline or other control character makes the feature unavailable. Tests: Task 3 `DesktopEntry_ExecQuotesSpecialCharacters`; Task 4 `Enable_CommandQuotesPathWithSpaces`.
2. **The user picks another default app after enabling, then disables.** Their newer choice must survive. Test: Task 3 `Disable_UserChoseAnotherAppMeanwhile_KeepsTheirChoice`.
3. **A hand-edited `mimeapps.list`** with comments, blank lines, other sections, CRLF, no trailing newline or unknown keys. Everything except MDownPad's own entries must be preserved. Test: Task 2 `RoundTrip_PreservesUnrelatedContentExactly`.
4. **Disabling from a different copy** (other path, other file name, own portable settings). Everything is still removed, because Disable is driven by the record, not by settings. Tests: Task 3 `Disable_FromAnotherCopy_RemovesEverything`; Task 4 `Disable_FromAnotherCopy_RemovesEverything`.
5. **Failure mid-way:** `~/.local/share` is unwritable, `xdg-mime` exits non-zero or hangs, or registry access is denied. The result is `Failed` with a readable message. Nothing throws, and no record claims a success that did not happen. Tests: Task 3 `Enable_DataHomeUnwritable_FailsWithoutRecord`; Task 4 `Enable_RegistryThrows_FailsWithoutRecord`.

---

## File Structure

```
src/MDownPad.Core/Association/
  FileAssociationTypes.cs      # AssociationState, AssociationStatus, AssociationOutcome, AssociationResult, MarkdownTypes
  IFileAssociation.cs          # the interface + UnavailableFileAssociation
  FileAssociation.cs           # ForCurrentProcess factory + IsUsableExecutablePath
  ToolLocator.cs               # absolute-path helper lookup (moved logic from PlatformLauncher.FindXdgOpen)
  ProcessRunner.cs             # IProcessRunner, ProcessResult, ProcessRunner (timeout, env overrides)
  MimeAppsList.cs              # lossless parser/editor of mimeapps.list
  DesktopEntry.cs              # .desktop text + Exec quoting
  LinuxAssociationRecord.cs    # record model + JSON context
  LinuxFileAssociation.cs
  IUserRegistry.cs             # HKCU abstraction
  IWindowsShell.cs             # HKCR read, AssocQueryString, SHChangeNotify, build, open URI, Open With dialog
  WindowsFileAssociation.cs
  Windows/RegistryUserRegistry.cs   # real IUserRegistry (Windows only)
  Windows/WindowsShell.cs           # real IWindowsShell (Windows only, LibraryImport)
src/MDownPad.App/Services/FileAssociationController.cs
src/MDownPad.App/Views/Dialogs/StopAssociationDialog.axaml(.cs)
tests/MDownPad.Core.Tests/Association/*.cs   # + Fakes: FakeProcessRunner, FakeUserRegistry, FakeWindowsShell
tests/MDownPad.App.Tests/Services/FileAssociationControllerTests.cs
tests/MDownPad.App.Tests/Fakes/FakeFileAssociation.cs
```

---

### Task 1: Shared types, availability and helper plumbing

**Files:**
- Create: `src/MDownPad.Core/Association/FileAssociationTypes.cs`, `IFileAssociation.cs`, `FileAssociation.cs`, `ToolLocator.cs`, `ProcessRunner.cs`
- Modify: `src/MDownPad.App/Services/PlatformLauncher.cs`: `FindXdgOpen` delegates to `ToolLocator.Find`; behaviour unchanged.
- Test: `tests/MDownPad.Core.Tests/Association/FileAssociationTests.cs`, `ToolLocatorTests.cs`, `ProcessRunnerTests.cs`

**Interfaces (Produces):**
```csharp
namespace MDownPad.Core.Association;
public static class MarkdownTypes {
    public static readonly IReadOnlyList<string> Extensions = [".md", ".markdown", ".mdown"];
    public static readonly IReadOnlyList<string> MimeTypes = ["text/markdown", "text/x-markdown"];
}
public enum AssociationState { Off, On, NotDefault, OtherCopy }
public sealed record AssociationStatus(AssociationState State, string? OtherCopyPath = null);
public enum AssociationOutcome { Enabled, NeedsConfirmation, Disabled, Failed }
public sealed record AssociationResult(AssociationOutcome Outcome, string? Error = null);
public interface IFileAssociation {
    bool IsAvailable { get; }
    AssociationStatus GetStatus();          // never throws; errors → Off
    AssociationResult Enable();             // never throws
    AssociationResult Disable();            // never throws
    bool Repair();                          // true when it re-pointed the registration; never throws
    void OpenDefaultAppChooser(nint ownerWindow); // Windows: §5.4 step 5; Linux/Unavailable: no-op
}
public sealed class UnavailableFileAssociation : IFileAssociation   // IsAvailable false, Off, Enable/Disable → Failed("not available")
public static class FileAssociation {
    public static bool IsUsableExecutablePath(string? processPath);
    public static IFileAssociation ForCurrentProcess(Func<byte[]> iconPng); // picks Windows/Linux/Unavailable
}
public static class ToolLocator {
    public static string? Find(string name, string? searchPath, Func<string, bool> fileExists); // absolute PATH entries, then /usr/bin/<name>
}
public sealed record ProcessResult(int ExitCode, string StandardOutput); // ExitCode -1 = could not start / timed out
public interface IProcessRunner {
    ProcessResult Run(string fileName, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string>? environment, TimeSpan timeout);
}
public sealed class ProcessRunner : IProcessRunner
```
In Task 1, `ForCurrentProcess` returns `UnavailableFileAssociation` on every OS. Tasks 3 and 5 switch it to the real implementations.

- [ ] **Step 1: Write the failing tests**
  - `IsUsableExecutablePath`:
    - `null` → false
    - `/home/u/.dotnet/dotnet` → false
    - `C:\x\dotnet.exe` → false
    - `/x/testhost` → false
    - `/x/mdownpad-0.1.0-linux-x64` → true
    - `C:\Apps\My Tools\mdownpad.exe` → true
    - `"/x/md\npad"` → false
  - `ToolLocatorTests`:
    - skips relative and empty PATH entries;
    - returns the first absolute hit;
    - falls back to `/usr/bin/<name>`;
    - returns null when nothing exists.
  - `ProcessRunnerTests` (Linux only, skipped elsewhere):
    - `/bin/sh -c "echo $FOO"` with env `FOO=bar` → ExitCode 0, stdout `bar\n`;
    - `/bin/sleep 5` with a 200 ms timeout → ExitCode -1, returns in < 2 s;
    - a missing file → ExitCode -1.
  - `UnavailableFileAssociation`: `GetStatus().State == Off` and `Enable().Outcome == Failed`.
- [ ] **Step 2: Run** `$HOME/.dotnet/dotnet test --project tests/MDownPad.Core.Tests` → the new tests FAIL to compile.
- [ ] **Step 3: Implement** the types above.
  - `ProcessRunner`:
    - Uses `UseShellExecute=false` with stdout redirected and stderr discarded.
    - Overrides entries in `environment` on `StartInfo.Environment`.
    - Kills the whole process tree on timeout.
    - Catches start exceptions and returns -1.
  - `PlatformLauncher.FindXdgOpen` becomes `ToolLocator.Find("xdg-open", _getSearchPath(), _fileExists)`.
- [ ] **Step 4: Run** `$HOME/.dotnet/dotnet test` → all PASS, including the existing `PlatformLauncherTests`.
- [ ] **Step 5: Commit** `feat(association): shared types, availability check and helper runner`.

---

### Task 2: Lossless `mimeapps.list` editor

**Files:**
- Create: `src/MDownPad.Core/Association/MimeAppsList.cs`
- Test: `tests/MDownPad.Core.Tests/Association/MimeAppsListTests.cs`

**Interfaces (Produces):**
```csharp
public sealed class MimeAppsList {
    public const string DefaultSection = "Default Applications";
    public const string AddedSection = "Added Associations";
    public static MimeAppsList Parse(string text);   // never throws
    public string? Get(string section, string key);
    public void Set(string section, string key, string value);     // replaces first occurrence in place, else appends to section (creating it at the end)
    public void Remove(string section, string key);                // removes every occurrence
    public void RemoveDesktopId(string section, string key, string desktopId); // drops it from the ;-list; removes the line when the list becomes empty
    public override string ToString();                             // exact original text where untouched
}
```

- [ ] **Step 1: Write the failing tests**
  - `RoundTrip_PreservesUnrelatedContentExactly`: input with a `# comment`, a blank line, `[Added Associations]`, `[Default Applications]`, an unknown section, CRLF line endings and no trailing newline. `Parse(x).ToString() == x`. Then `Set(Default,"text/markdown","a.desktop")` changes only that line. All other bytes are unchanged and the line keeps CRLF.
  - `Set_MissingSection_AppendsSectionAtEnd`: the result ends with `\n[Default Applications]\ntext/markdown=a.desktop\n`.
  - `Get_DuplicateKeys_ReturnsFirst`; `Remove_RemovesAllDuplicates`.
  - `RemoveDesktopId_KeepsOtherIds`: `text/markdown=x.desktop;io.github.mdownpad.MDownPad.desktop;` → `text/markdown=x.desktop;`. With only our id, the line is removed.
  - `Parse_Empty_ThenSet_ProducesValidFile`.
- [ ] **Step 2: Run** `... --filter-class "MDownPad.Core.Tests.Association.MimeAppsListTests"` → FAIL.
- [ ] **Step 3: Implement.** Keep a list of raw lines together with each line's original terminator. Edit lines in place. A new line uses the file's dominant terminator (`\n` for an empty file).
- [ ] **Step 4: Run** the same filter → PASS.
- [ ] **Step 5: Commit** `feat(association): lossless mimeapps.list editor`.

---

### Task 3: Linux association

**Files:**
- Create: `src/MDownPad.Core/Association/DesktopEntry.cs`, `LinuxAssociationRecord.cs`, `LinuxFileAssociation.cs`
- Modify: `FileAssociation.ForCurrentProcess` returns a `LinuxFileAssociation` on Linux when the path is usable.
- Test: `tests/MDownPad.Core.Tests/Association/DesktopEntryTests.cs`, `LinuxFileAssociationTests.cs`, `LinuxFileAssociationIntegrationTests.cs`, `Fakes/FakeProcessRunner.cs`

**Interfaces:**
- Consumes (Tasks 1–2): `IFileAssociation`, `IProcessRunner`, `ToolLocator`, `MimeAppsList`, `MarkdownTypes`.
- Produces:
```csharp
public static class DesktopEntry {
    public const string DesktopId = "io.github.mdownpad.MDownPad.desktop";
    public const string IconName = "io.github.mdownpad.MDownPad";
    public static string QuoteExec(string exePath);     // desktop-entry spec quoting + "%%"
    public static string Build(string exePath);         // full file text (§5.5 step 4)
    public static string? ReadExecPath(string desktopFileText); // unquotes the first Exec token; null if absent/invalid
}
public sealed record LinuxDesktopPaths(string DataHome, string ConfigHome, IReadOnlyList<string> CurrentDesktops, string? SearchPath) {
    public static LinuxDesktopPaths FromEnvironment(Func<string, string?> getEnv, string homeDir); // XDG rules: relative values ignored
}
public sealed class LinuxAssociationRecord {   // JSON, source-generated context LinuxAssociationJsonContext
    public string ExePath { get; set; } = "";
    public List<MimeEntrySnapshot> Snapshot { get; set; } = [];
}
public sealed class MimeEntrySnapshot { public string ListFile { get; set; } = ""; public string MimeType { get; set; } = ""; public string? PreviousValue { get; set; } }
public sealed class LinuxFileAssociation(string exePath, LinuxDesktopPaths paths, IProcessRunner runner, Func<string, bool> fileExists, Func<byte[]> iconPng) : IFileAssociation
```
- **Files touched:**
  - **List files:** `ConfigHome/mimeapps.list`, plus `ConfigHome/<desktop lowercased>-mimeapps.list` for each `CurrentDesktops` entry that already exists.
  - **Files written:** `DataHome/applications/io.github.mdownpad.MDownPad.desktop`, `DataHome/icons/hicolor/256x256/apps/io.github.mdownpad.MDownPad.png` and `DataHome/mdownpad/association.json`.
- **Helpers:**
  - `xdg-mime` and `update-desktop-database` are found with `ToolLocator`.
  - Every run passes `XDG_DATA_HOME` and `XDG_CONFIG_HOME` from `paths` as environment overrides, with a 10 s timeout.
- **Enable order** (§5.5):
  1. Snapshot the `[Default Applications]` entry for each MIME type and each list file. Missing file or key → `PreviousValue = null`. If a record already exists (re-enable or another copy), keep its original snapshot instead.
  2. Write the icon, then the desktop file. Create directories as needed.
  3. Run `xdg-mime default io.github.mdownpad.MDownPad.desktop text/markdown text/x-markdown`, then `update-desktop-database <DataHome>/applications`.
  4. For each list file whose `[Default Applications]` has an entry for a MIME type that does not start with our id: set it to `io.github.mdownpad.MDownPad.desktop;`. This covers desktop-specific lists, and `mimeapps.list` when `xdg-mime` is missing or failed.
  5. Write the record last.
  6. Return `Enabled`.
  7. Any IO or helper failure → delete the desktop file and icon only if this call created them, and return `Failed("<reason>")`.
- **Status** (§5.6):
  - No record → `Off`.
  - Record exe ≠ this exe and the record exe exists → `OtherCopy(recordExe)`.
  - Otherwise, effective default = `xdg-mime query default text/markdown`, trimmed. If `xdg-mime` is unavailable, use the first value in the list files, desktop-specific first. Equals our id → `On`, else `NotDefault`.
- **Disable** (§5.7), driven by the record:
  1. For each snapshot entry whose current value starts with our id: restore `PreviousValue`, or `Remove` when it is null.
  2. In every list file, `RemoveDesktopId` under `[Added Associations]` for both MIME types.
  3. Delete the desktop file and icon, run `update-desktop-database`, delete the record (and the `mdownpad` directory if it is empty).
  4. Return `Disabled`. With no record, also return `Disabled` (nothing to do).
- **Repair** (§5.8):
  - Applies only when the record exists and its exe does not exist.
  - Rewrites the desktop file `Exec` and the record's `ExePath` to this exe, then returns true.
  - Leaves defaults alone.

- [ ] **Step 1: Write the failing tests**
  - `DesktopEntryTests`:
    - `DesktopEntry_ExecQuotesSpecialCharacters`: path `/opt/My "Apps"/$x/50%/mdownpad` gives `Exec="/opt/My \"Apps\"/\$x/50%%/mdownpad" %F`. `ReadExecPath` returns the original path.
    - `Build` contains exactly these lines, in order: `[Desktop Entry]`, `Type=Application`, `Name=MDownPad`, `Exec=…`, `Icon=io.github.mdownpad.MDownPad`, `MimeType=text/markdown;text/x-markdown;`, `Categories=Utility;TextEditor;`, `Terminal=false`.
  - `LinuxFileAssociationTests`: temp DataHome/ConfigHome; a `FakeProcessRunner` that records calls and returns scripted results, and can emulate `xdg-mime default` by editing `mimeapps.list`.
    - `Enable_WritesDesktopFileIconAndRecord_RunsXdgMime`: asserts the exact arguments `["default","io.github.mdownpad.MDownPad.desktop","text/markdown","text/x-markdown"]` and the env overrides.
    - `Enable_RecordsUserEntriesNotEffectiveDefault`: `mimeapps.list` has `text/markdown=gedit.desktop` and nothing for `text/x-markdown` → snapshot is `gedit.desktop` and `null`.
    - `Enable_DesktopSpecificListOverrides_UpdatedToo`: `CurrentDesktops=["GNOME"]` and `gnome-mimeapps.list` has `text/markdown=x.desktop` → after Enable it starts with our id.
    - `Enable_NoXdgMime_WritesMimeAppsListDirectly`.
    - `Enable_DataHomeUnwritable_FailsWithoutRecord`: DataHome is a file, not a directory → `Failed`, no record exists, nothing throws.
    - `Enable_XdgMimeTimesOut_StillSetsListDirectly`: the runner returns -1 → `Enabled`, and `mimeapps.list` has our id.
    - `Enable_HandMadeMdownpadDesktop_NotTouched`: `applications/mdownpad.desktop` exists → its bytes are unchanged after Enable and after Disable.
    - `Disable_RestoresPreviousAndRemovesOurFiles`: `mimeapps.list` is byte-identical to before Enable when `xdg-mime` was emulated on the same file.
    - `Disable_UserChoseAnotherAppMeanwhile_KeepsTheirChoice`.
    - `Disable_FromAnotherCopy_RemovesEverything`: a different exe path constructs the instance after Enable.
    - `Status_States`: `Off` / `On` / `NotDefault` / `OtherCopy` (record exe exists and differs) / `NotDefault` when the record exe is missing.
    - `Repair_MovedExe_RepointsExecAndRecord`; `Repair_OtherCopyExists_DoesNothing`; `Repair_NoRecord_ReturnsFalse`; `Repair_OtherAppIsDefault_DefaultsUntouched` (after enable, `mimeapps.list` set to `gedit.desktop`, exe moved → Repair re-points Exec, `mimeapps.list` byte-identical).
  - `LinuxFileAssociationIntegrationTests`: skipped unless `/usr/bin/xdg-mime` exists. Uses the real `ProcessRunner`, temp homes, and `CurrentDesktops` empty.
    - Enable → `xdg-mime query default text/markdown` with the temp env prints our id.
    - Disable → the original temp `mimeapps.list` content is back.
- [ ] **Step 2: Run** `... --filter-class "MDownPad.Core.Tests.Association.LinuxFileAssociationTests"` → FAIL.
- [ ] **Step 3: Implement** as described above. The record JSON is written atomically: a temp file in the same directory, then a move.
- [ ] **Step 4: Run** the Desktop, Linux and integration test classes three times in a row → all PASS. Then run the full suite → PASS.
- [ ] **Step 5: Commit** `feat(association): Linux per-user association with exact restore`.

---

### Task 4: Windows association logic (tested with fakes on Linux)

**Files:**
- Create: `src/MDownPad.Core/Association/IUserRegistry.cs`, `IWindowsShell.cs`, `WindowsFileAssociation.cs`
- Test: `tests/MDownPad.Core.Tests/Association/WindowsFileAssociationTests.cs`, `Fakes/FakeUserRegistry.cs`, `Fakes/FakeWindowsShell.cs`

**Interfaces (Produces):**
```csharp
/// HKEY_CURRENT_USER only. Paths like @"Software\Classes\.md"; value name "" = the key's default value.
public interface IUserRegistry {
    string? GetString(string keyPath, string name);
    IReadOnlyList<string> GetValueNames(string keyPath);   // empty when the key is missing
    IReadOnlyList<string> GetSubKeyNames(string keyPath);
    void SetString(string keyPath, string name, string value); // creates keys
    void DeleteValue(string keyPath, string name);            // no-op when missing
    void DeleteTree(string keyPath);                          // no-op when missing
    void DeleteKeyIfEmpty(string keyPath);                    // no values (incl. default) and no subkeys
}
public interface IWindowsShell {
    string? GetMergedClassDefault(string extension);   // HKCR\.<ext> default value (HKCU over HKLM)
    string? GetDefaultExecutable(string extension);    // AssocQueryString(ASSOCSTR_EXECUTABLE, "open")
    void NotifyAssociationsChanged();                  // SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST)
    int OsBuild { get; }
    void OpenUri(string uri);                          // shell-execute (ms-settings:)
    void ShowOpenWithDialog(nint owner, string extension);
}
public sealed class WindowsFileAssociation(string exePath, IUserRegistry registry, IWindowsShell shell, Func<string, bool> fileExists) : IFileAssociation {
    public const string ProgId = "MDownPad.Markdown";
    public const int SettingsDeepLinkMinBuild = 22631;
}
```
- **Keys written by Enable** (§5.4). `<cmd>` = `"\"" + exe + "\" \"%1\""`.
  - `Software\Classes\MDownPad.Markdown`:
    - `""`="Markdown document";
    - `DefaultIcon` `""`=`"<exe>",0` (quoted path, then `,0`);
    - `shell\open\command` `""`=`<cmd>`.
  - For each extension `X`:
    - `Software\Classes\X\OpenWithProgids`, value `MDownPad.Markdown`="".
    - Also `Software\Classes\X` `""`=`MDownPad.Markdown`, only if `shell.GetMergedClassDefault(X)` is null or empty. Add `X` to the record's `DefaultSetFor`.
  - `Software\MDownPad\Capabilities`:
    - `ApplicationName`="MDownPad";
    - `ApplicationDescription`="Markdown viewer and editor";
    - `FileAssociations` with value `X`=`MDownPad.Markdown` for each extension.
  - `Software\RegisteredApplications`, value `MDownPad`=`Software\MDownPad\Capabilities`.
  - Record, last: `Software\MDownPad\Association`:
    - `ExePath`=exe;
    - `DefaultSetFor`=`;`-joined list, merged with any earlier record.
- **After writing the keys:**
  1. Call `NotifyAssociationsChanged()`.
  2. If `GetDefaultExecutable(".md")` equals exe (`Path.GetFullPath`, case-insensitive) → `Enabled`, else `NeedsConfirmation`.
- **On error:** any exception from the registry → `Failed(message)`, and the record is not written (if it was already present, it is left as it was).
- **`OpenDefaultAppChooser(owner)`:** if `OsBuild >= 22631`, `OpenUri("ms-settings:defaultapps?registeredAppUser=MDownPad")`; otherwise `ShowOpenWithDialog(owner, ".md")`. Exceptions are swallowed.
- **Status:** the same rules as Linux, using the record and `GetDefaultExecutable(".md")`.
- **Disable** (§5.7):
  1. Delete the tree `Software\Classes\MDownPad.Markdown`.
  2. For each extension: delete the `OpenWithProgids` value `MDownPad.Markdown` and run `DeleteKeyIfEmpty` on `OpenWithProgids`. If the extension is in `DefaultSetFor` and its default is still `MDownPad.Markdown`, delete that default. Then `DeleteKeyIfEmpty` on `Software\Classes\X`.
  3. Delete the tree `Software\MDownPad\Capabilities`, the `RegisteredApplications` value `MDownPad`, and the tree `Software\MDownPad\Association`, then run `DeleteKeyIfEmpty("Software\MDownPad")`.
  4. Notify → `Disabled`.
- **Repair:** if the record exe is missing, rewrite `DefaultIcon`, `shell\open\command` and the record's `ExePath`, notify, and return true.

- [ ] **Step 1: Write the failing tests**
  - `FakeUserRegistry`: an in-memory tree with case-insensitive paths. It can be armed to throw on the Nth write. Test helper: `Snapshot()` returns a sorted dump.
  - `FakeWindowsShell`: settable merged defaults, default executable and `OsBuild`; it records calls.
  - The tests:
    - `Enable_WritesExactlyTheDocumentedKeys`: compare `Snapshot()` against the full expected list above for exe `C:\Apps\mdownpad.exe`, with no merged defaults.
    - `Enable_CommandQuotesPathWithSpaces`: `C:\My Apps\mdownpad 0.1.exe` → command `"C:\My Apps\mdownpad 0.1.exe" "%1"`.
    - `Enable_MergedDefaultExists_DoesNotSetExtensionDefault`: the merged default for `.md` is `VSCode.md` → no `""` value written under `Software\Classes\.md`, and `.md` is not in `DefaultSetFor`.
    - `Enable_NeverCreatesApplicationsKeyOrUserChoice`: no path starts with `Software\Classes\Applications` or contains `UserChoice`.
    - `Enable_DefaultIsUs_ReturnsEnabled`; `Enable_DefaultIsOther_ReturnsNeedsConfirmation`. Both assert one `NotifyAssociationsChanged` call.
    - `Enable_RegistryThrows_FailsWithoutRecord`.
    - `Enable_FromSecondCopy_OverwritesPathsNoStaleKeys`: the key set is the same as after the first enable, only the paths differ.
    - `OpenDefaultAppChooser_Build22631_OpensSettingsDeepLink`; `OpenDefaultAppChooser_Build19045_ShowsOpenWith`.
    - `Disable_RestoresRegistryToPreEnableSnapshot`: start with an unrelated `Software\Classes\.md\OpenWithProgids` value `Other.md` and an unrelated `Software\RegisteredApplications` value `Foo`. After enable plus disable, `Snapshot()` equals the starting snapshot.
    - `Disable_FromAnotherCopy_RemovesEverything`.
    - `Disable_ExtensionDefaultChangedByOtherApp_LeftAlone`.
    - `Status_States` (as in Linux); `Repair_MovedExe_Repoints`; `Repair_OtherCopyExists_DoesNothing`; `Repair_NeverTouchesExtensionDefaultsOrOpensChooser` (no `OpenUri`/`ShowOpenWithDialog` call, extension defaults unchanged).
- [ ] **Step 2: Run** `... --filter-class "MDownPad.Core.Tests.Association.WindowsFileAssociationTests"` → FAIL.
- [ ] **Step 3: Implement** `WindowsFileAssociation`. It is plain C# with no Windows API calls, so it compiles and runs on Linux.
- [ ] **Step 4: Run** the same filter → PASS; full suite → PASS.
- [ ] **Step 5: Commit** `feat(association): Windows per-user registration logic`.

---

### Task 5: Windows adapters (registry + shell interop)

**Files:**
- Create: `src/MDownPad.Core/Association/Windows/RegistryUserRegistry.cs`, `Windows/WindowsShell.cs`
- Modify: `src/MDownPad.Core/MDownPad.Core.csproj`: add `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>`, needed by `[LibraryImport]`.
- Modify: `FileAssociation.ForCurrentProcess`: on Windows with a usable path, return `new WindowsFileAssociation(exe, new RegistryUserRegistry(), new WindowsShell(), File.Exists)`.
- Test: `tests/MDownPad.Core.Tests/Association/WindowsAdaptersTests.cs` (Windows only; skipped elsewhere).

**Interfaces:**
- Consumes: `IUserRegistry`, `IWindowsShell` (Task 4).
- Both classes are `[SupportedOSPlatform("windows")] internal sealed` and are only constructed behind `OperatingSystem.IsWindows()`.
- **`RegistryUserRegistry`:** `Microsoft.Win32.Registry.CurrentUser` with `RegistryValueKind.String` values.
- **`WindowsShell`:**
  - `GetMergedClassDefault` uses `Registry.ClassesRoot`.
  - `GetDefaultExecutable` uses `AssocQueryStringW(ASSOCF_NONE, ASSOCSTR_EXECUTABLE=2, ext, "open", buf, ref len)` and returns null on a failing HRESULT.
  - `NotifyAssociationsChanged` uses `SHChangeNotify(0x08000000, 0x0000, 0, 0)`.
  - `OsBuild` is `Environment.OSVersion.Version.Build`.
  - `OpenUri` uses `Process.Start(new ProcessStartInfo(uri){UseShellExecute=true})`.
  - `ShowOpenWithDialog` uses `SHOpenWithDialog(owner, OPENASINFO{ pcszFile=".md", pcszClass=null, oaifInFlags=OAIF_ALLOW_REGISTRATION|OAIF_REGISTER_EXT })`. The strings are marshalled by hand (`Marshal.StringToHGlobalUni`, freed in `finally`).

- [ ] **Step 1: Write the Windows-only tests.** They are skipped elsewhere and use a throwaway key `Software\MDownPad.Tests\<guid>`:
  - set, get, value names, delete value, `DeleteKeyIfEmpty` and delete tree round-trip;
  - `GetDefaultExecutable(".nonexistent-mdownpad-test")` → null.
- [ ] **Step 2: Implement.**
- [ ] **Step 3: Run** `$HOME/.dotnet/dotnet build -c Release` → 0 warnings. Then run `$HOME/.dotnet/dotnet publish src/MDownPad.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=true -o /tmp/claude-1000/s/702810517563/scratchpad/winpub` → succeeds, with no IL2xxx/IL3xxx warnings.
- [ ] **Step 4: Run** the full suite → PASS (the Windows tests are reported as skipped).
- [ ] **Step 5: Commit** `feat(association): Windows registry and shell adapters`.

---

### Task 6: Menu item, dialogs and startup repair

**Files:**
- Create: `src/MDownPad.App/Services/FileAssociationController.cs`, `src/MDownPad.App/Views/Dialogs/StopAssociationDialog.axaml(.cs)`, following the pattern of `SaveAsUtf8Dialog`.
- Modify:
  - `IDialogService.cs`, `DialogService.cs`, `tests/MDownPad.App.Tests/Fakes/FakeDialogService.cs`: add `Task<bool> AskStopAssociationAsync()` and `void ShowInfo(string message)`.
  - `AppServices.cs`: add `IFileAssociation FileAssociation`, an optional constructor parameter whose default is `FileAssociation.ForCurrentProcess(LoadIconPng)`. `LoadIconPng` reads `avares://mdownpad/Assets/mdownpad.png` via `AssetLoader`, lazily. Also add `FileAssociationController AssociationController`.
  - `MainWindow.axaml`: before `ExitItem`, add `<Separator />` and `<MenuItem x:Name="FileAssociationItem" Header="Open .md _Files with MDownPad" ToggleType="CheckBox" />`.
  - `MainWindow.Menu.cs`: wire it up.
  - `App.axaml.cs`: after the first window is shown, fire-and-forget `Task.Run(services.FileAssociation.Repair)`, guarded with try/catch and a `Trace` warning.
- Test: `tests/MDownPad.App.Tests/Services/FileAssociationControllerTests.cs`, `tests/MDownPad.App.Tests/Fakes/FakeFileAssociation.cs`, plus one headless test in `tests/MDownPad.App.Tests/Views/MainWindowTests.cs`.

**Interfaces:**
- Consumes: `IFileAssociation`, `AssociationStatus`, `AssociationResult` (Task 1).
- Produces:
```csharp
public sealed record AssociationMenuState(bool IsEnabled, bool IsChecked, string? ToolTip);
public sealed class FileAssociationController(IFileAssociation association, IDialogService dialogs) {
    public Task<AssociationMenuState> GetMenuStateAsync();      // GetStatus on the thread pool
    public Task<AssociationMenuState> ToggleAsync(Func<nint> ownerWindow); // returns the state to show afterwards; ignores re-entry while busy
}
```
- **Exact copy:**
  - Unavailable: `IsEnabled=false`, tooltip "Available only when running the published MDownPad executable."
  - `On`: checked, no tooltip.
  - `NotDefault`: unchecked, tooltip "MDownPad is registered, but another app opens .md files. Click to choose MDownPad."
  - `OtherCopy`: unchecked, tooltip "Another copy of MDownPad ({path}) opens .md files. Click to use this copy."
  - `Off`: unchecked, no tooltip.
  - **When `ToggleAsync` runs from `On`:**
    - It asks `AskStopAssociationAsync()`. The dialog title is "MDownPad". The text is "Stop opening .md files with MDownPad?" and the buttons are `Stop` / `Cancel`.
    - If confirmed, it calls `Disable` on the thread pool, then `ShowInfo("MDownPad no longer opens .md files.")`.
  - **When `ToggleAsync` runs from any other state, it calls `Enable` on the thread pool:**
    - `Enabled` → `ShowInfo("MDownPad now opens .md files.")`.
    - `NeedsConfirmation` → `ShowInfo("Windows needs your confirmation: in the window that opens, choose MDownPad for .md files (select 'Always' if asked).")`, then `OpenDefaultAppChooser(ownerWindow())` on the calling (UI) thread.
  - `Failed` → `ShowError("Could not change the .md file association: {error}")`.
  - `ShowInfo` uses the same `WindowNotificationManager` as `ShowError`, with `NotificationType.Information`, title "MDownPad" and a 10 s expiry.
- **Menu wiring:**
  - `FileMenu.SubmenuOpened` also awaits `GetMenuStateAsync()` and applies the state.
  - `FileAssociationItem.Click` awaits `ToggleAsync(() => TryGetPlatformHandle()?.Handle ?? 0)` and applies the returned state. This overrides the automatic check toggle.
  - The item is disabled while the toggle runs.

- [ ] **Step 1: Write the failing tests** (`FakeFileAssociation` is scripted per method and records calls):
  - `MenuState_Unavailable_DisabledWithTooltip`, plus one test per state, each asserting the exact tooltip.
  - `Toggle_FromOn_Confirmed_DisablesAndInforms`; `Toggle_FromOn_Cancelled_DoesNothing`.
  - `Toggle_FromOff_Enabled_Informs`.
  - `Toggle_NeedsConfirmation_InformsThenOpensChooserWithOwner`: owner handle 42 is passed through.
  - `Toggle_Failed_ShowsError`.
  - `Toggle_WhileBusy_SecondCallIgnored`.
  - Headless `MainWindow_FileMenu_HasAssociationItemBeforeExit`: the item exists, its header is "Open .md _Files with MDownPad", and it sits after a separator, immediately before `ExitItem`.
- [ ] **Step 2: Run** `$HOME/.dotnet/dotnet test --project tests/MDownPad.App.Tests -- --filter-class "MDownPad.App.Tests.Services.FileAssociationControllerTests"` → FAIL.
- [ ] **Step 3: Implement.** Existing tests that construct `AppServices` pass a `FakeFileAssociation`, or rely on the default, which is Unavailable under the test host.
- [ ] **Step 4: Run** the full suite → PASS. Then run `$HOME/.dotnet/dotnet run --project src/MDownPad.App` and check the menu by hand: the item is greyed, with the dev-run tooltip.
- [ ] **Step 5: Commit** `feat(association): File menu toggle, confirmation and startup repair`.

---

### Task 7: Documentation and end-to-end Linux check

**Files:**
- Modify: `README.md` (section "## Associating `.md` files with MDownPad", line 99 and after).
- Modify: `docs/superpowers/specs/2026-12-04-mdownpad-design.md` §5.4, the line "File associations / OS "Open with" registration are **not** performed…".

- [ ] **Step 1: Rewrite the README section:**
  - **Linux:** File → *Open .md Files with MDownPad* turns the association on, fully automatically.
  - **Windows:** the same item registers MDownPad, then Windows may ask the user once to confirm (choose MDownPad, select *Always*).
  - **Disabling:** turning the item off restores the previous app on Linux. On Windows, Windows asks which app to use next time.
  - **Moving the executable:** if you move MDownPad, start it once from the new place.
  - **Fallback:** keep the existing manual steps under "Manual association (fallback)", with a note that turning the option off does not remove a hand-made association.
- [ ] **Step 2: Update the main spec:** replace that line with "Optional per-user association of Markdown files, turned on and off from the File menu; see `2026-12-05-file-association-design.md`."
- [ ] **Step 3: Publish** with `build/publish.sh 0.1.0` → it succeeds within the 60 MB gate. The interactive end-to-end check (turn it on from the menu, double-click a `.md` in the file manager, turn it off) is done by the user on their desktop and is listed in the final report. The integration test in Task 3 already covers the same flow against temporary XDG directories.
- [ ] **Step 4: Run** the full suite one last time → PASS.
- [ ] **Step 5: Commit** `docs: describe the .md association option`.
