namespace MDownPad.Core.Markdown;

/// <summary>
/// Maps fractional 0-based editor lines to preview blocks and back, for scroll sync.
/// A block's fraction is the position within its inclusive line range: (line - start) / lineCount.
/// </summary>
public sealed class SourceMap
{
    private readonly IReadOnlyList<BlockInfo> _blocks;

    public SourceMap(IReadOnlyList<BlockInfo> blocks)
    {
        _blocks = blocks;
    }

    /// <summary>Returns the block containing <paramref name="line"/> and the position within it, in [0, 1].</summary>
    public (int BlockIndex, double Fraction) FromLine(double line)
    {
        if (_blocks.Count == 0)
        {
            return (-1, 0);
        }

        // Negated comparison so that NaN is treated like a line before the document.
        if (!(line > 0))
        {
            return (0, 0);
        }

        var found = LastBlockStartingAtOrBefore(line);
        if (found < 0)
        {
            return (0, 0);
        }

        var block = _blocks[found];
        if (line < block.EndLine + 1)
        {
            var lineCount = block.EndLine - block.StartLine + 1;
            return (found, Math.Clamp((line - block.StartLine) / lineCount, 0, 1));
        }

        // The line falls in a gap between blocks (maps to the next block's start) or past the last block.
        return found + 1 < _blocks.Count ? (found + 1, 0) : (found, 1);
    }

    /// <summary>Returns the fractional editor line for a position inside a block. Out-of-range inputs are clamped.</summary>
    public double ToLine(int blockIndex, double fraction)
    {
        if (_blocks.Count == 0)
        {
            return 0;
        }

        var block = _blocks[Math.Clamp(blockIndex, 0, _blocks.Count - 1)];
        return block.StartLine + Math.Clamp(fraction, 0, 1) * (block.EndLine - block.StartLine + 1);
    }

    private int LastBlockStartingAtOrBefore(double line)
    {
        var low = 0;
        var high = _blocks.Count - 1;
        var found = -1;
        while (low <= high)
        {
            var mid = (low + high) / 2;
            if (_blocks[mid].StartLine <= line)
            {
                found = mid;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        return found;
    }
}
