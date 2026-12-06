# MDownPad — Design

Date: 2026-12-04
Status: Approved (2026-12-04)

## 1. Intent

MDownPad is a lightweight, cross-platform desktop **viewer and editor for Markdown (`.md`) files**.

The author could not find an existing tool that meets all of these at once:

- a real window that shows Markdown **rendered properly**, not just as text;
- a single executable per platform: copy it and run it, **no installation**;
- **no runtime dependencies** on the target machine (no .NET runtime, no browser engine, no extra system packages).

Success means: drop one file on a Windows or Linux desktop (macOS later), double-click it (or `mdownpad file.md`), and read or edit a Markdown file with a good-looking preview.

## 2. Goals, non-goals, anti-goals

### Goals

- Read Markdown comfortably (rendered preview is the primary use).
- Edit Markdown with a decent text editor and live preview.
- One self-contained executable per platform, no installer.
- Same look and behavior on Windows and Linux; macOS deferred (see §3), but nothing in the code may rule it out.
- Multiple documents open at once, in tabs, from v1.
- Grow over three versions to cover export, math, remote images (see §5.9).

### Non-goals

- A full IDE or a note-taking system (no vaults, no wiki-links, no sync).
- Plugins / extensibility.
- WYSIWYG editing (editing is always on the Markdown source).
- Rendering Mermaid diagrams inside the app window (see §5.6).

### Anti-goals (failure even if it "works")

- Requiring the user to install anything: .NET runtime, WebView2, WebKitGTK, fonts, etc.
- Sending document content to any external service without the user explicitly turning it on.
- A heavy, slow app: it must start fast and stay light compared to Electron-class editors.
- Silent data loss: unsaved changes must never be discarded without asking.

## 3. Constraints

- **Platform:** .NET 10 (current LTS), C#.
- **Distribution:** self-contained, single-file executable per runtime identifier (RID). No installer.
- **"No dependencies"** means *no dependencies for the end user at runtime*. NuGet packages compiled into the executable are allowed, provided their license is permissive (MIT, BSD, Apache 2.0) and they require no system-installed native component beyond what a normal desktop already has (Windows: nothing; macOS: nothing; Linux: an X11 desktop with fontconfig, which every desktop distribution ships).
- **Target RIDs (v1):** `win-x64`, `win-arm64`, `linux-x64`, `linux-arm64`.
- **macOS is deferred** (user decision): no Mac is available for signing and testing. The code stays cross-platform (Avalonia, no Windows/Linux-only APIs without a fallback), so `osx-x64` / `osx-arm64` can be added later with an `.app` bundle and signing/notarization done on a Mac.
- **Documentation language:** all documentation (specs, plans, README, code comments, commit messages) is written in English.
- **Development environment:** Linux. The .NET 10 SDK must be installed (only 8.0 is present at the time of writing). Windows executables are cross-published from Linux and tested manually on Windows.

## 4. Approaches considered

| Approach | Summary | Trade-offs | Verdict |
|---|---|---|---|
| **A. Avalonia + Markdig, native renderer** | Avalonia UI draws the window; Markdig parses Markdown; our renderer maps the Markdig AST to Avalonia controls. Editor: AvaloniaEdit. | Truly dependency-free on all three OSes; identical behavior everywhere. Executable ~30–50 MB. Renderer must be written by us; Mermaid cannot be rendered natively. | **Chosen** |
| B. Photino / system WebView + Markdig → HTML | Window hosts the OS browser engine, preview is HTML/CSS. | Perfect rendering and Mermaid/math for free, ~15 MB. But Linux needs WebKitGTK installed and Windows 10 may lack WebView2 → violates "no dependencies". | Rejected |
| C. Avalonia + bundled Chromium (CefGlue) | Full browser inside the app. | 150 MB+, not "lightweight". | Rejected |

The user chose **A**.

## 5. Design

### 5.1 Technology stack

| Concern | Choice | License |
|---|---|---|
| UI framework | Avalonia (latest stable release compatible with .NET 10), Fluent theme | MIT |
| Markdown parsing | Markdig, with an explicit list of extensions (see §5.6; math added in v2) | BSD-2 |
| Source editor | AvaloniaEdit, with a custom `.xshd` Markdown highlighting definition (regex-based; avoids TextMate's native Oniguruma dependency) | MIT |
| Math (v2) | CSharpMath.Avalonia | MIT |
| PDF export (v3) | PDFsharp / MigraDoc | MIT |
| Tests | xUnit + Avalonia.Headless.XUnit | Apache 2.0 / MIT |

QuestPDF is explicitly excluded: its community license does not cover companies above the revenue threshold.

### 5.2 Solution layout

```
MDownPad/
├─ global.json                  # pins .NET 10 SDK
├─ Directory.Build.props        # common settings (nullable, warnings as errors, LangVersion)
├─ MDownPad.sln
├─ src/
│  ├─ MDownPad.Core/               # no Avalonia reference: documents, settings, file I/O, markdown pipeline, HTML export
│  └─ MDownPad.App/                # Avalonia app: windows, views, view-models, preview renderer
├─ tests/
│  ├─ MDownPad.Core.Tests/         # xUnit
│  └─ MDownPad.App.Tests/          # xUnit + Avalonia.Headless
├─ build/
│  ├─ publish.sh                # publishes all RIDs into artifacts/
│  └─ publish.ps1
└─ docs/
```

`MDownPad.Core` holds all logic that can be tested without a UI. `MDownPad.App` stays thin over it. Pattern: MVVM, using CommunityToolkit.Mvvm (MIT) for observable properties and commands.

### 5.3 Window and modes (v1)

```
┌ MDownPad — README.md * ──────────────────────────────────────────┐
│ File  Edit  View  Help                                        │
│ ┌README.md *┐┌ notes.md ┐┌ CHANGELOG.md ┐                  [+]│
│ [ Edit | Split | Preview ]                                    │
├──────────────────────────────┬────────────────────────────────┤
│ # Title                      │  Title                         │
│                              │  ═════                         │
│ Some **bold** text and a     │  Some bold text and a          │
│ - list item                  │   • list item                  │
│ ```cs                        │  ┌──────────────────────┐      │
│ var x = 1;                   │  │ var x = 1;           │      │
│ ```                          │  └──────────────────────┘      │
├──────────────────────────────┴────────────────────────────────┤
│ Ln 4, Col 12   UTF-8   LF                                     │
└───────────────────────────────────────────────────────────────┘
```

- **Tabs (v1, user decision):** each window holds a tab strip; one tab per open document. The view mode, scroll position, caret and undo history are per tab.
  - New tab: `Ctrl+N` or the `[+]` button (empty, Edit mode). Opening a file (dialog, drag-and-drop, command line, forwarded launch) adds a tab to the active window; if the file is already open in any window, that tab is activated instead of opening a duplicate.
  - Close tab: `Ctrl+W`, middle-click, or the tab's `×`; a dirty tab prompts Save / Don't Save / Cancel. Closing the last tab leaves an empty window with a "Open a file or drop it here" hint (the window stays open).
  - Switch tabs: `Ctrl+Tab` / `Ctrl+Shift+Tab`, `Ctrl+PageDown` / `Ctrl+PageUp`, click.
  - Reorder tabs by dragging within the strip. Moving tabs between windows is out of scope.
  - Tab header shows the file name, `*` when dirty, full path as tooltip; context menu: Close, Close Others, Close All, Copy Path, Reveal in File Manager.
  - Closing a window or quitting with several dirty tabs shows one dialog listing them: Save All / Discard All / Cancel (with per-file choice by going back and closing tabs individually).
  - Open tabs are **not** restored on next launch in v1 (recent files covers that); builder may add it if cheap.
  - File → New Window opens an additional window with one empty tab.
- Three view modes: **Edit** (source only), **Split** (source + preview side by side, draggable splitter), **Preview** (rendered only). Toggle via toolbar segmented button and a keyboard shortcut (`Ctrl+E` cycles; `Ctrl+1/2/3` direct).
- An existing file opens in **Preview** mode (the tool is primarily a viewer). A new, empty document opens in **Edit**.
- Title bar: `MDownPad — <active tab's file name>` plus `*` when the active tab has unsaved changes.
- Status bar: caret line/column, encoding, line-ending style.
- Structure: per-document state lives in a `DocumentViewModel`; a `MainWindowViewModel` holds an ordered collection of them plus the active one.
- **Single instance** *(builder-check call)*: one MDownPad process per user session hosts all windows. A second launch forwards its file paths to the running instance over a local IPC channel (named pipe on Windows, Unix domain socket on Linux, name derived from the user id) and exits; the running instance opens each path as a tab in its most recently active window and brings that window to the front. If the running instance does not answer within ~1 s, the new launch starts as the primary instance. This keeps settings and recent files written by a single process.

### 5.4 Opening and saving files

- Open from: command line (`mdownpad a.md b.md` opens one tab per path), File → Open dialog, drag-and-drop onto the window, OS "Open with…".
- Accepted extensions in the dialog: `.md`, `.markdown`, `.mdown`, `.txt`, plus "All files".
- **Encoding** *(builder-check call)*: detect BOM (UTF-8, UTF-16 LE/BE). Without a BOM, try strict UTF-8 decoding; if it fails, fall back to Windows-1252 (via `System.Text.Encoding.CodePages`, which works with `InvariantGlobalization`). The detected encoding is shown in the status bar; File → Reopen with Encoding… lets the user override (UTF-8, UTF-16 LE/BE, Windows-1252, ISO-8859-1). Save preserves the encoding and BOM presence. If the text contains characters the file's encoding cannot represent, the user is asked to save as UTF-8 instead — never silently replace characters. New files are UTF-8 without BOM.
- **Line endings** *(builder-check call)*: existing line endings are never normalized — a file with mixed LF/CRLF keeps each line as it was. Newly typed lines use the file's dominant style (or the platform default for new files). Status bar shows LF, CRLF or Mixed.
- **Atomic save details:** preserve the original file's permissions; if the path is a symlink, write to the target.
- **Save** writes atomically: write to a temp file in the same directory, then replace the original.
- **Unsaved changes:** closing a dirty tab, closing a window or quitting prompts as described in §5.3. Opening a file never replaces an existing tab's content.
- **External changes:** a file watcher detects modification on disk (events debounced, as editors often write a file in several steps). If the document has no unsaved changes, it reloads automatically, keeping caret and scroll position as close as possible, and the preview updates (§5.6). If it has unsaved changes, a non-modal bar in the tab asks whether to reload (losing edits) or keep their version. A deleted or renamed file marks the tab as "missing on disk" without closing it.
- Optional per-user association of Markdown files, turned on and off from the File menu; see `2026-12-05-file-association-design.md`.

### 5.5 Editor (v1)

- AvaloniaEdit with Markdown syntax highlighting, line numbers, word wrap (toggle, on by default), current-line highlight.
- Undo/Redo, Cut/Copy/Paste, Select All.
- Find / Replace bar (`Ctrl+F` / `Ctrl+H`): match case, whole word, regex; next/previous; replace / replace all.
- Monospace font chosen from a platform list (Cascadia Mono / Consolas, Menlo / SF Mono, DejaVu Sans Mono / Liberation Mono), falling back to the platform monospace default.

### 5.6 Preview renderer

Markdig parses the document into an AST; `MarkdownRenderer` (in `MDownPad.App`) walks the AST and builds an Avalonia visual tree inside a `ScrollViewer`.

Supported in **v1**:

| Element | Rendering |
|---|---|
| Headings h1–h6 | Scaled bold text; h1/h2 with bottom rule |
| Paragraphs, line breaks | `SelectableTextBlock` with inlines |
| Emphasis, strong, strikethrough, inline code | Inline runs with styles |
| Links | Clickable; `http(s)`/`mailto` open in the system browser/mail client; relative links to other `.md` files open in MDownPad; `#anchor` links scroll to the heading |
| Bullet / ordered / nested lists, task lists | Indented blocks; task checkboxes are display-only in v1 |
| Block quotes | Left bar + muted background |
| Fenced / indented code | Monospace block, muted background, horizontal scroll; language label. Syntax highlighting since v2 (see the [v2 spec](2026-12-05-mdownpad-v2-design.md) §4) |
| Tables (pipe tables) | Grid with header styling and column alignment |
| Thematic break | Horizontal rule |
| Images (local) | Path resolved relative to the document; PNG, JPEG, GIF (first frame), BMP, WebP if supported by Skia; SVG out of scope for v1 |
| Images (remote) | Placeholder with alt text and URL in v1; since v2 fetched on request, with a cache (see the [v2 spec](2026-12-05-mdownpad-v2-design.md)) |
| HTML blocks / inline HTML | Shown as literal source text (no HTML engine) |
| Footnotes | Rendered at the end of the document with back-links |
| Mermaid (` ```mermaid `) | Rendered as a code block with a "Mermaid diagram — open in browser to view" caption; rendered in the HTML export (see the [v2 spec](2026-12-05-mdownpad-v2-design.md)) |

Behavior:

- **Always in sync (user requirement):** the preview always reflects the current source text; there is no manual refresh. Every change to the source triggers a re-render: typing, paste, undo/redo, replace-all, reopen with another encoding, and reloads caused by external changes on disk (§5.4). This holds in every view mode — in Preview-only mode the hidden source still drives the preview, so a file changed on disk by another program updates on screen.
- Re-render is debounced (~200 ms after the last change) so typing stays smooth; the preview is visibly updated within ~0.5 s of a change. Parsing runs off the UI thread; building controls on the UI thread. A newer change cancels an in-flight render, so the preview never shows an older state after a newer one.
- Re-rendering keeps the preview's scroll position (anchored to the block at the top of the viewport), so updates do not make the view jump.
- **Incremental rendering** *(builder-check call)*: top-level blocks are keyed by a hash of their source text; on re-render only blocks whose key changed are rebuilt, unchanged controls are reused.
- **Other Markdown syntax** *(builder-check call)*: the table above is the complete v1 list, plus **definition lists** (term in bold, definition indented) and **YAML front matter** (shown as a muted, monospace box at the top). Markdig extensions are enabled explicitly (pipe tables, task lists, emphasis extras, auto-links, footnotes, definition lists, YAML front matter) — not `UseAdvancedExtensions()`. Any syntax not enabled shows as plain text.
- **Selection (user decision, option a):** text is selectable and copyable within a single block (paragraph, heading, list item, table cell, code block). Selection across blocks is not supported in v1. `Ctrl+A` in the preview followed by copy (and Edit → Copy Rendered Text) copies the whole document as plain text, in reading order. Cross-block selection may be revisited after v1 if needed.
- **Scroll sync in Split mode (user requirement: two-way sync must be optional):** View → Scroll Sync offers three choices, also reachable from a toolbar toggle:
  - **Off** — editor and preview scroll independently.
  - **Editor → Preview** (default) — scrolling the editor scrolls the preview to the block of the editor's top visible line. Moving the caret syncs only when it scrolls the editor; a caret move inside the visible area leaves the preview where it is.
  - **Both directions** — additionally, scrolling the preview scrolls the editor to the source line of the top visible block.
  The choice is a global setting, persisted, and applies to all tabs. Mapping uses the source line numbers Markdig records per block, interpolating within long blocks; a scroll caused by sync must not trigger sync back (no feedback loop or jitter).
- Preview styling follows the active light/dark theme.

### 5.7 Mermaid strategy (decided)

Mermaid needs a full browser to lay out diagrams, which approach A does not have. Decision:

- In the app window, Mermaid blocks are shown as code (see §5.6).
- **HTML export** (v2) embeds Mermaid (and KaTeX for math), so diagrams render when the exported file is opened in a browser.
- **"Open preview in browser"** (v2, View menu): writes the HTML export to a temp file and opens it with the system browser.
- No online rendering service is used. (A future opt-in, off-by-default mermaid.ink integration is possible but not planned.)

Note on the HTML export: Mermaid and KaTeX are referenced from a public CDN by default, so the exported file is small but needs internet to show diagrams/math. *Builder's call to revisit:* an "embed scripts" option that inlines them for offline viewing (adds ~3 MB to the executable).

### 5.8 Settings and UI comforts (v1)

- **Theme:** Light / Dark / Follow system (default).
- **Zoom:** `Ctrl+` / `Ctrl-` / `Ctrl+0`, applies to editor and preview, persisted.
- **Recent files:** last 10, in File → Open Recent; missing files are removed when selected.
- **Window state:** size, position, maximized state, view mode, splitter position persisted.
- **Settings file:** JSON (System.Text.Json source-generated, trim-safe).
  - **Portable mode:** if a file named `mdownpad.settings.json` exists next to the executable, it is used.
  - Otherwise the per-user config directory: `%APPDATA%\MDownPad\` (Windows), `~/.config/mdownpad/` (Linux, honoring `XDG_CONFIG_HOME`), `~/Library/Application Support/MDownPad/` (macOS).
  - A corrupt or unreadable settings file is ignored (defaults used) and never crashes the app.

### 5.9 Roadmap

| Version | Scope |
|---|---|
| **v1** | Everything in §5.3–§5.8: multiple documents in tabs, three view modes per tab, editor with find/replace, native preview of standard Markdown + local images, settings, recent files, themes, zoom, publish scripts for all RIDs. |
| **v2** (done, released as 0.2.0; details in [the v2 spec](2026-12-05-mdownpad-v2-design.md)) | Remote images (HTTP(S) fetch, on-disk cache in the user cache dir, size/time limits, placeholder on failure); math (`$…$`, `$$…$$`) via Markdig math extension + CSharpMath.Avalonia; HTML export (standalone file with embedded CSS, Mermaid and KaTeX) and "Open preview in browser"; syntax highlighting in preview code blocks. |
| **v3** | PDF export via PDFsharp/MigraDoc (Markdown AST → MigraDoc document; Mermaid blocks exported as code; math rendered to images via CSharpMath). |

Only v1 is in scope for the first implementation plan. v1 must not paint v2/v3 into a corner: the Markdown pipeline (Markdig configuration) lives in `MDownPad.Core` so HTML and PDF export reuse it.

### 5.10 Build and distribution

- `dotnet publish -c Release -r <RID> --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=true`.
- `InvariantGlobalization=true` (removes the ICU dependency on Linux). UI strings are English only in v1.
- Trimming: use Avalonia's compiled bindings (`x:CompileBindings`) and source-generated JSON so the trimmed build works; trim warnings are treated as errors.
- `build/publish.sh` and `build/publish.ps1` publish the four v1 RIDs into `artifacts/<rid>/` and name the executables `mdownpad-<version>-<rid>[.exe]`. Linux outputs are also packed as `.tar.gz` to keep the executable bit.
- Windows executables are unsigned in v1; the README explains the SmartScreen "More info → Run anyway" step.
- Size target: ≤ 60 MB per executable for v1 (trimmed single-file). Native AOT is an optional later optimization (it must be built on each target OS).
- Application icon included (`.ico` for Windows, PNG for the Linux window icon).

### 5.11 Performance targets *(builder-check call)*

- Cold start to a visible window with a document: < 2 s on a typical laptop.
- Idle memory with one document open: < 150 MB.
- Documents up to 1 MB / ~10,000 lines: typing stays responsive and the preview updates within ~0.5 s after the debounce.
- Larger files open; live preview may be slower (no hard target).

### 5.12 Error handling

- File read/write errors (permissions, missing file, locked file) show a non-modal error message naming the file and reason; the document stays open and unchanged.
- Rendering errors on a single block show an inline "could not render this block" note with the source; the rest of the preview still renders.
- Unhandled exceptions are caught at the top level, written to a log file in the user cache dir, and shown in a dialog that offers to save unsaved documents before exiting.

### 5.13 Testing

Development follows test-driven development.

- `MDownPad.Core.Tests`: encoding and line-ending detection/preservation, atomic save, settings load/save (portable vs per-user, corrupt file), recent-files list, external-change detection logic, link resolution (relative paths, anchors).
- `MDownPad.App.Tests` (Avalonia.Headless): renderer produces the expected control tree for each element in §5.6; view-mode switching; tabs (open, duplicate-file activation, close prompts, multi-dirty quit dialog); dirty-flag and save prompts; find/replace.
- A sample document set under `tests/samples/` covering every element in §5.6 (including Mermaid and HTML blocks) for manual and automated checks.
- Release check: run the published executable on Linux (locally) and Windows (manually) at least once.

## 6. Decided by the user

- Approach A (Avalonia + Markdig, native renderer).
- A real window with properly rendered Markdown is required.
- Tabs are in v1. PDF/HTML export, math, Mermaid and remote images are required, but not in v1.
- Mermaid: shown as code in the app; visible via HTML export / browser (option 1).
- All documentation in English.
- Preview selection: within a single block, plus copy-whole-document (option a).
- macOS excluded for now (no Mac available); code stays portable.

## 7. Left to the builder

- Exact Avalonia / AvaloniaEdit / Markdig versions (latest stable compatible with .NET 10).
- Visual styling details of the preview (fonts, spacing, colors) within the light/dark themes.
- Keyboard shortcuts beyond those listed (follow platform conventions; `Cmd` on macOS).
- CI setup (GitHub Actions or other) — optional for v1.
