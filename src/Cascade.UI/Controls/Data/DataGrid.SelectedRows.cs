namespace Cascade.UI;

/// <summary>A selection of several rows that the caller holds.</summary>
public sealed partial class DataGrid<T>
{
    private IEnumerable<int>? givenRows;
    private Action<IReadOnlyCollection<int>>? onRowsSelected;
    private bool areGivenRowsShown;

    /// <summary>
    /// Leaves it to the caller which rows are selected. They are counted as in <see cref="Items"/>, so
    /// they stay with the items when the grid sorts or filters. A click, a key or select-all shows at
    /// once and then calls <paramref name="onChange"/>. Render again with those rows, or with others: a
    /// caller may, say, let the first row stand for all of them.
    /// </summary>
    /// <param name="rows">The rows selected, in any order. Ones that don't exist are passed over.</param>
    /// <param name="onChange">
    /// Called with the rows selected now, in ascending order. The collection is the caller's to keep, and small
    /// however many rows there are.
    /// </param>
    public DataGrid<T> SelectedRows(IEnumerable<int> rows, Action<IReadOnlyCollection<int>> onChange)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(onChange);
        givenRows = rows;
        onRowsSelected = onChange;
        return this;
    }

    private bool ShowsRowsInDataOrder => sortedIndices is null && filteredIndices is null;

    /// <summary>Selects the caller's rows, wherever the grid shows them now.</summary>
    private void ShowGivenRows()
    {
        if (givenRows is null || areGivenRowsShown)
        {
            return;
        }

        areGivenRowsShown = true;
        int itemCount = Items.Value.Count;
        RowRangeSet given;
        if (givenRows is RowRangeSet ranges)
        {
            given = new RowRangeSet();
            given.CopyFrom(ranges, itemCount);
        }
        else
        {
            given = FromUnordered(givenRows, itemCount);
        }

        if (!ShowsRowsInDataOrder)
        {
            int rowCount = ((ITabularDataNode)this).RowCount;
            var shown = new RowRangeSet();
            for (int row = 0; row < rowCount && given.Count > 0; row++)
            {
                if (given.Contains(MapRow(row)))
                {
                    shown.Add(row);
                }
            }

            given = shown;
        }

        // The current row may be apart from a selection that is still the same.
        bool isAnother = !given.Ranges.SequenceEqual(selectedRows.Ranges);
        selectedRows = given;
        if (given.Count == 1 && !given.Contains(selectedRowIdx) && (isAnother || selectedRowIdx < 0))
        {
            selectedRowIdx = given.Ranges[0].Start;
            anchorRow = selectedRowIdx;
        }

        if (IsRangeMode)
        {
            cellBlocks.Clear();
            if (given.Count > 0)
            {
                currentCol = TabularCellNavigation.Clamp(this, currentCol);
                anchorCol = anchorCol < 0 ? currentCol : anchorCol;
                cellBlocks.Add(new CellBlock(new RowRangeSet(given), currentCol, currentCol));
            }
        }
    }

    /// <summary>Tells the caller, after the user selected something.</summary>
    private void TellSelectedRows()
    {
        if (onRowsSelected is null)
        {
            return;
        }

        RowRangeSet rows = ShowsRowsInDataOrder ? new RowRangeSet(selectedRows) : FromUnordered(selectedRows.Select(MapRow), Items.Value.Count);
        // What is shown is what the user did, until the caller renders again.
        givenRows = rows;
        areGivenRowsShown = true;
        onRowsSelected(rows);
    }

    private static RowRangeSet FromUnordered(IEnumerable<int> rows, int count)
    {
        ulong[] bits = new ulong[(count + 63) >> 6];
        foreach (int row in rows)
        {
            if ((uint)row < (uint)count)
            {
                bits[row >> 6] |= 1UL << (row & 63);
            }
        }

        return RowRangeSet.FromBits(bits);
    }
}