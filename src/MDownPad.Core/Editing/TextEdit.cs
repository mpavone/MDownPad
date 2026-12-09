namespace MDownPad.Core.Editing;

/// <summary>
/// One change to a document: replace <see cref="Length"/> characters at <see cref="Offset"/> with
/// <see cref="Replacement"/>, then select <see cref="SelectionStart"/>/<see cref="SelectionLength"/> (offsets in the
/// changed text).
/// </summary>
public readonly record struct TextEdit(int Offset, int Length, string Replacement, int SelectionStart, int SelectionLength);
