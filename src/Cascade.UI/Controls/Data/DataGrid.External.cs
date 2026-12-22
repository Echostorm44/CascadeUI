namespace Cascade.UI;

/// <summary>
/// Showing data that someone else puts in order: a database, a search index, or any source too large
/// to be sorted and filtered here. The grid asks for another order or filter and draws whatever
/// <see cref="Items"/> it is given next, reading only the rows it shows.
/// </summary>
public sealed partial class DataGrid<T>
{
    private IReadOnlyList<GridSort>? externalSort;
    private Action<IReadOnlyList<GridSort>>? onSortRequested;
    private Action<IReadOnlyList<GridColumnFilter>>? onFilterRequested;
    private Func<T, int>? findRow;
    private bool isFilterStale;

    /// <summary>
    /// Leaves sorting to the caller. <see cref="Items"/> are drawn in the order they are in; a click on
    /// a header changes nothing by itself but calls <paramref name="onSort"/> with the order that is
    /// asked for, empty when the data's own order is. Answer by rendering again with
    /// <see cref="Items"/> in that order, as another list object, and <paramref name="current"/> saying so.
    /// </summary>
    /// <param name="current">The order the items are in, the most significant column first. It decides which header shows an arrow.</param>
    /// <param name="onSort">Called with the order asked for.</param>
    public DataGrid<T> ExternalSort(IReadOnlyList<GridSort> current, Action<IReadOnlyList<GridSort>> onSort)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(onSort);
        externalSort = current;
        onSortRequested = onSort;
        sortableEnabled = true;
        return this;
    }

    /// <summary>
    /// Leaves filtering to the caller. The filter row, shown with <see cref="FilterRow"/>, keeps what is
    /// typed, and each change calls <paramref name="onFilter"/> with the columns that have a filter.
    /// Nothing is left out of <see cref="Items"/> by the grid, and <see cref="GlobalFilter"/> is the caller's
    /// to apply as well.
    /// </summary>
    public DataGrid<T> ExternalFilter(Action<IReadOnlyList<GridColumnFilter>> onFilter)
    {
        ArgumentNullException.ThrowIfNull(onFilter);
        onFilterRequested = onFilter;
        return this;
    }

    /// <summary>
    /// Says where an item is in <see cref="Items"/>, or -1 when it isn't there. With it the selection and
    /// the place on screen stay with the items when <see cref="Items"/> is replaced by another list, as
    /// after sorting; without it they are dropped. It also spares the grid a search through every
    /// item for the one in <see cref="Selected"/>. It is called once for each selected row, so it should
    /// be quick.
    /// </summary>
    public DataGrid<T> FindRow(Func<T, int> find)
    {
        ArgumentNullException.ThrowIfNull(find);
        findRow = find;
        return this;
    }

    private bool IsSortedByCaller => externalSort is not null;

    private bool IsFilteredByCaller => onFilterRequested is not null;

    /// <summary>The column of the arrow: the caller's when the caller sorts, or else the grid's own.</summary>
    private int ShownSortColumn => externalSort switch
    {
        null => sortColumnIdx,
        { Count: 0 } => -1,
        { } sort => ColumnAt(sort[0].Column),
    };
    private SortDirection ShownSortDirection => externalSort switch
    {
        null => currentSortDirection,
        { Count: 0 } => SortDirection.Ascending,
        { } sort => sort[0].Direction,
    };

    /// <summary>Ascending, then descending, then the data's own order, as the grid's own sorting goes.</summary>
    private void RequestSort(int col)
    {
        string header = Columns[col].Header;
        GridSort[] wanted = externalSort is [var first, ..] && first.Column == header
            ? first.Direction == SortDirection.Ascending ? [new GridSort(header, SortDirection.Descending)] : []
            : [new GridSort(header, SortDirection.Ascending)];
        onSortRequested!(wanted);
    }

    private void RequestFilter()
    {
        var wanted = new List<GridColumnFilter>();
        for (int c = 0; columnFilters is not null && c < columnFilters.Length && c < Columns.Count; c++)
        {
            if (columnFilters[c].Length > 0)
            {
                wanted.Add(new GridColumnFilter(Columns[c].Header, columnFilters[c]));
            }
        }

        onFilterRequested!(wanted);
    }

    /// <summary>
    /// Takes over what is typed in the filter row. Unlike a selection it belongs to the columns, so it
    /// stays whatever the items become.
    /// </summary>
    void ITabularDataNode.AdoptFilters(ITabularDataNode old)
    {
        if (!filterRowEnabled || old is not DataGrid<T> before)
        {
            return;
        }

        activeFilterCol = ColumnNow(before, before.activeFilterCol);
        filterCursorPos = before.filterCursorPos;
        if (before.columnFilters is not { } filters)
        {
            return;
        }

        columnFilters = new string[Columns.Count];
        Array.Fill(columnFilters, "");
        bool isAny = false;
        for (int c = 0; c < filters.Length; c++)
        {
            int now = filters[c].Length > 0 ? ColumnNow(before, c) : -1;
            if (now >= 0)
            {
                columnFilters[now] = filters[c];
                isAny = true;
            }
        }

        isFilterStale |= isAny;
    }

    private int ColumnNow(DataGrid<T> before, int col) => (uint)col < (uint)before.Columns.Count ? ColumnAt(before.Columns[col].Header) : -1;

    private int ColumnAt(string header)
    {
        for (int c = 0; c < columns.Count; c++)
        {
            if (columns[c].Header == header)
            {
                return c;
            }
        }

        return -1;
    }

    /// <summary>
    /// Applies filters that were set while the grid was being built or carried over, once its rows are
    /// asked for: by then every setting is known.
    /// </summary>
    private void EnsureFiltered()
    {
        if (isFilterStale)
        {
            isFilterStale = false;
            RebuildFilteredIndices();
        }
    }
    /// <summary>
    /// Finds the rows that were selected, and what was on screen, in items that are others or in
    /// another order. Only for a caller that says where an item is, and only with the order the
    /// items have: rows the grid sorts, filters or groups itself are elsewhere again.
    /// </summary>
    void ITabularDataNode.AdoptMovedRows(ITabularDataNode old)
    {
        if (findRow is null || old is not DataGrid<T> before || !ShowsItemsAsTheyAre || !before.ShowsItemsAsTheyAre)
        {
            return;
        }

        int rowCount = Items.Value.Count;
        selectedRowIdx = RowNow(before, before.selectedRowIdx);
        anchorRow = RowNow(before, before.anchorRow);
        selectedRows = MoveRows(before, before.selectedRows, rowCount);
        currentCol = before.currentCol < Columns.Count ? before.currentCol : -1;
        anchorCol = before.anchorCol < Columns.Count ? before.anchorCol : currentCol;
        foreach (CellBlock block in before.cellBlocks)
        {
            // "Every row" was every row of the items as they were.
            RowRangeSet rows = MoveRows(before, block.Rows ?? RowRangeSet.All(before.Items.Value.Count), rowCount);
            if (rows.Count > 0 && block.ColA < Columns.Count && block.ColB < Columns.Count)
            {
                cellBlocks.Add(new CellBlock(rows, block.ColA, block.ColB));
            }
        }

        scrollOffsetX = before.scrollOffsetX;
        scrollOffsetY = ScrollOffsetAfter(before);
    }

    private bool ShowsItemsAsTheyAre => !isFilterStale && sortedIndices is null && filteredIndices is null && groupKeySelector is null;

    private int RowNow(DataGrid<T> before, int row)
    {
        var items = before.Items.Value;
        if ((uint)row >= (uint)items.Count)
        {
            return -1;
        }

        int now = findRow!(items[row]);
        return (uint)now < (uint)Items.Value.Count ? now : -1;
    }

    private RowRangeSet MoveRows(DataGrid<T> before, RowRangeSet rows, int rowCount)
    {
        if (rows.Count == 0)
        {
            return new RowRangeSet();
        }

        // A bit for each row: the rows come out in order without being sorted.
        ulong[] bits = new ulong[(rowCount + 63) >> 6];
        foreach (int row in rows)
        {
            int now = RowNow(before, row);
            if (now >= 0)
            {
                bits[now >> 6] |= 1UL << (now & 63);
            }
        }

        return RowRangeSet.FromBits(bits);
    }

    /// <summary>
    /// A selected row that was on screen stays where it was on screen. Without one, items in the same
    /// order stay in place around the first that was shown, and in another order it begins at the top.
    /// </summary>
    private float ScrollOffsetAfter(DataGrid<T> before)
    {
        float height = ((ITabularDataNode)this).GetRowHeight();
        float selectedTop = before.selectedRowIdx * height;
        bool wasOnScreen = before.selectedRowIdx >= 0 && selectedTop + height > before.scrollOffsetY && selectedTop < before.scrollOffsetY + before.viewportHeight;
        if (wasOnScreen && selectedRowIdx >= 0)
        {
            return Math.Max(0f, before.scrollOffsetY + ((selectedRowIdx - before.selectedRowIdx) * height));
        }

        if (before.ShownSortColumn != ShownSortColumn || before.ShownSortDirection != ShownSortDirection)
        {
            return 0f;
        }

        int first = (int)(before.scrollOffsetY / height);
        int now = RowNow(before, first);
        return now >= 0 ? Math.Max(0f, before.scrollOffsetY + ((now - first) * height)) : before.scrollOffsetY;
    }
}

/// <summary>One column of an order, for <see cref="DataGrid{T}.ExternalSort"/>.</summary>
/// <param name="Column">The column's header.</param>
/// <param name="Direction">Which way.</param>
public readonly record struct GridSort(string Column, SortDirection Direction);

/// <summary>What is typed in a column of the filter row, for <see cref="DataGrid{T}.ExternalFilter"/>.</summary>
/// <param name="Column">The column's header.</param>
/// <param name="Text">What is typed, never empty.</param>
public readonly record struct GridColumnFilter(string Column, string Text);
