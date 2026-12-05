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
tar -xzf mdpad-0.1.0-linux-x64.tar.gz
chmod +x mdpad-0.1.0-linux-x64     # only needed if the executable bit was lost
./mdpad-0.1.0-linux-x64 README.md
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
```

- Headings, lists, task lists, quotes, code blocks, tables and links are laid out to the terminal width, with
  colors and bold/italic in a terminal. When the output is piped or redirected, plain text is printed (80
  columns, or `$COLUMNS`). `NO_COLOR` turns colors off.
- Console mode needs no display, so it also works over SSH.
- Piped input switches to console mode only when no file is named; `-mode cmd` and `-mode gui` always decide.
- Exit codes: `0` printed, `1` a file could not be read, `2` wrong command line.
- Windows: `mdpad.exe` is a windowed program, so a shell does not wait for it. The text appears in the console
  that started it, but the prompt is printed before it. Piping into `more` (`mdpad -mode cmd notes.md | more`)
  keeps them in order.

## Portable mode and settings

Settings (theme, zoom, scroll sync, word wrap, recent files, window size and layout) are stored in JSON:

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
images (PNG, JPEG, GIF, BMP, WebP), footnotes, definition lists and YAML front matter.

Not rendered in this version:

- **Mermaid diagrams** are shown as code with the caption "Mermaid diagram — open in browser to view". A later
  version adds HTML export and "Open preview in browser", where diagrams are rendered.
- **HTML** (blocks and inline) is shown as literal source text; there is no HTML engine.
- **Remote images** are shown as a placeholder with the alt text and the URL.
- Math, SVG images and syntax highlighting inside preview code blocks are not supported yet.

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
bash build/publish.sh 0.1.0         # or: pwsh build/publish.ps1 -Version 0.1.0
```

This publishes self-contained, trimmed single-file executables to `artifacts/<rid>/mdpad-<version>-<rid>[.exe]`
(Linux builds are also packed as `artifacts/mdpad-<version>-<rid>.tar.gz` to keep the executable bit). The script
fails on any trim warning and if an executable is larger than 60 MB. Set `DOTNET` to choose a specific `dotnet`
executable.

Other scripts in `build/`:

- `make-large-sample.sh` — generates `tests/samples/large-1mb.md` (about 1 MB, not committed) for performance checks.
- `make-icons.py` — regenerates the application icons (`src/MDpad.App/Assets/mdpad.ico` and `mdpad.png`).

Note: Avalonia's build tooling collects anonymous build-time usage data; see the Avalonia documentation for
details and the `AVALONIA_TELEMETRY_OPTOUT=1` opt-out. The published application sends nothing.

## Licenses of bundled components

MDpad's executable bundles the .NET runtime and these packages:

| Component | License |
| --- | --- |
| [.NET runtime](https://github.com/dotnet/runtime) | MIT |
| [Avalonia](https://github.com/AvaloniaUI/Avalonia) (Avalonia, Desktop, Themes.Fluent, Skia, HarfBuzz, X11, Win32, FreeDesktop) | MIT |
| [AvaloniaEdit](https://github.com/AvaloniaUI/AvaloniaEdit) | MIT |
| [Markdig](https://github.com/xoofx/markdig) | BSD-2-Clause |
| [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) | MIT |
| [SkiaSharp](https://github.com/mono/SkiaSharp) (native Skia: BSD-3-Clause) | MIT |
| [HarfBuzzSharp](https://github.com/mono/SkiaSharp) (native HarfBuzz: MIT) | MIT |
| [Tmds.DBus.Protocol](https://github.com/tmds/Tmds.DBus) (Linux) | MIT |
| [MicroCom.Runtime](https://github.com/kekekeks/MicroCom) | MIT |
| ANGLE (Avalonia.Angle.Windows.Natives, Windows only) | BSD-3-Clause |
| [Inter](https://github.com/rsms/inter) font (Avalonia.Fonts.Inter; package MIT) | SIL Open Font License 1.1 |

The MDpad icon is original artwork generated by `build/make-icons.py`.
