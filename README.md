# MDpad

MDpad is a small, fast Markdown viewer and editor for Windows and Linux. It is a single executable with
no installer and nothing else to install: download it, run it, open a `.md` file.

- **Tabs** — one tab per document; several windows if you want them (File → New Window).
- **Three view modes per tab** — Edit (source), Split (source and preview side by side) and Preview (rendered).
  Existing files open in Preview, new documents in Edit.
- **Native preview, always in sync** — the preview is rendered with native controls (no browser engine) and
  follows every change: typing, undo, replace-all, and changes made to the file by other programs.
- **Editor** — Markdown syntax highlighting, line numbers, word wrap, find and replace (match case, whole word,
  regular expressions).
- **Safe file handling** — encoding (UTF-8, UTF-16, Windows-1252, ...) and line endings (LF, CRLF, even mixed)
  are preserved on save; saves are atomic; unsaved changes are never lost without asking.
- **Comforts** — light/dark theme (or follow the system), zoom, recent files, scroll sync between editor and
  preview (off, editor → preview, or both directions), remembered window size and layout.
- **Single instance** — opening another file while MDpad is running adds a tab to the running window.

## Download and run

Each release provides one self-contained executable per platform:

| Platform | File |
| --- | --- |
| Windows x64 | `mdpad-<version>-win-x64.exe` |
| Windows ARM64 | `mdpad-<version>-win-arm64.exe` |
| Linux x64 | `mdpad-<version>-linux-x64.tar.gz` (contains `mdpad-<version>-linux-x64`) |
| Linux ARM64 | `mdpad-<version>-linux-arm64.tar.gz` (contains `mdpad-<version>-linux-arm64`) |

### Windows

Double-click the `.exe`. The executable is not signed, so the first time Windows SmartScreen may show
"Windows protected your PC": click **More info**, then **Run anyway**.

### Linux

```sh
tar -xzf mdpad-0.2.0-linux-x64.tar.gz
chmod +x mdpad-0.2.0-linux-x64     # only needed if the executable bit was lost
./mdpad-0.2.0-linux-x64 README.md
```

MDpad needs an X11 desktop (or Wayland with XWayland) and fontconfig, which every desktop distribution ships.
It draws with software rendering, so no OpenGL driver is used (this keeps memory use low).
On first start the executable unpacks its native libraries into `~/.net/` (standard .NET single-file behavior).

### Command line

```sh
mdpad notes.md todo.md      # opens one tab per file
```

If MDpad is already running, the files open as tabs in its most recently used window.

### Console mode

MDpad can also print Markdown formatted in the terminal, without opening a window:

```sh
mdpad -mode cmd README.md          # print one or more files
cat notes.md | mdpad               # Markdown piped into standard input is printed
mdpad -mode cmd < notes.md         # same, from a redirected file
mdpad -mode gui notes.md           # always open the window
mdpad --help                       # explain the parameters (also -h, -?, /?)
```

- Headings, lists, task lists, quotes, code blocks, tables and links are laid out to the terminal width, with
  colors and bold/italic in a terminal. When the output is piped or redirected, plain text is printed (80
  columns, or `$COLUMNS`). `NO_COLOR` turns colors off.
- Console mode needs no display, so it also works over SSH.
- Piped input switches to console mode only when no file is named; `-mode cmd` and `-mode gui` always decide.
- `--help` lists every parameter and wins over the other options (except after `--`).
- Exit codes: `0` printed, `1` a file could not be read, `2` wrong command line.
- Windows: `mdpad.exe` is a windowed program, so a shell does not wait for it. The text appears in the console
  that started it, but the prompt is printed before it. Piping into `more` (`mdpad -mode cmd notes.md | more`)
  keeps them in order.

## Portable mode and settings

Settings (theme, zoom, scroll sync, word wrap, remote-image loading, recent files, window size and layout) are stored in JSON:

| Mode | Location |
| --- | --- |
| Portable | `mdpad.settings.json` next to the executable — used whenever that file exists |
| Windows | `%APPDATA%\MDpad\settings.json` |
| Linux | `$XDG_CONFIG_HOME/mdpad/settings.json`, by default `~/.config/mdpad/settings.json` |

To make a copy portable (for example on a USB stick), create an empty file named `mdpad.settings.json` next to the
executable; MDpad writes its settings there from then on. A corrupt or unreadable settings file is ignored and
defaults are used.

If MDpad crashes, it offers to save unsaved documents and writes a `crash-*.log` file to
`%LOCALAPPDATA%\MDpad\Cache\` (Windows) or `$XDG_CACHE_HOME/mdpad/`, by default `~/.cache/mdpad/` (Linux).

## Keyboard shortcuts

| Shortcut | Action |
| --- | --- |
| `Ctrl+N` | New tab |
| `Ctrl+Shift+N` | New window |
| `Ctrl+O` | Open files |
| `Ctrl+S` | Save |
| `Ctrl+Shift+S` | Save as |
| `Ctrl+W` | Close tab (middle-click on a tab also closes it) |
| `Ctrl+Tab` / `Ctrl+PageDown` | Next tab |
| `Ctrl+Shift+Tab` / `Ctrl+PageUp` | Previous tab |
| `Ctrl+E` | Cycle view mode (Edit → Split → Preview) |
| `Ctrl+1` / `Ctrl+2` / `Ctrl+3` | Edit / Split / Preview mode |
| `Ctrl+F` | Find |
| `Ctrl+H` | Find and replace |
| `Enter` / `Shift+Enter` (in the find box) | Find next / previous |
| `Esc` | Close the find bar |
| `Ctrl+Z` / `Ctrl+Y` | Undo / redo (editor) |
| `Ctrl+X` / `Ctrl+C` / `Ctrl+V` | Cut / copy / paste |
| `Ctrl+A` | Select all in the editor; in the preview, copies the whole rendered document as plain text |
| `Ctrl++` (or `Ctrl+=`) / `Ctrl+-` | Zoom in / out (editor and preview) |
| `Ctrl+0` | Reset zoom |
| `Ctrl+Shift+E` | Export as HTML |
| `Ctrl+Shift+B` | Open the preview in the browser |

Edit → Copy Rendered Text copies the whole rendered document as plain text. Text in the preview can be selected
and copied within a single block (paragraph, heading, list item, table cell, code block).

## Associating `.md` files with MDpad

MDpad can make itself the app that opens `.md` files on double-click. The setting is per user (no administrator
rights needed) and is turned on and off from **File → Open .md Files with MDpad**.

- **Linux:** the menu item does everything automatically. It adds a launcher
  (`io.github.mdpad.MDpad.desktop`) and makes it the default for Markdown.
- **Windows:** the menu item registers MDpad for the current user. If Windows still needs your confirmation,
  MDpad opens Windows' default-apps page or the **Open with** dialog once: choose MDpad and select **Always**.
- **Turning it off:** on Linux, the app that was the default before is restored. On Windows, MDpad's
  registration is removed and Windows asks which app to use the next time you open a `.md` file.
- **If you pick another app later**, MDpad leaves your choice alone until you click the menu item again.
- **Moving the executable:** start MDpad once from the new place and it re-points its own registration.
- The option is greyed out when MDpad runs from `dotnet run`, because there is no executable to register.

### Manual association (fallback)

If you prefer to do it by hand, or the menu option does not work on your system, associate `.md` files manually.
Turning the menu option off does not remove an association you made by hand.

#### On Windows

1. Put the executable somewhere permanent, for example `C:\Tools\MDpad\mdpad.exe`.
2. Right-click a `.md` file → **Open with** → **Choose another app**.
3. Choose **More apps** → **Look for another app on this PC**, select the MDpad executable.
4. Tick **Always use this app to open .md files** (or click **Always**).

#### On Linux

Put the executable somewhere permanent, for example `~/.local/bin/mdpad`, then create
`~/.local/share/applications/mdpad-manual.desktop`:

```ini
[Desktop Entry]
Type=Application
Name=MDpad
Comment=Markdown viewer and editor
Exec=/home/you/.local/bin/mdpad %F
Terminal=false
Categories=Utility;TextEditor;
MimeType=text/markdown;text/x-markdown;
```

Replace `/home/you` with your home directory (`Exec` needs an absolute path). Then make MDpad the default
application for Markdown and refresh the desktop database:

```sh
xdg-mime default mdpad-manual.desktop text/markdown
xdg-mime default mdpad-manual.desktop text/x-markdown
update-desktop-database ~/.local/share/applications
```

To give the launcher an icon, copy `src/MDpad.App/Assets/mdpad.png` from this repository to
`~/.local/share/icons/mdpad.png` and add `Icon=mdpad` (or the absolute path to the PNG) to the `.desktop` file.

## Supported Markdown

Headings, paragraphs and line breaks, emphasis (including strikethrough, sub/superscript, inserted and marked
text), inline code, links (web and mail links open in the browser/mail client, links to other `.md` files open in
MDpad, `#anchor` links scroll to the heading), bullet/ordered/nested lists, task lists (display only), block quotes,
fenced and indented code blocks (with a language label), pipe tables with column alignment, thematic breaks, local
images (PNG, JPEG, GIF, BMP, WebP), remote images (on request, see below), footnotes, definition lists, YAML front
matter, math (`$...$` inline, `$$...$$` display) and syntax highlighting in code blocks.

Not rendered in the preview window:

- **Mermaid diagrams** are shown as code with the caption "Mermaid diagram — open in browser to view". They are
  rendered in the exported HTML and in View → Open Preview in Browser (see "Export as HTML").
- **HTML** (blocks and inline) is shown as literal source text; there is no HTML engine.
- SVG images are not supported.

### Remote images

MDpad never downloads an image without your consent. A document with `https://` images shows placeholders and a bar
with a **Load images** button for that tab. To always load them, turn on View → **Load Remote Images
Automatically** (setting `LoadRemoteImages`, off by default).

- Downloaded images are cached on disk in the user cache directory (`<cache dir>/images`, the same directory as
  the crash logs) for 7 days, up to 200 MiB. The cache is read only for tabs that allow remote images.
- Limits: 20 MiB per image, 15 seconds, at most 5 redirects (http and https only).
- When an image cannot be shown, the placeholder says why (for example "not an image", "too large", "timed out").

### Syntax highlighting

Fenced code blocks in the preview are coloured by the language in the info string (`cs`, `csharp`, `js`, `ts`, `py`,
`sh`, `bash`, `yaml`, `json`, `xml`, `html`, `css`, `sql`, `powershell`, `diff`, `c`, `cpp`, `java`, `php`, `vb` and
their usual aliases). Shell and YAML use definitions written for MDpad; the rest come from AvaloniaEdit. Unknown
languages stay plain. TeX/LaTeX blocks are not coloured: AvaloniaEdit's TeX definition is invalid and cannot be
loaded. Blocks over 2,000 lines or 100,000 characters stay plain.

### Math

`$...$` and `$$...$$` are drawn with CSharpMath (a pre-release library). LaTeX that cannot be parsed is shown as
source with the error in a tooltip. Dollar amounts such as `costs $5 and $10` stay text. Copy Rendered Text and
console mode (`-mode cmd`) keep the LaTeX source.

### Export as HTML

- **File → Export as HTML...** (`Ctrl+Shift+E`) writes a standalone `.html` file; **View → Open Preview in
  Browser** (`Ctrl+Shift+B`) writes it to a temporary file and opens it in your browser.
- The file works offline: styles are inline, local images are embedded (up to 20 MiB each, 100 MiB in total), and
  KaTeX (math) and Mermaid (diagrams) are inlined only when the document uses them. It follows the browser's
  light/dark preference.
- Raw HTML in the document is escaped, and a Content-Security-Policy blocks everything except inline content and
  data URIs. Remote images are included as links only if they are allowed for the tab.
- YAML front matter is not exported.

`tests/samples/` contains one sample document per element plus `all-elements.md`.

## Building from source

Requirements: the [.NET 10 SDK](https://dotnet.microsoft.com/download) (`global.json` pins 10.0.100 or a later
feature band). Development happens on Linux; Windows executables are cross-published from Linux.

```sh
dotnet build -warnaserror           # warnings are errors
dotnet test                         # all tests (xunit v3 on Microsoft.Testing.Platform, headless Avalonia)
dotnet run --project src/MDpad.App -- tests/samples/all-elements.md
```

Release executables for all four platforms:

```sh
bash build/publish.sh 0.2.0         # or: pwsh build/publish.ps1 -Version 0.2.0
```

This publishes self-contained, trimmed single-file executables to `artifacts/<rid>/mdpad-<version>-<rid>[.exe]`
(Linux builds are also packed as `artifacts/mdpad-<version>-<rid>.tar.gz` to keep the executable bit). The script
fails on any trim warning and if an executable is larger than 60 MB. Set `DOTNET` to choose a specific `dotnet`
executable.

Other scripts in `build/`:

- `make-large-sample.sh` — generates `tests/samples/large-1mb.md` (about 1 MB, not committed) for performance checks.
- `make-icons.py` — regenerates the application icons (`src/MDpad.App/Assets/mdpad.ico` and `mdpad.png`) and the
  Store package logos (`build/store/Assets/`).

Note: Avalonia's build tooling collects anonymous build-time usage data; see the Avalonia documentation for
details and the `AVALONIA_TELEMETRY_OPTOUT=1` opt-out. The published application sends nothing.

### Microsoft Store edition

The same source builds a Microsoft Store edition when `StoreBuild` is set (`dotnet build -p:StoreBuild=true`). It
differs from the normal edition in only a few ways:

- No *File → Open .md Files with MDpad* item: the package declares `.md`, `.markdown` and `.mdown`, so Windows lists
  MDpad in *Open with* and *Default apps*.
- No console mode: `-mode`, help options and piped input are ignored and the window opens.
- Its own settings and cache (`%APPDATA%\MDpad Store`, `%LOCALAPPDATA%\MDpad Store\Cache`) and its own
  single-instance channel, so it never shares settings or windows with a normal copy on the same PC. It is never
  portable.

The differences are all behind `AppEdition` (`src/MDpad.Core/AppEdition.cs`), the only code that tests the `STORE`
constant, so every new feature reaches both editions.

Packaging (`build/store/` holds the manifest template, the logos and `identity.json`):

```sh
bash build/publish-store.sh             # Linux: publish + package layouts in artifacts/store/layout-<rid>/
pwsh build/publish-store.ps1            # Windows (Windows SDK): layouts, .msix per architecture, .msixbundle
pwsh build/publish-store.ps1 -TestSign  # also a self-signed copy to install locally
```

`identity.json` holds placeholder values (`MDpad.Dev`); packages made from them install for testing but cannot be
uploaded until the values from Partner Center replace them. The package version is the app version plus `.0`.

## License

MDpad is released under the [MIT License](LICENSE).

## Licenses of bundled components

MDpad's executable bundles the .NET runtime and these packages:

| Component | License |
| --- | --- |
| [.NET runtime](https://github.com/dotnet/runtime) | MIT |
| [Avalonia](https://github.com/AvaloniaUI/Avalonia) (Avalonia, Desktop, Themes.Fluent, Skia, HarfBuzz, X11, Win32, FreeDesktop) | MIT |
| [AvaloniaEdit](https://github.com/AvaloniaUI/AvaloniaEdit) (also its C#, Python and other highlighting definitions) | MIT |
| [CSharpMath](https://github.com/verybadcat/CSharpMath) (CSharpMath, CSharpMath.Rendering, CSharpMath.Avalonia 1.0.0-pre.2) | MIT |
| Fonts embedded in CSharpMath.Rendering: Latin Modern Math | GUST Font License |
| Fonts embedded in CSharpMath.Rendering: AMS Capital Blackboard Bold, Cyrillic Modern (NMR10; both derived from AMS Computer Modern fonts) | SIL Open Font License 1.1 |
| [Mermaid](https://github.com/mermaid-js/mermaid) 12.4.1 (HTML export only; bundled dependencies keep their notices inside the library) | MIT |
| [KaTeX](https://github.com/KaTeX/KaTeX) 0.19.1 (HTML export only) | MIT |
| KaTeX fonts (inlined in the HTML export; derived from the AMS Computer Modern and related fonts) | SIL Open Font License 1.1 (upstream; see note below) |
| [Markdig](https://github.com/xoofx/markdig) | BSD-2-Clause |
| [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) | MIT |
| [SkiaSharp](https://github.com/mono/SkiaSharp) (native Skia: BSD-3-Clause) | MIT |
| [HarfBuzzSharp](https://github.com/mono/SkiaSharp) (native HarfBuzz: MIT) | MIT |
| [Tmds.DBus.Protocol](https://github.com/tmds/Tmds.DBus) (Linux) | MIT |
| [MicroCom.Runtime](https://github.com/kekekeks/MicroCom) | MIT |
| ANGLE (Avalonia.Angle.Windows.Natives, Windows only) | BSD-3-Clause |
| [Inter](https://github.com/rsms/inter) font (Avalonia.Fonts.Inter; package MIT) | SIL Open Font License 1.1 |

The full texts of the Mermaid and KaTeX licences are in `src/MDpad.Core/Export/Vendor/LICENSES.txt`; that file
contains the MIT texts only. The GUST Font License text is at <http://tug.org/fonts/licenses/GUST-FONT-LICENSE.txt>.
The KaTeX font licence is stated here from upstream documentation, not from a file in this repository.

The MDpad icon is original artwork generated by `build/make-icons.py`.
