# MDownPad Microsoft Store edition — design

Date: 2026-12-05 · Status: draft for approval

## 1. Intent

The user wants to publish MDownPad on the Microsoft Store, so Windows users can install and update it from the Store.
The Store edition is the normal app with two features removed:

- **No "Open .md Files with MDownPad" menu item.** Inside an MSIX package, writes to `HKCU\Software\Classes` are
  virtualized: they do not affect the rest of Windows.
- **No console mode.** The user decided this.

Every future feature must reach both editions without extra work. The user first proposed two long-lived git
branches. After seeing the trade-off, they chose a single branch with a build-time switch (§3).

## 2. Goals, non-goals, anti-goals

**Goals**
- Build the Store edition from the same `master` with one switch (`-p:StoreBuild=true`).
- Ship a Store-ready MSIX bundle for win-x64 and win-arm64, built by one script.
- Associate `.md` / `.markdown` / `.mdown` the way packaged apps do: declared in the package manifest. MDownPad then
  appears in "Open with" and in Default Apps without any menu item.
- Let the user install and try the package on their own PC before the Store has it. This needs an optional test
  signing step.

**Non-goals**
- Uploading to Partner Center, writing the Store listing (description, screenshots, age rating, privacy policy)
  and reserving the name. The user does these in Partner Center; the README lists the steps.
- Snap, Flathub, winget, or an MSIX for Linux.
- Auto-update logic. The Store updates the app.

**Anti-goals** (count as failure even if it builds)
- The normal edition changes behaviour or loses a feature.
- The Store edition shows a dead or greyed-out association item, or prints anything to a console.
- Keeping the editions in step needs manual work: no second branch and no copied source files.

## 3. Approaches

- **A. Two long-lived branches** (`master`, `store`), with `master` merged into `store` regularly. It keeps the main
  code free of Store logic. But every merge can conflict in exactly the files the Store changes touch, and a
  forgotten merge leaves the Store edition behind without anyone noticing. Rejected.
- **B. One branch, build-time switch** (chosen by the user). An MSBuild property `StoreBuild=true` defines the
  compile constant `STORE`. A few `#if STORE` points select Store behaviour, and packaging is a separate script. New
  features reach both editions automatically.

## 4. Design

### 4.1 Build switch
- `Directory.Build.props`: when `'$(StoreBuild)' == 'true'`, append `STORE` to `DefineConstants` for every project.
  The default build is unchanged.
- Store behaviour is plain logic in `MDownPad.Core`, unit-tested in the normal test run. `#if STORE` only chooses
  which logic to call, so the tests need no second build. The repo has no CI. The compile check for
  `StoreBuild=true` is `build/publish-store.sh` itself: it publishes both Windows architectures with trim warnings
  as errors. Run it before each Store release.

### 4.2 Console mode off
- In `Program.Main`, under `STORE`, the console plan is never used. Stdin is not probed, and `SystemConsole.Run` is
  never called.
- The `-mode` options are still stripped, so that `mdownpad -mode cmd notes.md` opens `notes.md` in the window
  instead of trying to open files called `-mode` and `cmd`.
- Arguments that would be a usage error in the normal edition open the window with whatever file arguments remain,
  with no error output.
- This is a pure Core function, e.g. `CommandLine.GuiArgsOnly(args)`, with unit tests.

### 4.3 File association item off
- Under `STORE`, `FileAssociation.ForCurrentProcess` returns `UnavailableFileAssociation`. Startup `Repair()` then
  does nothing.
- The `FileAssociationItem` menu item is hidden (`IsVisible = false`), not disabled.
- The association comes from the manifest instead (§4.5).

### 4.4 Other behaviour in a package
- **Coexistence with the normal edition** (designer's call: keep them apart).
  - On current Windows, MSIX redirects only the AppData files that the package creates new. An existing
    `%APPDATA%\MDownPad\settings.json` from the normal edition would be shared, edited by both editions, and left
    behind on uninstall.
  - The single-instance pipe name is per user only, so one edition could hand files to the other.
  - Under `STORE`, the settings folder is `MDownPad Store` instead of `MDownPad`, the cache folder is
    `MDownPad Store\Cache`, and the pipe name gets a `-store` suffix.
  - Both are plain Core logic, for example an edition parameter on `AppPaths` and on the pipe-name helper, with
    unit tests.
  - Settings are not migrated from the normal edition.
- **Uninstall:** Windows removes the files the package created under AppData.
- **Portable mode** cannot trigger: the install folder is read-only and has no settings file.
- **Single-instance named pipe, remote image downloads, opening the browser:** all work in a full-trust packaged app.
- **About box:** may say "Microsoft Store edition". This is the builder's call.

### 4.5 Package
- **Manifest template** `build/store/AppxManifest.xml`, with tokens for identity name, publisher, publisher display
  name, version, and processor architecture.
  - Full-trust desktop app: `EntryPoint="Windows.FullTrustApplication"`, `rescap:runFullTrust`.
  - `TargetDeviceFamily Windows.Desktop`, minimum 10.0.17763.0.
  - Display name "MDownPad".
  - A `uap:FileTypeAssociation` for `.md`, `.markdown`, `.mdown`. The list comes from `MarkdownTypes.Extensions`,
    and a unit test keeps the two in step.
  - No `AppExecutionAlias`: with console mode off there is no command to expose.
- **Identity values** come from Partner Center once the user reserves the name. Until then the script uses clearly
  marked placeholder defaults (`MDownPad.Dev`, `CN=MDownPad-Dev`) and prints a warning that such a package cannot be
  uploaded.
  - The real values are passed as script parameters or kept in `build/store/identity.json`. That file is
    committed: identity values are public, not secrets.
- **Version:** `Directory.Build.props` stays `0.2.0`, so the app keeps showing `0.2.0`. The scripts add `.0` when
  they fill in the manifest, because the Store needs a fourth part and it must be 0.
- **Logos:**
  - `build/make-icons.py` is extended to also write the Store images: `Square44x44Logo` (with `targetsize-16/24/32/48/256`
    and `altform-unplated` variants), `Square150x150Logo`, `Wide310x150Logo`, `StoreLogo`.
  - They are written to `build/store/Assets/` and committed, like `mdownpad.ico`, so packaging needs no Python.
- **Payload:** the Store executable, published like today (self-contained, single-file, trimmed, under 60 MB),
  renamed `mdownpad.exe`, plus the manifest and the Assets folder.

### 4.6 Scripts
- **`build/publish-store.ps1`** (Windows, Windows SDK required) is the one command that makes the upload file.
  1. Publish win-x64 and win-arm64 with `StoreBuild=true`.
  2. Lay out each package and fill in the manifest.
  3. Run `makeappx pack` per architecture, then `makeappx bundle` into `artifacts/store/MDownPad-<version>.msixbundle`.
  4. Optional `-TestSign`: create or reuse a self-signed certificate whose subject equals the publisher, sign with
     `signtool`, and print how to trust the certificate and install the package.

  The upload to the Store is unsigned: the Store signs it.
- **`build/publish-store.sh`** (Linux) does steps 1–2 only and leaves the package layouts in `artifacts/store/`. They
  can be checked and copied to Windows. Packing on Linux is not attempted, because Microsoft's `makemsix` has no
  official Linux pack build. Optionally, the script runs `makemsix pack` if one is on `PATH`.

### 4.7 Docs
- **README:** a "Microsoft Store edition" section covering:
  - how to build;
  - what differs from the normal edition;
  - how to test-install;
  - the Partner Center steps: account, reserve the name, copy the identity values, upload the bundle, fill in the
    listing, add a privacy policy URL (MDownPad downloads remote images when the user asks).

## 5. Left to the builder
- The exact helper names, and where the `#if STORE` lines sit.
- Whether the Linux script runs `makemsix` when it is present.
- The About-box wording.
- Logo artwork details: reuse the existing design, transparent margins as Windows recommends.

## 6. Verification

- `publish-store.ps1` uses `makeappx` and `signtool`, which do not run on the Linux development machine. The user
  runs it for the first time on Windows.
- The argument handling of §4.2 is covered by unit tests only. Without an execution alias, the packaged app cannot
  practically be started with arbitrary arguments.
- **Unit tests** (normal build): argument stripping, Store association selection logic, manifest extensions in step
  with `MarkdownTypes`.
- **Publishing:** `StoreBuild=true` publish for both Windows architectures succeeds with no trim warnings; size under
  60 MB.
- **Linux layout check:** the manifest is well-formed XML, every referenced logo file exists, version has 4 parts.
- **Manual on Windows (user):**
  - run `publish-store.ps1 -TestSign` and install the package;
  - check: app starts; `.md` in "Open with"; no association item; settings persist across restarts and are
    separate from the normal edition's; with the normal edition also running, a file opened from one does not
    land in the other;
  - run the Windows App Certification Kit on the bundle.
