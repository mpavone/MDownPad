# Formatting toolbar — design

Date: 2026-12-07. Status: approved.

## Intent

Make editing easier: a formatting toolbar so Markdown can be written without remembering its syntax, modelled on the
row of buttons the user showed (new, save, undo/redo, bold, italic, strikethrough, quote, H1–H6, lists, rule, table,
code, link, image, clear formatting).

## Goals

- One new toolbar row, full window width, directly below the existing Edit/Split/Preview bar.
- Visible only while the editor is shown (Edit and Split); hidden in Preview and when no tab is open.
- Every button acts on the active tab's editor, as one undo step, and gives focus back to the editor.
- Links, images and tables are inserted directly with a placeholder (no dialogs).

## Non-goals

- No WYSIWYG editing in the preview; the preview stays read-only.
- No dialogs for link, image or table.
- No customisable toolbar (no hiding or reordering buttons) and no menu entries for the formatting actions in this
  version.

## Anti-goals

- An action must never lose text: clear formatting keeps link and image URLs, and every action is undone by one Ctrl+Z.
- No change to existing shortcuts.

## Approaches considered

1. **Pure formatting functions in MDownPad.Core, toolbar in MainWindow** (chosen). Each action is a function from
   (text, selection) to an edit (range to replace, replacement, new selection). Every behaviour is unit-tested
   without UI, as the rest of the project does; the toolbar only applies the edit to the editor.
2. All logic in the window's code-behind, acting on the AvaloniaEdit document directly: less code, but the delicate
   part (toggling, numbering, headings) could be tested only through the UI.
3. A toolbar inside each document view, above the editor pane only: clearer in Split mode, but one bar per tab and
   different from the full-width bar the user showed.

## Layout

```
 [Edit|Split|Preview]  [Scroll Sync]                                   (existing bar)
 [New][Save] | [Undo][Redo] | [B][I][S][Quote] | H1 H2 H3 H4 H5 H6 | [1.][•][—] | [Table][Code block][</>][Link][Image] | [Clear]
```

Icons are vector paths (Fluent UI System Icons, MIT) so they follow the light and dark themes; H1–H6 are text
buttons. Each button has a tooltip with its name and shortcut, if any.

## Behaviour

"Selection" means the editor selection; "selected lines" means every line touched by the selection (the caret line
when nothing is selected).

| Button | With a selection | Without a selection |
|---|---|---|
| Bold `**`, Italic `*`, Strikethrough `~~`, Inline code `` ` `` | Wraps the selection; if it is already wrapped by that marker (inside or just outside the selection), unwraps it | Inserts the marker around a placeholder (`bold text`, `italic text`, `strikethrough text`, `code`) and selects the placeholder |
| Quote `> ` | Toggles the prefix on the selected lines (removed if all lines have it, else added) | Same, on the caret line |
| Bulleted list `- ` | Toggles the prefix on the selected lines | Same, on the caret line |
| Numbered list `1. ` | Toggles; when adding, numbers the lines 1., 2., 3., … | Same, on the caret line |
| H1–H6 | Sets that heading level on the selected lines (replacing any existing `#` prefix); if every line already has that level, removes it | Same, on the caret line |
| Horizontal rule | Inserts `---` on its own line after the selected lines, with blank lines around it as needed | Same, after the caret line |
| Code block | Wraps the selected lines in ```` ``` ```` fences | Inserts an empty fenced block with the caret inside |
| Link | `[selection](url)`, with `url` selected | `[link text](url)`, with `link text` selected |
| Image | `![selection](url)`, with `url` selected | `![alt text](url)`, with `alt text` selected |
| Table | Inserted on its own line after the selected lines: 3 columns, header and 2 empty rows, first header cell selected | Same |
| Clear formatting | Removes bold, italic, strikethrough and inline-code markers inside the selection, and heading, quote and list prefixes from the selected lines; keeps link and image syntax | Same, on the caret line |
| New, Save, Undo, Redo | Existing commands (`NewTabCommand`, `SaveCommand`, editor `Undo`/`Redo`) | Same |

Table template:

```
| Column 1 | Column 2 | Column 3 |
| -------- | -------- | -------- |
|          |          |          |
|          |          |          |
```

Line prefixes keep the line's leading indentation and are inserted after it. The document's line endings are kept
(inserted lines use the document's line ending).

## Shortcuts

Ctrl+B (bold), Ctrl+I (italic), Ctrl+K (link); Cmd on macOS, like the existing shortcuts. They act only while the
editor is shown. Checked against `MainWindow.Shortcuts.cs`: none is in use (Ctrl+Shift+B, Open in Browser, is
unchanged).

## Constraints

- The application UI is in English; button tooltips are in English.
- Build with warnings as errors; trimmed single-file publish must stay free of trim warnings.
- One undo step per action (AvaloniaEdit `Document.BeginUpdate`/`EndUpdate` or a single `Replace`).

## Left to the builder

- The exact Fluent icon for each button and the toolbar's spacing and separators.
- The internal API shape of the formatting functions, as long as each is a pure function tested in
  `MDownPad.Core.Tests`.
- README: document the toolbar and the three new shortcuts in the keyboard-shortcuts table.
