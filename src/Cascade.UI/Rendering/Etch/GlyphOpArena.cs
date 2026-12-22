namespace Cascade.UI.Backend.Etch;

/// <summary>
/// The glyph runs of a frame, used again in the next. A recording takes a run's arrays as they are, so
/// each must be exactly as long as the run: runs are kept by length. Text that doesn't change, or
/// only moves, has the same lengths from frame to frame and then allocates nothing.
/// </summary>
internal sealed class GlyphOpArena
{
    /// <summary>Longer runs are rare, and are made anew.</summary>
    private const int LongestKept = 256;

    private readonly List<EtchBackend.GlyphOp>?[] kept = new List<EtchBackend.GlyphOp>?[LongestKept + 1];
    private readonly int[] used = new int[LongestKept + 1];

    /// <summary>A run of a length, with whatever was in it before. It belongs to the caller until <see cref="Reset"/>.</summary>
    internal EtchBackend.GlyphOp Rent(int glyphCount)
    {
        if (glyphCount > LongestKept)
        {
            return New(glyphCount);
        }

        List<EtchBackend.GlyphOp> ops = kept[glyphCount] ??= [];
        if (used[glyphCount] == ops.Count)
        {
            ops.Add(New(glyphCount));
        }

        return ops[used[glyphCount]++];
    }

    /// <summary>
    /// Takes every run back. Lengths the frame needed far fewer of than are kept lose some of them, so
    /// one crowded frame doesn't hold its memory for good.
    /// </summary>
    internal void Reset()
    {
        for (int length = 0; length < used.Length; length++)
        {
            if (kept[length] is { Count: > 64 } ops && used[length] < ops.Count / 4)
            {
                ops.RemoveRange(ops.Count / 2, ops.Count - (ops.Count / 2));
            }

            used[length] = 0;
        }
    }

    internal static EtchBackend.GlyphOp New(int glyphCount) => new()
    {
        GlyphIds = new ushort[glyphCount],
        Positions = new float[glyphCount * 2],
    };
}
