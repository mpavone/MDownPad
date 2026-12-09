namespace MDownPad.Core.Editing;

/// <summary>Computes the edit a toolbar formatting action makes to a document and its selection.</summary>
public static class MarkdownFormatter
{
    /// <summary>
    /// The edit <paramref name="format"/> makes to <paramref name="text"/> with the given selection; inserted line breaks
    /// use <paramref name="newLine"/>.
    /// </summary>
    public static TextEdit Apply(MarkdownFormat format, string text, int selectionStart, int selectionLength, string newLine)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(newLine);
        ArgumentOutOfRangeException.ThrowIfNegative(selectionStart);
        ArgumentOutOfRangeException.ThrowIfNegative(selectionLength);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(selectionStart + selectionLength, text.Length);

        return format switch
        {
            MarkdownFormat.Bold => InlineFormatting.ToggleWrap(text, selectionStart, selectionLength, "**", "bold text"),
            MarkdownFormat.Italic => InlineFormatting.ToggleWrap(text, selectionStart, selectionLength, "*", "italic text"),
            MarkdownFormat.Strikethrough =>
                InlineFormatting.ToggleWrap(text, selectionStart, selectionLength, "~~", "strikethrough text"),
            MarkdownFormat.InlineCode => InlineFormatting.ToggleWrap(text, selectionStart, selectionLength, "`", "code"),
            MarkdownFormat.Link => InlineFormatting.InsertLink(text, selectionStart, selectionLength, image: false),
            MarkdownFormat.Image => InlineFormatting.InsertLink(text, selectionStart, selectionLength, image: true),
            MarkdownFormat.Quote => LineFormatting.TogglePrefix(text, selectionStart, selectionLength, LinePrefix.Quote),
            MarkdownFormat.BulletedList =>
                LineFormatting.TogglePrefix(text, selectionStart, selectionLength, LinePrefix.Bulleted),
            MarkdownFormat.NumberedList =>
                LineFormatting.TogglePrefix(text, selectionStart, selectionLength, LinePrefix.Numbered),
            >= MarkdownFormat.Heading1 and <= MarkdownFormat.Heading6 =>
                LineFormatting.ToggleHeading(text, selectionStart, selectionLength, format - MarkdownFormat.Heading1 + 1),
            MarkdownFormat.HorizontalRule => BlockFormatting.InsertRule(text, selectionStart, selectionLength, newLine),
            MarkdownFormat.CodeBlock => BlockFormatting.ToggleCodeBlock(text, selectionStart, selectionLength, newLine),
            MarkdownFormat.Table => BlockFormatting.InsertTable(text, selectionStart, selectionLength, newLine),
            MarkdownFormat.ClearFormatting => ClearFormatting.Clear(text, selectionStart, selectionLength),
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
        };
    }
}
