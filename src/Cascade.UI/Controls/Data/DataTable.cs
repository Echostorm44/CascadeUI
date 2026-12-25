namespace Cascade.UI;

/// <summary>
/// Non-generic interface for data table/grid rendering. Enables the layout solver
/// and painter to work with generic DataTable{T} and DataGrid{T} without knowing T.
/// </summary>
internal interface ITabularDataNode
{
    int RowCount { get; }
    int ColumnCount { get; }
    string GetColumnHeader(int col);
    string GetCellText(int row, int col);
    ColumnAlignment GetColumnAlignment(int col);
    float GetColumnWidth(int col, float availableWidth);

    /// <summary>
    /// How this column wants to be sized. Read by <see cref="TabularColumnWidths"/>, which owns
    /// width resolution for both tabular controls.
    /// </summary>
    ColumnSizing GetColumnSizing(int col);

    /// <summary>
    /// Per-column widths produced by the user dragging a column border, indexed by column, or
    /// null when nothing has been resized. Held on the node rather than on the caller's column
    /// definitions — <c>Render()</c> usually rebuilds those every pass, so a drag written there
    /// is lost, and a caller who hoists their columns into a static field would have the width
    /// leak into every table sharing them. The reconciler transfers this across re-renders.
    /// </summary>
    float?[]? ColumnWidthOverrides { get; set; }

    /// <summary>
    /// Content widths for <see cref="DataColumnWidth.Auto"/> columns, indexed by column, or null
    /// before the painter has measured them. Measurement needs font metrics, which live in the
    /// painter, so the painter fills this in once per data source and the width resolver reads it
    /// back. Cleared when the data source changes.
    /// </summary>
    float?[]? AutoColumnWidths { get; set; }

    /// <summary>True when any column asked to be sized to its content.</summary>
    bool HasAutoColumns { get; }

    /// <summary>
    /// Snapshots selection, sort and scroll so the reconciler can move them to the node that
    /// replaces this one.
    /// </summary>
    TabularInteractionState CaptureInteractionState();

    /// <summary>
    /// Applies a snapshot taken from the outgoing node. Implementations clamp every index to
    /// their own row and column counts — the incoming node may be showing fewer rows.
    /// </summary>
    void RestoreInteractionState(TabularInteractionState state);

    /// <summary>Takes over what is typed in the filter row of the node this one replaces.</summary>
    void AdoptFilters(ITabularDataNode old)
    {
    }

    /// <summary>
    /// Keeps the selection and the place on screen with their items when the node this one replaces
    /// showed another list, if the control has a way to find them.
    /// </summary>
    void AdoptMovedRows(ITabularDataNode old)
    {
    }

    bool IsStriped { get; }
    float GetRowHeight();

    // ── Interactive state ─────────────────────────────────────────────

    /// <summary>Whether this column uses a boolean accessor (rendered as circle indicator).</summary>
    bool IsBoolColumn(int col);

    /// <summary>Gets the raw boolean value for a bool column cell.</summary>
    bool GetBoolValue(int row, int col);

    /// <summary>Whether this column uses a custom render callback (Node-based content).</summary>
    bool IsCustomColumn(int col);

    /// <summary>Gets the rendered Node for a custom column cell.</summary>
    Node? GetCustomCellNode(int row, int col);

    /// <summary>Whether the table supports sorting.</summary>
    bool IsSortable { get; }

    /// <summary>Whether a specific column is sortable.</summary>
    bool IsColumnSortable(int col);

    /// <summary>Current sort column index, or -1 if unsorted.</summary>
    int SortColumnIndex { get; }

    /// <summary>Current sort direction.</summary>
    SortDirection SortDirectionValue { get; }

    /// <summary>Currently selected row index (primary/anchor), or -1 if no selection.</summary>
    int SelectedRowIndex { get; }

    /// <summary>Returns true if the given display row is part of the current selection.</summary>
    bool IsRowSelected(int row);

    /// <summary>Currently hovered row index, or -1 if no hover.</summary>
    int HoveredRowIndex { get; set; }

    /// <summary>What a click on a column's header does to the order; with Shift the column joins the ones sorted by already.</summary>
    void ApplySort(int col, bool isAdding = false);

    /// <summary>How many columns the rows are sorted by.</summary>
    int SortedColumnCount => SortColumnIndex >= 0 ? 1 : 0;

    /// <summary>Which of the columns sorted by this one is, from 1; 0 when it isn't one.</summary>
    int GetSortPlace(int col, out SortDirection direction)
    {
        direction = SortDirectionValue;
        return SortColumnIndex == col ? 1 : 0;
    }

    /// <summary>The menu of the header at a column, or beside them all (-1). Empty when it has none.</summary>
    IReadOnlyList<ContextMenuItem> GetHeaderMenu(int col) => [];

    /// <summary>Makes a column as wide as its texts.</summary>
    void FitColumn(int col) { }

    /// <summary>The user has finished changing the widths.</summary>
    void NotifyLayoutChanged() { }

    /// <summary>Takes over how the columns were arranged in the node this one replaces.</summary>
    void AdoptColumnArrangement(ITabularDataNode old) { }

    /// <summary>Whether the columns are those of the node this one replaces, in the same places.</summary>
    bool HasColumnsOf(ITabularDataNode old) => ColumnCount == old.ColumnCount;

    /// <summary>Another node shows the table from now on.</summary>
    void ReplacedBy(ITabularDataNode next) { }

    /// <summary>The node that shows the table now: this one, or what replaced it.</summary>
    ITabularDataNode Latest => this;

    /// <summary>Whether a row's texts are drawn fainter.</summary>
    bool IsRowMuted(int row) => false;

    /// <summary>Whether one cell's text is drawn fainter.</summary>
    bool IsCellMuted(int row, int col) => false;

    /// <summary>Whether a text too long for a column loses its start, and not its end.</summary>
    bool ShortensStart(int col) => false;

    /// <summary>When the pointer came to the cell it is over, as a <see cref="System.Diagnostics.Stopwatch"/> tells it; 0 when that isn't known.</summary>
    long HoveredSince => 0;

    /// <summary>An icon that takes the place of a cell's text, or null.</summary>
    Icon? GetCellIcon(int row, int col) => null;

    bool IsProgressColumn(int col) => false;

    /// <summary>How far, from 0 to 1; NaN when there is nothing to show; null when it isn't such a column.</summary>
    float? GetProgress(int row, int col) => null;

    /// <summary>Selects the given row with optional modifier key behavior.</summary>
    void SelectRow(int row, bool ctrl, bool shift);

    /// <summary>
    /// Makes the value of the <c>Selected(Bindable&lt;T&gt;)</c> binding the current selection,
    /// if a binding was supplied. The painter calls this before drawing rows so a selection set in
    /// code is visible; no-op without a binding.
    /// </summary>
    void SyncSelectionFromBinding();

    /// <summary>Moves the selection by the given delta (positive = down, negative = up).</summary>
    void MoveSelection(int delta);

    /// <summary>Selects the first row.</summary>
    void SelectFirst();

    /// <summary>Selects the last row.</summary>
    void SelectLast();

    // ── Row context menu ──────────────────────────────────────────────

    /// <summary>
    /// Whether rows have a context menu: <c>RowContextMenu</c> on either control, or
    /// <c>BatchActions</c> on the grid.
    /// </summary>
    bool HasRowContextMenu { get; }

    /// <summary>Number of selected rows.</summary>
    int SelectedRowCount { get; }

    /// <summary>
    /// The context menu for display row <paramref name="row"/>, built when the menu opens: the
    /// grid's batch actions over every selected row when <paramref name="row"/> is part of a
    /// multi-row selection, otherwise the row's own menu (or, on a grid with batch actions and no
    /// row menu, the batch actions over that one row). Empty when there is nothing to show.
    /// </summary>
    IReadOnlyList<ContextMenuItem> GetRowContextMenu(int row);

    /// <summary>What assistive technology calls display row <paramref name="row"/>, when the app says.</summary>
    string? GetRowAccessibleName(int row) => null;

    /// <summary>Whether hover highlighting is enabled.</summary>
    bool IsHoverHighlightEnabled { get; }

    // ── Inline row actions ────────────────────────────────────────────

    /// <summary>
    /// The inline action buttons configured with <c>RowActions</c>, painted in a strip after the
    /// last column, or null when the control has none.
    /// </summary>
    TabularRowActions? RowActionStrip { get; }

    /// <summary>Number of visible rows in the current viewport, set by the painter.</summary>
    int VisibleRowCount { get; set; }

    /// <summary>Absolute bounds in window coordinates, set by the painter for hit-testing.</summary>
    Rect AbsoluteBounds { get; set; }

    // ── Cell text cache (perf) ─────────────────────────────────────────
    // The cache avoids re-running GetCellText's accessor + formatting path
    // (which allocates a fresh string per call for value-type cells) on every
    // paint. The reconciler transfers the cache across re-renders when the
    // Items reference is unchanged; see Reconciler.TransferInteractiveState.

    /// <summary>
    /// The texts of the rows drawn lately. Reconciler transfers this across re-renders
    /// when CellTextCacheKey is reference-equal between old and new instances.
    /// </summary>
    CellTextCache? CellTextCache { get; set; }

    /// <summary>
    /// Identity of the data source the cache was built against. Reconciler
    /// uses reference-equality against this value to decide whether cached
    /// entries are still valid for the new node instance.
    /// </summary>
    object? CellTextCacheKey { get; }

    // ── Cell editing ──────────────────────────────────────────────────

    /// <summary>Whether this column is editable (has a setter and is not read-only).</summary>
    bool IsColumnEditable(int col);

    /// <summary>Whether the grid is currently in edit mode for a cell.</summary>
    bool IsEditing { get; }

    /// <summary>The row currently being edited, or -1.</summary>
    int EditingRow { get; }

    /// <summary>The column currently being edited, or -1.</summary>
    int EditingCol { get; }

    /// <summary>The current edit buffer text.</summary>
    string EditBuffer { get; }

    /// <summary>The cursor position within the edit buffer.</summary>
    int EditCursorPos { get; set; }

    /// <summary>The text being typed, its caret and its selection; null for a table that isn't edited.</summary>
    LineEditor? Editor => null;

    /// <summary>What is wrong with the text being typed, or null.</summary>
    string? EditProblem => null;

    /// <summary>The text the edit began with.</summary>
    string EditStart => "";

    /// <summary>What stands in the cell being edited while it is empty.</summary>
    string EditPlaceholder => "";

    /// <summary>Whether the edit is for several rows and asks before it writes them.</summary>
    bool AsksBeforeCommit => false;

    /// <summary>The text field in the cell being edited, from the table's corner, as last painted.</summary>
    Rect EditorBounds { get => default; set { } }

    /// <summary>How far the text being typed is moved left so that the caret can be seen.</summary>
    float EditScroll { get => 0f; set { } }

    /// <summary>The column clicked last, which F2 edits; -1 for none.</summary>
    int PointedColumn { get => -1; set { } }

    /// <summary>Has what was typed, pasted or deleted looked at: what may complete it, and what is wrong with it.</summary>
    void AfterTyping(bool isAddition) { }

    /// <summary>Continues an edit begun in the node this one takes the place of, if its row and column are still here, and keeps what can be undone.</summary>
    void AdoptEdit(ITabularDataNode old) { }

    /// <summary>The edit mode (ClickToEdit, DoubleClick, SecondClick, AlwaysEditing).</summary>
    GridEditMode EditModeValue { get; }

    /// <summary>Begins editing a cell. Returns true if editing started.</summary>
    bool BeginEdit(int row, int col);

    /// <summary>Commits the current edit, calling the column setter.</summary>
    bool CommitEdit();

    /// <summary>Cancels the current edit, discarding changes.</summary>
    void CancelEdit();

    /// <summary>Handles a character typed during editing.</summary>
    void HandleEditChar(char ch);

    /// <summary>Handles a special key during editing (Backspace, Delete, Left, Right).</summary>
    void HandleEditKey(Key key);

    /// <summary>Toggles a bool column value directly (no edit buffer needed).</summary>
    void ToggleBool(int row, int col);

    // ── Column type detection ─────────────────────────────────────────

    /// <summary>Whether this column is a select (dropdown) column.</summary>
    bool IsSelectColumn(int col);

    /// <summary>Whether this column is a date column.</summary>
    bool IsDateColumn(int col);

    /// <summary>Gets the available options for a select column.</summary>
    IReadOnlyList<object>? GetSelectOptions(int col);

    // ── Select dropdown overlay state ─────────────────────────────────

    /// <summary>Whether the select dropdown overlay is currently visible.</summary>
    bool IsSelectDropdownOpen { get; }

    /// <summary>The row being edited via select dropdown.</summary>
    int SelectDropdownRow { get; }

    /// <summary>The column being edited via select dropdown.</summary>
    int SelectDropdownCol { get; }

    /// <summary>Currently hovered option index in the select dropdown (-1 = none).</summary>
    int SelectDropdownHoverIndex { get; set; }

    /// <summary>Absolute bounds of the select dropdown, set by painter for hit testing.</summary>
    Rect SelectDropdownBounds { get; set; }

    /// <summary>Absolute bounds of the cell that triggered the select dropdown.</summary>
    Rect SelectDropdownCellBounds { get; set; }

    /// <summary>Opens the select dropdown for the specified cell.</summary>
    void OpenSelectDropdown(int row, int col);

    /// <summary>Commits the selected option by index, closing the dropdown.</summary>
    void CommitSelectOption(int index);

    /// <summary>Closes the select dropdown without committing.</summary>
    void CloseSelectDropdown();

    // ── Date popup overlay state ──────────────────────────────────────

    /// <summary>Whether the date popup overlay is currently visible.</summary>
    bool IsDatePopupOpen { get; }

    /// <summary>The row being edited via date popup.</summary>
    int DatePopupRow { get; }

    /// <summary>The column being edited via date popup.</summary>
    int DatePopupCol { get; }

    /// <summary>Absolute bounds of the cell that triggered the date popup.</summary>
    Rect DatePopupCellBounds { get; set; }

    /// <summary>The DatePicker used for calendar popup state (null if not open).</summary>
    DatePicker? DatePopupPicker { get; }

    /// <summary>Opens the date popup for the specified cell.</summary>
    void OpenDatePopup(int row, int col);

    /// <summary>Commits a selected date, closing the popup.</summary>
    void CommitDateValue(DateOnly date);

    /// <summary>Closes the date popup without committing.</summary>
    void CloseDatePopup();

    /// <summary>Closes any open overlay (select dropdown or date popup).</summary>
    void CloseOverlay();

    // ── Column resize / reorder / pin ─────────────────────────────────

    /// <summary>Whether column resizing is enabled (any column has resizable set).</summary>
    bool IsResizingEnabled { get; }

    /// <summary>Whether column reordering is enabled.</summary>
    bool IsReorderingEnabled { get; }

    /// <summary>Column index currently being resized, or -1.</summary>
    int ResizingColumnIndex { get; set; }

    /// <summary>The starting width of the column being resized.</summary>
    float ResizeStartWidth { get; set; }

    /// <summary>The mouse X at drag start for resize.</summary>
    float ResizeStartMouseX { get; set; }

    /// <summary>Whether a specific column is resizable.</summary>
    bool IsColumnResizable(int col);

    /// <summary>Sets the runtime width of a column (used during/after resize).</summary>
    void SetColumnWidth(int col, float width);

    /// <summary>Column index currently being dragged for reorder, or -1.</summary>
    int ReorderDragIndex { get; set; }

    /// <summary>The current drop target index for reorder (-1 = none).</summary>
    int ReorderDropIndex { get; set; }

    /// <summary>The absolute X position of the dragged column header during reorder.</summary>
    float ReorderDragX { get; set; }

    /// <summary>The width of the column being reordered (for ghost rendering).</summary>
    float ReorderDragWidth { get; set; }

    /// <summary>The absolute Y of the header row (for reorder ghost rendering).</summary>
    float ReorderHeaderY { get; set; }

    /// <summary>The height of the header row.</summary>
    float ReorderHeaderHeight { get; set; }

    /// <summary>Commits the column reorder, moving a column from one position to another.</summary>
    void ReorderColumn(int fromIndex, int toIndex);

    /// <summary>Gets the pin position for a column, or null if unpinned.</summary>
    ColumnPin? GetColumnPin(int col);

    /// <summary>Whether any column is pinned left.</summary>
    bool HasLeftPinnedColumns { get; }

    /// <summary>Whether any column is pinned right.</summary>
    bool HasRightPinnedColumns { get; }

    /// <summary>The hovered column header index, or -1.</summary>
    int HoveredHeaderCol { get; set; }

    /// <summary>Whether the mouse is near a column border (for resize cursor).</summary>
    bool IsNearColumnBorder { get; set; }

    // ── Grouping ──────────────────────────────────────────────────────

    /// <summary>Whether the data is currently grouped.</summary>
    bool IsGrouped { get; }

    /// <summary>The number of groups.</summary>
    int GroupCount { get; }

    /// <summary>Gets the display text for a group header.</summary>
    string GetGroupKey(int groupIndex);

    /// <summary>Gets the number of data rows in a group.</summary>
    int GetGroupRowCount(int groupIndex);

    /// <summary>Whether a group is currently collapsed.</summary>
    bool IsGroupCollapsed(int groupIndex);

    /// <summary>Maps a (groupIndex, rowInGroup) pair to a data row index suitable for GetCellText etc.</summary>
    int GetGroupDataRowIndex(int groupIndex, int rowInGroup);

    /// <summary>Toggles a group's collapsed state.</summary>
    void ToggleGroupCollapse(int groupIndex);

    // ── Filtering ─────────────────────────────────────────────────────

    /// <summary>Whether the filter row is shown below the header.</summary>
    bool HasFilterRow { get; }

    /// <summary>Gets the current filter text for a column (empty string = no filter).</summary>
    string GetColumnFilter(int col);

    /// <summary>Sets the filter text for a column. Triggers a rebuild of filtered indices.</summary>
    void SetColumnFilter(int col, string value);

    /// <summary>The column index of the currently focused filter cell, or -1.</summary>
    int ActiveFilterCol { get; set; }

    /// <summary>Cursor position within the active filter cell text.</summary>
    int FilterCursorPos { get; set; }

    /// <summary>The number of rows after all filters are applied.</summary>
    int FilteredRowCount { get; }

    /// <summary>Whether any filter is currently active (column or global).</summary>
    bool HasActiveFilter { get; }

    /// <summary>What an empty table says in place of its rows; null for the usual words.</summary>
    string? EmptyText => null;

    /// <summary>The current global filter text, or empty.</summary>
    string GlobalFilterText { get; }

    // ── Row detail expansion ──────────────────────────────────────────

    /// <summary>Whether row detail expansion is enabled.</summary>
    bool HasRowDetail { get; }

    /// <summary>Whether the specified display row is currently expanded to show detail.</summary>
    bool IsRowExpanded(int row);

    /// <summary>Gets the height of the detail panel for an expanded row.</summary>
    float GetRowDetailHeight(int row);

    /// <summary>Toggles the expanded state of a row, respecting RowDetailMode.</summary>
    void ToggleRowDetail(int row);

    /// <summary>Whether Single (one at a time) or Multi (many) row detail expansion.</summary>
    RowDetailMode RowDetailModeValue { get; }

    /// <summary>Gets the text content for a row's detail panel.</summary>
    string GetRowDetailText(int row);

    // ── Aggregate row ───────────────────────────────────────────────

    /// <summary>Whether an aggregate (summary) row is configured.</summary>
    bool HasAggregateRow { get; }

    /// <summary>Where the aggregate row is positioned (Top or Bottom).</summary>
    AggregatePosition AggregatePos { get; }

    /// <summary>Gets the formatted aggregate value for the specified column, or empty string.</summary>
    string GetAggregateText(int col);

    /// <summary>Gets the height of the aggregate row.</summary>
    float GetAggregateRowHeight();

    // ── Frozen rows ─────────────────────────────────────────────────

    /// <summary>Number of data rows frozen (pinned) at the top of the scroll region.</summary>
    int FrozenRowCount { get; }

    // ── Undo / Redo ─────────────────────────────────────────────────

    /// <summary>Whether undo/redo is enabled for cell edits.</summary>
    bool IsUndoEnabled { get; }

    /// <summary>Gets the UndoStack for this grid, or null if undo is not enabled.</summary>
    UndoStack? GetUndoStack();

    /// <summary>Undoes the last cell edit. Returns true if an undo was performed.</summary>
    bool UndoEdit();

    /// <summary>Redoes the last undone edit. Returns true if a redo was performed.</summary>
    bool RedoEdit();

    // ── Clipboard ───────────────────────────────────────────────────

    /// <summary>Whether clipboard support (Ctrl+C/V/X) is enabled.</summary>
    bool IsClipboardEnabled { get; }

    /// <summary>Copies the selected cells/rows to the clipboard as tab-separated text.</summary>
    Task CopyCellsAsync();

    /// <summary>Cuts the selected cells (copy then clear). Returns true if cut was performed.</summary>
    Task<bool> CutCellsAsync();

    /// <summary>Pastes tab-separated text from clipboard into selected cell range.</summary>
    Task<bool> PasteCellsAsync();

    // ── Batch edit ──────────────────────────────────────────────────

    /// <summary>Whether batch editing of selected rows is enabled.</summary>
    bool IsBatchEditEnabled { get; }

    /// <summary>
    /// Applies a cell value change to all selected rows for the same column.
    /// The value is taken from the current edit cell.
    /// </summary>
    void ApplyBatchEdit(int col, string value);

    // ── Export ───────────────────────────────────────────────────────

    /// <summary>Whether export functionality is enabled.</summary>
    bool IsExportEnabled { get; }

    /// <summary>Generates a CSV string from the visible data.</summary>
    string ExportCsv(GridExportOptions? options);

    // ── Layout persistence ──────────────────────────────────────────

    /// <summary>Captures current column order, widths, visibility, and sort state.</summary>
    GridLayoutState SaveLayout();

    /// <summary>Whether a restored layout is pending application.</summary>
    bool HasPendingLayoutRestore { get; }

    /// <summary>Applies the pending restored layout state to runtime columns.</summary>
    void ApplyRestoredLayout();

    // ── Column chooser ──────────────────────────────────────────────

    /// <summary>Whether the column chooser dropdown is enabled.</summary>
    bool IsColumnChooserEnabled { get; }

    /// <summary>Whether the column chooser dropdown is currently open.</summary>
    bool IsColumnChooserOpen { get; }

    /// <summary>Toggles the column chooser dropdown open/closed.</summary>
    void ToggleColumnChooser();

    /// <summary>Whether the specified column is currently visible.</summary>
    bool GetColumnVisible(int col);

    /// <summary>Toggles visibility of the specified column.</summary>
    void ToggleColumnVisibility(int col);

    /// <summary>Number of currently visible columns.</summary>
    int VisibleColumnCount { get; }

    /// <summary>Absolute bounds of the column chooser dropdown, set by the painter.</summary>
    Rect ColumnChooserBounds { get; set; }

    /// <summary>Currently hovered item index in the column chooser dropdown (-1 = none).</summary>
    int ColumnChooserHoverIndex { get; set; }

    /// <summary>Absolute bounds of the column chooser button, set by the painter.</summary>
    Rect ColumnChooserButtonBounds { get; set; }

    // ── Validation ─────────────────────────────────────────────────────

    /// <summary>Whether the specified cell has a validation error.</summary>
    bool HasCellError(int row, int col);

    /// <summary>Gets the validation error message for the specified cell, or null if valid.</summary>
    string? GetCellErrorMessage(int row, int col);

    /// <summary>Currently hovered column index within data rows, or -1 if none.</summary>
    int HoveredColIndex { get; set; }

    /// <summary>Runs validation on the specified display row and caches results.</summary>
    void ValidateRow(int row);

    // ── Virtualization & Scroll ───────────────────────────────────────

    /// <summary>Current vertical scroll offset in pixels within the data area.</summary>
    float ScrollOffsetY { get; set; }

    /// <summary>Current horizontal scroll offset in pixels.</summary>
    float ScrollOffsetX { get; set; }

    /// <summary>The scrollbar, once the painter has drawn one.</summary>
    TabularScrollbar? Scrollbar { get; set; }

    /// <summary>The scrollbar along the bottom, once the painter has drawn one.</summary>
    TabularScrollbar? HorizontalScrollbar { get => null; set { } }

    /// <summary>Whether columns too wide to fit together are scrolled sideways instead of being squeezed.</summary>
    bool ScrollsSideways => false;

    /// <summary>The width of all columns, and the width there is for them, set with the column widths.</summary>
    void SetColumnExtent(float content, float viewport)
    {
    }

    /// <summary>Whether a double-click or Enter on a row does something.</summary>
    bool CanActivateRows => false;

    /// <summary>What a double-click or Enter on a display row does.</summary>
    void ActivateRow(int displayRow)
    {
    }

    /// <summary>Maximum vertical scroll offset (TotalContentHeight - ViewportHeight).</summary>
    float MaxScrollOffsetY { get; }

    /// <summary>Maximum horizontal scroll offset.</summary>
    float MaxScrollOffsetX { get; }

    /// <summary>Height of the visible data area (excluding header, filter, aggregate), set by the painter.</summary>
    float ViewportHeight { get; set; }

    /// <summary>Total height of all data content (rows + details + groups) for scroll range.</summary>
    float TotalContentHeight { get; }

    /// <summary>Number of extra rows to render above/below the viewport for smooth scrolling.</summary>
    int VirtualizationBufferRows { get; }

    /// <summary>Scrolls the viewport to ensure the given display row is visible.</summary>
    void ScrollIntoView(int displayRow);

    /// <summary>Maximum visible rows before the grid caps its height and scrolls internally, or null for unbounded.</summary>
    int? MaxVisibleRows { get; }
}

/// <summary>
/// A read-only, virtualized, sortable, filterable table for displaying
/// structured data. No inline editing. For editable grids, use
/// <see cref="DataGrid{T}"/>.
/// </summary>
/// <typeparam name="T">The row data type.</typeparam>
public sealed class DataTable<T> : Node, ITabularDataNode
{
    /// <summary>
    /// Creates a data table with the specified items and column definitions.
    /// </summary>
    /// <param name="items">The data source.</param>
    /// <param name="columns">Column definitions.</param>
    public DataTable(
        IReadOnlyList<T> items,
        IReadOnlyList<DataColumn<T>> columns)
    {
        Items = items;
        Columns = columns;
    }

    /// <summary>The data source.</summary>
    public IReadOnlyList<T> Items { get; }

    /// <summary>Column definitions.</summary>
    public IReadOnlyList<DataColumn<T>> Columns { get; }

    // ── Internal state ────────────────────────────────────────────────

    internal bool sortableEnabled;
    internal string? defaultSortColumn;
    internal SortDirection defaultSortDirection;
    internal Action<string, SortDirection>? onSortHandler;
    internal bool filterRowEnabled;
    internal Bindable<string>? globalFilterBinding;
    internal SelectionMode selectionModeValue;
    internal Bindable<T?>? selectedBinding;
    internal Action<T>? onSelectHandler;
    internal Func<T, IReadOnlyList<ContextMenuItem>>? rowContextMenuFactory;
    internal Func<T, IReadOnlyList<Node>>? rowActionsFactory;
    internal float? rowHeightValue;
    internal bool stripedEnabled;
    internal bool hoverHighlightEnabled;
    internal Node emptyStateNode = Node.Empty;

    // ── Sorting ───────────────────────────────────────────────────────

    /// <summary>Enables or disables column sorting.</summary>
    public DataTable<T> Sortable(bool enabled)
    {
        sortableEnabled = enabled;
        return this;
    }

    /// <summary>Sets the default sort column and direction.</summary>
    public DataTable<T> DefaultSort(string columnHeader, SortDirection direction)
    {
        defaultSortColumn = columnHeader;
        defaultSortDirection = direction;
        return this;
    }

    /// <summary>Callback for server-side sorting.</summary>
    public DataTable<T> OnSort(Action<string, SortDirection> onSort)
    {
        onSortHandler = onSort;
        return this;
    }

    // ── Filtering ─────────────────────────────────────────────────────

    /// <summary>Shows a filter input row below the header.</summary>
    public DataTable<T> FilterRow(bool enabled)
    {
        filterRowEnabled = enabled;
        return this;
    }

    /// <summary>Binds a global filter query that filters all text columns.</summary>
    public DataTable<T> GlobalFilter(Bindable<string> query)
    {
        globalFilterBinding = query;
        return this;
    }

    // ── Selection ─────────────────────────────────────────────────────

    /// <summary>Sets the row selection mode.</summary>
    public DataTable<T> SelectionMode(SelectionMode mode)
    {
        selectionModeValue = mode;
        return this;
    }

    /// <summary>
    /// Binds the selected item. The bound value is selected when the table paints, and the clicked
    /// item is pushed back through the binding. <c>null</c> means "nothing selected", which is
    /// why the parameter is <c>Bindable&lt;T?&gt;</c>: bind a nullable field without a <c>!</c>.
    /// </summary>
    public DataTable<T> Selected(Bindable<T?> selected)
    {
        selectedBinding = selected;
        return this;
    }

    /// <summary>Callback when the selection changes.</summary>
    public DataTable<T> OnSelect(Action<T> onSelect)
    {
        onSelectHandler = onSelect;
        return this;
    }

    // ── Row actions ───────────────────────────────────────────────────

    /// <summary>
    /// Gives every row a context menu, built by <paramref name="factory"/> for the row's item when
    /// the menu opens. Right-clicking a row selects it and opens the menu at the pointer; a
    /// right-click on a row that is already selected keeps the selection (so a multi-selection
    /// survives). With the table focused, the context-menu key or Shift+F10 opens the selected
    /// row's menu below the row, and <see cref="ShowContextMenu"/> opens it from the app's own
    /// shortcut. Right-clicks on the header, filter row, aggregate row or empty space open
    /// nothing. Return an empty list for an item that has no menu.
    /// </summary>
    public DataTable<T> RowContextMenu(Func<T, IReadOnlyList<ContextMenuItem>> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        rowContextMenuFactory = factory;
        return this;
    }

    /// <summary>
    /// Opens the <see cref="RowContextMenu"/> of the selected row, below the row (scrolling it into
    /// view first) — for an app that handles the shortcut itself. Keep a <see cref="NodeRef{T}"/>
    /// to the table to call it. Returns false when nothing is selected, no menu is configured, the
    /// row's menu is empty, or no window is running.
    /// </summary>
    public bool ShowContextMenu()
    {
        ITabularDataNode self = this;
        return InputDispatcher.Active?.OpenTabularContextMenu(self, self.SelectedRowIndex, pointer: null) == true;
    }

    bool ITabularDataNode.HasRowContextMenu => rowContextMenuFactory is not null;

    int ITabularDataNode.SelectedRowCount => selectedRows.Count;

    IReadOnlyList<ContextMenuItem> ITabularDataNode.GetRowContextMenu(int row)
    {
        if (rowContextMenuFactory is not { } factory || row < 0 || row >= Items.Count)
        {
            return [];
        }

        return factory(Items[MapRow(row)]) ?? [];
    }

    /// <summary>
    /// Gives every row inline action buttons, built by <paramref name="factory"/> for the row's
    /// item and shown right-aligned in a column after the last data column. The column is as wide
    /// as the widest of the first 50 rows' actions; the data columns share what is left. Each node
    /// in the list is one action — usually an <see cref="IconButton"/> (give it a
    /// <c>Tooltip</c> or <c>AccessibleLabel</c> so it has a name) or a <see cref="Button"/>.
    /// Clicking an action runs it without changing the selection. From the keyboard, with the
    /// table focused and a row selected, Right/Left move through the selected row's actions,
    /// Enter or Space runs the focused one, and Escape returns to the row. Return an empty list
    /// for an item that has no actions.
    /// </summary>
    public DataTable<T> RowActions(Func<T, IReadOnlyList<Node>> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        rowActionsFactory = factory;
        rowActions = new TabularRowActions<T>(factory, () => Items, MapRow);
        return this;
    }

    internal TabularRowActions? rowActions;

    TabularRowActions? ITabularDataNode.RowActionStrip => rowActions;

    // ── Appearance ────────────────────────────────────────────────────

    /// <summary>Sets fixed row height in logical pixels.</summary>
    public DataTable<T> RowHeight(float height)
    {
        rowHeightValue = height;
        return this;
    }

    /// <summary>Enables alternating row backgrounds.</summary>
    public DataTable<T> Striped(bool enabled)
    {
        stripedEnabled = enabled;
        return this;
    }

    /// <summary>Enables hover highlighting on rows.</summary>
    public DataTable<T> HoverHighlight(bool enabled)
    {
        hoverHighlightEnabled = enabled;
        return this;
    }

    /// <summary>Sets the empty state displayed when the table has no rows.</summary>
    public DataTable<T> EmptyState(Node emptyState)
    {
        emptyStateNode = emptyState;
        return this;
    }

    // ── Runtime interaction state ────────────────────────────────────

    internal int sortColumnIdx = -1;
    internal SortDirection currentSortDirection;
    internal int selectedRowIdx = -1;
    internal int hoveredRowIdx = -1;
    internal int[]? sortedIndices;
    internal RowRangeSet selectedRows = new();
    internal int anchorRow = -1;
    internal int visibleRowCount;

    // ── ITabularDataNode implementation ───────────────────────────────

    private int MapRow(int displayRow) => sortedIndices != null ? sortedIndices[displayRow] : displayRow;

    int ITabularDataNode.RowCount => Items.Count;
    int ITabularDataNode.ColumnCount => Columns.Count;
    string ITabularDataNode.GetColumnHeader(int col) => Columns[col].Header;
    bool ITabularDataNode.IsStriped => stripedEnabled;
    float ITabularDataNode.GetRowHeight() => rowHeightValue ?? 36f;

    bool ITabularDataNode.IsBoolColumn(int col) => Columns[col].boolAccessor != null;

    bool ITabularDataNode.GetBoolValue(int row, int col)
    {
        var accessor = Columns[col].boolAccessor;
        return accessor != null && accessor(Items[MapRow(row)]);
    }

    bool ITabularDataNode.IsCustomColumn(int col) => Columns[col].customRenderer != null;

    Node? ITabularDataNode.GetCustomCellNode(int row, int col)
    {
        var renderer = Columns[col].customRenderer;
        if (renderer is null)
        {
            return null;
        }
        return renderer(Items[MapRow(row)]);
    }

    bool ITabularDataNode.IsSortable => sortableEnabled;

    bool ITabularDataNode.IsColumnSortable(int col)
    {
        return sortableEnabled && (Columns[col].sortableValue ?? true);
    }

    int ITabularDataNode.SortColumnIndex => sortColumnIdx;
    SortDirection ITabularDataNode.SortDirectionValue => currentSortDirection;
    int ITabularDataNode.SelectedRowIndex => selectedRowIdx;

    bool ITabularDataNode.IsRowSelected(int row) => selectedRows.Contains(row);

    int ITabularDataNode.HoveredRowIndex
    {
        get => hoveredRowIdx;
        set => hoveredRowIdx = value;
    }

    bool ITabularDataNode.IsHoverHighlightEnabled => hoverHighlightEnabled;

    int ITabularDataNode.VisibleRowCount
    {
        get => visibleRowCount;
        set => visibleRowCount = value;
    }

    Rect ITabularDataNode.AbsoluteBounds { get; set; }

    // DataTable is read-only — editing stubs return false/no-op
    bool ITabularDataNode.IsColumnEditable(int col) => false;
    bool ITabularDataNode.IsEditing => false;
    int ITabularDataNode.EditingRow => -1;
    int ITabularDataNode.EditingCol => -1;
    string ITabularDataNode.EditBuffer => "";
    int ITabularDataNode.EditCursorPos { get => 0; set { } }
    GridEditMode ITabularDataNode.EditModeValue => GridEditMode.ClickToEdit;
    bool ITabularDataNode.BeginEdit(int row, int col) => false;
    bool ITabularDataNode.CommitEdit() => false;
    void ITabularDataNode.CancelEdit() { }
    void ITabularDataNode.HandleEditChar(char ch) { }
    void ITabularDataNode.HandleEditKey(Key key) { }
    void ITabularDataNode.ToggleBool(int row, int col) { }

    // ── Overlay no-ops (DataTable is read-only) ───────────────────────

    bool ITabularDataNode.IsSelectColumn(int col) => false;
    bool ITabularDataNode.IsDateColumn(int col) => false;
    IReadOnlyList<object>? ITabularDataNode.GetSelectOptions(int col) => null;
    bool ITabularDataNode.IsSelectDropdownOpen => false;
    int ITabularDataNode.SelectDropdownRow => -1;
    int ITabularDataNode.SelectDropdownCol => -1;
    int ITabularDataNode.SelectDropdownHoverIndex { get => -1; set { } }
    Rect ITabularDataNode.SelectDropdownBounds { get => default; set { } }
    Rect ITabularDataNode.SelectDropdownCellBounds { get => default; set { } }
    void ITabularDataNode.OpenSelectDropdown(int row, int col) { }
    void ITabularDataNode.CommitSelectOption(int index) { }
    void ITabularDataNode.CloseSelectDropdown() { }
    bool ITabularDataNode.IsDatePopupOpen => false;
    int ITabularDataNode.DatePopupRow => -1;
    int ITabularDataNode.DatePopupCol => -1;
    Rect ITabularDataNode.DatePopupCellBounds { get => default; set { } }
    DatePicker? ITabularDataNode.DatePopupPicker => null;
    void ITabularDataNode.OpenDatePopup(int row, int col) { }
    void ITabularDataNode.CommitDateValue(DateOnly date) { }
    void ITabularDataNode.CloseDatePopup() { }
    void ITabularDataNode.CloseOverlay() { }

    // ── Column resize / reorder / pin (no-op defaults for read-only DataTable) ──

    bool ITabularDataNode.IsResizingEnabled => false;
    bool ITabularDataNode.IsReorderingEnabled => false;
    int ITabularDataNode.ResizingColumnIndex { get; set; } = -1;
    float ITabularDataNode.ResizeStartWidth { get; set; }
    float ITabularDataNode.ResizeStartMouseX { get; set; }
    /// <summary>
    /// Resizable unless the column opted out, matching <see cref="DataGrid{T}"/> and the
    /// documented default. This returned a hard <c>false</c> until CONTROLS-003, so
    /// <c>Resizable(true)</c> was stored and never consulted and no DataTable column could be
    /// dragged.
    /// </summary>
    bool ITabularDataNode.IsColumnResizable(int col)
    {
        if ((uint)col >= (uint)Columns.Count)
        {
            return false;
        }

        return Columns[col].resizableValue != false;
    }

    void ITabularDataNode.SetColumnWidth(int col, float width)
    {
        if ((uint)col >= (uint)Columns.Count)
        {
            return;
        }

        if (columnWidthOverrides is null || columnWidthOverrides.Length != Columns.Count)
        {
            columnWidthOverrides = new float?[Columns.Count];
        }

        var column = Columns[col];
        columnWidthOverrides[col] = TabularColumnWidths.Clamp(
            width,
            new ColumnSizing(
                Fixed: null,
                Override: null,
                Min: column.minWidthValue ?? TabularColumnWidths.MinimumResizeWidth,
                Max: column.maxWidthValue,
                Visible: true));
    }
    int ITabularDataNode.ReorderDragIndex { get; set; } = -1;
    int ITabularDataNode.ReorderDropIndex { get; set; } = -1;
    float ITabularDataNode.ReorderDragX { get; set; }
    float ITabularDataNode.ReorderDragWidth { get; set; }
    float ITabularDataNode.ReorderHeaderY { get; set; }
    float ITabularDataNode.ReorderHeaderHeight { get; set; }
    void ITabularDataNode.ReorderColumn(int fromIndex, int toIndex) { }
    ColumnPin? ITabularDataNode.GetColumnPin(int col) => null;
    bool ITabularDataNode.HasLeftPinnedColumns => false;
    bool ITabularDataNode.HasRightPinnedColumns => false;
    int ITabularDataNode.HoveredHeaderCol { get; set; } = -1;
    bool ITabularDataNode.IsNearColumnBorder { get; set; }

    // ── Grouping no-ops (DataTable does not support grouping) ─────────

    bool ITabularDataNode.IsGrouped => false;
    int ITabularDataNode.GroupCount => 0;
    string ITabularDataNode.GetGroupKey(int groupIndex) => "";
    int ITabularDataNode.GetGroupRowCount(int groupIndex) => 0;
    bool ITabularDataNode.IsGroupCollapsed(int groupIndex) => false;
    int ITabularDataNode.GetGroupDataRowIndex(int groupIndex, int rowInGroup) => rowInGroup;
    void ITabularDataNode.ToggleGroupCollapse(int groupIndex) { }

    // ── Filtering no-ops ─────────────────────────────────────────────
    bool ITabularDataNode.HasFilterRow => filterRowEnabled;
    string ITabularDataNode.GetColumnFilter(int col) => "";
    void ITabularDataNode.SetColumnFilter(int col, string value) { }
    int ITabularDataNode.ActiveFilterCol { get => -1; set { } }
    int ITabularDataNode.FilterCursorPos { get => 0; set { } }
    int ITabularDataNode.FilteredRowCount => Items.Count;
    bool ITabularDataNode.HasActiveFilter => false;
    string ITabularDataNode.GlobalFilterText => globalFilterBinding?.Value ?? "";

    // ── Row detail no-ops (DataTable is read-only, no detail expansion) ──
    bool ITabularDataNode.HasRowDetail => false;
    bool ITabularDataNode.IsRowExpanded(int row) => false;
    float ITabularDataNode.GetRowDetailHeight(int row) => 0f;
    void ITabularDataNode.ToggleRowDetail(int row) { }
    RowDetailMode ITabularDataNode.RowDetailModeValue => RowDetailMode.Single;
    string ITabularDataNode.GetRowDetailText(int row) => "";

    // ── Aggregate / frozen row no-ops ───────────────────────────────
    bool ITabularDataNode.HasAggregateRow => false;
    AggregatePosition ITabularDataNode.AggregatePos => AggregatePosition.Bottom;
    string ITabularDataNode.GetAggregateText(int col) => "";
    float ITabularDataNode.GetAggregateRowHeight() => 0f;
    int ITabularDataNode.FrozenRowCount => 0;

    // ── Undo / clipboard / batch no-ops (DataTable is read-only) ────
    bool ITabularDataNode.IsUndoEnabled => false;
    UndoStack? ITabularDataNode.GetUndoStack() => null;
    bool ITabularDataNode.UndoEdit() => false;
    bool ITabularDataNode.RedoEdit() => false;
    bool ITabularDataNode.IsClipboardEnabled => false;
    Task ITabularDataNode.CopyCellsAsync() => Task.CompletedTask;
    Task<bool> ITabularDataNode.CutCellsAsync() => Task.FromResult(false);
    Task<bool> ITabularDataNode.PasteCellsAsync() => Task.FromResult(false);
    bool ITabularDataNode.IsBatchEditEnabled => false;
    void ITabularDataNode.ApplyBatchEdit(int col, string value) { }

    // ── Export / layout / column chooser no-ops ──────────────────────
    bool ITabularDataNode.IsExportEnabled => false;
    string ITabularDataNode.ExportCsv(GridExportOptions? options) => "";
    GridLayoutState ITabularDataNode.SaveLayout() => new()
    {
        ColumnOrder = [],
        ColumnVisibility = new Dictionary<string, bool>(),
        ColumnWidths = new Dictionary<string, float>(),
    };
    bool ITabularDataNode.HasPendingLayoutRestore => false;
    void ITabularDataNode.ApplyRestoredLayout() { }
    bool ITabularDataNode.IsColumnChooserEnabled => false;
    bool ITabularDataNode.IsColumnChooserOpen => false;
    void ITabularDataNode.ToggleColumnChooser() { }
    bool ITabularDataNode.GetColumnVisible(int col) => true;
    void ITabularDataNode.ToggleColumnVisibility(int col) { }
    int ITabularDataNode.VisibleColumnCount => Columns.Count;
    Rect ITabularDataNode.ColumnChooserBounds { get => default; set { } }
    int ITabularDataNode.ColumnChooserHoverIndex { get => -1; set { } }
    Rect ITabularDataNode.ColumnChooserButtonBounds { get => default; set { } }

    // ── Validation no-ops (DataTable is read-only, no validation) ────
    bool ITabularDataNode.HasCellError(int row, int col) => false;
    string? ITabularDataNode.GetCellErrorMessage(int row, int col) => null;
    int ITabularDataNode.HoveredColIndex { get => -1; set { } }
    void ITabularDataNode.ValidateRow(int row) { }

    // ── Virtualization & scroll ───────────────────────────────────────
    //
    // These were all no-op stubs, so a DataTable taller than its box simply clipped the rows
    // past the bottom edge: no scrollbar, and the wheel did nothing because InputDispatcher
    // gates wheel handling on MaxScrollOffsetY > 0. The painter's tabular path is shared with
    // DataGrid and already sets ViewportHeight, clamps the offset, computes the visible row
    // window from VirtualizationBufferRows and draws the scrollbar — it only ever needed these
    // to return real values.

    internal float scrollOffsetY;
    internal float viewportHeight;
    internal int virtualizationBufferRows = 10;

    float ITabularDataNode.ScrollOffsetY
    {
        get => scrollOffsetY;
        set => scrollOffsetY = Math.Clamp(value, 0f, ((ITabularDataNode)this).MaxScrollOffsetY);
    }

    TabularScrollbar? ITabularDataNode.Scrollbar { get; set; }

    float ITabularDataNode.MaxScrollOffsetY =>
        Math.Max(0f, ((ITabularDataNode)this).TotalContentHeight - viewportHeight);

    float ITabularDataNode.ViewportHeight
    {
        get => viewportHeight;
        set => viewportHeight = value;
    }

    float ITabularDataNode.TotalContentHeight =>
        Items.Count * ((ITabularDataNode)this).GetRowHeight();

    int ITabularDataNode.VirtualizationBufferRows => virtualizationBufferRows;

    /// <summary>
    /// Brings a row fully into view, scrolling the minimum distance. Keyboard selection relies on
    /// this: without it, arrowing past the bottom of the viewport moved a selection the user
    /// could no longer see.
    /// </summary>
    void ITabularDataNode.ScrollIntoView(int displayRow)
    {
        var self = (ITabularDataNode)this;
        float rowHeight = self.GetRowHeight();
        float rowTop = displayRow * rowHeight;
        float rowBottom = rowTop + rowHeight;

        if (rowTop < scrollOffsetY)
        {
            self.ScrollOffsetY = rowTop;
        }
        else if (rowBottom > scrollOffsetY + viewportHeight)
        {
            self.ScrollOffsetY = rowBottom - viewportHeight;
        }
    }

    // Horizontal scrolling is not offered: columns are resolved to fit the available width
    // (see TabularColumnWidths), so there is nothing to pan to. DataGrid reports the same.
    float ITabularDataNode.ScrollOffsetX { get => 0; set { } }
    float ITabularDataNode.MaxScrollOffsetX => 0;
    int? ITabularDataNode.MaxVisibleRows => null;

    void ITabularDataNode.ApplySort(int col, bool isAdding)
    {
        if (!sortableEnabled)
        {
            return;
        }

        if (sortColumnIdx == col)
        {
            currentSortDirection = currentSortDirection == SortDirection.Ascending
                ? SortDirection.Descending
                : SortDirection.Ascending;
        }
        else
        {
            sortColumnIdx = col;
            currentSortDirection = SortDirection.Ascending;
        }

        RebuildSortedIndices();

        selectedRowIdx = -1;
        selectedRows.Clear();
        anchorRow = -1;
        onSortHandler?.Invoke(Columns[col].Header, currentSortDirection);
    }

    /// <summary>
    /// Rebuilds the display order for the current sort column and direction, without toggling
    /// the direction the way <see cref="ITabularDataNode.ApplySort"/> does. Separate so a sort
    /// restored across a re-render lands in the same order it was in, rather than flipping.
    /// </summary>
    private void RebuildSortedIndices()
    {
        if ((uint)sortColumnIdx >= (uint)Columns.Count)
        {
            sortedIndices = null;
            return;
        }

        int count = Items.Count;
        var indices = new int[count];
        for (int i = 0; i < count; i++)
        {
            indices[i] = i;
        }

        var column = Columns[sortColumnIdx];
        Array.Sort(indices, (a, b) =>
        {
            string textA = GetSortKey(Items[a], column);
            string textB = GetSortKey(Items[b], column);
            int cmp = string.Compare(textA, textB, StringComparison.OrdinalIgnoreCase);
            return currentSortDirection == SortDirection.Ascending ? cmp : -cmp;
        });

        sortedIndices = indices;
    }

    private static string GetSortKey(T item, DataColumn<T> column)
    {
        if (column.textAccessor != null)
        {
            return column.textAccessor(item);
        }
        if (column.numberAccessor != null)
        {
            return column.numberAccessor(item)?.ToString() ?? "";
        }
        if (column.dateAccessor != null)
        {
            return column.dateAccessor(item)?.ToString() ?? "";
        }
        if (column.boolAccessor != null)
        {
            return column.boolAccessor(item) ? "1" : "0";
        }
        if (column.enumAccessor != null)
        {
            return column.enumAccessor(item)?.ToString() ?? "";
        }
        return "";
    }

    void ITabularDataNode.SelectRow(int row, bool ctrl, bool shift)
    {
        if (row < 0 || row >= Items.Count)
        {
            return;
        }

        if (shift && anchorRow >= 0)
        {
            // Range select from anchor to row
            selectedRows.Clear();
            int lo = Math.Min(anchorRow, row);
            int hi = Math.Max(anchorRow, row);
            for (int i = lo; i <= hi; i++)
            {
                selectedRows.Add(i);
            }
            selectedRowIdx = row;
        }
        else if (ctrl)
        {
            // Toggle this row in selection
            if (!selectedRows.Add(row))
            {
                selectedRows.Remove(row);
            }
            selectedRowIdx = row;
            anchorRow = row;
        }
        else
        {
            // Single select — clear others
            selectedRows.Clear();
            selectedRows.Add(row);
            selectedRowIdx = row;
            anchorRow = row;
        }

        int dataRow = MapRow(row);
        if (dataRow >= 0 && dataRow < Items.Count)
        {
            T item = Items[dataRow];
            // Push the selection out through the binding as well as the event, so a caller holding
            // Bind(selected, v => selected = v) sees it the way they would on any other control.
            // Before CONTROLS-008 the binding was accepted and never touched in either direction.
            if (selectedBinding is { } binding)
            {
                binding.OnChange(item);
            }

            onSelectHandler?.Invoke(item);
        }
    }

    /// <summary>
    /// Makes the bound value the selection. Called by the painter before rows are drawn, so a
    /// selection set in code shows up without a click — <c>Selected(Bind(...))</c> used to be
    /// stored and never read (CONTROLS-008). Compares against the primary selected item only, so
    /// a multi-selection the user built by Ctrl-clicking is left alone as long as its anchor
    /// still matches the binding.
    /// </summary>
    void ITabularDataNode.SyncSelectionFromBinding()
    {
        if (selectedBinding is not { } binding)
        {
            return;
        }

        T? wanted = binding.Value;
        if (wanted is null)
        {
            if (selectedRowIdx >= 0)
            {
                selectedRows.Clear();
                selectedRowIdx = -1;
                anchorRow = -1;
            }

            return;
        }

        int dataIndex = IndexOfItem(wanted);
        if (dataIndex < 0)
        {
            // Bound to something not in the list — nothing sensible to show; leave what is there.
            return;
        }

        int displayRow = DisplayRowOf(dataIndex);
        if (displayRow < 0 || displayRow == selectedRowIdx)
        {
            return;
        }

        selectedRows.Clear();
        selectedRows.Add(displayRow);
        selectedRowIdx = displayRow;
        anchorRow = displayRow;
    }

    private int IndexOfItem(T item)
    {
        var comparer = EqualityComparer<T>.Default;
        for (int i = 0; i < Items.Count; i++)
        {
            T candidate = Items[i];
            if (ReferenceEquals(candidate, item) || comparer.Equals(candidate, item))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Inverse of <see cref="MapRow"/>: the display row currently showing a data index.</summary>
    private int DisplayRowOf(int dataIndex)
    {
        if (sortedIndices is null)
        {
            return dataIndex;
        }

        return Array.IndexOf(sortedIndices, dataIndex);
    }

    void ITabularDataNode.MoveSelection(int delta)
    {
        SelectForNavigation(TabularNavigation.Step(this, selectedRowIdx, delta));
    }

    void ITabularDataNode.SelectFirst()
    {
        SelectForNavigation(TabularNavigation.First(this));
    }

    void ITabularDataNode.SelectLast()
    {
        SelectForNavigation(TabularNavigation.Last(this));
    }

    /// <summary>
    /// Makes <paramref name="row"/> the single selection unless it already is, so a key that
    /// cannot move (Down on the last row) does not fire <c>OnSelect</c> again.
    /// </summary>
    private void SelectForNavigation(int row)
    {
        if (row < 0 || (row == selectedRowIdx && selectedRows.Count == 1))
        {
            return;
        }

        ((ITabularDataNode)this).SelectRow(row, false, false);
    }

    ColumnAlignment ITabularDataNode.GetColumnAlignment(int col)
    {
        return Columns[col].alignValue ?? ColumnAlignment.Left;
    }

    float ITabularDataNode.GetColumnWidth(int col, float availableWidth) =>
        TabularColumnWidths.Resolve(this, col, availableWidth);

    ColumnSizing ITabularDataNode.GetColumnSizing(int col)
    {
        if ((uint)col >= (uint)Columns.Count)
        {
            // default(ColumnSizing).Visible is false, which resolves to zero width.
            return default;
        }

        var column = Columns[col];
        return new ColumnSizing(
            Fixed: column.widthValue,
            Override: WidthOverride(col),
            Min: column.minWidthValue,
            Max: column.maxWidthValue,
            Visible: true,
            Auto: column.widthStrategy == DataColumnWidth.Auto,
            Measured: AutoWidth(col));
    }

    internal float?[]? autoColumnWidths;

    float?[]? ITabularDataNode.AutoColumnWidths
    {
        get => autoColumnWidths;
        set => autoColumnWidths = value;
    }

    bool ITabularDataNode.HasAutoColumns
    {
        get
        {
            for (int c = 0; c < Columns.Count; c++)
            {
                if (Columns[c].widthStrategy == DataColumnWidth.Auto)
                {
                    return true;
                }
            }

            return false;
        }
    }

    private float? AutoWidth(int col)
    {
        var widths = autoColumnWidths;
        if (widths is null || widths.Length != Columns.Count)
        {
            return null;
        }

        return widths[col];
    }

    /// <summary>
    /// Widths the user dragged, or null. Sized to the column count and dropped when the column
    /// set changes, so an override can never be read against a different column.
    /// </summary>
    internal float?[]? columnWidthOverrides;

    float?[]? ITabularDataNode.ColumnWidthOverrides
    {
        get => columnWidthOverrides;
        set => columnWidthOverrides = value;
    }

    private float? WidthOverride(int col)
    {
        var overrides = columnWidthOverrides;
        if (overrides is null || overrides.Length != Columns.Count)
        {
            return null;
        }

        return overrides[col];
    }

    TabularInteractionState ITabularDataNode.CaptureInteractionState() =>
        new(
            SortColumnIndex: sortColumnIdx,
            SortDirection: currentSortDirection,
            SelectedRowIndex: selectedRowIdx,
            AnchorRow: anchorRow,
            SelectedRows: selectedRows.Count > 0 ? new RowRangeSet(selectedRows) : null,
            ScrollOffsetY: scrollOffsetY,
            ScrollOffsetX: 0f);

    void ITabularDataNode.RestoreInteractionState(TabularInteractionState state)
    {
        int rowCount = Items.Count;

        // The replacement node may be showing fewer rows than the one that held the selection —
        // a filter tightened, a row was removed — so every index is clamped or dropped rather
        // than restored blindly.
        if (state.SortColumnIndex >= 0 && state.SortColumnIndex < Columns.Count)
        {
            sortColumnIdx = state.SortColumnIndex;
            currentSortDirection = state.SortDirection;
            RebuildSortedIndices();
        }

        selectedRowIdx = state.SelectedRowIndex < rowCount ? state.SelectedRowIndex : -1;
        anchorRow = state.AnchorRow < rowCount ? state.AnchorRow : -1;

        selectedRows.Clear();
        if (state.SelectedRows is { } rows)
        {
            selectedRows.CopyFrom(rows, rowCount);
        }

        // Restored raw rather than through the clamping setter: the replacement node has not been
        // painted yet, so its viewportHeight is still 0 and MaxScrollOffsetY would clamp any
        // offset to zero, snapping the table back to the top on every re-render. The painter
        // clamps it on the next frame, once the viewport is known.
        scrollOffsetY = Math.Max(0f, state.ScrollOffsetY);
    }

    string ITabularDataNode.GetCellText(int row, int col)
    {
        int dataRow = MapRow(row);
        int colCount = Columns.Count;

        var cache = cellTextCache;
        if (cache == null || !cache.Fits(Items.Count, colCount))
        {
            cache = new CellTextCache(Items.Count, colCount);
            cellTextCache = cache;
        }

        if (cache.Get(row, dataRow, col) is { } hit)
        {
            return hit;
        }

        var item = Items[dataRow];
        var column = Columns[col];
        string text;

        if (column.textAccessor != null)
        {
            text = column.textAccessor(item);
        }
        else if (column.numberAccessor != null)
        {
            var val = column.numberAccessor(item);
            text = column.formatString != null
                ? string.Format(column.ComposedFormat, val)
                : val?.ToString() ?? "";
        }
        else if (column.dateAccessor != null)
        {
            var val = column.dateAccessor(item);
            text = column.formatString != null
                ? string.Format(column.ComposedFormat, val)
                : val?.ToString() ?? "";
        }
        else if (column.boolAccessor != null)
        {
            text = column.boolAccessor(item) ? "✓" : "✗";
        }
        else if (column.enumAccessor != null)
        {
            text = column.enumAccessor(item)?.ToString() ?? "";
        }
        else
        {
            text = "";
        }

        cache.Set(row, dataRow, col, text);
        return text;
    }

    /// <summary>
    /// Backing cell text cache. Populated lazily in GetCellText;
    /// transferred across re-renders by the reconciler when Items reference
    /// is unchanged.
    /// </summary>
    internal CellTextCache? cellTextCache;

    CellTextCache? ITabularDataNode.CellTextCache
    {
        get => cellTextCache;
        set => cellTextCache = value;
    }

    object? ITabularDataNode.CellTextCacheKey => Items;

    /// <summary>
    /// Invalidates the entire cell text cache. Call this after mutating
    /// properties on row items that would change their displayed text,
    /// since Cascade does not use INotifyPropertyChanged.
    /// </summary>
    public void InvalidateCellCache()
    {
        cellTextCache?.Clear();
    }

    /// <summary>
    /// Invalidates cached text for all cells in a single data-row (the index
    /// into the underlying Items list, not the display row).
    /// </summary>
    /// <param name="dataRow">Index into <see cref="Items"/>.</param>
    public void InvalidateCellCache(int dataRow)
    {
        cellTextCache?.ClearRow(dataRow);
    }
}

/// <summary>
/// A column definition for <see cref="DataTable{T}"/>.
/// </summary>
/// <typeparam name="T">The row data type.</typeparam>
public sealed class DataColumn<T>
{
    private DataColumn(string header)
    {
        Header = header;
    }

    /// <summary>Column header text.</summary>
    public string Header { get; }

    // ── Internal state ────────────────────────────────────────────────

    internal Func<T, string>? textAccessor;
    internal Func<T, object>? numberAccessor;
    internal Func<T, object>? dateAccessor;
    internal Func<T, bool>? boolAccessor;
    internal Func<T, object>? enumAccessor;
    internal Func<T, Node>? customRenderer;
    internal Func<object, Node>? enumRenderer;
    internal string? formatString;
    // Cached "{0:format}" template, built lazily once per column. Avoids
    // allocating a fresh interpolation string on every GetCellText call.
    private string? composedFormat;
    internal string ComposedFormat => composedFormat ??= formatString is null
        ? "{0}"
        : string.Concat("{0:", formatString, "}");
    internal float? widthValue;
    internal DataColumnWidth? widthStrategy;
    internal float? minWidthValue;
    internal float? maxWidthValue;
    internal bool? sortableValue;
    internal bool? resizableValue;
    internal ColumnPin? pinValue;
    internal ColumnAlignment? alignValue;
    internal ColumnAlignment? headerAlignValue;
    internal Func<T, string>? tooltipFactory;

    /// <summary>Creates a text column (left-aligned).</summary>
    public static DataColumn<T> Text(string header, Func<T, string> accessor, float? width = null)
    {
        return new DataColumn<T>(header)
        {
            textAccessor = accessor,
            widthValue = width,
            alignValue = ColumnAlignment.Left,
        };
    }

    /// <summary>Creates a numeric column (right-aligned).</summary>
    public static DataColumn<T> Number(string header, Func<T, object> accessor, string? format = null, float? width = null)
    {
        return new DataColumn<T>(header)
        {
            numberAccessor = accessor,
            formatString = format,
            widthValue = width,
            alignValue = ColumnAlignment.Right,
        };
    }

    /// <summary>Creates a date column.</summary>
    public static DataColumn<T> Date(string header, Func<T, object> accessor, string? format = null, float? width = null)
    {
        return new DataColumn<T>(header)
        {
            dateAccessor = accessor,
            formatString = format,
            widthValue = width,
        };
    }

    /// <summary>Creates a boolean column (read-only checkbox).</summary>
    public static DataColumn<T> Bool(string header, Func<T, bool> accessor, float? width = null)
    {
        return new DataColumn<T>(header)
        {
            boolAccessor = accessor,
            widthValue = width,
            alignValue = ColumnAlignment.Center,
        };
    }

    /// <summary>Creates an enum column with optional custom rendering.</summary>
    public static DataColumn<T> Enum(string header, Func<T, object> accessor, float? width = null, Func<object, Node>? render = null)
    {
        return new DataColumn<T>(header)
        {
            enumAccessor = accessor,
            widthValue = width,
            enumRenderer = render,
        };
    }

    /// <summary>Creates a custom column with arbitrary node rendering.</summary>
    public static DataColumn<T> Custom(string header, Func<T, Node> render)
    {
        return new DataColumn<T>(header)
        {
            customRenderer = render,
        };
    }

    // ── Column options (fluent) ───────────────────────────────────────

    /// <summary>Sets fixed column width in logical pixels.</summary>
    public DataColumn<T> Width(float width)
    {
        widthValue = width;
        widthStrategy = null;
        return this;
    }

    /// <summary>Sets column width strategy (Fill or Auto).</summary>
    public DataColumn<T> Width(DataColumnWidth width)
    {
        widthStrategy = width;
        widthValue = null;
        return this;
    }

    /// <summary>Sets minimum column width.</summary>
    public DataColumn<T> MinWidth(float minWidth)
    {
        minWidthValue = minWidth;
        return this;
    }

    /// <summary>Sets maximum column width.</summary>
    public DataColumn<T> MaxWidth(float maxWidth)
    {
        maxWidthValue = maxWidth;
        return this;
    }

    /// <summary>Enables or disables sorting on this column.</summary>
    public DataColumn<T> Sortable(bool enabled)
    {
        sortableValue = enabled;
        return this;
    }

    /// <summary>Enables or disables column resizing.</summary>
    public DataColumn<T> Resizable(bool enabled)
    {
        resizableValue = enabled;
        return this;
    }

    /// <summary>Pins (freezes) the column to the left or right edge.</summary>
    public DataColumn<T> Pinned(ColumnPin pin)
    {
        pinValue = pin;
        return this;
    }

    /// <summary>Sets cell content alignment.</summary>
    public DataColumn<T> Align(ColumnAlignment alignment)
    {
        alignValue = alignment;
        return this;
    }

    /// <summary>Sets header text alignment.</summary>
    public DataColumn<T> HeaderAlign(ColumnAlignment alignment)
    {
        headerAlignValue = alignment;
        return this;
    }

    /// <summary>Sets a per-cell tooltip.</summary>
    public DataColumn<T> Tooltip(Func<T, string> tooltipFactory)
    {
        this.tooltipFactory = tooltipFactory;
        return this;
    }
}

/// <summary>
/// Column width strategy for data tables.
/// </summary>
public enum DataColumnWidth
{
    /// <summary>Takes remaining space — one fill column per table.</summary>
    Fill,

    /// <summary>Sized to content by sampling visible rows.</summary>
    Auto
}

/// <summary>
/// Column pin position for frozen columns.
/// </summary>
public enum ColumnPin
{
    /// <summary>Pinned to the left edge.</summary>
    Left,

    /// <summary>Pinned to the right edge.</summary>
    Right
}

/// <summary>
/// Column content alignment.
/// </summary>
public enum ColumnAlignment
{
    /// <summary>Left-aligned content.</summary>
    Left,

    /// <summary>Center-aligned content.</summary>
    Center,

    /// <summary>Right-aligned content.</summary>
    Right
}

/// <summary>
/// Sort direction for table columns.
/// </summary>
public enum SortDirection
{
    /// <summary>Ascending (A→Z, 0→9).</summary>
    Ascending,

    /// <summary>Descending (Z→A, 9→0).</summary>
    Descending
}
