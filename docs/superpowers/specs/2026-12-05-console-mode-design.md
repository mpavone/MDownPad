# Console mode — design

Date: 2026-12-05. Status: implemented on `feature/console-mode`.

## Intent

The user wants to read a Markdown file formatted in a terminal: `mdownpad -mode cmd FILE`, or Markdown passed through
standard input. MDownPad prints it and exits; no window opens. The output is meant for reading by eye, not for scripts.

## Behaviour

- **When.** `-mode cmd` (also `--mode cmd`, `-mode=cmd`, any case) prints the named files, or standard input when no
  file is named. Without `-mode`, console mode runs only when standard input is a pipe or a regular file *and* no
  file is named. `-mode gui` always opens the window. `--` ends the options. A missing/unknown mode value, or
  `-mode cmd` with no file and standard input a terminal, is a usage error (exit 2).
- **Standard input kinds.** Terminal / Data (pipe, regular file) / Other (`/dev/null`, socket, device, none).
  Desktop launches get `/dev/null` (verified on GNOME), so they never enter console mode. On Linux the kind comes
  from `/proc/self/fd/0`. On Windows it comes from `GetFileType` of the standard input handle (with `NUL`, a
  character device without a console mode, counted as Other).
- **Before the window.** `Program.Main` decides before the single-instance election and before Avalonia is
  built, so console mode works without a display and never hands off to a running window. The window receives
  its arguments without the `-mode` option.
- **Rendering.** `ConsoleMarkdownRenderer` walks the Markdig AST of `ParsedDocument`, so the pipeline is the
  same as the preview's:
  - Headings: H1 is underlined with `═`, H2 with `─`, both colored; H3 and lower are bold.
  - Lists use bullets `•` / `◦` / `▪` by depth, or numbers; task items use `☐` / `☑`.
  - Quotes have a `│` bar. Code blocks are indented by 4 and never wrapped.
  - Tables are drawn with box characters, honor column alignment, and wrap their cells to fit the width.
  - Links show `(url)` unless the text is the URL. Images show `[image: alt]`. Footnotes are listed as `[n]`.
    Definition lists are indented. HTML is shown as written. Front matter is hidden.
  - A document that falls back to its source (`ParseWarning`) prints the warning and then the source.
- **Styles.** Colors and bold/italic are used only when standard output is a terminal and neither `NO_COLOR`
  nor `TERM=dumb` is set. Every escape states the whole style, so wrapping can close a style at a line end and
  reopen it on the next line.
- **Width.** In a terminal, the window width is used. Otherwise it is `$COLUMNS`, or 80. The minimum is 10.
- **Safety.** Control characters other than tab and line breaks are removed from the document before rendering,
  so a file cannot send its own terminal escape sequences.
- **Several files.** Each file gets a `── name ──` header. A file that cannot be read is reported on standard
  error, the others are still printed, and the exit code is 1. A closed pipe (`| head`) ends quietly with 0.
- **Windows.** `mdownpad.exe` stays a GUI-subsystem program, so double-clicking it never flashes a console.
  - When an output is a pipe or a file, it is written as UTF-8.
  - Otherwise MDownPad attaches to the parent's console (`AttachConsole`) and writes UTF-16 with `WriteConsoleW`,
    so the code page does not matter. It enables VT processing for colors and restores the console mode on exit.
  - Known limitation: the shell does not wait for a GUI program, so its prompt is printed before the text.
    `| more` avoids it.

## Approaches considered

1. **GUI exe attaching to the parent console (chosen).** One executable and no change to packaging; the prompt
   ordering limitation applies on Windows only.
2. **A second console exe (`mdownpad.com` next to `mdownpad.exe`, as `devenv.com` does).** The shell would wait properly
   on Windows. But it doubles what is published and needs a second single-file app. It is kept as a follow-up if
   the prompt ordering bothers in practice.
3. **Make `mdownpad.exe` a console program.** Rejected: every double-click would flash a console window.

## Code

`src/MDownPad.Core/Cli/`:

- `CommandLine` decides what to run (pure).
- `TextWrapper` wraps text that contains escapes.
- `ConsoleMarkdownRenderer` renders the document.
- `ConsoleRunner` handles files, standard input, errors and exit codes.
- `SystemConsole` is the platform layer.

Tests: `tests/MDownPad.Core.Tests/Cli/`.
