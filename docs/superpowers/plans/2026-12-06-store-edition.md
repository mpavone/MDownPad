# MDownPad Microsoft Store Edition Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** One `master`, two editions. Running `-p:StoreBuild=true` produces a Store edition with no association
menu item and no console mode. Scripts lay it out as MSIX packages and, on Windows, pack it as an `.msixbundle`.

**Architecture:**
- **One compile-time switch.** `AppEdition.Current` (Core) is the only `#if STORE` in the code.
- **Store behaviour is plain Core logic.** It takes an `Edition` parameter, so the normal test run covers it.
- **Packaging lives under `build/store/`.**
  - Manifest template, logos and identity file.
  - Two scripts: `publish-store.sh` for the Linux layout and check, and `publish-store.ps1` for the Windows layout,
    pack, bundle and optional test signing.

**Tech Stack:** .NET 10, Avalonia 12, xunit.v3, MSIX (`makeappx`/`signtool` from the Windows SDK), PowerShell 7, bash, Python 3 (stdlib).

**Spec:** `docs/superpowers/specs/2026-12-05-store-edition-design.md`

## Global Constraints

**Toolchain and build**
- .NET SDK: `$HOME/.dotnet/dotnet`. The `dotnet` on `PATH` is 8.0; never use it.
- `TreatWarningsAsErrors` stays on. Publishing keeps `ILLinkTreatWarningsAsErrors`.
- Each Windows executable must stay under 60 MiB.

**Editions**
- The normal edition must not change behaviour (anti-goal). With `StoreBuild` unset, every existing test passes
  unchanged.
- The Store edition never prints to a console and never shows a dead association item.
- Store edition names: settings folder `MDownPad Store`, cache folder `MDownPad Store\Cache` on Windows, pipe-name suffix
  `-store`.

**Package**
- Package version is the app version plus `.0`. `Directory.Build.props` stays `0.2.0`.
- Placeholder identity: `MDownPad.Dev` / `CN=MDownPad-Dev`. A warning is printed when it is used.
- Manifest file types are exactly `MarkdownTypes.Extensions` (`.md`, `.markdown`, `.mdown`).

**Process**
- Docs and comments are in English.
- `docs/publishing/` is never committed.

## Review Focus

1. **`-mode` / `--help` / `--` in the Store edition.** `mdownpad -mode cmd a.md`, `mdownpad --help`, `mdownpad -- -x.md`.
   These must open the window with only the real files; options must never be taken as file names.
   Tests: Task 1, `PlanForStore_*`.
2. **Portable marker file next to a Store exe.** A Store edition must never become portable. Test: Task 1,
   `Store_IgnoresPortableFile`.
3. **Normal-edition settings path unchanged on Windows** (`%APPDATA%\MDownPad\settings.json`). The existing
   `AppPathsTests` stay untouched, and a Standard-edition test is added.
4. **Manifest references a logo file that does not exist, or a malformed token.** `makeappx` would fail only on
   Windows. Test: Task 2, `Manifest_ReferencedLogosExist`, plus a check that no `{{` is left after filling.
5. **Re-running the scripts.** The output folder must be cleaned. A second run must neither fail nor produce a stale
   layout. Check: Task 3, step 4 runs the script twice.

---

### Task 1: Edition switch and Store behaviour

**Files:**
- Modify: `Directory.Build.props`
- Create: `src/MDownPad.Core/AppEdition.cs`
- Modify: `src/MDownPad.Core/Settings/AppPaths.cs`, `src/MDownPad.Core/Ipc/InstanceChannel.cs`,
  `src/MDownPad.Core/Cli/CommandLine.cs`, `src/MDownPad.Core/Association/FileAssociation.cs`
- Modify: `src/MDownPad.App/Program.cs`, `src/MDownPad.App/Startup.cs`, `src/MDownPad.App/Views/MainWindow.Menu.cs`
- Test: `tests/MDownPad.Core.Tests/AppEditionTests.cs`, `tests/MDownPad.Core.Tests/Settings/AppPathsTests.cs`,
  `tests/MDownPad.Core.Tests/Cli/CommandLineTests.cs`, the existing pipe-name tests (`grep -rn PipeName tests`)

**Interfaces:**
- Produces:
  - `public enum Edition { Standard, Store }`
  - `public static class AppEdition`
    - `Edition Current` is `Store` under `#if STORE`, otherwise `Standard`.
    - `bool IsStore => Current == Edition.Store`.
    - `string? Label` is `"Microsoft Store edition"` for Store, otherwise `null`.
  - `AppPaths(string executableDir, HostOs os, Func<string,string?> getEnv, string homeDir, Edition edition = Edition.Standard)`
  - `InstanceChannel.PipeName(string userName, Edition edition = Edition.Standard)`
  - `CommandLine.PlanForStore(IReadOnlyList<string> args) : GuiLaunch`

**Steps:**
- [ ] **Step 1: Write failing tests.**
  - **`AppPathsTests`:**
    - `Store_Windows_UsesTheStoreFolders`: settings are `%APPDATA%\MDownPad Store\settings.json`; cache is
      `%LOCALAPPDATA%\MDownPad Store\Cache`.
    - `Store_Linux_UsesTheStoreFolders`: `mdownpad-store` under the config and cache dirs.
    - `Store_IgnoresPortableFile`: an `mdownpad.settings.json` next to the exe leaves `IsPortable == false` and the
      settings file in the config dir.
    - `Standard_Windows_IsUnchanged`.
  - **Pipe name:**
    - `PipeName_Store_DiffersFromStandard`: `PipeName("u", Edition.Store) == PipeName("u") + "-store"`.
  - **`CommandLineTests`:**
    - `PlanForStore_DropsModeOptions`: `-mode cmd a.md` → `["a.md"]`; also `--mode gui`, `-mode=cmd`, `--mode=gui`.
      A trailing `-mode` with no value is dropped.
    - `PlanForStore_DropsHelpOptions`: `--help`, `-h`, `-?`, `/?`, `-help` → `[]`.
    - `PlanForStore_DoubleDash_KeepsWhatFollowsAsFiles`: `-- --help -mode` → `["--help", "-mode"]`.
    - `PlanForStore_KeepsOtherArguments`: `a.md b.md` → `["a.md", "b.md"]`.
  - **`AppEditionTests`:**
    - `Current_IsStandard_InTheNormalBuild`.
    - `Label_IsNullForStandard`.
- [ ] **Step 2: Run.**
  - Command: `$HOME/.dotnet/dotnet test`
  - Expected: compile errors for the missing members.
- [ ] **Step 3: Implement.**
  - **`Directory.Build.props`:** add `<DefineConstants Condition="'$(StoreBuild)' == 'true'">$(DefineConstants);STORE</DefineConstants>`.
  - **`AppPaths`:**
    - Store folder names: Windows `MDownPad Store`, macOS `MDownPad Store`, Linux `mdownpad-store`.
    - `IsPortable` is false for Store.
    - `ForCurrentProcess` passes `AppEdition.Current`.
  - **`InstanceChannel.PipeName`:** appends `-store` for Store. `Startup.PipeNameFor` passes `AppEdition.Current`.
  - **`CommandLine.PlanForStore`:** reuse the existing `-mode` parsing rules. Drop help options before `--`; drop the
    first `--` itself. Never returns a console plan.
  - **`FileAssociation.ForCurrentProcess`:** returns `UnavailableFileAssociation` when `AppEdition.IsStore`.
  - **`Program.Main`:** `var plan = AppEdition.IsStore ? CommandLine.PlanForStore(args) : CommandLine.Plan(args, SystemConsole.ProbeStdin());`.
    The rest is unchanged.
  - **`MainWindow.Menu`:**
    - In `InitializeMenu`, set `FileAssociationItem.IsVisible = !AppEdition.IsStore`.
    - When hidden, skip the association refresh in `SubmenuOpened`.
    - About box: when `AppEdition.Label` is not null, add a `TextBlock` with it under the version line.
- [ ] **Step 4: Run.**
  - `$HOME/.dotnet/dotnet test`. Expected: all pass, 0 failed.
  - Then `$HOME/.dotnet/dotnet build src/MDownPad.App -p:StoreBuild=true`. Expected: 0 warnings, 0 errors.
- [ ] **Step 5: Commit** with message `feat(store): StoreBuild switch, Store-edition paths, pipe, arguments and menu`.

### Task 2: Store logos and manifest template

**Files:**
- Modify: `build/make-icons.py`
- Create:
  - `build/store/Assets/*.png` (generated, committed)
  - `build/store/AppxManifest.xml`
  - `build/store/identity.json`
- Modify: `tests/MDownPad.Core.Tests/MDownPad.Core.Tests.csproj`, to copy `build/store/**` to `store/` in the test output
- Test: `tests/MDownPad.Core.Tests/Store/StorePackageTests.cs`

**Interfaces:**
- Produces:
  - **Template tokens:** `{{IdentityName}}`, `{{Publisher}}`, `{{PublisherDisplayName}}`, `{{Version}}`,
    `{{Architecture}}`. These are the only `{{…}}` in the file.
  - **`identity.json` keys:** `IdentityName`, `Publisher`, `PublisherDisplayName`. Committed values: `MDownPad.Dev`,
    `CN=MDownPad-Dev`, `MDownPad (development)`.
  - **Logo files:**
    - `StoreLogo.png` (50×50);
    - `Square150x150Logo.png` (150×150, icon at 66% centred, transparent around);
    - `Wide310x150Logo.png` (310×150, icon 100 px centred, transparent);
    - `Square44x44Logo.png` (44×44);
    - `Square44x44Logo.targetsize-{16,24,32,48,256}.png`, plus the same sizes with `_altform-unplated`.

**Steps:**
- [ ] **Step 1: Write failing tests** in `StorePackageTests`.
  - `Manifest_IsWellFormed_WithOnlyKnownTokens`: replace every token with a sample value; `XDocument.Parse`
    succeeds and no `{{` is left.
  - `Manifest_FileTypes_MatchMarkdownTypes`: the `uap:FileType` values, in order, equal `MarkdownTypes.Extensions`.
  - `Manifest_ReferencedLogosExist`: every `*Logo` attribute and `Properties/Logo` names an existing file under
    `store/`.
  - `Manifest_IsAFullTrustDesktopApp`:
    - `EntryPoint="Windows.FullTrustApplication"`;
    - `Executable="mdownpad.exe"`;
    - a `rescap:Capability Name="runFullTrust"`;
    - `TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.17763.0"`;
    - no `AppExecutionAlias`.
  - `Identity_HasThePlaceholderValues`.
- [ ] **Step 2: Run.** Expected: FAIL, because the files are missing.
- [ ] **Step 3: Implement.**
  - **`make-icons.py`:**
    - Extend it to write the logo set into `build/store/Assets/`.
    - Compose the padded and wide images by placing `render(n)` on a transparent canvas.
    - Keep the output deterministic.
  - Run `python3 build/make-icons.py`.
  - **Manifest:**
    - Foundation, `uap` and `rescap` namespaces.
    - `Identity` with `ProcessorArchitecture="{{Architecture}}"`.
    - `Properties`: DisplayName `MDownPad`.
    - `Resources` `en-us`.
    - `MaxVersionTested="10.0.26100.0"`.
    - `uap:VisualElements`: Description `Markdown editor and viewer`, `BackgroundColor="transparent"`.
    - `uap:FileTypeAssociation Name="markdown"`.
- [ ] **Step 4: Run** `$HOME/.dotnet/dotnet test`. Expected: all pass. Running `make-icons.py` twice gives an empty
  `git status` the second time.
- [ ] **Step 5: Commit** with message `feat(store): MSIX manifest template, Store logos and placeholder identity`.

### Task 3: Packaging scripts and docs

**Files:**
- Create: `build/publish-store.sh`, `build/publish-store.ps1`
- Modify: `README.md` (new section "Microsoft Store edition")

**Interfaces:**
- Consumes: Task 2 files and tokens.
- Produces:
  - `artifacts/store/layout-<rid>/` containing `mdownpad.exe`, `AppxManifest.xml` (filled in) and `Assets/`.
  - On Windows:
    - `artifacts/store/MDownPad-<ver4>-<arch>.msix`
    - `artifacts/store/MDownPad-<ver4>.msixbundle`
    - with `-TestSign`, `artifacts/store/MDownPad-test.cer`

**Steps:**
- [ ] **Step 1: Write `publish-store.sh [version]`.** The default version is read from `Directory.Build.props`.
  For `win-x64` and `win-arm64` (arch `x64` and `arm64`), it does the following:
  1. `dotnet publish` with the same flags as `publish.sh`, plus `-p:StoreBuild=true`. Delete the `.pdb` files.
  2. Fail if the exe is over 60 MiB.
  3. Copy `build/store/Assets`. Fill the template from `identity.json`, with version `<ver>.0` and the arch.
  4. Check the result: `xmllint --noout` if present, otherwise python; no `{{` left; every logo file exists.
  5. If `makemsix` is on `PATH`, run `makemsix pack -d layout -p MDownPad-<ver4>-<arch>.msix`.

  It warns when the identity is the placeholder, and prints a summary.
- [ ] **Step 2: Write `publish-store.ps1 [-Version] [-TestSign] [-SkipPack]`.**
  1. Do the same layout as the bash script.
  2. Find the newest `makeappx.exe` and `signtool.exe` under `${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\`.
  3. Run `makeappx pack /o /d <layout> /p <msix>` per arch, then
     `makeappx bundle /o /bv <ver4> /d <dir with the two msix> /p <bundle>`.
  4. With `-TestSign`:
     - find or create a CurrentUser code-signing certificate whose subject equals the publisher (EKU
       1.3.6.1.5.5.7.3.3, `-Type Custom`);
     - export `MDownPad-test.cer`;
     - run `signtool sign /fd SHA256 /sha1 <thumbprint> <bundle>`;
     - print the `Import-Certificate` and `Add-AppxPackage` commands.

     The unsigned bundle is kept as the upload file under the name `MDownPad-<ver4>.msixbundle`. The signed copy is
     `MDownPad-<ver4>-testsigned.msixbundle`.
  5. `-SkipPack` stops after the layout, so it can run on Linux with `pwsh`.
- [ ] **Step 3: README.** Add a "Microsoft Store edition" section covering:
  - what differs from the normal edition;
  - the two scripts;
  - test installation.

  The section must not include the Partner Center procedure, which stays private.
- [ ] **Step 4: Verify on Linux.**
  - `bash build/publish-store.sh`, run twice. Expected: both runs succeed; layouts are complete; sizes are under
    60 MiB; the placeholder warning is printed.
  - `pwsh build/publish-store.ps1 -SkipPack`. Expected: the same layouts.
- [ ] **Step 5: Commit** with message `feat(store): publish-store scripts and README section`.
