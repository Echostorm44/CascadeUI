namespace Cascade.UI;

/// <summary>
/// The formatted text of the cells drawn lately, so that a repaint formats nothing again. It has
/// room for a fixed number of rows however many the data has. A row's place is where it is shown,
/// modulo that, so rows on screen together never push each other out; the place remembers which row
/// of the data it holds, so another order or filter only makes texts be formatted again.
/// </summary>
internal sealed class CellTextCache
{
    /// <summary>Many screens of rows. A power of two, so that a row's place is a mask away.</summary>
    internal const int MostRows = 2048;

    private readonly string?[] texts;
    private readonly int[] rowAt;
    private readonly int columnCount;
    private readonly int mask;

    internal CellTextCache(int rowCount, int columnCount)
    {
        RowCount = rowCount;
        this.columnCount = columnCount;
        int slots = rowCount >= MostRows ? MostRows : (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Math.Max(1, rowCount));
        mask = slots - 1;
        rowAt = new int[slots];
        Array.Fill(rowAt, -1);
        texts = new string?[slots * columnCount];
    }

    /// <summary>How many rows the data had. With another number of rows it is another cache's turn.</summary>
    internal int RowCount { get; }

    internal bool Fits(int rowCount, int columns) => rowCount == RowCount && columns == columnCount;

    internal string? Get(int displayRow, int dataRow, int column) => rowAt[displayRow & mask] == dataRow ? texts[((displayRow & mask) * columnCount) + column] : null;

    internal void Set(int displayRow, int dataRow, int column, string text)
    {
        int slot = displayRow & mask;
        if (rowAt[slot] != dataRow)
        {
            texts.AsSpan(slot * columnCount, columnCount).Clear();
            rowAt[slot] = dataRow;
        }

        texts[(slot * columnCount) + column] = text;
    }
    internal void Clear()
    {
        Array.Fill(rowAt, -1);
        texts.AsSpan().Clear();
    }

    /// <summary>Forgets a row of the data, wherever it was shown.</summary>
    internal void ClearRow(int dataRow)
    {
        for (int slot = 0; slot < rowAt.Length; slot++)
        {
            if (dataRow >= 0 && rowAt[slot] == dataRow)
            {
                rowAt[slot] = -1;
                texts.AsSpan(slot * columnCount, columnCount).Clear();
            }
        }
    }
}
