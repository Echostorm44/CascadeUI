namespace Cascade.UI;

/// <summary>
/// How the columns are arranged: their order, which are shown, how wide they are, and what the rows are
/// sorted by. The user arranges them by dragging, from the menu of the header, or with the column chooser. An
/// arrangement stays when the view renders again, and an app keeps it for the next time with
/// <see cref="OnLayoutChange"/> and <see cref="RestoreLayout"/>.
/// </summary>
public sealed partial class DataGrid<T>
{
    /// <summary>Rows measured for "size to fit" besides those on screen, spread over all there are.</summary>
    private const int FitSampleRows = 200;

    /// <summary>One endless text shouldn't push every other column away. The user can still drag it wider.</summary>
    private const float WidestFit = 600f;

    private const float FitCellFontSize = 13f;
    private const float FitHeaderFontSize = 12f;
    private const float FitCellPadding = 8f;

    /// <summary>The columns in the order the app gave them, for going back to.</summary>
    private readonly DataGridColumn<T>[] declaredColumns;
    private readonly List<DataGridColumn<T>> columns;
    private bool headerMenuEnabled;
    private Action<GridLayoutState>? onLayoutChange;

    /// <summary>Whether the columns were arranged, by the user or from a saved layout, and are to stay so.</summary>
    private bool isArranged;

    /// <summary>What the rows are sorted by where the first column is the same.</summary>
    private GridSort[] thenSorts = [];

    /// <summary>
    /// Gives the header a menu, opened with a right-click: size a column or all of them to fit, choose
    /// which are shown, and go back to the columns as the app declared them.
    /// </summary>
    public DataGrid<T> HeaderMenu(bool enabled = true)
    {
        headerMenuEnabled = enabled;
        return this;
    }

    /// <summary>
    /// The layout to begin with, one that <see cref="OnLayoutChange"/> gave. Columns it doesn't know come
    /// last, as they were declared. Once the grid is shown the user's arranging goes on from there, whatever is
    /// given here; give the grid another <c>Key</c> to begin anew.
    /// </summary>
    public DataGrid<T> RestoreLayout(GridLayoutState state)
    {
        restoredLayout = state;
        return this;
    }

    /// <summary>
    /// Called after the user has changed the layout: once at the end of a drag, not all along it. With
    /// <see cref="ExternalSort"/> the order is the caller's and asking for another isn't a change of layout.
    /// </summary>
    public DataGrid<T> OnLayoutChange(Action<GridLayoutState> onChange)
    {
        ArgumentNullException.ThrowIfNull(onChange);
        onLayoutChange = onChange;
        return this;
    }

    void ITabularDataNode.NotifyLayoutChanged() => LayoutChanged();

    private void LayoutChanged()
    {
        isArranged = true;
        onLayoutChange?.Invoke(((ITabularDataNode)this).SaveLayout());
    }

    // ── From one render to the next ─────────────────────────────────────

    /// <summary>
    /// Takes over how the columns were arranged. Before anything else that is carried over: the rest counts columns by their place.
    /// </summary>
    void ITabularDataNode.AdoptColumnArrangement(ITabularDataNode old)
    {
        if (old is not DataGrid<T> before || !before.isArranged || before.Columns.Count != columns.Count)
        {
            return;
        }

        var arranged = new List<DataGridColumn<T>>(columns.Count);
        foreach (var column in before.columns)
        {
            int now = ColumnAt(column.Header);
            if (now < 0)
            {
                // Other columns than before: these are arranged as declared.
                return;
            }

            arranged.Add(columns[now]);
        }

        restoredLayout = null;
        isColumnOrderApplied = true;
        isArranged = true;
        columns.Clear();
        columns.AddRange(arranged);
        runtimeColumnVisibility = before.runtimeColumnVisibility is { } shown ? new Dictionary<int, bool>(shown) : null;
    }

    bool ITabularDataNode.HasColumnsOf(ITabularDataNode old)
    {
        if (old is not DataGrid<T> before || before.Columns.Count != Columns.Count)
        {
            return false;
        }

        for (int c = 0; c < columns.Count; c++)
        {
            if (columns[c].Header != before.columns[c].Header)
            {
                return false;
            }
        }

        return true;
    }

    private bool isColumnOrderApplied;

    /// <summary>Applies the layout to begin with, once everything about the grid is known.</summary>
    private void EnsureArranged()
    {
        if (columnOrderValue is not null && !isColumnOrderApplied)
        {
            isColumnOrderApplied = true;
            if (restoredLayout is null)
            {
                PutInOrder(columnOrderValue);
            }
        }

        if (restoredLayout is not null)
        {
            ((ITabularDataNode)this).ApplyRestoredLayout();
        }
    }

    private void PutInOrder(IReadOnlyList<string> headers)
    {
        // Counted by place, so found again by name.
        IReadOnlyList<GridSort> sort = IsSortedByCaller ? [] : ShownSort;
        var remaining = new List<DataGridColumn<T>>(columns);
        columns.Clear();
        foreach (string header in headers)
        {
            int at = remaining.FindIndex(column => column.Header == header);
            if (at >= 0)
            {
                columns.Add(remaining[at]);
                remaining.RemoveAt(at);
            }
        }

        // Columns the saved order doesn't know: added to the app since.
        columns.AddRange(remaining);
        cellTextCache = null;
        SetSort(sort);
    }

    // ── The header's menu ───────────────────────────────────────────────

    IReadOnlyList<ContextMenuItem> ITabularDataNode.GetHeaderMenu(int col)
    {
        if (!headerMenuEnabled)
        {
            return [];
        }

        ITabularDataNode self = this;
        var items = new List<ContextMenuItem>(Columns.Count + 5);
        if (col >= 0 && self.IsColumnResizable(col))
        {
            string header = columns[col].Header;
            items.Add(ContextMenuItem.Action("Size to Fit", () => FromMenu(grid => ((ITabularDataNode)grid).FitColumn(grid.ColumnAt(header)))));
        }

        items.Add(ContextMenuItem.Action("Size All to Fit", () => FromMenu(grid => grid.FitAllColumns())));
        items.Add(ContextMenuItem.Action("Reset Columns", () => FromMenu(grid => grid.ResetColumns())));
        items.Add(ContextMenuItem.Separator());
        for (int c = 0; c < columns.Count; c++)
        {
            string header = columns[c].Header;
            bool isShown = self.GetColumnVisible(c);
            items.Add(ContextMenuItem.Toggle(header, isShown, _ => FromMenu(grid => ((ITabularDataNode)grid).ToggleColumnVisibility(grid.ColumnAt(header))),
                disabled: isShown && self.VisibleColumnCount == 1));
        }

        return items;
    }

    /// <summary>The view may have rendered again while the menu was open: what is chosen is for the grid that is there now.</summary>
    private void FromMenu(Action<DataGrid<T>> choice)
    {
        choice((DataGrid<T>)((ITabularDataNode)this).Latest);
        InputDispatcher.Active?.RequestRepaint?.Invoke();
    }

    private DataGrid<T>? replacedBy;

    /// <summary>
    /// Takes over a drag along the header that is going on: the view may render again in the middle of it.
    /// </summary>
    private void AdoptHeaderDrag(DataGrid<T> before)
    {
        resizingColumnIndex = before.resizingColumnIndex;
        resizeStartWidth = before.resizeStartWidth;
        resizeStartMouseX = before.resizeStartMouseX;
        reorderDragIndex = before.reorderDragIndex;
        reorderDropIndex = before.reorderDropIndex;
        reorderDragX = before.reorderDragX;
        reorderDragWidth = before.reorderDragWidth;
        reorderHeaderY = before.reorderHeaderY;
        reorderHeaderHeight = before.reorderHeaderHeight;
        hoveredHeaderCol = before.hoveredHeaderCol;
        isNearColumnBorder = before.isNearColumnBorder;
        ((ITabularRatings)this).Preview = ((ITabularRatings)before).Preview;
    }

    void ITabularDataNode.ReplacedBy(ITabularDataNode next)
    {
        if (next is DataGrid<T> grid && !ReferenceEquals(grid, this))
        {
            replacedBy = grid;
            if (next.HasColumnsOf(this))
            {
                grid.AdoptHeaderDrag(this);
            }
        }
    }

    ITabularDataNode ITabularDataNode.Latest
    {
        get
        {
            DataGrid<T> grid = this;
            while (grid.replacedBy is { } next)
            {
                grid = next;
            }

            return grid;
        }
    }

    // ── Size to fit ─────────────────────────────────────────────────────

    void ITabularDataNode.FitColumn(int col)
    {
        if (((ITabularDataNode)this).IsColumnResizable(col))
        {
            Fit(col);
            LayoutChanged();
        }
    }

    private void FitAllColumns()
    {
        for (int c = 0; c < Columns.Count; c++)
        {
            if (((ITabularDataNode)this).GetColumnVisible(c) && ((ITabularDataNode)this).IsColumnResizable(c))
            {
                Fit(c);
            }
        }

        LayoutChanged();
    }

    /// <summary>
    /// As wide as the widest text among the rows on screen and a sample of the others, never all of them:
    /// there may be half a million.
    /// </summary>
    private void Fit(int col)
    {
        ITabularDataNode self = this;
        if (columns[col].ratingGetter is not null)
        {
            self.SetColumnWidth(col, Math.Max(RatingCell.Width(columns[col].starCount), MenuOverlay.MeasureText(columns[col].Header, FitHeaderFontSize) + (2f * FitCellPadding)));
            return;
        }

        if (self.IsCustomColumn(col) || self.IsProgressColumn(col))
        {
            // Drawn by the app: only its own width is known to suit it.
            if (columnWidthOverrides is { } widths && col < widths.Length)
            {
                widths[col] = null;
            }

            return;
        }

        float widest = MenuOverlay.MeasureText(columns[col].Header, FitHeaderFontSize);
        int rowCount = self.RowCount;
        float rowHeight = self.GetRowHeight();
        int first = Math.Clamp((int)(scrollOffsetY / rowHeight), 0, rowCount);
        int end = Math.Clamp((int)((scrollOffsetY + viewportHeight) / rowHeight) + 1, first, rowCount);
        for (int row = first; row < end; row++)
        {
            widest = Math.Max(widest, MenuOverlay.MeasureText(self.GetCellText(row, col), FitCellFontSize));
        }

        int samples = Math.Min(rowCount, FitSampleRows);
        for (int sample = 0; sample < samples; sample++)
        {
            int row = (int)((long)sample * rowCount / samples);
            widest = Math.Max(widest, MenuOverlay.MeasureText(self.GetCellText(row, col), FitCellFontSize));
        }

        self.SetColumnWidth(col, Math.Min(MathF.Ceiling(widest) + (2f * FitCellPadding) + 1f, WidestFit));
    }

    private void ResetColumns()
    {
        PutInOrder([.. declaredColumns.Select(column => column.Header)]);
        runtimeColumnVisibility = null;
        columnWidthOverrides = null;
        autoColumnWidths = null;
        currentCol = -1;
        anchorCol = -1;
        ResetCellBlocks();
        LayoutChanged();
    }

    // ── Sorting by more than one column ─────────────────────────────────

    /// <summary>What the rows are sorted by, the most significant first: the caller's when the caller sorts.</summary>
    private IReadOnlyList<GridSort> ShownSort =>
        externalSort ?? (sortColumnIdx >= 0 && sortColumnIdx < Columns.Count
            ? [new GridSort(columns[sortColumnIdx].Header, currentSortDirection), .. thenSorts]
            : []);

    int ITabularDataNode.SortedColumnCount => externalSort is { } sort ? sort.Count : sortColumnIdx >= 0 ? 1 + thenSorts.Length : 0;

    int ITabularDataNode.GetSortPlace(int col, out SortDirection direction)
    {
        direction = SortDirection.Ascending;
        string header = Columns[col].Header;
        if (externalSort is { } sort)
        {
            for (int place = 0; place < sort.Count; place++)
            {
                if (sort[place].Column == header)
                {
                    direction = sort[place].Direction;
                    return place + 1;
                }
            }

            return 0;
        }

        if (sortColumnIdx == col)
        {
            direction = currentSortDirection;
            return 1;
        }

        for (int place = 0; sortColumnIdx >= 0 && place < thenSorts.Length; place++)
        {
            if (thenSorts[place].Column == header)
            {
                direction = thenSorts[place].Direction;
                return place + 2;
            }
        }

        return 0;
    }

    /// <summary>
    /// The order after a click on a header. A click sorts by that column alone: ascending, then
    /// descending, then the data's own order. With Shift the column goes through the same without
    /// touching the others, and joins them at the end when it is new.
    /// </summary>
    private static GridSort[] SortAfterClick(IReadOnlyList<GridSort> current, string header, bool isAdding)
    {
        int place = -1;
        for (int i = 0; i < current.Count; i++)
        {
            if (current[i].Column == header)
            {
                place = i;
                break;
            }
        }

        if (!isAdding)
        {
            return place != 0 ? [new GridSort(header, SortDirection.Ascending)]
                : current[0].Direction == SortDirection.Ascending ? [new GridSort(header, SortDirection.Descending)]
                : [];
        }

        if (place < 0)
        {
            return [.. current, new GridSort(header, SortDirection.Ascending)];
        }

        GridSort[] next = [.. current];
        if (next[place].Direction == SortDirection.Ascending)
        {
            next[place] = new GridSort(header, SortDirection.Descending);
            return next;
        }

        return [.. next.Where((_, index) => index != place)];
    }

    /// <summary>Takes an order as the grid's own, leaving out columns there aren't.</summary>
    private void SetSort(IReadOnlyList<GridSort> sort)
    {
        sortColumnIdx = -1;
        var then = new List<GridSort>();
        foreach (GridSort part in sort)
        {
            int col = ColumnAt(part.Column);
            if (col < 0)
            {
                continue;
            }

            if (sortColumnIdx < 0)
            {
                sortColumnIdx = col;
                currentSortDirection = part.Direction;
            }
            else
            {
                then.Add(part);
            }
        }

        thenSorts = [.. then];
    }
}
