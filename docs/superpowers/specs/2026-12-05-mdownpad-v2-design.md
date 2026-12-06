# MDownPad v2: design

Date: 2026-12-05. Target: version 0.2.0. Platforms: Windows and Linux; macOS stays out of scope, as for v1.

The v2 roadmap comes from the main spec (`2026-12-04-mdownpad-design.md` §5.9). It has four independent parts, built in
this order: remote images, syntax highlighting, math, then HTML export with "Open preview in browser". Math comes
before the export because the export must show it too.

## 1. Intent and decisions

The v1 preview leaves out four things people expect from a Markdown viewer: pictures hosted on the web, coloured
code, formulas and Mermaid diagrams. v2 adds them without giving up v1's character: one small self-contained
executable, a native preview with no browser engine, and nothing leaving the machine unless the user asks.

User decisions:

- **Remote images are never downloaded automatically.** The user enables them with a button. Downloading an image
  tells its server that the document was opened, which is why mail clients block images too.
- **The rest:** the user handed the how to the builder (“procedi con gli altri sviluppi”). The calls below marked
  *(call)* are the builder's choices and can be revised.

## 2. Goals, non-goals and anti-goals

**Goals**

- Remote images on request, cached on disk and loaded asynchronously, with size, time and format limits.
- Coloured code blocks in the preview, correct in both the light and the dark theme.
- Inline (`$…$`) and display (`$$…$$`) math in the preview.
- A standalone HTML export that works offline, plus "Open preview in browser". In the exported file Mermaid
  diagrams and math render.

**Non-goals**

- SVG images.
- Rendering Mermaid inside the app window (decided in v1 §5.7).
- Highlighting in the editor for languages other than Markdown.
- PDF export (that is v3).

**Anti-goals**

- Any network request the user did not ask for, including from cached data, telemetry or update checks.
- An exported or browser-opened file that runs the document's own HTML or scripts.
- Growing the published executable past the 60 MiB gate.
- Breaking the always-in-sync preview or its incremental rendering.

## 3. Remote images

### 3.1 Behaviour

- **No download by default.** A remote image (`http`/`https`) keeps the v1 placeholder `[image: alt] url`.
- **Info bar.** When the active document contains at least one remote image and they are not allowed, the tab
  shows an info bar. It uses the `doc-bar` pattern of the existing bars:

  ```
  ⓘ This document has 3 remote images. They are not loaded, so their sites can't see you opened it.  [Load images]
  ```

- **Load images.** The button allows remote images *for that tab* for as long as it is open (session only, not
  persisted). The bar then disappears.
- **Setting.** View → **Load Remote Images Automatically** is a checkbox, persisted in `AppSettings` as
  `LoadRemoteImages` (default `false`). When it is on, the bar is never shown and every tab loads its remote
  images. Turning it off does not unload images a tab already shows; it only affects tabs that had not been
  allowed yet. *(call)*
- **While loading,** the placeholder reads `[image: alt] loading…`, styled with the existing placeholder class.
  When the download completes, only the blocks that contain that image are re-rendered.
- **On failure,** the placeholder reads `[image: alt] url — not loaded: <short reason>`. Reasons: timeout, too large,
  HTTP status, not an image, unsupported format. A failed URL is retried only when the document is reloaded or
  the tab is reopened. *(call)*
- **Links around images** keep working as in v1.

### 3.2 Download and cache *(call)*

- **Fetcher.** One shared `HttpClient`:
  - `SocketsHttpHandler` with no cookies and no credentials.
  - At most 5 redirects, all of them `http`/`https`.
  - A 15 s timeout per image and at most 4 downloads at a time.
  - `User-Agent: MDownPad/<version>`.
  - At most 20 MiB per response, enforced while streaming, whatever `Content-Length` says.
- **Validation.** The format is decided by decoding with Skia, not by the `Content-Type` header. The decode limits
  are the ones v1 uses for local images: at most 2048 px wide and at most 40 Mpx.
- **Disk cache.**
  - Location: `<CacheDir>/images/`, with one file per URL named by the SHA-256 of the URL, plus a small metadata
    file (URL, fetch time, size).
  - Lifetime: entries are reused for 7 days.
  - Size: the cache is capped at 200 MiB and evicted oldest-access first.
  - Consent: the cache is read **only** when the tab allows remote images, so cached data never shows images the
    user did not enable.
- **Decoded bitmaps** go into the preview's existing ref-counted cache. The cache gets a key type for remote entries
  (URL plus cache-file stamp) next to the file key. It stays UI-thread-only, and downloads complete on the UI
  thread by posting.
- **Placement.** The fetcher and disk cache live in `MDownPad.Core` (no Avalonia) and are tested with a fake
  `HttpMessageHandler`. Decoding and controls live in the app.

### 3.3 Re-rendering

- The per-tab allowed flag goes into `RenderContext`. Changing it rebuilds that tab's preview. Toggles are rare, so
  the full rebuild is acceptable.
- Each block's key includes the load state of the remote images it contains: not allowed, loading, ready or failed.
  When a download finishes, the tab re-runs its preview update, and only the blocks whose key changed are rebuilt.
  This is the v1 incremental mechanism, unchanged.
- `DocumentView` re-runs `UpdatePreview()` when:
  - the tab's flag changes;
  - the setting changes (`ApplySettings`);
  - a download for one of its URLs completes. These updates are coalesced: at most one per 100 ms.

## 4. Syntax highlighting in the preview

- **Engine** *(call)*: AvaloniaEdit's highlighting engine and its built-in definitions, already bundled and checked to
  survive trimming:
  - ASPX, Boo, C++, C#, CSS, HTML, Java, JavaScript, JSON, Patch/diff, PHP, PowerShell, Python, TeX, T-SQL, VB, XML.
  - Two small new `.xshd` definitions: **Shell** (bash/sh/zsh) and **YAML**.
  - No TextMate: its regex engine is native, which adds a library per platform.
- **Language from the fence's info string,** first word, case-insensitive, with aliases:

  | Info string | Definition |
  |---|---|
  | `cs`, `csharp`, `c#` | C# |
  | `js`, `javascript`, `ts`, `typescript`, `jsx`, `tsx` | JavaScript |
  | `py`, `python` | Python |
  | `sh`, `bash`, `shell`, `zsh`, `console` | Shell |
  | `yml`, `yaml` | YAML |
  | `ps1`, `powershell`, `pwsh` | PowerShell |
  | `sql`, `tsql` | T-SQL |
  | `xml`, `xaml`, `axaml`, `csproj`, `svg` | XML |
  | `html`, `htm` | HTML |
  | `css` | CSS |
  | `json`, `jsonc` | JSON |
  | `diff`, `patch` | Patch |
  | `c`, `cpp`, `c++`, `h`, `hpp` | C++ |
  | `java` | Java |
  | `php` | PHP |
  | `vb`, `vbnet` | VB |
  | `tex`, `latex` | TeX |

  An unknown or missing language stays plain, as in v1. Mermaid blocks also stay plain, with their caption.
- **Tokens.** Each highlighted span becomes one of these token kinds: keyword, type, string, comment, number,
  preprocessor, tag, attribute, or none. The kind is chosen by matching the definition's colour *name*
  (`Comment`, `String`, `Char`, `Digits`/`Number`, `Keywords`/`Modifiers`/`Visibility`/…, `Types`/`ReferenceTypes`,
  `Preprocessor`, `XmlTag`/`HtmlTag`, `Attribute`). Names that match nothing stay plain. The definitions' own
  colours are never used, because they only suit a light background.
- **Rendering.** The code block's `SelectableTextBlock` gets `Run`s with classes `md-tok-<kind>`. Their brushes are
  defined in the Light and Dark theme dictionaries of `PreviewStyles.axaml`, so a theme switch recolours them
  without re-rendering. Selection and copy keep the plain text.
- **Limits.** Blocks over 2,000 lines or 100,000 characters are not highlighted. Tokenization runs where the block
  is rendered today. The tokenizer is a pure function (language + text → token spans), shared with the HTML
  export.

## 5. Math

- **Parser:** Markdig's `UseMathematics()` is added to the shared pipeline. The preview, plain-text copy, console
  mode and export all see the same math.
- **Renderer:** CSharpMath.Avalonia *(call)*. The only version that supports Avalonia 12 is the **pre-release
  1.0.0-pre.2**. That is a known risk, accepted because there is no other native LaTeX renderer for Avalonia.
- **Gate.** The first implementation task is a spike. It checks, against our build, that the library:
  - renders headless in tests;
  - publishes trimmed with no trim warnings (warnings fail the build);
  - adds a measured size that keeps every artifact under the 60 MiB gate;
  - draws in light and dark.

  If any of these fails, stop and report to the user. The fallback is to show math as styled source in the app and
  render it only in the HTML export.
- **Display math** (`$$…$$`, a `MathBlock`) is centred, scrolls horizontally when wide, and uses the theme's text
  colour.
- **Inline math** (`$…$`) is an embedded control inside the paragraph, as local images are.
- **A formula that fails to parse** shows its LaTeX source in the inline-code style, with class `md-math-error` and a
  tooltip giving the error. The preview never fails because of math.
- **Everywhere `MathBlock` (which derives from `FencedCodeBlock`) and `MathInline` could fall into a generic case,**
  they are matched first:
  - preview block and inline renderers;
  - alt-text extraction;
  - `PlainTextExtractor`, which copies the LaTeX source (`$x$` / `$$…$$` as written);
  - console mode, which prints the source in the inline-code colour.
- **Dollars.** Markdig's math rules decide what is math. A test documents that ordinary amounts such as
  `costs $5 and $10` stay text. Verified: plain `UseMathematics()` already keeps them text (covered by
  `DollarAmounts_AreNotMath`), so no extra option was needed.

## 6. HTML export and "Open preview in browser"

### 6.1 Commands

- **File → Export as HTML…** (`Ctrl+Shift+E`) opens a save dialog. The suggested name is the document's base name
  with `.html`, and the filter is HTML. The export writes the current editor text, saved or not.
- **View → Open Preview in Browser** (`Ctrl+Shift+B`) writes the same HTML to
  `<CacheDir>/browser-preview/<hash of the document path or tab id>.html` and opens it with the system browser.
  Re-running it overwrites that file. Old files are removed when the app starts. *(call)*
- **Failures** (write error, browser not launchable) go to the existing error dialog.

### 6.2 The document *(call)*

- **Generation.** `Markdig.Markdown.ToHtml` with the shared pipeline plus `DisableHtml()`. Raw HTML in the Markdown
  is escaped and shown as text, as the app does. The document's own markup or scripts never run.
- **One self-contained file:**
  - Embedded CSS that mirrors the preview's look, with a light and a dark palette chosen by
    `prefers-color-scheme`.
  - `<title>` taken from the first heading, or the file name.
  - A Content-Security-Policy `<meta>`:
    `default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; font-src data:; img-src data:`.
    When remote images are allowed for the tab, `http: https:` are added to `img-src`.
- **Local images** are embedded as `data:` URIs, up to 20 MiB each. Larger or unreadable ones become the
  placeholder text.
- **Remote images** follow the tab's state. If allowed, they stay `<img src="https://…">`. If not, they become the
  placeholder `[image: alt] url`, so opening the export in a browser does not fetch them behind the user's back.
- **Code blocks** use the same tokenizer as the preview, rendered as `<span class="tok-…">`.
- **Math.** Markdig's math output (`<span class="math">`, `<div class="math">`) is rendered by **KaTeX** at load time.
  KaTeX's JS, CSS and fonts are inlined, and only when the document contains math.
- **Mermaid.** ` ```mermaid ` blocks become `<pre class="mermaid">`, rendered by **Mermaid** at load time with its
  theme following `prefers-color-scheme`. The library is inlined only when the document has a Mermaid block.
- **Links.** Relative links stay relative. For "Open preview in browser", a `<base href>` points at the document's
  folder, so they resolve against it.

### 6.3 Bundled libraries *(call)*

- **Versions:** Mermaid 12.4.1 (MIT) and KaTeX 0.19.1 (MIT), pinned.
- **Fetching them.** A script, `build/vendor.sh`, downloads exactly those versions and checks their SHA-256. It
  writes `katex.css` with its woff2 fonts inlined as `data:` URIs, then gzips the files into
  `src/MDownPad.Core/Export/Vendor/`. The gzipped files are committed, so the build needs no network.
- **Embedding.** They are embedded resources of `MDownPad.Core` and are decompressed only when an export needs them.
  The expected cost is about 2 MB per executable.
- **Exporter API.** The exporter lives in `MDownPad.Core` (`HtmlExporter`). It takes the tokenizer and an image
  policy, so Core stays free of Avalonia. The tokenizer implementation (AvaloniaEdit) is in the app.

## 7. Other changes

- **`PlainTextExtractor`:** an unmatched `[` (`LinkDelimiterInline`) is kept. It was dropped in v1; the console
  renderer already handles it.
- **README:**
  - "Supported Markdown" for v2.
  - New sections on remote images, export, math and highlighting.
  - Bundled-component licences: CSharpMath (MIT), Mermaid (MIT, with its bundled dependencies' licences noted
    in the file), KaTeX (MIT).
- **Version 0.2.0** in the build scripts and `AppInfo`.
- **Main spec §5.6** table rows for remote images, code blocks and Mermaid point to this document.

## 8. Approaches considered

- **Remote images**
  - Automatic loading (v1 roadmap wording): rejected by the user, for privacy.
  - Per-image click-to-load: more clicks for the same consent; the per-tab bar plus a global setting is the common
    mail-client pattern.
- **Highlighting**
  - TextMate grammars (AvaloniaEdit.TextMate): better grammars, but a native Oniguruma library per platform and
    several MB more.
  - AvaloniaEdit's engine plus two small definitions (chosen): no new dependency.
- **Math**
  - CSharpMath pre-release (chosen, with a spike gate).
  - Source-only display plus KaTeX in the export: the fallback if the gate fails.
- **Export libraries**
  - Loading Mermaid/KaTeX from a CDN: smaller, but needs a network, which contradicts "nothing leaves the
    machine" and does not work offline.
  - Inlining them (chosen).

## 9. Testing

- **Core**
  - Fetcher: redirects, size cap, timeout, scheme check, cookies off.
  - Disk cache: hit, expiry, eviction, corrupt metadata.
  - Exporter: escaped HTML, CSP, data URIs, image policy, tokens, math and Mermaid markup, library inclusion only
    when needed, title.
  - Plain text and console for math.
  - The dollar-amount case.
- **App, headless**
  - Bar visibility and button.
  - Setting wiring and persistence.
  - Placeholder → loading → image, and the failure text.
  - Only affected blocks re-render.
  - Token classes for a few languages.
  - Theme switch keeps the classes.
  - Math control presence, error fallback, menu commands with a fake dialog and a fake launcher.
- **Publish:** all four RIDs under 60 MiB with no trim warnings. A manual check opens an exported file in a
  browser offline and sees math and a diagram.
