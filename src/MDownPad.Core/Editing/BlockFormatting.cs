namespace MDownPad.Core.Editing;

/// <summary>
/// Blocks inserted on their own lines: horizontal rule, table and fenced code block. A block goes after the last
/// selected line, separated from the text before and after it by exactly one blank line (an existing blank line is
/// reused, never doubled); at the end of the document it is followed by one line break.
/// </summary>
internal static class BlockFormatting
{
    private static readonly string[] TableLines =
    [
        "| Column 1 | Column 2 | Column 3 |",
        "| -------- | -------- | -------- |",
        "|          |          |          |",
        "|          |          |          |",
    ];

    public static TextEdit InsertRule(string text, int start, int length, string newLine) =>
        InsertBlock(text, start, length, newLine, "---", 3, 0);

    /// <summary>A 3-column table with two empty rows; "Column 1" is selected.</summary>
    public static TextEdit InsertTable(string text, int start, int length, string newLine) =>
        InsertBlock(text, start, length, newLine, string.Join(newLine, TableLines), 2, "Column 1".Length);

    /// <summary>
    /// Wraps the selected lines in <c>```</c> fences, or, with nothing selected, inserts an empty fenced block with the
    /// caret on its empty line.
    /// </summary>
    public static TextEdit ToggleCodeBlock(string text, int start, int length, string newLine)
    {
        if (length == 0)
        {
            return InsertBlock(text, start, length, newLine, "```" + newLine + newLine + "```", 3 + newLine.Length, 0);
        }

        var block = LineFormatting.LineBlock.Of(text, start, length);
        var replacement = "```" + newLine + text[block.Start..block.End] + newLine + "```";
        return new TextEdit(block.Start, block.End - block.Start, replacement, block.Start, replacement.Length);
    }

    /// <summary>
    /// Inserts <paramref name="content"/> as a block after the last selected line and selects
    /// <paramref name="selectionLength"/> characters at <paramref name="selectionOffset"/> within it.
    /// </summary>
    private static TextEdit InsertBlock(
        string text, int start, int length, string newLine, string content, int selectionOffset, int selectionLength)
    {
        var block = LineFormatting.LineBlock.Of(text, start, length);
        var lineEnd = block.End;
        var lineStart = lineEnd == 0 ? 0 : text.LastIndexOf('\n', lineEnd - 1) + 1;
        var lastLineBlank = string.IsNullOrWhiteSpace(text[lineStart..lineEnd]);

        // What follows the last line: its line break, then the rest of the document.
        var after = text[lineEnd..];
        var rest = after.StartsWith("\r\n", StringComparison.Ordinal) ? after[2..]
            : after.StartsWith('\n') ? after[1..]
            : after;
        var nextLineBreak = rest.IndexOf('\n');
        var nextLine = nextLineBreak < 0 ? rest : rest[..nextLineBreak];
        var nextIsText = after.Length > 0 && rest.Length > 0 && !string.IsNullOrWhiteSpace(nextLine);

        string lead;
        int replaceStart;
        if (lastLineBlank)
        {
            // The block takes the blank line's place; a blank line is kept before it unless the text above is blank.
            replaceStart = lineStart;
            var previousEnd = lineStart == 0 ? -1 : lineStart - 1;
            var previousStart = previousEnd <= 0 ? 0 : text.LastIndexOf('\n', previousEnd - 1) + 1;
            var previousIsText = previousEnd >= 0 && !string.IsNullOrWhiteSpace(text[previousStart..previousEnd]);
            lead = previousIsText ? newLine : "";
        }
        else
        {
            replaceStart = lineEnd;
            lead = newLine + newLine;
        }

        var trail = after.Length == 0 ? newLine : nextIsText ? newLine : "";
        var replacement = lead + content + trail;
        var contentStart = replaceStart + lead.Length;
        return new TextEdit(replaceStart, lineEnd - replaceStart, replacement, contentStart + selectionOffset, selectionLength);
    }
}
