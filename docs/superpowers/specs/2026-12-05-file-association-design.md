# MDownPad — optional `.md` file association (design)

Status: Draft 2026-12-05 · Target: v1 release (0.1.x) · Platforms: Windows, Linux (macOS out of scope, as for v1)

## 1. Intent

The user wants to open a Markdown file with a single double-click in the file manager (Explorer, Nautilus, Dolphin…), with MDownPad opening it. Today MDownPad touches nothing in the system; the README only explains how to associate files by hand.

The association must be:
- **driven by the program** — the user turns it on or off from inside MDownPad, with no manual registry editing, `.desktop` writing, or terminal commands;
- **optional** — never done automatically, never required, never nagged about;
- **robust and official** — only documented, supported OS mechanisms (user's explicit choice of approach B, see §4).

## 2. Goals, non-goals, anti-goals

**Goals**
- One menu toggle: turn the association on, turn it off, and always show the real current state.
- Linux: fully automatic (no further clicks).
- Windows: MDownPad registers itself officially; if Windows still needs the user's confirmation to make MDownPad the default, MDownPad itself opens the Windows UI for that choice (one click there).
- Turning it off removes everything MDownPad added and leaves the system as it was before (Linux restores the previous default; Windows falls back to its own default handling).
- Double-clicking several files opens them as tabs in the running instance (already provided by single-instance IPC).

**Non-goals**
- Writing Windows' protected `UserChoice` keys or computing their hash (approach A — rejected by the user).
- System-wide (all users / admin) registration. Everything is per-user, no elevation, no password.
- Associating other extensions beyond the Markdown set below; shell context-menu verbs ("Edit with MDownPad"); thumbnails/preview handlers.
- macOS.

**Anti-goals** (would make it a failure even if it "works")
- Any change to the system without the user turning the option on.
- Leaving broken associations behind (e.g. pointing to an executable that no longer exists) when MDownPad can know about it.
- Disabling leaves files that open with nothing / an error.
- Requiring administrator rights or a password.
- Breaking or slowing down normal startup when the feature is off.

## 3. Constraints

- Same global constraints as v1: .NET 10, trimmed single-file, no new native dependencies, only MIT/BSD/Apache packages, `MDownPad.Core` must not reference Avalonia, compiled bindings, English UI strings and docs.
- MDownPad is portable (no installer): the association points to the executable's current absolute path (`Environment.ProcessPath`).
- When MDownPad runs from `dotnet run` / tests (process path is the `dotnet` host, not `mdownpad[.exe]`), the feature is unavailable: the menu item is disabled with a tooltip explaining why.
- Windows: only documented per-user mechanisms (`HKEY_CURRENT_USER\Software\Classes`, `RegisteredApplications`, `SHChangeNotify`, Windows' own default-app UI).
- Linux: freedesktop standards (`.desktop` file in `$XDG_DATA_HOME/applications`, `xdg-mime`, `update-desktop-database` if present, hicolor icon theme).

## 4. Approaches considered

| | Approach | Trade-off | Decision |
|---|---|---|---|
| A | Write Windows' `UserChoice` with the reverse-engineered hash (as Firefox does) | Fully automatic, but undocumented: can break with any Windows update, blocked by UCPD on some builds, may look suspicious to antivirus | Rejected |
| **B** | **Register officially, then open Windows' own default-app UI for the one-click confirmation; Linux fully automatic** | **Robust and supported; on Windows one click may remain when another app is already the default** | **Chosen by the user ("robusto ed ufficiale")** |
| C | Try A, verify, fall back to B | Automatic most of the time, but still carries A's fragility | Rejected (user prefers B) |

## 5. Design

### 5.1 Markdown types
Extensions `.md`, `.markdown`, `.mdown` (the same set as the Open dialog filter). MIME types on Linux: `text/markdown`, `text/x-markdown`.

### 5.2 User interface
- New checkable menu item **File → "Open .md Files with MDownPad"** (placed before Exit, with a separator).
  - Checked = the association currently points to *this* executable (§5.5). It is queried when the File menu opens and is not a stored setting.
  - Clicking it when unchecked → enable (§5.3/§5.4). Enabling from a copy always makes *this* copy the registered one, replacing an older copy's registration. That is the normal upgrade path.
  - Clicking it when checked → disable (§5.6), after a short confirmation question ("Stop opening .md files with MDownPad?" `Stop` / `Cancel`).
  - If the association points to another MDownPad copy that still exists, the item is unchecked and its tooltip says so: "Another copy of MDownPad (path) opens .md files. Click to use this copy." *(my call)*
  - Disabled (greyed), with a tooltip, when the feature is unavailable: a dev run or an unsupported OS.
- After enabling or disabling, a non-modal notification (the existing `WindowNotificationManager`) reports the outcome in plain words. Examples:
  - "MDownPad now opens .md files."
  - "Windows needs you to confirm: choose MDownPad and select 'Always'."
  - "MDownPad no longer opens .md files."
- Failures report what went wrong; nothing throws.
- No first-run prompt, no reminders.

### 5.3 Ownership record *(my call, from the builder check)*
Settings can be portable, so each copy may have its own settings file. The OS registration, by contrast, is one per user. The record of what MDownPad did is therefore stored **with the registration**, not in `AppSettings`:
- **Windows:** values under `HKCU\Software\MDownPad\Association`:
  - the registered exe path;
  - `DefaultSetFor`: the extensions whose default value MDownPad set.

  The keys and values MDownPad creates are not listed in the record: they have fixed names (§5.4), so Disable removes them by name.
- **Linux:** `$XDG_DATA_HOME/mdownpad/association.json`, holding:
  - the registered exe path;
  - the files MDownPad wrote;
  - a snapshot of the user's own `[Default Applications]` lines for the Markdown MIME types, from each user-level mimeapps file that had them (or "absent").

Any copy of MDownPad can read this record, and use it to repair or disable. The record exists if and only if the association is enabled.

### 5.4 Enable — Windows (per user, no admin)
1. Register under `HKCU\Software\Classes`:
   - ProgID `MDownPad.Markdown`:
     - friendly name "Markdown document";
     - `DefaultIcon` = `"<exe>",0`;
     - `shell\open\command` = `"<exe>" "%1"`.
   - For each extension, add `MDownPad.Markdown` to `.<ext>\OpenWithProgids`.
     - If the **merged** class view (HKCR, i.e. HKCU over HKLM) has no default ProgID for the extension, also set the HKCU default value to `MDownPad.Markdown`, and record that MDownPad set it. It is never set when a machine-wide or per-user default exists, because that would hide another app's default. *(my call)*
   - MDownPad does **not** create `Applications\<exe file name>`. That key is Windows' own territory (Windows creates it when the user picks "Look for another app"), and the exe name changes with every version. The ProgID plus Capabilities are enough for both the Open With list and Default Apps. *(my call)*
   - Capabilities for Default Apps:
     - `HKCU\Software\MDownPad\Capabilities`, containing `ApplicationName`, `ApplicationDescription`, and `FileAssociations\.<ext>` = `MDownPad.Markdown`;
     - `HKCU\Software\RegisteredApplications`, value `MDownPad` = `Software\MDownPad\Capabilities`.
   - Because the ProgID and Capabilities have fixed names, enabling from a new copy simply overwrites the paths. No stale per-version keys are left behind.
2. Write the ownership record (§5.3).
3. Notify the shell with `SHChangeNotify(SHCNE_ASSOCCHANGED, …)`.
4. Check the effective default for `.md` with `AssocQueryString` (the open verb's executable). MDownPad does **not** inspect the `UserChoice` or `UserChoiceLatest` keys directly, because their layout changes across Windows builds. If the default is this executable → done.
5. Otherwise, open Windows' own UI so the user can confirm:
   - **Windows 11 builds that support it** (detected by OS build number, because the deep link opens the generic page silently on older builds): the Default Apps page for MDownPad, `ms-settings:defaultapps?registeredAppUser=MDownPad`.
   - **Otherwise:** the system "Open with" chooser for a `.md` file (`SHOpenWithDialog`). There the user picks MDownPad and "Always".
   - A notification explains the one click that is needed. The checkmark reflects the real result the next time the File menu opens.

### 5.5 Enable — Linux (per user, fully automatic)
1. **Desktop file name:** use `io.github.mdownpad.MDownPad.desktop`, which differs from the README's hand-made `mdownpad.desktop`. MDownPad never overwrites or deletes a file it did not write. *(my call)*
2. **Snapshot before changing anything:** record the user's own `[Default Applications]` entries for `text/markdown` and `text/x-markdown` in the ownership record (§5.3). The sources are:
   - `$XDG_CONFIG_HOME/mimeapps.list`;
   - any desktop-specific `$XDG_CONFIG_HOME/<desktop>-mimeapps.list`, for each desktop listed in `$XDG_CURRENT_DESKTOP`.

   The effective default from `xdg-mime query` is not recorded: it may come from system files the user never chose.
3. **Icon:** copy the 256 px icon (passed from the App's resources as bytes) to `$XDG_DATA_HOME/icons/hicolor/256x256/apps/io.github.mdownpad.MDownPad.png`. If a user-level `icon-theme.cache` exists in that hicolor directory, rebuild it with `gtk-update-icon-cache -f -t` (or, without the tool, make it older than the directory so it is ignored); otherwise a stale cache hides the icon and docks show a generic one. The same refresh runs after Disable removes the icon.
4. **Desktop file:** write it in `$XDG_DATA_HOME/applications/` with these keys:
   - `Type=Application`
   - `Name=MDownPad`
   - `Exec="<exe>" %F`
   - `Icon=io.github.mdownpad.MDownPad`
   - `MimeType=text/markdown;text/x-markdown;`
   - `Categories=Utility;TextEditor;`
   - `Terminal=false`
   - `StartupWMClass=mdownpad` (matches the windows' X11 class, so docks show MDownPad's icon)
5. **Set the default:** run `xdg-mime default io.github.mdownpad.MDownPad.desktop text/markdown text/x-markdown`. Then run `update-desktop-database $XDG_DATA_HOME/applications` if it is available. Helpers are started by absolute path with `ArgumentList` (same hardening as Reveal).
6. **Desktop-specific lists:** if a desktop-specific list has its own entry for these types, it takes precedence over `mimeapps.list`. Update MDownPad's entry there too, so the change is not silently overridden.
7. **Without `xdg-mime`:** edit `[Default Applications]` in `$XDG_CONFIG_HOME/mimeapps.list` directly, preserving the rest of the file.
8. **Verify** by reading the user-level lists MDownPad manages, in precedence order (desktop-specific lists, then `mimeapps.list`): for each Markdown MIME type the first entry must name MDownPad. `xdg-mime query default` is at most an extra signal, because on KDE and LXQt it reads a desktop cache that is rebuilt later. If the check fails, undo the enable like any other failure (lists back byte for byte, created files removed, no record) and report "The default application for Markdown files could not be set."
9. **Hand-made `mdownpad.desktop`:** if the README's manual `mdownpad.desktop` was the default, it simply stops being the default. It is left in place.

### 5.6 Reading the current state
There are three states: **this copy**, **another existing copy**, or **not MDownPad**.
- **Windows:** the effective default for `.md` (`AssocQueryString`) is compared with this exe and with the recorded path.
- **Linux:** the effective default for `text/markdown` is compared with our desktop file, and our desktop file's `Exec` with this exe.

### 5.7 Disable
Disable is driven by the ownership record, so it works from any copy:
- **Windows:**
  - Delete MDownPad's fixed-name keys and values: the ProgID, its `OpenWithProgids` values, the extension default values the record's `DefaultSetFor` lists (only while they still name MDownPad's ProgID), `Software\MDownPad\Capabilities`, the `RegisteredApplications` value, and the record itself.
  - Then call `SHChangeNotify`.
  - If Windows' protected user choice pointed to MDownPad, Windows itself asks the user what to use the next time a `.md` file is opened. No association is left broken.
- **Linux:**
  - Restore the snapshot, line by line: put back the user's own entries exactly as they were, or remove MDownPad's entries where the user had none. This applies to every list file MDownPad touched.
  - MDownPad's entries in `[Added Associations]` (which `gio` adds on GNOME) are removed as well.
  - Delete our desktop file and icon, run `update-desktop-database`, and delete the record.

### 5.7a Another app chosen later (user decision, 2026-12-05)
If the user configures another app for Markdown files after MDownPad was enabled, MDownPad leaves that setting alone, always:
- Disable restores or removes only entries that still point to MDownPad.
- Repair at startup never takes the default back. It only re-points MDownPad's own registration.
- The menu shows "registered, but another app opens .md files". Nothing happens until the user clicks the menu item.

### 5.8 Executable moved or replaced
MDownPad is portable, so the user may move the executable or replace it after enabling.
- **When:** at startup, only if the ownership record exists. The check runs cheaply, off the UI thread.
- **Repair:** if the recorded exe no longer exists, MDownPad silently re-points its **own** registration to the current executable, because the user already opted in.
- **Another copy still exists:** if the recorded exe still exists and is a different copy, nothing changes. The menu shows the "another copy" state (§5.2), and one click moves the association to this copy.
- **Updated MDownPad (Linux):** if the recorded exe is this one but MDownPad's own desktop file was written by an older version, it is rewritten with the current content (e.g. `StartupWMClass`). Defaults and the record are untouched; a missing desktop file is not recreated.

### 5.9 Code shape
- **`MDownPad.Core`:**
  - An `IFileAssociation` interface with `IsAvailable`, `GetState()` (the three states), `Enable()` → outcome, `Disable()` → outcome and `Repair()`.
  - Two implementations, `WindowsFileAssociation` and `LinuxFileAssociation`. They sit behind small seams (a registry abstraction, a process runner, file-system paths), so they can be unit-tested on Linux with fakes and temporary `XDG_*` directories.
  - Windows P/Invoke (`SHChangeNotify`, `AssocQueryString`, `SHOpenWithDialog`) lives in a small, trim-safe interop class that is used only on Windows.
- **`MDownPad.App`:** the menu item and the notifications. All the work runs off the UI thread, and only results are posted back. `AppSettings` is not changed.
- **Docs:**
  - README: replace the manual association section with the menu option. Keep the manual steps as a fallback, and note that disabling the option does not remove a hand-made association.
  - Main spec §5.4: update the line that says associations are not performed.

### 5.10 Testing
- **Unit tests with fakes, Windows:**
  - The registry writes and deletes are exactly the ones listed.
  - A merged (HKLM) default from another app is never shadowed.
  - The decision between "default now" and "open the confirmation UI", including the choice by OS build.
  - Enabling from a second copy overwrites the paths and leaves no stale keys.
- **Unit tests with fakes, Linux:**
  - The desktop file content and the `xdg-mime` arguments.
  - Snapshot and restore of the user's own entries, including the desktop-specific list and the "absent" case.
  - The `mimeapps.list` fallback.
  - A hand-made `mdownpad.desktop` is never touched.
- **Shared:**
  - The repair logic.
  - Disable driven by the record, from a copy with different settings.
  - The unavailable state in dev runs.
- **Linux integration test** against a temporary `XDG_DATA_HOME`/`XDG_CONFIG_HOME`, run only when `xdg-mime` is installed (otherwise skipped).
- **Manual check on Windows 10/11** by the user, added to the existing Windows checklist:
  1. Enable, then double-click a `.md` → it opens in MDownPad.
  2. Disable → the association is gone.
  3. Move the exe → it still works after one start.
  4. Enable from a newer copy → the newer copy opens files.

## 6. Left to the builder
- Exact Win32 call details and fallbacks inside the stated mechanisms (e.g. how to detect that the Windows 11 deep link is unsupported).
- Exact notification wording, within the meaning above.
- Whether the Linux integration test runs in CI.
- The exact Windows build number used to choose the Settings deep link.
