# Formatting Toolbar Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A Markdown formatting toolbar, shown only while the editor is visible, whose buttons (and Ctrl+B/I/K) apply
Markdown syntax to the active editor as one undo step.

**Architecture:** Every formatting action is a pure function in `MDownPad.Core.Editing` from (text, selection,
newline) to a `TextEdit` (range to replace, replacement, new selection), unit-tested in `MDownPad.Core.Tests`.
`MainWindow` hosts one toolbar row bound to `IsEditorShown`; each button applies the `TextEdit` to the active tab's
`TextEditor` with a single `Document.Replace`, then selects and focuses.

**Tech Stack:** .NET 10, C# latest, Avalonia 12 + AvaloniaEdit 12, xunit v3 (Core) and Avalonia.Headless.XUnit (App).

**Spec:** `docs/superpowers/specs/2026-12-07-formatting-toolbar-design.md`

## Global Constraints

- `dotnet build -warnaserror` must stay clean (`TreatWarningsAsErrors` is on); the trimmed single-file publish
  (`pwsh build/publish.ps1 -Version 0.2.0`) must stay free of trim warnings.
- UI text and tooltips are in English.
- One undo step per action; focus returns to the editor after a toolbar click.
- No change to existing shortcuts; new ones: Ctrl+B bold, Ctrl+I italic, Ctrl+K link (Cmd on macOS), active only
  while the editor is shown.
- Clear formatting never removes link or image syntax.
- Inserted line breaks use the document's dominant newline: `LineEndings.DominantNewLine(text, "\n")`.
- Known pre-existing failures on Windows, not in scope (Linux-only or timing tests):
  `DesktopEntryTests.FromEnvironment_UsesAbsoluteXdgValuesOnly`, `DesktopEntryTests.FromEnvironment_Defaults`,
  `PathIdentityTests.PathIdentity_NonexistentPath_ReturnsFullPath`,
  `PlatformLauncherTests.OpenFile_Linux_PassesPathAsSingleArgument`,
  `FileAssociationControllerTests.Toggle_WhileBusy_SecondCallIgnored` (flaky). "All tests pass" below means no
  failure outside this list.

## Review Focus

- A word selected with a trailing space (e.g. `b `) must be bolded as `**b** `, not `**b **` (which Markdown does not
  render) — test `Bold_SelectionWithSurroundingSpaces_WrapsOnlyTheText` in Task 2.
- Italic on text that is already bold must give bold italic (`***b***`), and italic toggled off `***b***` must leave
  `**b**` — tests `Italic_OnBoldText_AddsOneAsterisk`, `Italic_OnBoldItalic_RemovesOneAsterisk` in Task 2.
- Clear formatting must not touch arithmetic or identifiers: `2 * 3 * 4` and `snake_case_name` stay unchanged — test
  `Clear_LeavesArithmeticAndIdentifiersAlone` in Task 4.
- A CRLF document must stay CRLF after inserting a table or code block — test `Table_InCrLfDocument_UsesCrLf` in
  Task 4.
- Ctrl+B pressed in Preview mode must not change the document — test `CtrlB_InPreview_DoesNothing` in Task 5.

---

### Task 1: Store identity test matches the real Partner Center identity

**Files:**
- Modify: `tests/MDownPad.Core.Tests/Store/StorePackageTests.cs:81-90`
- Modify: `README.md:291-292`

**Interfaces:** none.

- [ ] **Step 1: Rename and update the test** to `Identity_HasThePartnerCenterValues`, asserting
  `IdentityName == "MartinoPavone.MDownPad"`, `Publisher == "CN=B8B676CE-3B29-45B7-A081-541E39772392"`,
  `PublisherDisplayName == "Martino Pavone"` (the values committed in `build/store/identity.json`).
- [ ] **Step 2: Run it**

  Run: `dotnet test tests/MDownPad.Core.Tests --filter-method "*Identity_HasThePartnerCenterValues"`
  Expected: PASS.
- [ ] **Step 3: README** — replace the paragraph at `README.md:291-292` with: "`identity.json` holds the
  Partner Center identity of the published app (`MartinoPavone.MDownPad`). The package version is the app version
  plus `.0`." (The scripts' placeholder warning stays: it still guards a reset file.)
- [ ] **Step 4: Commit** — `test(store): identity test checks the Partner Center values`.

### Task 2: Core edit model and inline formatting (bold, italic, strikethrough, inline code, link, image)

**Files:**
- Create: `src/MDownPad.Core/Editing/TextEdit.cs`
- Create: `src/MDownPad.Core/Editing/MarkdownFormat.cs`
- Create: `src/MDownPad.Core/Editing/InlineFormatting.cs`
- Create: `src/MDownPad.Core/Editing/MarkdownFormatter.cs`
- Test: `tests/MDownPad.Core.Tests/Editing/InlineFormattingTests.cs`

**Interfaces:**
- Produces:
  - `public readonly record struct TextEdit(int Offset, int Length, string Replacement, int SelectionStart, int SelectionLength);`
    — replace `Length` chars at `Offset` with `Replacement`; then select `SelectionStart`/`SelectionLength`
    (offsets in the new text).
  - `public enum MarkdownFormat { Bold, Italic, Strikethrough, InlineCode, Link, Image, Quote, BulletedList, NumberedList, Heading1, Heading2, Heading3, Heading4, Heading5, Heading6, HorizontalRule, CodeBlock, Table, ClearFormatting }`
  - `public static class MarkdownFormatter { public static TextEdit Apply(MarkdownFormat format, string text, int selectionStart, int selectionLength, string newLine); }`
    — dispatches to the `InlineFormatting`, `LineFormatting` (Task 3) and `BlockFormatting` (Task 4) classes;
    until those exist, their cases throw `NotSupportedException`.
  - `internal static class InlineFormatting` with `TextEdit ToggleWrap(string text, int start, int length, string marker, string placeholder)` and
    `TextEdit InsertLink(string text, int start, int length, bool image)`.

Tests call `MarkdownFormatter.Apply(format, text, start, length, "\n")` and apply the result with a helper in the
test class: `static (string Text, int SelStart, int SelLength) Run(MarkdownFormat f, string text, int start, int length)`.

- [ ] **Step 1: Write the failing tests** (`InlineFormattingTests`), each asserting the resulting text and selection:

  | Test | Format, text, selection | Text after | Selection after |
  |---|---|---|---|
  | `Bold_WrapsSelection` | Bold, `a b c`, (2,1) | `a **b** c` | (4,1) |
  | `Bold_SelectionInsideMarkers_Unwraps` | Bold, `a **b** c`, (4,1) | `a b c` | (2,1) |
  | `Bold_SelectionIncludingMarkers_Unwraps` | Bold, `a **b** c`, (2,5) | `a b c` | (2,1) |
  | `Bold_NoSelection_InsertsPlaceholder` | Bold, `ab`, (1,0) | `a**bold text**b` | (3,9) |
  | `Bold_SelectionWithSurroundingSpaces_WrapsOnlyTheText` | Bold, `a b c`, (1,3) | `a **b** c` | (4,1) |
  | `Italic_NoSelection_InsertsPlaceholder` | Italic, ``, (0,0) | `*italic text*` | (1,11) |
  | `Italic_OnBoldText_AddsOneAsterisk` | Italic, `**b**`, (2,1) | `***b***` | (3,1) |
  | `Italic_OnBoldItalic_RemovesOneAsterisk` | Italic, `***b***`, (3,1) | `**b**` | (2,1) |
  | `Bold_OnBoldItalic_RemovesTwoAsterisks` | Bold, `***b***`, (3,1) | `*b*` | (1,1) |
  | `Strikethrough_TogglesTildes` | Strikethrough, `x`, (0,1) → `~~x~~` (2,1); then again on (2,1) → `x` (0,1) | | |
  | `InlineCode_NoSelection_InsertsPlaceholder` | InlineCode, ``, (0,0) | `` `code` `` | (1,4) |
  | `Link_WithSelection_SelectsUrl` | Link, `see site`, (4,4) | `see [site](url)` | (11,3) |
  | `Link_NoSelection_SelectsText` | Link, ``, (0,0) | `[link text](url)` | (1,9) |
  | `Image_WithSelection_SelectsUrl` | Image, `a`, (0,1) | `![a](url)` | (5,3) |
  | `Image_NoSelection_SelectsAltText` | Image, ``, (0,0) | `![alt text](url)` | (2,8) |

  Placeholders are fixed copy: `bold text`, `italic text`, `strikethrough text`, `code`, `link text`, `alt text`,
  `url`.
- [ ] **Step 2: Run them to verify they fail**

  Run: `dotnet test tests/MDownPad.Core.Tests --filter-class "*InlineFormattingTests"`
  Expected: build error (types not defined).
- [ ] **Step 3: Implement** `TextEdit`, `MarkdownFormat`, `MarkdownFormatter.Apply` and `InlineFormatting`.
  Before wrapping, trim leading/trailing whitespace out of the selection. For `*`, count the run of asterisks
  directly before and after the (trimmed) selection, or at its own ends when the selection includes them: bold is
  present when both runs are ≥ 2, italic when both runs are odd; unwrapping removes 2 (bold) or 1 (italic) from each
  side. `~~` and `` ` `` are exact-match markers.
- [ ] **Step 4: Run the tests** — same command, expected: all PASS.
- [ ] **Step 5: Commit** — `feat(editing): inline Markdown formatting functions`.

### Task 3: Line formatting (quote, bulleted and numbered lists, H1–H6)

**Files:**
- Create: `src/MDownPad.Core/Editing/LineFormatting.cs`
- Modify: `src/MDownPad.Core/Editing/MarkdownFormatter.cs` (wire the cases)
- Test: `tests/MDownPad.Core.Tests/Editing/LineFormattingTests.cs`

**Interfaces:**
- Consumes: `TextEdit`, `MarkdownFormat`, `MarkdownFormatter.Apply` (Task 2).
- Produces: `internal static class LineFormatting` with `TextEdit TogglePrefix(string text, int start, int length, LinePrefix kind)` and
  `TextEdit ToggleHeading(string text, int start, int length, int level)`; `internal enum LinePrefix { Quote, Bulleted, Numbered }`.

Rules the tests pin: the affected lines are every line touched by the selection (the caret line when empty).
The replacement covers those whole lines (without their final line break). Afterwards, with an empty original
selection the caret goes to the end of the (single) transformed line; otherwise the whole transformed range is
selected. Leading indentation is kept and the prefix goes after it. When several lines are affected, blank lines are
skipped by lists and headings (not numbered, not prefixed) and get a bare `>` in quotes; a single blank caret line
does get the prefix (so a heading or list can be started and then typed). "Every line already has it" ignores blank
lines.
Adding a list marker first removes the other list kind's marker (`- `, `* `, `+ `, `\d+[.)] `). Headings replace any
existing `#{1,6} ` prefix.

- [ ] **Step 1: Write the failing tests** (`LineFormattingTests`), via `MarkdownFormatter.Apply(..., "\n")`:

  | Test | Format, text, selection | Text after | Selection after |
  |---|---|---|---|
  | `Quote_AddsToEveryLine` | Quote, `a\nb`, (0,3) | `> a\n> b` | (0,7) |
  | `Quote_AllQuoted_Removes` | Quote, `> a\n> b`, (0,7) | `a\nb` | (0,3) |
  | `Quote_BlankLineInside_GetsBareMarker` | Quote, `a\n\nb`, (0,4) | `> a\n>\n> b` | (0,9) |
  | `Bulleted_NoSelection_CaretToLineEnd` | BulletedList, `a\nb`, (3,0) | `a\n- b` | (5,0) |
  | `Bulleted_KeepsIndentation` | BulletedList, `  a`, (0,0) | `  - a` | (5,0) |
  | `Numbered_NumbersNonBlankLines` | NumberedList, `a\n\nb\nc`, (0,6) | `1. a\n\n2. b\n3. c` | (0,15) |
  | `Numbered_OnBulletedLines_ReplacesMarkers` | NumberedList, `- a\n- b`, (0,7) | `1. a\n2. b` | (0,9) |
  | `Numbered_AllNumbered_Removes` | NumberedList, `1. a\n2) b`, (0,9) | `a\nb` | (0,3) |
  | `Heading2_SetsLevel` | Heading2, `Title`, (0,0) | `## Title` | (8,0) |
  | `Heading3_ReplacesOtherLevel` | Heading3, `# Title`, (2,0) | `### Title` | (9,0) |
  | `Heading2_SameLevel_Removes` | Heading2, `## Title`, (3,0) | `Title` | (5,0) |
  | `Heading1_EmptyLine_InsertsPrefix` | Heading1, `a\n`, (2,0) | `a\n# ` | (4,0) |
- [ ] **Step 2: Run them to verify they fail**

  Run: `dotnet test tests/MDownPad.Core.Tests --filter-class "*LineFormattingTests"`
  Expected: FAIL (`NotSupportedException`).
- [ ] **Step 3: Implement** `LineFormatting` and wire `Quote`, `BulletedList`, `NumberedList`, `Heading1`–`Heading6`
  in `MarkdownFormatter.Apply`. Lines are split on `\r\n` and `\n`; the original line breaks inside the range are
  kept as they are.
- [ ] **Step 4: Run the tests** — same command, expected: all PASS.
- [ ] **Step 5: Commit** — `feat(editing): quote, list and heading line formatting`.

### Task 4: Block insertion (rule, code block, table) and clear formatting

**Files:**
- Create: `src/MDownPad.Core/Editing/BlockFormatting.cs`
- Create: `src/MDownPad.Core/Editing/ClearFormatting.cs`
- Modify: `src/MDownPad.Core/Editing/MarkdownFormatter.cs` (wire the cases; no `NotSupportedException` left)
- Test: `tests/MDownPad.Core.Tests/Editing/BlockFormattingTests.cs`, `tests/MDownPad.Core.Tests/Editing/ClearFormattingTests.cs`

**Interfaces:**
- Consumes: `TextEdit`, `MarkdownFormatter.Apply` (Task 2); `LinePrefix` regexes may be shared from Task 3.
- Produces: `internal static class BlockFormatting` with `TextEdit InsertRule(...)`, `TextEdit InsertTable(...)`,
  `TextEdit ToggleCodeBlock(...)`, and `internal static class ClearFormatting` with `TextEdit Clear(...)`, all taking
  `(string text, int start, int length, string newLine)`.

Block rule the tests pin: a rule, a table or an empty code block goes after the last selected line, separated from
the text before and after by exactly one blank line (an existing blank line is reused, never doubled); at the start
of the document no blank line is added before it, and at the end the block is followed by one line break.

- [ ] **Step 1: Write the failing tests.** `BlockFormattingTests` (newline `"\n"` unless stated):

  | Test | Format, text, selection | Text after | Selection after |
  |---|---|---|---|
  | `Rule_BetweenLines` | HorizontalRule, `a\nb`, (0,0) | `a\n\n---\n\nb` | (6,0) |
  | `Rule_AtEnd` | HorizontalRule, `a`, (1,0) | `a\n\n---\n` | (6,0) |
  | `Rule_EmptyDocument` | HorizontalRule, ``, (0,0) | `---\n` | (3,0) |
  | `Rule_OnBlankLine_ReusesIt` | HorizontalRule, `a\n\nb`, (2,0) | `a\n\n---\n\nb` | (6,0) |
  | `CodeBlock_NoSelection_CaretInside` | CodeBlock, `a`, (1,0) | ``a\n\n```\n\n```\n`` | (7,0) |
  | `CodeBlock_WrapsSelectedLines` | CodeBlock, `x\ny`, (0,3) | ``` ```\nx\ny\n``` ``` | (0,11) |
  | `Table_AtEnd_SelectsFirstHeader` | Table, `a`, (1,0) | `a\n\n` + table + `\n` | (5,8) |
  | `Table_InCrLfDocument_UsesCrLf` | Table, `a\r\nb`, (0,0), newline `"\r\n"` | contains no lone `\n`; table lines joined by `\r\n` | |

  The table is the spec's fixed copy (4 lines): `| Column 1 | Column 2 | Column 3 |`,
  `| -------- | -------- | -------- |`, `|          |          |          |` twice.

  `ClearFormattingTests`:

  | Test | Text, selection | Text after |
  |---|---|---|
  | `Clear_RemovesInlineMarkers_KeepsLinks` | `**a** *b* ~~c~~ \`d\` __e__ [f](u) ![g](v)`, all | `a b c d e [f](u) ![g](v)` |
  | `Clear_RemovesLinePrefixes` | `# T\n> q\n- x\n1. y`, all | `T\nq\nx\ny` |
  | `Clear_NoSelection_ClearsCaretLineOnly` | `**a** b\n**c**`, (0,0) | `a b\n**c**` |
  | `Clear_LeavesArithmeticAndIdentifiersAlone` | `2 * 3 * 4 snake_case_name`, all | unchanged |

  After a clear, the whole cleared range is selected.
- [ ] **Step 2: Run them to verify they fail**

  Run: `dotnet test tests/MDownPad.Core.Tests --filter-class "*BlockFormattingTests" --filter-class "*ClearFormattingTests"`
  Expected: FAIL.
- [ ] **Step 3: Implement** `BlockFormatting` and `ClearFormatting`, and wire `HorizontalRule`, `CodeBlock`, `Table`,
  `ClearFormatting`. Inline markers are removed only around non-space text (e.g. `\*\*(?=\S)(.+?)(?<=\S)\*\*`), and
  `_`/`__` only at word boundaries, so `2 * 3` and `snake_case` survive; line prefixes removed are `#{1,6} `,
  repeated `> `/`>`, `- `/`* `/`+ ` and `\d+[.)] `, after the indentation.
- [ ] **Step 4: Run all Core tests**

  Run: `dotnet test tests/MDownPad.Core.Tests`
  Expected: PASS except the known pre-existing failures listed in Global Constraints.
- [ ] **Step 5: Commit** — `feat(editing): rule, code block, table and clear formatting`.

### Task 5: Toolbar, shortcuts and README

**Files:**
- Create: `src/MDownPad.App/Assets/ToolbarIcons.axaml` (a `ResourceDictionary` of `StreamGeometry` keyed `Icon.New`,
  `Icon.Save`, `Icon.Undo`, `Icon.Redo`, `Icon.Bold`, `Icon.Italic`, `Icon.Strikethrough`, `Icon.Quote`,
  `Icon.NumberedList`, `Icon.BulletedList`, `Icon.Rule`, `Icon.Table`, `Icon.CodeBlock`, `Icon.InlineCode`,
  `Icon.Link`, `Icon.Image`, `Icon.Clear`)
- Modify: `src/MDownPad.App/App.axaml` (merge the dictionary)
- Modify: `src/MDownPad.App/Views/MainWindow.axaml` (new row after the view-mode `Border`, before the `Grid`)
- Create: `src/MDownPad.App/Views/MainWindow.Formatting.cs`
- Modify: `src/MDownPad.App/Views/MainWindow.Shortcuts.cs` (Ctrl+B, Ctrl+I, Ctrl+K)
- Modify: `README.md` (shortcuts table, a short "Formatting toolbar" section, bundled-components row)
- Test: `tests/MDownPad.App.Tests/Views/MainWindowTests.cs`

**Interfaces:**
- Consumes: `MarkdownFormatter.Apply(MarkdownFormat, string, int, int, string)` and `TextEdit` (Tasks 2–4);
  `LineEndings.DominantNewLine(string, string)`; existing `ShownEditor`, `NewTabCommand`, `SaveCommand`,
  `IsEditorShown`.
- Produces: `internal void ApplyFormat(MarkdownFormat format)` on `MainWindow`.

Icons: Fluent UI System Icons (MIT), the `*_20_regular` SVGs from
`https://github.com/microsoft/fluentui-system-icons/tree/main/assets` — `Document Add`, `Save`, `Arrow Undo`,
`Arrow Redo`, `Text Bold`, `Text Italic`, `Text Strikethrough`, `Text Quote`, `Text Number List Ltr`,
`Text Bullet List Ltr`, `Line Horizontal 1`, `Table`, `Code Block`, `Code`, `Link`, `Image`,
`Text Clear Formatting`. Copy each SVG's path data into the geometry (join multiple paths); if a name does not exist,
use the closest icon and note it in the commit message.

Toolbar row: `Border x:Name="FormatToolbar"`, same padding and bottom border as the view-mode bar,
`IsVisible="{Binding IsEditorShown}"`. Buttons, left to right, in groups separated by a thin vertical separator:
New, Save | Undo, Redo | Bold, Italic, Strikethrough, Quote | H1…H6 (text) | NumberedList, BulletedList, Rule |
Table, CodeBlock, InlineCode, Link, Image | Clear. Icon buttons are `Button` with a `PathIcon`; names are
`FormatNewButton`, `FormatSaveButton`, `FormatUndoButton`, `FormatRedoButton` and `Format{MarkdownFormat}Button` for
the rest (e.g. `FormatBoldButton`, `FormatHeading2Button`), with `Tag` set to the `MarkdownFormat` value and one shared
click handler calling `ApplyFormat`. Tooltips: `New Tab (Ctrl+N)`, `Save (Ctrl+S)`, `Undo (Ctrl+Z)`, `Redo (Ctrl+Y)`,
`Bold (Ctrl+B)`, `Italic (Ctrl+I)`, `Strikethrough`, `Quote`, `Heading 1`…`Heading 6`, `Numbered List`,
`Bulleted List`, `Horizontal Rule`, `Table`, `Code Block`, `Inline Code`, `Link (Ctrl+K)`, `Image`,
`Clear Formatting`. Buttons must not take focus away for good: `ApplyFormat` ends with `editor.Focus()`.

- [ ] **Step 1: Write the failing headless tests** in `MainWindowTests`:
  - `FormatToolbar_VisibleOnlyWhenEditorShown`: no tab → `FormatToolbar.IsVisible` false; `vm.NewTab()` → true;
    `ViewMode.Preview` → false; `ViewMode.Split` → true.
  - `FormatBoldButton_WrapsSelection_OneUndoStep`: new tab, editor text `a b c`, `editor.Select(2,1)`, raise
    `Button.ClickEvent` on `FormatBoldButton` → `editor.Text == "a **b** c"`, `SelectionStart == 4`,
    `SelectionLength == 1`; `editor.Undo()` → `"a b c"`.
  - `FormatHeading2Button_SetsHeading`: text `Title`, caret 0, click → `"## Title"`.
  - `CtrlB_CtrlI_CtrlK_FormatTheSelection`: text `x`, select all, `Press(window, Key.B)` → `**x**`; reset text `x`,
    select all, `Key.I` → `*x*`; reset, select all, `Key.K` → `[x](url)`.
  - `CtrlB_InPreview_DoesNothing`: text `x`, select all, set `ViewMode.Preview`, `Press(window, Key.B)` → text
    still `x`.

  Get the editor with `window.ViewFor(vm.ActiveTab!)!.Editor`.
- [ ] **Step 2: Run them to verify they fail**

  Run: `dotnet test tests/MDownPad.App.Tests --filter-class "*MainWindowTests"`
  Expected: the five new tests FAIL (controls not found / text unchanged).
- [ ] **Step 3: Implement** the icon dictionary, the toolbar row, `MainWindow.Formatting.cs` and the shortcuts.
  `ApplyFormat`: return when `ShownEditor` is null; compute the edit from `editor.Document.Text`,
  `editor.SelectionStart`, `editor.SelectionLength` and the dominant newline; apply it with one
  `editor.Document.Replace(offset, length, replacement)`; `editor.Select(...)`; `editor.Focus()`. New/Save buttons
  bind `NewTabCommand`/`SaveCommand`; Undo/Redo call `ShownEditor?.Undo()`/`Redo()`. Shortcuts: in the Ctrl branch
  of `ShortcutFor`, `Key.B/I/K when ShownEditor is not null` map to `ApplyFormat(Bold/Italic/Link)`.
- [ ] **Step 4: Run the tests** — same command, expected: all PASS.
- [ ] **Step 5: README** — add `Ctrl+B` Bold, `Ctrl+I` Italic, `Ctrl+K` Link to the shortcuts table; add a short
  "Formatting toolbar" section after it (shown in Edit and Split; what each group does, one line each; link,
  image and table insert placeholders); add a row to "Licenses of bundled components":
  `[Fluent UI System Icons](https://github.com/microsoft/fluentui-system-icons) (toolbar icons) | MIT`.
- [ ] **Step 6: Full verification**

  Run: `dotnet build -warnaserror` then `dotnet test`
  Expected: build succeeds with 0 warnings; no test failure outside the known list.
  Run: `pwsh build/publish.ps1 -Version 0.2.0`
  Expected: completes without trim warnings.
- [ ] **Step 7: Manual check** — `dotnet run --project src/MDownPad.App -- tests/samples/all-elements.md`, switch
  to Split, try every button once in the light and dark theme; the toolbar disappears in Preview.
- [ ] **Step 8: Commit** — `feat(toolbar): Markdown formatting toolbar with Ctrl+B/I/K`.
