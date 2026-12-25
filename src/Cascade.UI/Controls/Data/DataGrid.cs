namespace Cascade.UI;

/// <summary>
/// Editable, virtualized data grid with cell editing, row add/delete, clipboard
/// support, cell-level selection, undo/redo, batch editing, export, and
/// validation. Extends <see cref="DataTable{T}"/> concepts with inline editing
/// capabilities.
/// </summary>
/// <typeparam name="T">The row data type.</typeparam>
public sealed partial class DataGrid<T> : Node, ITabularDataNode, ITabularCellGrid
{
    /// <summary>
    /// Creates an editable data grid.
    /// </summary>
    /// <param name="items">Two-way binding to the data source.</param>
    /// <param name="columns">Column definitions.</param>
    public DataGrid(
        Bindable<IReadOnlyList<T>> items,
        IReadOnlyList<DataGridColumn<T>> columns)
    {
        Items = items;
        declaredColumns = [.. columns];
        this.columns = [.. columns];
    }

    /// <summary>Two-way binding to the data source.</summary>
    public Bindable<IReadOnlyList<T>> Items { get; }

    /// <summary>Column definitions, in the order they are shown in.</summary>
    public IReadOnlyList<DataGridColumn<T>> Columns
    {
        get
        {
            EnsureArranged();
            return columns;
        }
    }

    // ── Internal state ────────────────────────────────────────────────

    internal GridEditMode editModeValue;
    internal CellSelectionMode cellSelectionModeValue;
    internal Func<T>? addRowFactory;
    internal RowAddPosition addRowPosition;
    internal Func<T, bool>? canDeletePredicate;
    internal Action<T>? onDeleteHandler;
    internal Func<T, bool>? canDuplicatePredicate;
    internal Func<T, T>? cloneFactory;
    internal Action<T>? onChangeHandler;
    internal bool reorderableEnabled;
    internal Action<int, int>? onReorderHandler;
    internal bool undoEnabledValue;
    internal int undoDepthValue = 100;
    internal bool batchEditEnabled;
    /// <summary>
    /// The smallest selection an inline batch edit asks about before it writes every row (see
    /// <see cref="BatchEditConfirmation(bool)"/>); <see cref="int.MaxValue"/> means never ask.
    /// </summary>
    internal int batchEditConfirmFromRows = 2;
    internal Func<IReadOnlyList<T>, IReadOnlyList<ContextMenuItem>>? batchActionsFactory;
    internal bool columnReorderingEnabled;
    internal bool columnChooserEnabled;
    internal string[]? columnOrderValue;
    internal IReadOnlyDictionary<string, bool>? columnVisibilityMap;
    internal Func<T, Node>? rowDetailRenderer;
    internal RowDetailMode rowDetailModeValue;
    internal bool sortableEnabled;
    internal bool filterRowEnabled;
    internal Bindable<string>? globalFilterBinding;
    internal Func<T, object>? groupKeySelector;
    internal Func<object, IReadOnlyList<T>, Node>? groupHeaderRenderer;
    internal GroupOrder groupOrderValue;
    internal bool groupsCollapsedByDefaultFlag;
    internal Func<object, bool>? groupsCollapsedPredicate;
    internal AggregatePosition? aggregatePosition;
    internal IReadOnlyList<ColumnAggregate<T>>? aggregates;
    internal bool isExportEnabled;
    internal bool clipboardEnabled = true;
    internal Func<T, ValidationResult>? rowValidator;
    internal int frozenRowCount;
    internal int virtualizationBufferRows = 10;
    internal int virtualizationBufferColumns = 5;
    internal int? maxVisibleRows;
    internal GridLayoutState? restoredLayout;
    internal float? rowHeightValue;
    internal bool stripedEnabled;
    internal Node emptyStateNode = Node.Empty;
    private Func<T, string>? itemAccessibleName;
    internal Func<T, IReadOnlyList<ContextMenuItem>>? rowContextMenuFactory;

    // ── Column resize / reorder runtime state ─────────────────────────

    private int resizingColumnIndex = -1;
    private float resizeStartWidth;
    private float resizeStartMouseX;
    private int reorderDragIndex = -1;
    private int reorderDropIndex = -1;
    private float reorderDragX;
    private float reorderDragWidth;
    private float reorderHeaderY;
    private float reorderHeaderHeight;
    private int hoveredHeaderCol = -1;
    private bool isNearColumnBorder;

    // ── Grouping runtime state ────────────────────────────────────────

    private GroupedSection[]? groupedSections;
    private readonly Dictionary<string, bool> groupCollapsed = new();

    // ── Filtering runtime state ──────────────────────────────────────

    private string[]? columnFilters;
    private int[]? filteredIndices;
    private int activeFilterCol = -1;
    private int filterCursorPos;

    // ── Row detail runtime state ─────────────────────────────────────

    private readonly HashSet<int> expandedRows = new();
    internal Func<T, string>? rowDetailTextGetter;

    // ── Undo runtime state ───────────────────────────────────────────

    private UndoStack? undoStack;

    // ── Column chooser runtime state ─────────────────────────────────

    private bool columnChooserOpen;
    private Rect columnChooserBounds;
    private int columnChooserHoverIndex = -1;
    private Rect columnChooserButtonBounds;
    private Dictionary<int, bool>? runtimeColumnVisibility;

    // ── Validation runtime state ──────────────────────────────────────

    private readonly Dictionary<(int dataRow, int col), ValidationResult> validationErrors = new();
    private int hoveredColIndex = -1;

    // ── Virtualization runtime state ──────────────────────────────────

    private float scrollOffsetY;
    private float scrollOffsetX;
    private float viewportHeight;

    internal readonly struct GroupedSection
    {
        public readonly string Key;
        public readonly int[] RowIndices;

        public GroupedSection(string key, int[] rowIndices)
        {
            Key = key;
            RowIndices = rowIndices;
        }
    }

    // ── Edit mode ─────────────────────────────────────────────────────

    /// <summary>Sets how cells enter edit mode.</summary>
    public DataGrid<T> EditMode(GridEditMode mode)
    {
        editModeValue = mode;
        return this;
    }

    // ── Cell selection ────────────────────────────────────────────────

    /// <summary>Sets the cell selection mode.</summary>
    public DataGrid<T> CellSelection(CellSelectionMode mode)
    {
        cellSelectionModeValue = mode;
        return this;
    }

    // ── Row operations ────────────────────────────────────────────────

    /// <summary>Enables adding new rows via a factory function.</summary>
    public DataGrid<T> AddRow(Func<T> factory, RowAddPosition position = RowAddPosition.Bottom)
    {
        addRowFactory = factory;
        addRowPosition = position;
        return this;
    }

    /// <summary>Enables row deletion with an optional predicate.</summary>
    public DataGrid<T> DeleteRow(Func<T, bool>? canDelete = null, Action<T>? onDelete = null)
    {
        canDeletePredicate = canDelete;
        onDeleteHandler = onDelete;
        return this;
    }

    /// <summary>Enables row duplication.</summary>
    public DataGrid<T> DuplicateRow(Func<T, bool>? canDuplicate = null, Func<T, T>? clone = null)
    {
        canDuplicatePredicate = canDuplicate;
        cloneFactory = clone;
        return this;
    }

    /// <summary>Callback when any cell value changes.</summary>
    public DataGrid<T> OnChange(Action<T> onChange)
    {
        onChangeHandler = onChange;
        return this;
    }

    /// <summary>Enables drag-to-reorder rows.</summary>
    public DataGrid<T> Reorderable(bool enabled, Action<int, int>? onReorder = null)
    {
        reorderableEnabled = enabled;
        onReorderHandler = onReorder;
        return this;
    }

    // ── Undo / Redo ───────────────────────────────────────────────────

    /// <summary>Enables or disables undo/redo.</summary>
    public DataGrid<T> UndoEnabled(bool enabled)
    {
        undoEnabledValue = enabled;
        return this;
    }

    /// <summary>Sets the maximum undo depth.</summary>
    public DataGrid<T> UndoDepth(int maxSteps)
    {
        undoDepthValue = Math.Max(1, maxSteps);
        return this;
    }

    // ── Batch edit ────────────────────────────────────────────────────

    /// <summary>
    /// Enables batch editing of selected rows: a cell edited inline while two or more rows are
    /// selected writes the same value into that column of every selected row (as one undo step,
    /// after the confirmation set by <see cref="BatchEditConfirmation(bool)"/>), and the menu of a
    /// multi-row selection offers "Set [Column] for selected rows…" for each editable column.
    /// </summary>
    /// <param name="inMenu">Whether the menu offers it. False for an app whose own menu has something for it.</param>
    public DataGrid<T> BatchEdit(bool enabled, bool inMenu = true)
    {
        batchEditInMenu = inMenu;
        batchEditEnabled = enabled;
        return this;
    }

    /// <summary>
    /// Whether an inline edit on a multi-row selection asks "Apply to all N selected rows?" before
    /// writing every selected row. On by default; <c>false</c> applies immediately. The dialog's
    /// "Apply to all" writes every selected row; "Only this row" (or Escape, or a click outside)
    /// keeps the edit on the edited row alone.
    /// </summary>
    public DataGrid<T> BatchEditConfirmation(bool enabled)
    {
        batchEditConfirmFromRows = enabled ? 2 : int.MaxValue;
        return this;
    }

    /// <summary>
    /// Asks before an inline batch edit only when at least <paramref name="minimumRows"/> rows are
    /// selected; smaller selections apply immediately. <c>BatchEditConfirmation(10)</c> lets a
    /// handful of rows change without a prompt but stops a slip from rewriting a hundred.
    /// </summary>
    public DataGrid<T> BatchEditConfirmation(int minimumRows)
    {
        batchEditConfirmFromRows = Math.Max(2, minimumRows);
        return this;
    }

    /// <summary>
    /// The context menu for a multi-row selection. Right-clicking any row of a selection of two or
    /// more rows keeps the selection and opens the menu <paramref name="factory"/> builds for the
    /// selected items, in display (sort/filter) order; the context-menu key, Shift+F10 and
    /// <see cref="ShowContextMenu"/> do the same when the selected row belongs to such a
    /// selection. A single row gets its <see cref="RowContextMenu"/>, or — when the grid has none
    /// — this menu over that one item. Return an empty list to show nothing.
    /// </summary>
    public DataGrid<T> BatchActions(Func<IReadOnlyList<T>, IReadOnlyList<ContextMenuItem>> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        batchActionsFactory = factory;
        return this;
    }

    // ── Column management ─────────────────────────────────────────────

    /// <summary>Enables drag-to-reorder columns.</summary>
    public DataGrid<T> ColumnReordering(bool enabled)
    {
        columnReorderingEnabled = enabled;
        return this;
    }

    /// <summary>Shows a column chooser dropdown in the header.</summary>
    public DataGrid<T> ColumnChooser(bool enabled)
    {
        columnChooserEnabled = enabled;
        return this;
    }

    /// <summary>The column order to begin with. What the user makes of it stays, as with <see cref="RestoreLayout"/>.</summary>
    public DataGrid<T> ColumnOrder(string[] order)
    {
        columnOrderValue = order;
        return this;
    }

    /// <summary>Restores saved column visibility.</summary>
    public DataGrid<T> ColumnVisibility(IReadOnlyDictionary<string, bool> visibility)
    {
        columnVisibilityMap = visibility;
        return this;
    }

    // ── Row detail ────────────────────────────────────────────────────

    /// <summary>Enables expandable row detail panels.</summary>
    public DataGrid<T> RowDetail(Func<T, Node> detailRenderer)
    {
        rowDetailRenderer = detailRenderer;
        return this;
    }

    /// <summary>Enables expandable row detail panels with text content.</summary>
    public DataGrid<T> RowDetail(Func<T, string> textRenderer)
    {
        rowDetailTextGetter = textRenderer;
        return this;
    }

    /// <summary>Sets whether one or many rows can be expanded simultaneously.</summary>
    public DataGrid<T> RowDetailMode(RowDetailMode mode)
    {
        rowDetailModeValue = mode;
        return this;
    }

    // ── Sorting and filtering ─────────────────────────────────────────

    /// <summary>Enables or disables column sorting.</summary>
    public DataGrid<T> Sortable(bool enabled)
    {
        sortableEnabled = enabled;
        return this;
    }

    /// <summary>Shows a filter input row below the header.</summary>
    public DataGrid<T> FilterRow(bool enabled)
    {
        filterRowEnabled = enabled;
        return this;
    }

    /// <summary>Binds a global filter query.</summary>
    public DataGrid<T> GlobalFilter(Bindable<string> query)
    {
        globalFilterBinding = query;
        isFilterStale = query.Value is { Length: > 0 };
        return this;
    }

    // ── Grouping ──────────────────────────────────────────────────────

    /// <summary>Groups rows by a key selector with a custom header renderer.</summary>
    public DataGrid<T> GroupBy(Func<T, object> keySelector, Func<object, IReadOnlyList<T>, Node>? headerRender = null, GroupOrder groupOrder = GroupOrder.Ascending)
    {
        groupKeySelector = keySelector;
        groupHeaderRenderer = headerRender;
        groupOrderValue = groupOrder;
        return this;
    }

    /// <summary>Controls whether groups start collapsed.</summary>
    public DataGrid<T> GroupsCollapsedByDefault(bool collapsed)
    {
        groupsCollapsedByDefaultFlag = collapsed;
        groupsCollapsedPredicate = null;
        return this;
    }

    /// <summary>Controls whether groups start collapsed using a per-group predicate.</summary>
    public DataGrid<T> GroupsCollapsedByDefault(Func<object, bool> predicate)
    {
        groupsCollapsedPredicate = predicate;
        return this;
    }

    // ── Aggregation ───────────────────────────────────────────────────

    /// <summary>Adds an aggregate (summary) row.</summary>
    public DataGrid<T> AggregateRow(AggregatePosition position, IReadOnlyList<ColumnAggregate<T>> aggregates)
    {
        aggregatePosition = position;
        this.aggregates = aggregates;
        return this;
    }

    // ── Export ─────────────────────────────────────────────────────────

    /// <summary>Enables the export toolbar button.</summary>
    public DataGrid<T> ExportEnabled(bool enabled)
    {
        isExportEnabled = enabled;
        return this;
    }

    // ── Clipboard ─────────────────────────────────────────────────────

    /// <summary>Enables clipboard support (Ctrl+C/V/X).</summary>
    public DataGrid<T> ClipboardSupport(bool enabled)
    {
        clipboardEnabled = enabled;
        return this;
    }

    /// <summary>
    /// Inspects pasted clipboard text before any cell is written. Return <c>false</c> to reject
    /// the paste entirely — nothing is committed and no undo entry is recorded.
    /// </summary>
    /// <param name="validate">
    /// Receives the raw clipboard text, exactly as it will be parsed (tab- or comma-separated
    /// lines). Returning <c>false</c> cancels.
    /// </param>
    /// <remarks>
    /// Runs before parsing, so a malformed or unexpected payload can be turned away as one unit
    /// rather than being partially applied and then undone cell by cell.
    /// </remarks>
    public DataGrid<T> OnPaste(Func<string, bool> validate)
    {
        onPasteValidator = validate;
        return this;
    }

    internal Func<string, bool>? onPasteValidator;

    // ── Validation ────────────────────────────────────────────────────

    /// <summary>Adds a per-row cross-column validation rule.</summary>
    public DataGrid<T> ValidateRow(Func<T, ValidationResult> validator)
    {
        rowValidator = validator;
        return this;
    }

    // ── Frozen rows ───────────────────────────────────────────────────

    /// <summary>Freezes the first N rows at the top of the grid.</summary>
    public DataGrid<T> FrozenRows(int count)
    {
        frozenRowCount = Math.Max(0, count);
        return this;
    }

    // ── Virtualization ────────────────────────────────────────────────

    /// <summary>Sets the off-screen buffer for row and column virtualization.</summary>
    public DataGrid<T> VirtualizationBuffer(int rows = 10, int columns = 5)
    {
        virtualizationBufferRows = Math.Max(0, rows);
        virtualizationBufferColumns = Math.Max(0, columns);
        return this;
    }

    /// <summary>
    /// Sets the maximum number of visible rows before the grid scrolls internally.
    /// When set, the grid caps its layout height and enables internal scroll with virtualization.
    /// </summary>
    public DataGrid<T> MaxVisibleRows(int rows)
    {
        maxVisibleRows = Math.Max(1, rows);
        return this;
    }

    // ── Selection ─────────────────────────────────────────────────────

    /// <summary>
    /// Binds the primary selected item. The grid selects the bound value when it paints, and
    /// pushes the clicked item back through the binding — the same two-way contract as
    /// <see cref="DataTable{T}.Selected"/>. <c>null</c> means "nothing selected", hence
    /// <c>Bindable&lt;T?&gt;</c>. Added with CONTROLS-008; the grid previously had no
    /// selection binding at all, only the row highlight from clicking.
    /// </summary>
    public DataGrid<T> Selected(Bindable<T?> selected)
    {
        selectedBinding = selected;
        return this;
    }

    /// <summary>Callback when the user selects a row.</summary>
    public DataGrid<T> OnSelect(Action<T> onSelect)
    {
        onSelectHandler = onSelect;
        return this;
    }

    /// <summary>
    /// Called with the row that is double-clicked, or that is current when Enter is pressed: to open or to
    /// play it. A cell that can be edited keeps both for editing.
    /// </summary>
    public DataGrid<T> OnActivate(Action<T> onActivate)
    {
        ArgumentNullException.ThrowIfNull(onActivate);
        onActivateHandler = onActivate;
        return this;
    }

    private Action<T>? onActivateHandler;

    bool ITabularDataNode.CanActivateRows => onActivateHandler is not null;

    void ITabularDataNode.ActivateRow(int displayRow)
    {
        int row = MapRow(displayRow);
        var items = Items.Value;
        if ((uint)row < (uint)items.Count)
        {
            onActivateHandler?.Invoke(items[row]);
        }
    }

    internal Bindable<T?>? selectedBinding;
    internal Action<T>? onSelectHandler;

    // ── Appearance ────────────────────────────────────────────────────

    /// <summary>
    /// Lets columns keep the width they are given and scrolls sideways when they don't fit: with the
    /// scrollbar along the bottom, a wheel that tilts, or Shift and the wheel. Only the columns on
    /// screen are drawn. Without it columns that don't fit are made narrower until they do. Pinned
    /// columns move with the others.
    /// </summary>
    public DataGrid<T> HorizontalScroll(bool enabled = true)
    {
        scrollsSideways = enabled;
        return this;
    }

    private bool scrollsSideways;
    private float maxScrollOffsetX;

    /// <summary>Sets fixed row height in logical pixels.</summary>
    public DataGrid<T> RowHeight(float height)
    {
        rowHeightValue = height;
        return this;
    }

    /// <summary>Enables alternating row backgrounds.</summary>
    public DataGrid<T> Striped(bool enabled)
    {
        stripedEnabled = enabled;
        return this;
    }

    private string? emptyText;

    string? ITabularDataNode.EmptyText => emptyText;

    /// <summary>
    /// What the grid says in place of its rows while there are none, such as "Looking…" or "Nothing
    /// was found". An empty text says nothing; without this it says "No items". Rows that a filter
    /// of the grid hides are still "No matching rows".
    /// </summary>
    public DataGrid<T> EmptyText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        emptyText = text;
        return this;
    }

    /// <summary>
    /// Sets the empty state displayed when the grid has no rows. The grid doesn't draw it yet; words
    /// are said with <see cref="EmptyText"/>.
    /// </summary>
    public DataGrid<T> EmptyState(Node emptyState)
    {
        emptyStateNode = emptyState;
        return this;
    }

    /// <summary>
    /// Gives every row a context menu, built by <paramref name="factory"/> for the row's item when
    /// the menu opens. Right-clicking a row commits any cell edit, selects the row and opens the
    /// menu at the pointer; a right-click on a row that is already selected keeps the selection.
    /// With the grid focused, the context-menu key or Shift+F10 opens the selected row's menu
    /// below the row, and <see cref="ShowContextMenu"/> opens it from the app's own shortcut. A
    /// multi-row selection shows <see cref="BatchActions"/> instead, when configured. Right-clicks
    /// on the header, filter row, group headers, detail panels, aggregate row or empty space open
    /// nothing. Return an empty list for an item that has no menu.
    /// </summary>
    public DataGrid<T> RowContextMenu(Func<T, IReadOnlyList<ContextMenuItem>> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        rowContextMenuFactory = factory;
        return this;
    }

    /// <summary>
    /// Sets what assistive technology calls a row. Without it a row says all its visible cells in a grid whose rows are
    /// selected (<see cref="CellSelectionMode.RowOnly"/>), and in others its first cell that has any text.
    /// </summary>
    /// <param name="name">The name of an item's row.</param>
    public DataGrid<T> ItemAccessibleName(Func<T, string> name)
    {
        ArgumentNullException.ThrowIfNull(name);
        itemAccessibleName = name;
        return this;
    }

    string? ITabularDataNode.GetRowAccessibleName(int row) =>
        row < 0 || row >= ((ITabularDataNode)this).RowCount ? null : itemAccessibleName?.Invoke(Items.Value[MapRow(row)]);

    /// <summary>
    /// Opens the context menu of the selected row (its <see cref="RowContextMenu"/>, or the
    /// <see cref="BatchActions"/> when it is part of a multi-row selection), below the row,
    /// scrolling it into view first — for an app that handles the shortcut itself. Keep a
    /// <see cref="NodeRef{T}"/> to the grid to call it. Returns false when nothing is selected, no
    /// menu is configured, the menu is empty, the row is in a collapsed group, or no window is
    /// running.
    /// </summary>
    public bool ShowContextMenu()
    {
        ITabularDataNode self = this;
        return InputDispatcher.Active?.OpenTabularContextMenu(self, self.SelectedRowIndex, pointer: null) == true;
    }

    /// <summary>
    /// Gives every row inline action buttons, built by <paramref name="factory"/> for the row's
    /// item and shown right-aligned in a column after the last data column — the same as
    /// <see cref="DataTable{T}.RowActions"/>. Clicking an action commits any cell edit and runs
    /// the action without changing the selection. From the keyboard, with the grid focused and a
    /// row selected, Right/Left move through the selected row's actions, Enter or Space runs the
    /// focused one, and Escape returns to the row. Return an empty list for an item that has no
    /// actions.
    /// </summary>
    public DataGrid<T> RowActions(Func<T, IReadOnlyList<Node>> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        rowActions = new TabularRowActions<T>(factory, () => Items.Value, MapRow);
        return this;
    }

    internal TabularRowActions? rowActions;

    TabularRowActions? ITabularDataNode.RowActionStrip => rowActions;

    bool ITabularDataNode.HasRowContextMenu =>
        rowContextMenuFactory is not null || batchActionsFactory is not null || batchEditEnabled;

    int ITabularDataNode.SelectedRowCount => selectedRows.Count;

    IReadOnlyList<ContextMenuItem> ITabularDataNode.GetRowContextMenu(int row)
    {
        if (row < 0 || row >= ((ITabularDataNode)this).RowCount)
        {
            return [];
        }

        if (selectedRows.Count > 1 && selectedRows.Contains(row) && (batchActionsFactory is not null || batchEditEnabled))
        {
            return BatchMenu();
        }

        T item = Items.Value[MapRow(row)];
        if (rowContextMenuFactory is { } factory)
        {
            return factory(item) ?? [];
        }

        return batchActionsFactory is { } single ? single([item]) ?? [] : [];
    }

    /// <summary>The selected items in display (sort/filter) order.</summary>
    private T[] SelectedItemsInDisplayOrder()
    {
        var rows = SelectedRowsInDisplayOrder();
        var items = Items.Value;
        var result = new T[rows.Length];
        for (int i = 0; i < rows.Length; i++)
        {
            result[i] = items[MapRow(rows[i])];
        }

        return result;
    }

    /// <summary>The selected display rows, in display (sort/filter) order.</summary>
    private int[] SelectedRowsInDisplayOrder()
    {
        int rowCount = ((ITabularDataNode)this).RowCount;
        var rows = new List<int>(selectedRows.Count);
        foreach (int row in selectedRows)
        {
            if ((uint)row < (uint)rowCount)
            {
                rows.Add(row);
            }
        }

        return [.. rows];
    }

    /// <summary>
    /// The menu for a multi-row selection: the app's <see cref="BatchActions"/>, then — with
    /// <see cref="BatchEdit"/> on — one "Set [Column] for selected rows…" item per visible
    /// editable column, separated from them.
    /// </summary>
    private IReadOnlyList<ContextMenuItem> BatchMenu()
    {
        var rows = SelectedRowsInDisplayOrder();
        var items = Items.Value;
        var targets = new T[rows.Length];
        for (int i = 0; i < rows.Length; i++)
        {
            targets[i] = items[MapRow(rows[i])];
        }

        var menu = new List<ContextMenuItem>();
        if (batchActionsFactory is { } batch && batch(targets) is { } custom)
        {
            menu.AddRange(custom);
        }

        if (!batchEditEnabled || !batchEditInMenu)
        {
            return menu;
        }

        var tdn = (ITabularDataNode)this;
        bool separated = menu.Count == 0;
        for (int col = 0; col < Columns.Count; col++)
        {
            var column = Columns[col];
            if (!tdn.IsColumnEditable(col) || !tdn.GetColumnVisible(col) || column.kind == DataColumnKind.Custom)
            {
                continue;
            }

            if (!separated)
            {
                menu.Add(ContextMenuItem.Separator());
                separated = true;
            }

            int capturedCol = col;
            menu.Add(ContextMenuItem.Action(
                BatchEditLabel(column.Header),
                () => { _ = ShowBatchEditorAsync(capturedCol, rows, targets); }));
        }

        return menu;
    }

    /// <summary>The built-in batch item's label: "Set Genre for selected rows…".</summary>
    internal static string BatchEditLabel(string header) => $"Set {header} for selected rows…";

    /// <summary>
    /// Opens the batch editor for column <paramref name="col"/> over the rows that were selected
    /// when the menu opened, and applies the chosen value to all of them as one undo step.
    /// Cancelling changes nothing.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Reliability",
        "CA2000:Dispose objects before losing scope",
        Justification = "Dialog.ShowAsync hands the view to the overlay, which unmounts it when the dialog closes.")]
    internal async Task ShowBatchEditorAsync(int col, int[] displayRows, T[] targets)
    {
        if (col < 0 || col >= Columns.Count || targets.Length == 0)
        {
            return;
        }

        var column = Columns[col];
        var value = await Dialog.ShowAsync<BatchEditValue>(new BatchEditDialogView(BatchEditorFor(column, targets)));
        if (value is null)
        {
            return;
        }

        ApplyBatchValue(column, displayRows, targets, value);
        InputDispatcher.Active?.RequestRepaint?.Invoke();
    }

    private static BatchEditorSpec BatchEditorFor(DataGridColumn<T> column, T[] targets)
    {
        var kind = column.kind switch
        {
            DataColumnKind.Number => BatchEditorKind.Number,
            DataColumnKind.Date => BatchEditorKind.Date,
            DataColumnKind.Select => BatchEditorKind.Select,
            DataColumnKind.Bool => BatchEditorKind.Bool,
            _ => column.isMultiLine ? BatchEditorKind.MultiLine : BatchEditorKind.Text,
        };
        if (column.editWrite is not null)
        {
            kind = BatchEditorKind.Text;
        }

        string text = CommonValue(targets, item => column.editRead?.Invoke(item) ?? column.textGetter?.Invoke(item) ?? column.objectGetter?.Invoke(item)?.ToString() ?? "") ?? "";
        bool flag = column.boolGetter is { } getBool && CommonValue(targets, item => getBool(item) ? "1" : "0") == "1";
        DateOnly? date = kind == BatchEditorKind.Date ? CommonDate(column, targets) : null;

        var options = column.selectOptions ?? [];
        var labels = new string[options.Count];
        for (int i = 0; i < options.Count; i++)
        {
            labels[i] = options[i]?.ToString() ?? "";
        }

        int option = -1;
        if (kind == BatchEditorKind.Select && column.objectGetter is { } getOption)
        {
            string? shared = CommonValue(targets, item => getOption(item)?.ToString() ?? "");
            option = shared is null ? -1 : Array.IndexOf(labels, shared);
        }

        Func<string, bool> isValid = kind == BatchEditorKind.Number
            ? value => ParseEditValue(value, column) is not string
            : text => column.editProblem?.Invoke(text) is null;

        return new BatchEditorSpec(column.Header, targets.Length, kind, text, flag, date, labels, option, isValid);
    }

    /// <summary>The text every target shares, or null when they differ.</summary>
    private static string? CommonValue(T[] targets, Func<T, string> read)
    {
        string? shared = null;
        foreach (var item in targets)
        {
            string value = read(item);
            if (shared is null)
            {
                shared = value;
            }
            else if (!string.Equals(shared, value, StringComparison.Ordinal))
            {
                return null;
            }
        }

        return shared;
    }

    private static DateOnly? CommonDate(DataGridColumn<T> column, T[] targets)
    {
        if (column.objectGetter is not { } get)
        {
            return null;
        }

        DateOnly? shared = null;
        foreach (var item in targets)
        {
            DateOnly? value = get(item) switch
            {
                DateOnly d => d,
                DateTime dt => DateOnly.FromDateTime(dt),
                DateTimeOffset dto => DateOnly.FromDateTime(dto.DateTime),
                _ => null,
            };

            if (value is null || (shared is not null && shared != value))
            {
                return null;
            }

            shared = value;
        }

        return shared;
    }

    /// <summary>
    /// Writes <paramref name="value"/> into <paramref name="column"/> of every target (one undo
    /// step when undo is on), then raises <c>OnChange</c> per row, refreshes the cell text and
    /// re-validates the rows.
    /// </summary>
    private void ApplyBatchValue(DataGridColumn<T> column, int[] displayRows, T[] targets, BatchEditValue value)
    {
        if (column.editWrite is not null)
        {
            WriteInlineEdit(column, InlineEditTargets(displayRows), value.Text);
            return;
        }

        Action<T> write;
        if (column.boolSetter is { } setBool)
        {
            write = item => { setBool(item, value.Bool); };
        }
        else if (column.textSetter is { } setText)
        {
            write = item => { setText(item, value.Text); };
        }
        else if (column.objectSetter is { } setObject)
        {
            object? newValue = column.kind switch
            {
                DataColumnKind.Date => value.Date,
                DataColumnKind.Select when column.selectOptions is { } options
                    && value.OptionIndex >= 0 && value.OptionIndex < options.Count => options[value.OptionIndex],
                DataColumnKind.Select => null,
                _ => ParseEditValue(value.Text, column),
            };

            if (newValue is null)
            {
                return;
            }

            write = item => { setObject(item, newValue); };
        }
        else
        {
            return;
        }

        if (undoEnabledValue)
        {
            EnsureUndoStack();
            var saved = CaptureValues(column, targets);
            undoStack!.Execute(UndoCommand.Create(
                $"Set {column.Header} on {targets.Length} rows",
                () => { WriteAll(targets, write); },
                () => { RestoreValues(column, targets, saved); }));
        }
        else
        {
            WriteAll(targets, write);
        }

        foreach (var item in targets)
        {
            onChangeHandler?.Invoke(item);
        }

        var tdn = (ITabularDataNode)this;
        foreach (int row in displayRows)
        {
            if (row < tdn.RowCount)
            {
                tdn.ValidateRow(row);
            }
        }
    }

    private void WriteAll(T[] targets, Action<T> write)
    {
        foreach (var item in targets)
        {
            write(item);
        }

        // The whole cache, in place: the array is shared with the node that replaced this one
        // across a re-render (same data source), so this refreshes what is on screen too.
        InvalidateCellCache();
    }

    /// <summary>Each target's current value in <paramref name="column"/>, by position (the undo half).</summary>
    private static object?[] CaptureValues(DataGridColumn<T> column, T[] targets)
    {
        var saved = new object?[targets.Length];
        for (int i = 0; i < targets.Length; i++)
        {
            var item = targets[i];
            saved[i] = column.boolGetter is { } getBool ? getBool(item)
                : column.textGetter is { } getText ? getText(item)
                : column.objectGetter?.Invoke(item);
        }

        return saved;
    }

    private void RestoreValues(DataGridColumn<T> column, T[] targets, object?[] saved)
    {
        for (int i = 0; i < targets.Length; i++)
        {
            var item = targets[i];
            object? old = saved[i];
            if (column.boolSetter is { } setBool && old is bool b)
            {
                setBool(item, b);
            }
            else if (column.textSetter is { } setText)
            {
                setText(item, old as string ?? "");
            }
            else if (column.objectSetter is { } setObject && old is not null)
            {
                setObject(item, old);
            }
        }

        InvalidateCellCache();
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

    // ── Cell editing state ────────────────────────────────────────────

    internal int editingRow = -1;
    internal int editingCol = -1;

    // ── Select dropdown overlay state ─────────────────────────────────

    internal bool selectDropdownOpen;
    internal int selectDropdownRow = -1;
    internal int selectDropdownCol = -1;
    internal int selectDropdownHoverIndex = -1;
    internal Rect selectDropdownBounds;
    internal Rect selectDropdownCellBounds;

    // ── Date popup overlay state ──────────────────────────────────────

    internal DatePicker? datePopupPicker;
    internal int datePopupRow = -1;
    internal int datePopupCol = -1;
    internal Rect datePopupCellBounds;

    // ── ITabularDataNode implementation ───────────────────────────────

    private int MapRow(int displayRow)
    {
        EnsureFiltered();
        if (sortedIndices != null)
        {
            return sortedIndices[displayRow];
        }
        if (filteredIndices != null)
        {
            return filteredIndices[displayRow];
        }
        return displayRow;
    }

    int ITabularDataNode.RowCount
    {
        get
        {
            EnsureFiltered();
            return filteredIndices?.Length ?? Items.Value.Count;
        }
    }

    int ITabularDataNode.ColumnCount => Columns.Count;
    string ITabularDataNode.GetColumnHeader(int col) => Columns[col].Header;
    bool ITabularDataNode.IsStriped => stripedEnabled;
    float ITabularDataNode.GetRowHeight() => rowHeightValue ?? 36f;

    bool ITabularDataNode.IsBoolColumn(int col) => Columns[col].boolGetter != null;

    bool ITabularDataNode.GetBoolValue(int row, int col)
    {
        var getter = Columns[col].boolGetter;
        return getter != null && getter(Items.Value[MapRow(row)]);
    }

    bool ITabularDataNode.IsCustomColumn(int col) => false;

    Node? ITabularDataNode.GetCustomCellNode(int row, int col) => null;

    bool ITabularDataNode.IsSortable => sortableEnabled;

    bool ITabularDataNode.IsColumnSortable(int col)
    {
        return sortableEnabled && (Columns[col].sortableValue ?? true);
    }

    int ITabularDataNode.SortColumnIndex => ShownSortColumn;
    SortDirection ITabularDataNode.SortDirectionValue => ShownSortDirection;
    int ITabularDataNode.SelectedRowIndex => selectedRowIdx;

    bool ITabularDataNode.IsRowSelected(int row) => selectedRows.Contains(row);

    int ITabularDataNode.HoveredRowIndex
    {
        get => hoveredRowIdx;
        set
        {
            hoveredSince = hoveredRowIdx == value ? hoveredSince : System.Diagnostics.Stopwatch.GetTimestamp();
            hoveredRowIdx = value;
        }
    }

    bool ITabularDataNode.IsHoverHighlightEnabled => true;

    int ITabularDataNode.VisibleRowCount
    {
        get => visibleRowCount;
        set => visibleRowCount = value;
    }

    Rect ITabularDataNode.AbsoluteBounds { get; set; }

    // ── Cell editing implementation ───────────────────────────────────

    bool ITabularDataNode.IsColumnEditable(int col)
    {
        if (col < 0 || col >= Columns.Count)
        {
            return false;
        }
        var column = Columns[col];
        if (column.editWrite is not null)
        {
            return true;
        }

        // Computed columns are never editable
        if (column.isReadOnly || column.computeFunc != null)
        {
            return false;
        }
        // Must have at least one setter
        return column.textSetter != null || column.objectSetter != null ||
               column.boolSetter != null;
    }

    bool ITabularDataNode.IsEditing => editingRow >= 0 && editingCol >= 0;
    int ITabularDataNode.EditingRow => editingRow;
    int ITabularDataNode.EditingCol => editingCol;
    string ITabularDataNode.EditBuffer => editBuffer;
    int ITabularDataNode.EditCursorPos
    {
        get => editCursorPos;
        set => editCursorPos = value;
    }
    GridEditMode ITabularDataNode.EditModeValue => editModeValue;

    bool ITabularDataNode.BeginEdit(int row, int col)
    {
        if (!((ITabularDataNode)this).IsColumnEditable(col))
        {
            return false;
        }
        if (row < 0 || row >= ((ITabularDataNode)this).RowCount)
        {
            return false;
        }

        if (Columns[col].editWrite is not null)
        {
            return BeginEditOfText(row, col);
        }

        // Bool columns don't enter edit mode — they toggle directly
        if (Columns[col].boolGetter != null)
        {
            return false;
        }

        // Select columns open a dropdown overlay instead of text buffer
        if (Columns[col].kind == DataColumnKind.Select)
        {
            ((ITabularDataNode)this).OpenSelectDropdown(row, col);
            return true;
        }

        // Date columns open a calendar popup instead of text buffer
        if (Columns[col].kind == DataColumnKind.Date)
        {
            ((ITabularDataNode)this).OpenDatePopup(row, col);
            return true;
        }

        editingRow = row;
        editingCol = col;

        // For Number columns, show the raw numeric value (no currency/format symbols)
        var editCol = Columns[col];
        if (editCol.kind == DataColumnKind.Number && editCol.objectGetter != null)
        {
            int dataRowIdx = MapRow(row);
            var item = Items.Value[dataRowIdx];
            editBuffer = editCol.objectGetter(item)?.ToString() ?? "";
        }
        else
        {
            editBuffer = ((ITabularDataNode)this).GetCellText(row, col);
        }
        editOriginal = editBuffer;
        return true;
    }

    bool ITabularDataNode.CommitEdit()
    {
        if (editingRow < 0 || editingCol < 0)
        {
            return false;
        }

        // Nothing was changed: end the edit without writing. Writing anyway re-raised OnChange and,
        // with BatchEdit on, copied this row's unchanged value into every other selected row —
        // a click that merely entered edit mode on a multi-selection overwrote the others.
        if (IsEditUnchanged)
        {
            ((ITabularDataNode)this).CancelEdit();
            return true;
        }

        if (EditProblem is not null)
        {
            return false;
        }

        int dataRow = MapRow(editingRow);
        var items = Items.Value;
        if (dataRow < 0 || dataRow >= items.Count)
        {
            ((ITabularDataNode)this).CancelEdit();
            return false;
        }

        var column = Columns[editingCol];
        string newValue = editBuffer;
        int committedRow = editingRow;

        // Leave edit mode first: the value is written below, possibly after a confirmation dialog.
        ((ITabularDataNode)this).CancelEdit();

        // An inline batch edit: the edited row is one of several selected rows, so the value goes
        // to all of them — after asking, when the selection is at least the confirmation size.
        if (batchEditEnabled && selectedRows.Count > 1 && selectedRows.Contains(committedRow))
        {
            var targets = InlineEditTargets(SelectedRowsInDisplayOrder());
            if (targets.Length >= batchEditConfirmFromRows)
            {
                var edited = Array.Find(targets, t => t.Display == committedRow);
                _ = ConfirmInlineBatchEditAsync(column, edited, targets, newValue);
                return true;
            }

            WriteInlineEdit(column, targets, newValue);
            return true;
        }

        WriteInlineEdit(column, [new InlineEditTarget(committedRow, dataRow, items[dataRow])], newValue);
        return true;
    }

    /// <summary>A row an inline edit writes: its display row (for validation), data row (for the cell cache) and item.</summary>
    private readonly record struct InlineEditTarget(int Display, int Data, T Item);

    private InlineEditTarget[] InlineEditTargets(int[] displayRows)
    {
        var items = Items.Value;
        var targets = new List<InlineEditTarget>(displayRows.Length);
        foreach (int row in displayRows)
        {
            int data = MapRow(row);
            if (data >= 0 && data < items.Count)
            {
                targets.Add(new InlineEditTarget(row, data, items[data]));
            }
        }

        return [.. targets];
    }

    /// <summary>The confirmation title: "Apply to all 40 selected rows?".</summary>
    internal static string BatchConfirmTitle(int rowCount) => $"Apply to all {rowCount:N0} selected rows?";

    /// <summary>
    /// Asks whether an inline edit on a multi-row selection should go to every selected row.
    /// "Apply to all" writes them all; "Only this row", Escape or a click outside writes just the
    /// edited row — the user did edit it — so declining never loses the edit itself.
    /// </summary>
    private async Task ConfirmInlineBatchEditAsync(
        DataGridColumn<T> column, InlineEditTarget edited, InlineEditTarget[] targets, string value)
    {
        bool all = await Dialog.ConfirmAsync(
            BatchConfirmTitle(targets.Length),
            $"Set {column.Header} to \"{value}\" on every selected row, or only on the row you edited.",
            confirmLabel: "Apply to all",
            cancelLabel: "Only this row");

        WriteInlineEdit(column, all ? targets : [edited], value);
        InputDispatcher.Active?.RequestRepaint?.Invoke();
    }

    /// <summary>
    /// Writes an inline edit's text into <paramref name="column"/> of every target as one undo
    /// step (when undo is on), then raises <c>OnChange</c> per row, refreshes their cells and
    /// re-validates them. Before this, a batch edit pushed an undo step for the edited cell only,
    /// so undo left every other row changed.
    /// </summary>
    private void WriteInlineEdit(DataGridColumn<T> column, InlineEditTarget[] targets, string value)
    {
        if (targets.Length == 0)
        {
            return;
        }

        if (column.editWrite is not null)
        {
            WriteAtOnce(column, targets, value);
        }
        else if (undoEnabledValue)
        {
            EnsureUndoStack();
            var old = new string[targets.Length];
            for (int i = 0; i < targets.Length; i++)
            {
                var item = targets[i].Item;
                old[i] = column.textGetter != null
                    ? column.textGetter(item) ?? ""
                    : column.objectGetter?.Invoke(item)?.ToString() ?? "";
            }

            string description = targets.Length == 1
                ? $"Edit {column.Header}"
                : $"Edit {column.Header} on {targets.Length} rows";

            // Execute applies the new value and pushes onto the undo stack; each half refreshes
            // the cached cell text, since there is no change notification.
            undoStack!.Execute(UndoCommand.Create(
                description,
                () =>
                {
                    for (int i = 0; i < targets.Length; i++)
                    {
                        ApplyCellValue(targets[i].Item, column, value);
                        InvalidateCellCache(targets[i].Data);
                    }
                },
                () =>
                {
                    for (int i = 0; i < targets.Length; i++)
                    {
                        ApplyCellValue(targets[i].Item, column, old[i]);
                        InvalidateCellCache(targets[i].Data);
                    }
                }));
        }
        else
        {
            foreach (var target in targets)
            {
                ApplyCellValue(target.Item, column, value);
                InvalidateCellCache(target.Data);
            }
        }

        foreach (var target in targets)
        {
            onChangeHandler?.Invoke(target.Item);
        }

        var tdn = (ITabularDataNode)this;
        foreach (var target in targets)
        {
            if (target.Display < tdn.RowCount)
            {
                tdn.ValidateRow(target.Display);
            }
        }
    }
    void ITabularDataNode.CancelEdit()
    {
        editingRow = -1;
        editingCol = -1;
        editBuffer = "";
        editOriginal = "";
        isEditMixed = false;
        editScroll = 0f;
    }

    void ITabularDataNode.HandleEditChar(char ch)
    {
        if (editingRow < 0)
        {
            return;
        }
        editor.Insert(ch.ToString());
        AfterTyping(isAddition: true);
    }

    void ITabularDataNode.HandleEditKey(Key key)
    {
        if (editingRow < 0)
        {
            return;
        }

        editor.Press(key);
        AfterTyping(isAddition: false);
    }

    void ITabularDataNode.ToggleBool(int row, int col)
    {
        if (col < 0 || col >= Columns.Count)
        {
            return;
        }
        var column = Columns[col];
        if (column.boolGetter == null || column.boolSetter == null)
        {
            return;
        }
        int dataRow = MapRow(row);
        var items = Items.Value;
        if (dataRow < 0 || dataRow >= items.Count)
        {
            return;
        }
        var item = items[dataRow];
        column.boolSetter(item, !column.boolGetter(item));
        onChangeHandler?.Invoke(item);
        ((ITabularDataNode)this).ValidateRow(row);
    }

    // ── Column type detection ─────────────────────────────────────────

    bool ITabularDataNode.IsSelectColumn(int col)
    {
        return col >= 0 && col < Columns.Count && Columns[col].kind == DataColumnKind.Select;
    }

    bool ITabularDataNode.IsDateColumn(int col)
    {
        return col >= 0 && col < Columns.Count && Columns[col].kind == DataColumnKind.Date;
    }

    IReadOnlyList<object>? ITabularDataNode.GetSelectOptions(int col)
    {
        return col >= 0 && col < Columns.Count ? Columns[col].selectOptions : null;
    }

    // ── Select dropdown overlay ───────────────────────────────────────

    bool ITabularDataNode.IsSelectDropdownOpen => selectDropdownOpen;
    int ITabularDataNode.SelectDropdownRow => selectDropdownRow;
    int ITabularDataNode.SelectDropdownCol => selectDropdownCol;

    int ITabularDataNode.SelectDropdownHoverIndex
    {
        get => selectDropdownHoverIndex;
        set => selectDropdownHoverIndex = value;
    }

    Rect ITabularDataNode.SelectDropdownBounds
    {
        get => selectDropdownBounds;
        set => selectDropdownBounds = value;
    }

    Rect ITabularDataNode.SelectDropdownCellBounds
    {
        get => selectDropdownCellBounds;
        set => selectDropdownCellBounds = value;
    }

    void ITabularDataNode.OpenSelectDropdown(int row, int col)
    {
        if (col < 0 || col >= Columns.Count)
        {
            return;
        }
        var column = Columns[col];
        if (column.selectOptions == null || column.selectOptions.Count == 0)
        {
            return;
        }

        // Close any existing overlay first
        ((ITabularDataNode)this).CloseOverlay();

        selectDropdownOpen = true;
        selectDropdownRow = row;
        selectDropdownCol = col;

        // Pre-select the current value in the hover
        string currentText = ((ITabularDataNode)this).GetCellText(row, col);
        selectDropdownHoverIndex = -1;
        for (int i = 0; i < column.selectOptions.Count; i++)
        {
            if (string.Equals(column.selectOptions[i]?.ToString(), currentText, StringComparison.Ordinal))
            {
                selectDropdownHoverIndex = i;
                break;
            }
        }
    }

    void ITabularDataNode.CommitSelectOption(int index)
    {
        if (!selectDropdownOpen || selectDropdownCol < 0)
        {
            return;
        }
        var column = Columns[selectDropdownCol];
        if (column.selectOptions == null || index < 0 || index >= column.selectOptions.Count)
        {
            return;
        }

        int dataRow = MapRow(selectDropdownRow);
        var items = Items.Value;
        int capturedRow = selectDropdownRow;
        if (dataRow >= 0 && dataRow < items.Count && column.objectSetter != null)
        {
            column.objectSetter(items[dataRow], column.selectOptions[index]);
            onChangeHandler?.Invoke(items[dataRow]);
            // Drop the row's cached cell text so the new selection is displayed —
            // Cascade has no INotifyPropertyChanged, so the flat cell cache is stale
            // otherwise (same reason CommitEdit invalidates it).
            InvalidateCellCache(dataRow);
        }

        selectDropdownOpen = false;
        selectDropdownRow = -1;
        selectDropdownCol = -1;
        selectDropdownHoverIndex = -1;
        selectDropdownBounds = default;

        ((ITabularDataNode)this).ValidateRow(capturedRow);
    }

    void ITabularDataNode.CloseSelectDropdown()
    {
        selectDropdownOpen = false;
        selectDropdownRow = -1;
        selectDropdownCol = -1;
        selectDropdownHoverIndex = -1;
        selectDropdownBounds = default;
    }

    // ── Date popup overlay ────────────────────────────────────────────

    bool ITabularDataNode.IsDatePopupOpen => datePopupPicker != null;
    int ITabularDataNode.DatePopupRow => datePopupRow;
    int ITabularDataNode.DatePopupCol => datePopupCol;

    Rect ITabularDataNode.DatePopupCellBounds
    {
        get => datePopupCellBounds;
        set => datePopupCellBounds = value;
    }

    DatePicker? ITabularDataNode.DatePopupPicker => datePopupPicker;

    void ITabularDataNode.OpenDatePopup(int row, int col)
    {
        if (col < 0 || col >= Columns.Count)
        {
            return;
        }

        // Close any existing overlay first
        ((ITabularDataNode)this).CloseOverlay();

        int dataRow = MapRow(row);
        var items = Items.Value;
        if (dataRow < 0 || dataRow >= items.Count)
        {
            return;
        }

        var column = Columns[col];
        var currentValue = column.objectGetter?.Invoke(items[dataRow]);
        DateOnly? dateValue = currentValue switch
        {
            DateOnly d => d,
            DateTime dt => DateOnly.FromDateTime(dt),
            _ => null
        };

        // Create a temporary DatePicker for calendar state
        datePopupPicker = new DatePicker(
            new Bindable<DateOnly?>(dateValue, _ => { }));
        datePopupPicker.OpenCalendar();
        datePopupRow = row;
        datePopupCol = col;
    }

    void ITabularDataNode.CommitDateValue(DateOnly date)
    {
        if (datePopupPicker == null || datePopupCol < 0)
        {
            return;
        }

        int dataRow = MapRow(datePopupRow);
        var items = Items.Value;
        var column = Columns[datePopupCol];
        int capturedRow = datePopupRow;

        if (dataRow >= 0 && dataRow < items.Count && column.objectSetter != null)
        {
            column.objectSetter(items[dataRow], date);
            onChangeHandler?.Invoke(items[dataRow]);
            // Drop the row's cached cell text so the new date is displayed — the
            // flat cell cache is otherwise stale (same reason CommitEdit does this).
            InvalidateCellCache(dataRow);
        }

        datePopupPicker.CloseCalendar();
        datePopupPicker = null;
        datePopupRow = -1;
        datePopupCol = -1;
        datePopupCellBounds = default;

        ((ITabularDataNode)this).ValidateRow(capturedRow);
    }

    void ITabularDataNode.CloseDatePopup()
    {
        if (datePopupPicker != null)
        {
            datePopupPicker.CloseCalendar();
            datePopupPicker = null;
        }
        datePopupRow = -1;
        datePopupCol = -1;
        datePopupCellBounds = default;
    }

    void ITabularDataNode.CloseOverlay()
    {
        ((ITabularDataNode)this).CloseSelectDropdown();
        ((ITabularDataNode)this).CloseDatePopup();
        if (columnChooserOpen)
        {
            columnChooserOpen = false;
            columnChooserHoverIndex = -1;
        }
    }

    // ── Column resize / reorder / pin ─────────────────────────────────

    bool ITabularDataNode.IsResizingEnabled
    {
        get
        {
            for (int i = 0; i < Columns.Count; i++)
            {
                if (Columns[i].resizableValue != false)
                {
                    return true;
                }
            }
            return false;
        }
    }

    bool ITabularDataNode.IsReorderingEnabled => columnReorderingEnabled;

    int ITabularDataNode.ResizingColumnIndex
    {
        get => resizingColumnIndex;
        set => resizingColumnIndex = value;
    }

    float ITabularDataNode.ResizeStartWidth
    {
        get => resizeStartWidth;
        set => resizeStartWidth = value;
    }

    float ITabularDataNode.ResizeStartMouseX
    {
        get => resizeStartMouseX;
        set => resizeStartMouseX = value;
    }

    bool ITabularDataNode.IsColumnResizable(int col)
    {
        if (col < 0 || col >= Columns.Count)
        {
            return false;
        }
        // Default to resizable unless explicitly set to false
        return Columns[col].resizableValue != false;
    }

    void ITabularDataNode.SetColumnWidth(int col, float width)
    {
        if ((uint)col >= (uint)Columns.Count)
        {
            return;
        }

        // Recorded on the node, not written back into Columns[col].widthValue. Mutating the
        // caller's column definition lost the drag whenever Render() rebuilt the columns, and
        // persisted it globally whenever the caller hoisted them into a static field.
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

    int ITabularDataNode.ReorderDragIndex
    {
        get => reorderDragIndex;
        set => reorderDragIndex = value;
    }

    int ITabularDataNode.ReorderDropIndex
    {
        get => reorderDropIndex;
        set => reorderDropIndex = value;
    }

    float ITabularDataNode.ReorderDragX
    {
        get => reorderDragX;
        set => reorderDragX = value;
    }

    float ITabularDataNode.ReorderDragWidth
    {
        get => reorderDragWidth;
        set => reorderDragWidth = value;
    }

    float ITabularDataNode.ReorderHeaderY
    {
        get => reorderHeaderY;
        set => reorderHeaderY = value;
    }

    float ITabularDataNode.ReorderHeaderHeight
    {
        get => reorderHeaderHeight;
        set => reorderHeaderHeight = value;
    }

    void ITabularDataNode.ReorderColumn(int fromIndex, int toIndex)
    {
        if (fromIndex == toIndex || fromIndex < 0 || toIndex < 0 ||
            fromIndex >= columns.Count || toIndex >= columns.Count)
        {
            return;
        }
        var col = columns[fromIndex];
        columns.RemoveAt(fromIndex);
        columns.Insert(toIndex, col);

        // The cell-text cache is flat-indexed by *display column*, so a bare
        // reorder leaves every cached string bound to the column that used to
        // sit at that index — the header moves but the values don't. Drop the
        // cache; GetCellText repopulates it lazily against the new order.
        cellTextCache = null;

        // Runtime visibility is likewise keyed by column index and must be
        // permuted the same way the list was, or a hidden column's flag stays
        // pinned to a position instead of following the column.
        if (runtimeColumnVisibility is { Count: > 0 })
        {
            var remapped = new Dictionary<int, bool>(runtimeColumnVisibility.Count);
            foreach (var (oldIdx, vis) in runtimeColumnVisibility)
            {
                remapped[RemapReorderedIndex(oldIdx, fromIndex, toIndex)] = vis;
            }
            runtimeColumnVisibility = remapped;
        }

        // Widths are the column's, not the place's.
        MoveEntry(columnWidthOverrides, fromIndex, toIndex);
        MoveEntry(autoColumnWidths, fromIndex, toIndex);

        // Keep the sort indicator tracking the same logical column.
        sortColumnIdx = RemapReorderedIndex(sortColumnIdx, fromIndex, toIndex);

        // The current cell follows its column; a cell block keeps its two edge columns.
        currentCol = RemapReorderedIndex(currentCol, fromIndex, toIndex);
        anchorCol = RemapReorderedIndex(anchorCol, fromIndex, toIndex);
        foreach (var block in cellBlocks)
        {
            block.ColA = RemapReorderedIndex(block.ColA, fromIndex, toIndex);
            block.ColB = RemapReorderedIndex(block.ColB, fromIndex, toIndex);
        }

        if (editingCol >= 0)
        {
            editingCol = RemapReorderedIndex(editingCol, fromIndex, toIndex);
        }

        LayoutChanged();
    }

    private static void MoveEntry(float?[]? widths, int from, int to)
    {
        if (widths is null || from >= widths.Length || to >= widths.Length)
        {
            return;
        }

        float? moved = widths[from];
        if (from < to)
        {
            Array.Copy(widths, from + 1, widths, from, to - from);
        }
        else
        {
            Array.Copy(widths, to, widths, to + 1, from - to);
        }

        widths[to] = moved;
    }

    /// <summary>
    /// Maps a column index through a move of the column at <paramref name="from"/>
    /// to <paramref name="to"/> — the same permutation the columns list undergoes
    /// (remove at <paramref name="from"/>, insert at <paramref name="to"/>). A
    /// negative index (e.g. "no sort", -1) is returned unchanged.
    /// </summary>
    static int RemapReorderedIndex(int index, int from, int to)
    {
        if (index < 0)
        {
            return index;
        }
        if (index == from)
        {
            return to;
        }
        if (from < to)
        {
            return index > from && index <= to ? index - 1 : index;
        }
        return index >= to && index < from ? index + 1 : index;
    }

    ColumnPin? ITabularDataNode.GetColumnPin(int col)
    {
        if (col < 0 || col >= Columns.Count)
        {
            return null;
        }
        return Columns[col].pinValue;
    }

    bool ITabularDataNode.HasLeftPinnedColumns
    {
        get
        {
            for (int i = 0; i < Columns.Count; i++)
            {
                if (Columns[i].pinValue == ColumnPin.Left)
                {
                    return true;
                }
            }
            return false;
        }
    }

    bool ITabularDataNode.HasRightPinnedColumns
    {
        get
        {
            for (int i = 0; i < Columns.Count; i++)
            {
                if (Columns[i].pinValue == ColumnPin.Right)
                {
                    return true;
                }
            }
            return false;
        }
    }

    int ITabularDataNode.HoveredHeaderCol
    {
        get => hoveredHeaderCol;
        set => hoveredHeaderCol = value;
    }

    bool ITabularDataNode.IsNearColumnBorder
    {
        get => isNearColumnBorder;
        set => isNearColumnBorder = value;
    }

    // ── Grouping ──────────────────────────────────────────────────────

    bool ITabularDataNode.IsGrouped
    {
        get
        {
            if (groupKeySelector == null)
            {
                return false;
            }
            if (groupedSections == null)
            {
                RebuildGroupedRows();
            }
            return groupedSections != null && groupedSections.Length > 0;
        }
    }
    int ITabularDataNode.GroupCount => groupedSections?.Length ?? 0;

    string ITabularDataNode.GetGroupKey(int groupIndex)
    {
        if (groupedSections == null || groupIndex < 0 || groupIndex >= groupedSections.Length)
        {
            return "";
        }
        return groupedSections[groupIndex].Key;
    }

    int ITabularDataNode.GetGroupRowCount(int groupIndex)
    {
        if (groupedSections == null || groupIndex < 0 || groupIndex >= groupedSections.Length)
        {
            return 0;
        }
        return groupedSections[groupIndex].RowIndices.Length;
    }

    bool ITabularDataNode.IsGroupCollapsed(int groupIndex)
    {
        if (groupedSections == null || groupIndex < 0 || groupIndex >= groupedSections.Length)
        {
            return false;
        }
        string key = groupedSections[groupIndex].Key;
        if (groupCollapsed.TryGetValue(key, out bool collapsed))
        {
            return collapsed;
        }
        // Check per-group predicate or global default
        if (groupsCollapsedPredicate != null)
        {
            return groupsCollapsedPredicate(key);
        }
        return groupsCollapsedByDefaultFlag;
    }

    int ITabularDataNode.GetGroupDataRowIndex(int groupIndex, int rowInGroup)
    {
        if (groupedSections == null || groupIndex < 0 || groupIndex >= groupedSections.Length)
        {
            return 0;
        }
        var section = groupedSections[groupIndex];
        if (rowInGroup < 0 || rowInGroup >= section.RowIndices.Length)
        {
            return 0;
        }
        return section.RowIndices[rowInGroup];
    }

    void ITabularDataNode.ToggleGroupCollapse(int groupIndex)
    {
        // Sections are built lazily on first use; a toggle before anything else asked must not be lost.
        if (groupedSections == null && groupKeySelector != null)
        {
            RebuildGroupedRows();
        }

        if (groupedSections == null || groupIndex < 0 || groupIndex >= groupedSections.Length)
        {
            return;
        }
        string key = groupedSections[groupIndex].Key;
        bool current = ((ITabularDataNode)this).IsGroupCollapsed(groupIndex);
        groupCollapsed[key] = !current;
    }

    /// <summary>
    /// Rebuilds the grouped sections from the current data + sort state.
    /// Called after sort changes or when data is first laid out.
    /// </summary>
    internal void RebuildGroupedRows()
    {
        if (groupKeySelector == null)
        {
            groupedSections = null;
            return;
        }

        if (isFilterStale)
        {
            // Filtering groups what is left.
            EnsureFiltered();
            return;
        }

        var items = Items.Value;
        // When filtering is active, use filtered row count instead of total
        int count = filteredIndices != null ? filteredIndices.Length
                  : sortedIndices != null ? sortedIndices.Length
                  : items.Count;
        if (count == 0)
        {
            groupedSections = Array.Empty<GroupedSection>();
            return;
        }

        // Build index mapping (respects current sort and filter order)
        var groups = new Dictionary<string, List<int>>();
        var groupOrder = new List<string>();
        for (int i = 0; i < count; i++)
        {
            int dataIdx = sortedIndices != null ? sortedIndices[i]
                        : filteredIndices != null ? filteredIndices[i]
                        : i;
            string key = groupKeySelector(items[dataIdx])?.ToString() ?? "(null)";
            if (!groups.TryGetValue(key, out var list))
            {
                list = new List<int>();
                groups[key] = list;
                groupOrder.Add(key);
            }
            // Store display-order index (i), not data index — GetCellText uses MapRow
            list.Add(i);
        }

        // Sort group keys if requested
        if (groupOrderValue == GroupOrder.Ascending)
        {
            groupOrder.Sort(StringComparer.OrdinalIgnoreCase);
        }
        else if (groupOrderValue == GroupOrder.Descending)
        {
            groupOrder.Sort(StringComparer.OrdinalIgnoreCase);
            groupOrder.Reverse();
        }
        // GroupOrder.Preserve keeps insertion order

        var sections = new GroupedSection[groupOrder.Count];
        for (int i = 0; i < groupOrder.Count; i++)
        {
            sections[i] = new GroupedSection(groupOrder[i], groups[groupOrder[i]].ToArray());
        }
        groupedSections = sections;
    }

    // ── Filtering ─────────────────────────────────────────────────────

    bool ITabularDataNode.HasFilterRow => filterRowEnabled;

    string ITabularDataNode.GetColumnFilter(int col)
    {
        if (columnFilters == null || col < 0 || col >= columnFilters.Length)
        {
            return "";
        }
        return columnFilters[col];
    }

    void ITabularDataNode.SetColumnFilter(int col, string value)
    {
        if (col < 0 || col >= Columns.Count)
        {
            return;
        }
        if (columnFilters == null)
        {
            columnFilters = new string[Columns.Count];
            Array.Fill(columnFilters, "");
        }
        columnFilters[col] = value ?? "";
        if (IsFilteredByCaller)
        {
            RequestFilter();
            return;
        }

        RebuildFilteredIndices();
    }

    int ITabularDataNode.ActiveFilterCol
    {
        get => activeFilterCol;
        set => activeFilterCol = value;
    }

    int ITabularDataNode.FilterCursorPos
    {
        get => filterCursorPos;
        set => filterCursorPos = value;
    }

    int ITabularDataNode.FilteredRowCount => ((ITabularDataNode)this).RowCount;

    bool ITabularDataNode.HasActiveFilter
    {
        get
        {
            if (columnFilters != null)
            {
                for (int i = 0; i < columnFilters.Length; i++)
                {
                    if (columnFilters[i].Length > 0)
                    {
                        return true;
                    }
                }
            }
            string globalText = globalFilterBinding?.Value ?? "";
            return globalText.Length > 0;
        }
    }

    string ITabularDataNode.GlobalFilterText => globalFilterBinding?.Value ?? "";

    // ── Row detail ────────────────────────────────────────────────────

    bool ITabularDataNode.HasRowDetail => rowDetailRenderer != null || rowDetailTextGetter != null;

    RowDetailMode ITabularDataNode.RowDetailModeValue => rowDetailModeValue;

    bool ITabularDataNode.IsRowExpanded(int row) => expandedRows.Contains(row);

    float ITabularDataNode.GetRowDetailHeight(int row)
    {
        string text = ((ITabularDataNode)this).GetRowDetailText(row);
        int lineCount = Math.Max(1, text.Split('\n').Length);
        return 16f + lineCount * 18f;
    }

    void ITabularDataNode.ToggleRowDetail(int row)
    {
        if (!expandedRows.Remove(row))
        {
            if (rowDetailModeValue == Cascade.UI.RowDetailMode.Single)
            {
                expandedRows.Clear();
            }
            expandedRows.Add(row);
        }
    }

    string ITabularDataNode.GetRowDetailText(int row)
    {
        int dataRow = MapRow(row);
        var items = Items.Value;
        if (dataRow < 0 || dataRow >= items.Count)
        {
            return "";
        }
        var item = items[dataRow];
        if (rowDetailTextGetter != null)
        {
            return rowDetailTextGetter(item) ?? "";
        }
        if (rowDetailRenderer != null)
        {
            var node = rowDetailRenderer(item);
            return node?.ToString() ?? "";
        }
        return "";
    }

    // ── Aggregate row ────────────────────────────────────────────────

    bool ITabularDataNode.HasAggregateRow => aggregatePosition.HasValue && aggregates != null && aggregates.Count > 0;

    AggregatePosition ITabularDataNode.AggregatePos => aggregatePosition ?? AggregatePosition.Bottom;

    float ITabularDataNode.GetAggregateRowHeight() => ((ITabularDataNode)this).GetRowHeight() + 4f;

    string ITabularDataNode.GetAggregateText(int col)
    {
        if (aggregates == null || col < 0 || col >= Columns.Count)
        {
            return "";
        }

        string colHeader = Columns[col].Header;
        foreach (var agg in aggregates)
        {
            if (string.Equals(agg.ColumnHeader, colHeader, StringComparison.Ordinal) && agg.Compute != null)
            {
                var items = Items.Value;
                // Use filtered data if filters are active
                IReadOnlyList<T> dataSource;
                if (filteredIndices != null)
                {
                    var filtered = new List<T>(filteredIndices.Length);
                    for (int i = 0; i < filteredIndices.Length; i++)
                    {
                        filtered.Add(items[filteredIndices[i]]);
                    }
                    dataSource = filtered;
                }
                else
                {
                    dataSource = items;
                }

                try
                {
                    object result = agg.Compute(dataSource);
                    if (agg.Format != null)
                    {
                        return string.Format($"{{0:{agg.Format}}}", result);
                    }
                    return result?.ToString() ?? "";
                }
                catch
                {
                    return "ERR";
                }
            }
        }
        return "";
    }

    // ── Frozen rows ──────────────────────────────────────────────────

    int ITabularDataNode.FrozenRowCount => Math.Min(frozenRowCount, ((ITabularDataNode)this).RowCount);

    // ── Undo / Redo ──────────────────────────────────────────────────

    bool ITabularDataNode.IsUndoEnabled => undoEnabledValue;

    UndoStack? ITabularDataNode.GetUndoStack()
    {
        if (!undoEnabledValue)
        {
            return null;
        }
        EnsureUndoStack();
        return undoStack;
    }

    bool ITabularDataNode.UndoEdit()
    {
        if (!undoEnabledValue || undoStack == null || !undoStack.CanUndo)
        {
            return false;
        }
        undoStack.Undo();
        InvalidateCellCache();
        return true;
    }

    bool ITabularDataNode.RedoEdit()
    {
        if (!undoEnabledValue || undoStack == null || !undoStack.CanRedo)
        {
            return false;
        }
        undoStack.Redo();
        InvalidateCellCache();
        return true;
    }

    private void EnsureUndoStack()
    {
        undoStack ??= new UndoStack(undoDepthValue);
    }

    private static void ApplyCellValue(T item, DataGridColumn<T> column, string value)
    {
        if (column.editWrite is { } write)
        {
            write([item], value);
        }
        else if (column.textSetter != null)
        {
            column.textSetter(item, value);
        }
        else if (column.objectSetter != null)
        {
            object? parsed = ParseEditValue(value, column);
            if (parsed != null)
            {
                column.objectSetter(item, parsed);
            }
        }
    }

    // ── Clipboard ────────────────────────────────────────────────────

    bool ITabularDataNode.IsClipboardEnabled => clipboardEnabled;

    async Task ITabularDataNode.CopyCellsAsync()
    {
        if (!clipboardEnabled)
        {
            return;
        }

        string text = SelectionAsTsv();
        if (text.Length > 0)
        {
            await Clipboard.WriteTextAsync(text);
        }
    }

    /// <summary>
    /// The selection as tab-separated text, rows and columns in screen order: a cell block as its
    /// rectangle (several blocks as their bounding columns, cells outside a block left empty), the
    /// current cell in Single mode, or whole rows (visible columns) when rows are selected.
    /// </summary>
    internal string SelectionAsTsv()
    {
        CollectSelection(out var rows, out var cols, out bool cellBased);
        if (rows.Count == 0 || cols.Count == 0)
        {
            return "";
        }

        ITabularDataNode tdn = this;
        var sb = new System.Text.StringBuilder();
        foreach (int row in rows)
        {
            for (int i = 0; i < cols.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append('\t');
                }

                if (!cellBased || ((ITabularCellGrid)this).IsCellSelected(row, cols[i]))
                {
                    sb.Append(tdn.GetCellText(row, cols[i]));
                }
            }

            sb.Append("\r\n");
        }

        return sb.ToString();
    }

    async Task<bool> ITabularDataNode.CutCellsAsync()
    {
        if (!clipboardEnabled)
        {
            return false;
        }

        // Copy first, then clear exactly the cells that were copied, as one undo step.
        CollectSelection(out var rows, out var cols, out bool cellBased);
        string text = SelectionAsTsv();
        if (text.Length == 0)
        {
            return false;
        }

        await Clipboard.WriteTextAsync(text);

        var cells = new List<(int Row, int Col)>(rows.Count * cols.Count);
        foreach (int row in rows)
        {
            foreach (int col in cols)
            {
                if (!cellBased || ((ITabularCellGrid)this).IsCellSelected(row, col))
                {
                    cells.Add((row, col));
                }
            }
        }

        return ClearCells(cells, "Cut");
    }

    async Task<bool> ITabularDataNode.PasteCellsAsync()
    {
        if (!clipboardEnabled)
        {
            return false;
        }

        var content = await Clipboard.GetContentAsync();
        if (!content.HasText)
        {
            return false;
        }

        string? text = await content.GetTextAsync();
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        // Interception point (OnPaste): before parsing and before the undo batch opens, so a
        // rejected paste leaves no partial writes and no undo entry.
        if (onPasteValidator is not null && !onPasteValidator(text))
        {
            return false;
        }

        return PasteText(text);
    }

    /// <summary>
    /// Writes tab-separated <paramref name="text"/> into the grid from the current cell: each line
    /// into the next row on screen, each value into the next visible column. Read-only and toggle
    /// cells are skipped (their value is not written, the column still advances); values past the
    /// last row or column are dropped. One undo step.
    /// </summary>
    internal bool PasteText(string text)
    {
        var lines = new List<string>(text.Split('\n'));
        if (lines.Count > 0 && lines[^1].TrimEnd('\r').Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        if (lines.Count == 0)
        {
            return false;
        }

        ITabularDataNode tdn = this;
        int startRow = selectedRowIdx >= 0 ? selectedRowIdx : TabularNavigation.First(this);
        int startCol = TabularCellNavigation.Clamp(this, currentCol);
        if (startRow < 0 || startCol < 0)
        {
            return false;
        }

        var items = Items.Value;
        bool anyPasted = false;

        IDisposable? batch = null;
        if (undoEnabledValue)
        {
            EnsureUndoStack();
            batch = undoStack!.BeginBatch("Paste");
        }

        try
        {
            int targetRow = startRow;
            for (int lineIdx = 0; lineIdx < lines.Count && targetRow >= 0; lineIdx++)
            {
                int dataRow = MapRow(targetRow);
                if ((uint)dataRow >= (uint)items.Count)
                {
                    break;
                }

                string[] cells = lines[lineIdx].TrimEnd('\r').Split('\t');
                var item = items[dataRow];
                bool rowChanged = false;

                int col = startCol;
                for (int cellIdx = 0; cellIdx < cells.Length && col >= 0; cellIdx++, col = TabularCellNavigation.Next(this, col, +1))
                {
                    if (!tdn.IsColumnEditable(col) || tdn.IsBoolColumn(col))
                    {
                        continue;
                    }

                    string newVal = cells[cellIdx];
                    var column = Columns[col];

                    if (undoEnabledValue)
                    {
                        string oldVal = column.textGetter != null
                            ? column.textGetter(item) ?? ""
                            : column.objectGetter != null
                                ? column.objectGetter(item)?.ToString() ?? ""
                                : "";

                        int capturedDataRow = dataRow;
                        int capturedCol = col;

                        // Invalidate the row's cached text in each lambda so the apply,
                        // undo, and redo all refresh GetCellText — same reason as
                        // CommitEdit/ApplyBatchEdit (no INotifyPropertyChanged).
                        undoStack!.Execute(UndoCommand.Create(
                            $"Paste {column.Header}",
                            () => { ApplyCellValue(items[capturedDataRow], Columns[capturedCol], newVal); InvalidateCellCache(capturedDataRow); },
                            () => { ApplyCellValue(items[capturedDataRow], Columns[capturedCol], oldVal); InvalidateCellCache(capturedDataRow); }));
                    }
                    else
                    {
                        ApplyCellValue(item, column, newVal);
                        InvalidateCellCache(dataRow);
                    }

                    anyPasted = true;
                    rowChanged = true;
                }

                if (rowChanged)
                {
                    onChangeHandler?.Invoke(item);
                    tdn.ValidateRow(targetRow);
                }

                int next = TabularNavigation.Step(this, targetRow, 1);
                targetRow = next == targetRow ? -1 : next;
            }
        }
        finally
        {
            batch?.Dispose();
        }

        return anyPasted;
    }

    // ── Batch edit ───────────────────────────────────────────────────

    bool ITabularDataNode.IsBatchEditEnabled => batchEditEnabled;

    void ITabularDataNode.ApplyBatchEdit(int col, string value)
    {
        if (!batchEditEnabled || col < 0 || col >= Columns.Count)
        {
            return;
        }
        if (!((ITabularDataNode)this).IsColumnEditable(col))
        {
            return;
        }

        WriteInlineEdit(Columns[col], InlineEditTargets(SelectedRowsInDisplayOrder()), value);
    }

    // ── Export ───────────────────────────────────────────────────────

    bool ITabularDataNode.IsExportEnabled => isExportEnabled;

    string ITabularDataNode.ExportCsv(GridExportOptions? options)
    {
        if (!isExportEnabled)
        {
            return "";
        }

        var opts = options ?? new GridExportOptions();
        var sb = new System.Text.StringBuilder();
        var items = Items.Value;
        ITabularDataNode tdn = this;

        // Headers
        if (opts.IncludeHeaders)
        {
            bool first = true;
            for (int c = 0; c < Columns.Count; c++)
            {
                if (!opts.IncludeHiddenCols && !tdn.GetColumnVisible(c))
                {
                    continue;
                }
                if (!first)
                {
                    sb.Append(opts.Delimiter);
                }
                first = false;
                AppendCsvField(sb, Columns[c].Header, opts.Delimiter);
            }
            sb.AppendLine();
        }

        // Data rows — respect current sort/filter order
        int rowCount = filteredIndices?.Length ?? items.Count;
        for (int r = 0; r < rowCount; r++)
        {
            int dataRow = MapRow(r);
            if (dataRow < 0 || dataRow >= items.Count)
            {
                continue;
            }

            bool first = true;
            for (int c = 0; c < Columns.Count; c++)
            {
                if (!opts.IncludeHiddenCols && !tdn.GetColumnVisible(c))
                {
                    continue;
                }
                if (!first)
                {
                    sb.Append(opts.Delimiter);
                }
                first = false;
                AppendCsvField(sb, tdn.GetCellText(r, c), opts.Delimiter);
            }
            sb.AppendLine();
        }

        return sb.ToString();
    }

    private static void AppendCsvField(System.Text.StringBuilder sb, string value, char delimiter)
    {
        string delimStr = delimiter.ToString();
        bool needsQuoting = value.Contains(delimStr, StringComparison.Ordinal) ||
                            value.Contains('"', StringComparison.Ordinal) ||
                            value.Contains('\n', StringComparison.Ordinal) ||
                            value.Contains('\r', StringComparison.Ordinal);
        if (needsQuoting)
        {
            sb.Append('"');
            sb.Append(value.Replace("\"", "\"\"", StringComparison.Ordinal));
            sb.Append('"');
        }
        else
        {
            sb.Append(value);
        }
    }

    // ── Layout persistence ──────────────────────────────────────────

    GridLayoutState ITabularDataNode.SaveLayout()
    {
        var order = new string[Columns.Count];
        var widths = new Dictionary<string, float>();
        var visibility = new Dictionary<string, bool>();

        for (int c = 0; c < Columns.Count; c++)
        {
            var col = Columns[c];
            order[c] = col.Header;
            // Only widths the user chose: the others may be declared otherwise next time.
            if (WidthOverride(c) is { } w)
            {
                widths[col.Header] = w;
            }
            visibility[col.Header] = ((ITabularDataNode)this).GetColumnVisible(c);
        }

        return new GridLayoutState
        {
            ColumnOrder = order,
            ColumnWidths = widths,
            ColumnVisibility = visibility,
            SortColumn = ShownSortColumn >= 0 && ShownSortColumn < Columns.Count
                ? Columns[ShownSortColumn].Header
                : null,
            SortDirectionValue = ShownSortColumn >= 0 ? ShownSortDirection : null,
            Sort = ShownSort,
        };
    }

    bool ITabularDataNode.HasPendingLayoutRestore => restoredLayout != null;

    void ITabularDataNode.ApplyRestoredLayout()
    {
        if (restoredLayout == null)
        {
            return;
        }

        var layout = restoredLayout;
        restoredLayout = null;
        isArranged = true;
        PutInOrder(layout.ColumnOrder);

        // Restore column widths, on the grid and not in the caller's column definitions
        for (int c = 0; c < Columns.Count; c++)
        {
            if (layout.ColumnWidths.TryGetValue(Columns[c].Header, out float w))
            {
                ((ITabularDataNode)this).SetColumnWidth(c, w);
            }
        }

        // Restore column visibility
        runtimeColumnVisibility ??= new Dictionary<int, bool>();
        for (int c = 0; c < Columns.Count; c++)
        {
            if (layout.ColumnVisibility.TryGetValue(Columns[c].Header, out bool vis))
            {
                runtimeColumnVisibility[c] = vis;
            }
        }

        // Restore sort state, unless the order is the caller's
        if (!IsSortedByCaller)
        {
            if (layout.Sort.Count > 0)
            {
                SetSort(layout.Sort);
            }
            else if (layout.SortColumn is not null && layout.SortDirectionValue is { } direction)
            {
                SetSort([new GridSort(layout.SortColumn, direction)]);
            }

            // The rows are put in that order when they are asked for.
            isFilterStale |= sortColumnIdx >= 0;
        }
    }

    // ── Column chooser ──────────────────────────────────────────────

    bool ITabularDataNode.IsColumnChooserEnabled => columnChooserEnabled;
    bool ITabularDataNode.IsColumnChooserOpen => columnChooserOpen;

    void ITabularDataNode.ToggleColumnChooser()
    {
        columnChooserOpen = !columnChooserOpen;
        columnChooserHoverIndex = -1;
    }

    bool ITabularDataNode.GetColumnVisible(int col)
    {
        if (col < 0 || col >= Columns.Count)
        {
            return false;
        }
        // Runtime visibility overrides take priority
        if (runtimeColumnVisibility != null && runtimeColumnVisibility.TryGetValue(col, out bool vis))
        {
            return vis;
        }
        // Then check the configuration-time visibility map
        if (columnVisibilityMap != null && columnVisibilityMap.TryGetValue(Columns[col].Header, out bool mapVis))
        {
            return mapVis;
        }
        // Fall back to the column's default
        return Columns[col].visibleValue;
    }

    void ITabularDataNode.ToggleColumnVisibility(int col)
    {
        if (col < 0 || col >= Columns.Count)
        {
            return;
        }
        runtimeColumnVisibility ??= new Dictionary<int, bool>();
        bool current = ((ITabularDataNode)this).GetColumnVisible(col);
        // Don't allow hiding the last visible column
        if (current && ((ITabularDataNode)this).VisibleColumnCount <= 1)
        {
            return;
        }
        runtimeColumnVisibility[col] = !current;
        LayoutChanged();
    }

    int ITabularDataNode.VisibleColumnCount
    {
        get
        {
            int count = 0;
            for (int c = 0; c < Columns.Count; c++)
            {
                if (((ITabularDataNode)this).GetColumnVisible(c))
                {
                    count++;
                }
            }
            return count;
        }
    }

    Rect ITabularDataNode.ColumnChooserBounds
    {
        get => columnChooserBounds;
        set => columnChooserBounds = value;
    }

    int ITabularDataNode.ColumnChooserHoverIndex
    {
        get => columnChooserHoverIndex;
        set => columnChooserHoverIndex = value;
    }

    Rect ITabularDataNode.ColumnChooserButtonBounds
    {
        get => columnChooserButtonBounds;
        set => columnChooserButtonBounds = value;
    }

    // ── Validation ────────────────────────────────────────────────────

    bool ITabularDataNode.HasCellError(int row, int col)
    {
        int dataRow = MapRow(row);
        return validationErrors.ContainsKey((dataRow, col));
    }

    string? ITabularDataNode.GetCellErrorMessage(int row, int col)
    {
        int dataRow = MapRow(row);
        if (validationErrors.TryGetValue((dataRow, col), out var result))
        {
            return result.Message;
        }
        return null;
    }

    int ITabularDataNode.HoveredColIndex
    {
        get => hoveredColIndex;
        set
        {
            hoveredSince = hoveredColIndex == value ? hoveredSince : System.Diagnostics.Stopwatch.GetTimestamp();
            hoveredColIndex = value;
        }
    }

    void ITabularDataNode.ValidateRow(int displayRow)
    {
        int dataRow = MapRow(displayRow);
        var items = Items.Value;
        if (dataRow < 0 || dataRow >= items.Count)
        {
            return;
        }

        var item = items[dataRow];

        // Run per-cell validators
        for (int c = 0; c < Columns.Count; c++)
        {
            var column = Columns[c];
            if (column.cellValidator != null)
            {
                object? cellValue = column.objectGetter != null
                    ? column.objectGetter(item)
                    : column.textGetter != null
                        ? column.textGetter(item)
                        : column.boolGetter != null
                            ? (object)column.boolGetter(item)
                            : null;

                var result = column.cellValidator(cellValue!);
                if (result.Status == ValidationStatus.Error)
                {
                    validationErrors[(dataRow, c)] = result;
                }
                else
                {
                    validationErrors.Remove((dataRow, c));
                }
            }
        }

        // Run row-level validator (produces errors keyed to col -1)
        if (rowValidator != null)
        {
            var rowResult = rowValidator(item);
            if (rowResult.Status == ValidationStatus.Error)
            {
                validationErrors[(dataRow, -1)] = rowResult;
            }
            else
            {
                validationErrors.Remove((dataRow, -1));
            }
        }
    }

    // ── Virtualization & Scroll ───────────────────────────────────────

    float ITabularDataNode.ScrollOffsetY
    {
        get => scrollOffsetY;
        set => scrollOffsetY = Math.Clamp(value, 0, ((ITabularDataNode)this).MaxScrollOffsetY);
    }

    float ITabularDataNode.ScrollOffsetX
    {
        get => scrollOffsetX;
        set => scrollOffsetX = Math.Clamp(value, 0, ((ITabularDataNode)this).MaxScrollOffsetX);
    }

    TabularScrollbar? ITabularDataNode.Scrollbar { get; set; }

    float ITabularDataNode.MaxScrollOffsetY
    {
        get
        {
            float content = ((ITabularDataNode)this).TotalContentHeight;
            // The last row can be brought clear of the scrollbar along the bottom.
            return Math.Max(0, content + (maxScrollOffsetX > 0f ? TabularScrollbar.HitWidth : 0f) - viewportHeight);
        }
    }

    float ITabularDataNode.MaxScrollOffsetX => maxScrollOffsetX;

    bool ITabularDataNode.ScrollsSideways => scrollsSideways;

    TabularScrollbar? ITabularDataNode.HorizontalScrollbar { get; set; }

    void ITabularDataNode.SetColumnExtent(float content, float viewport)
    {
        maxScrollOffsetX = Math.Max(0f, content - viewport);
        scrollOffsetX = Math.Min(scrollOffsetX, maxScrollOffsetX);
    }

    float ITabularDataNode.ViewportHeight
    {
        get => viewportHeight;
        set => viewportHeight = value;
    }

    float ITabularDataNode.TotalContentHeight => ComputeTotalDataContentHeight();

    int ITabularDataNode.VirtualizationBufferRows => virtualizationBufferRows;

    int? ITabularDataNode.MaxVisibleRows => maxVisibleRows;

    void ITabularDataNode.ScrollIntoView(int displayRow)
    {
        var tdn = (ITabularDataNode)this;
        float rowHeight = tdn.GetRowHeight();

        // The row's top in the data content, from the same geometry the painter and the hit tests
        // use. A row in a collapsed group is not on screen, so there is nothing to scroll to (this
        // used to scroll to the end of the content instead).
        if (!TabularRowGeometry.TryGetRowContentTop(tdn, displayRow, out float rowTop))
        {
            return;
        }

        float rowBottom = rowTop + rowHeight;

        if (rowTop < scrollOffsetY)
        {
            tdn.ScrollOffsetY = rowTop;
        }
        else if (rowBottom > scrollOffsetY + viewportHeight)
        {
            tdn.ScrollOffsetY = rowBottom - viewportHeight;
        }
    }

    private float ComputeTotalDataContentHeight()
    {
        var tdn = (ITabularDataNode)this;
        float rowHeight = tdn.GetRowHeight();
        const float groupHeaderHeight = 32f;
        float total = 0;

        if (tdn.IsGrouped)
        {
            for (int g = 0; g < tdn.GroupCount; g++)
            {
                total += groupHeaderHeight;
                if (!tdn.IsGroupCollapsed(g))
                {
                    int groupRowCount = tdn.GetGroupRowCount(g);
                    total += groupRowCount * rowHeight;

                    if (tdn.HasRowDetail)
                    {
                        for (int r = 0; r < groupRowCount; r++)
                        {
                            int dataRow = tdn.GetGroupDataRowIndex(g, r);
                            if (tdn.IsRowExpanded(dataRow))
                            {
                                total += tdn.GetRowDetailHeight(dataRow);
                            }
                        }
                    }
                }
            }
        }
        else
        {
            total = tdn.RowCount * rowHeight;

            if (tdn.HasRowDetail)
            {
                for (int r = 0; r < tdn.RowCount; r++)
                {
                    if (tdn.IsRowExpanded(r))
                    {
                        total += tdn.GetRowDetailHeight(r);
                    }
                }
            }
        }

        return total;
    }

    /// <summary>
    /// Rebuilds filtered indices from the current column filters and global filter.
    /// Called when any filter text changes. Also rebuilds sort and groups.
    /// </summary>
    internal void RebuildFilteredIndices()
    {
        isFilterStale = false;
        var items = Items.Value;
        int dataCount = items.Count;
        string globalText = globalFilterBinding?.Value ?? "";
        bool hasAnyFilter = !IsFilteredByCaller && globalText.Length > 0;

        if (!IsFilteredByCaller && !hasAnyFilter && columnFilters != null)
        {
            for (int i = 0; i < columnFilters.Length; i++)
            {
                if (columnFilters[i].Length > 0)
                {
                    hasAnyFilter = true;
                    break;
                }
            }
        }

        if (!hasAnyFilter)
        {
            filteredIndices = null;
        }
        else
        {
            var passing = new List<int>(dataCount);
            for (int r = 0; r < dataCount; r++)
            {
                if (RowPassesFilter(items[r], r, globalText))
                {
                    passing.Add(r);
                }
            }
            filteredIndices = passing.ToArray();
        }

        // Rebuild sort from new filtered set
        if (sortColumnIdx >= 0 && sortableEnabled)
        {
            RebuildSortedIndices();
        }
        else
        {
            sortedIndices = null;
        }

        // Rebuild groups
        RebuildGroupedRows();

        // Clear selection
        areGivenRowsShown = false;
        selectedRowIdx = -1;
        selectedRows.Clear();
        anchorRow = -1;
        ResetCellBlocks();
    }

    private bool RowPassesFilter(T item, int dataRow, string globalText)
    {
        // Check per-column filters
        if (columnFilters != null)
        {
            for (int c = 0; c < Columns.Count && c < columnFilters.Length; c++)
            {
                string filter = columnFilters[c];
                if (filter.Length == 0)
                {
                    continue;
                }
                string cellText = GetRawCellText(item, c);
                if (!cellText.Contains(filter, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }
        }

        // Check global filter
        if (globalText.Length > 0)
        {
            bool found = false;
            for (int c = 0; c < Columns.Count; c++)
            {
                string cellText = GetRawCellText(item, c);
                if (cellText.Contains(globalText, StringComparison.OrdinalIgnoreCase))
                {
                    found = true;
                    break;
                }
            }
            if (!found)
            {
                return false;
            }
        }

        return true;
    }

    private string GetRawCellText(T item, int col)
    {
        var column = Columns[col];
        if (column.textGetter != null)
        {
            return column.textGetter(item) ?? "";
        }
        if (column.objectGetter != null)
        {
            object? val = column.objectGetter(item);
            if (column.formatString != null && val is IFormattable fmt)
            {
                return fmt.ToString(column.formatString, null);
            }
            return val?.ToString() ?? "";
        }
        if (column.boolGetter != null)
        {
            return column.boolGetter(item) ? "True" : "False";
        }
        if (column.computeFunc != null)
        {
            object? val = column.computeFunc(item);
            return val?.ToString() ?? "";
        }
        return "";
    }

    private static object? ParseEditValue(string text, DataGridColumn<T> column)
    {
        if (column.objectGetter != null)
        {
            // For Number columns, try decimal first (most common in financial/business data)
            // This prevents type mismatches where "50" parses as int but setter expects decimal
            if (column.kind == DataColumnKind.Number)
            {
                if (decimal.TryParse(text, System.Globalization.NumberStyles.Currency,
                    System.Globalization.CultureInfo.CurrentCulture, out decimal decVal))
                {
                    return decVal;
                }
                if (double.TryParse(text, System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.CurrentCulture, out double dblVal))
                {
                    return dblVal;
                }
                if (int.TryParse(text, out int intVal))
                {
                    return intVal;
                }
                return text;
            }

            // For other column types, try common numeric types
            if (int.TryParse(text, out int intVal2))
            {
                return intVal2;
            }
            if (decimal.TryParse(text, out decimal decVal2))
            {
                return decVal2;
            }
            if (double.TryParse(text, out double dblVal2))
            {
                return dblVal2;
            }
            if (DateTime.TryParse(text, out DateTime dtVal))
            {
                return dtVal;
            }
            return text;
        }
        return text;
    }

    void ITabularDataNode.ApplySort(int col, bool isAdding)
    {
        if (!sortableEnabled)
        {
            return;
        }

        GridSort[] wanted = SortAfterClick(ShownSort, Columns[col].Header, isAdding);
        if (IsSortedByCaller)
        {
            onSortRequested!(wanted);
            return;
        }

        SetSort(wanted);
        RebuildSortedIndices();

        // Clear selection since row indices changed
        areGivenRowsShown = false;
        selectedRowIdx = -1;
        selectedRows.Clear();
        anchorRow = -1;
        ResetCellBlocks();

        // Rebuild groups from new sort order
        RebuildGroupedRows();
        LayoutChanged();
    }

    /// <summary>
    /// Rebuilds the display order for the current sort column and direction, without the
    /// direction toggling that <see cref="ITabularDataNode.ApplySort"/> applies. Separate so a
    /// sort restored across a re-render lands in the order it was already in.
    /// </summary>
    private void RebuildSortedIndices()
    {
        if (IsSortedByCaller || (uint)sortColumnIdx >= (uint)Columns.Count)
        {
            sortedIndices = null;
            return;
        }

        // Build sorted index from filtered set (or all rows)
        var items = Items.Value;
        int count;
        if (filteredIndices != null)
        {
            count = filteredIndices.Length;
            sortedIndices = new int[count];
            Array.Copy(filteredIndices, sortedIndices, count);
        }
        else
        {
            count = items.Count;
            sortedIndices = new int[count];
            for (int i = 0; i < count; i++)
            {
                sortedIndices[i] = i;
            }
        }

        (DataGridColumn<T> Column, bool IsDescending)[] keys =
            [.. ShownSort.Select(part => (columns[ColumnAt(part.Column)], part.Direction == SortDirection.Descending))];
        Array.Sort(sortedIndices, (a, b) =>
        {
            foreach (var (column, isDescending) in keys)
            {
                int cmp = CompareSortValues(items[a], items[b], column);
                if (cmp != 0)
                {
                    return isDescending ? -cmp : cmp;
                }
            }

            // Rows that are the same in all of that stay in the order the data has.
            return a.CompareTo(b);
        });
    }

    private static int CompareSortValues(T itemA, T itemB, DataGridColumn<T> column)
    {
        if (column.objectGetter != null)
        {
            var valA = column.objectGetter(itemA);
            var valB = column.objectGetter(itemB);
            if (valA is IComparable compA)
            {
                return compA.CompareTo(valB);
            }
            return string.Compare(valA?.ToString() ?? "", valB?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);
        }
        if (column.textGetter != null)
        {
            return string.Compare(column.textGetter(itemA), column.textGetter(itemB), StringComparison.OrdinalIgnoreCase);
        }
        if (column.ratingGetter is not null)
        {
            return Nullable.Compare(column.ratingGetter(itemA), column.ratingGetter(itemB));
        }
        if (column.progressGetter is not null)
        {
            return column.progressGetter(itemA).CompareTo(column.progressGetter(itemB));
        }
        if (column.boolGetter != null)
        {
            return column.boolGetter(itemA).CompareTo(column.boolGetter(itemB));
        }
        if (column.computeFunc != null)
        {
            var valA = column.computeFunc(itemA);
            var valB = column.computeFunc(itemB);
            if (valA is IComparable compA)
            {
                return compA.CompareTo(valB);
            }
            return string.Compare(valA?.ToString() ?? "", valB?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);
        }
        return 0;
    }

    void ITabularDataNode.SelectRow(int row, bool ctrl, bool shift)
    {
        var items = Items.Value;
        // Display rows index the filtered order; past its end MapRow would read out of range.
        if (row < 0 || row >= ((ITabularDataNode)this).RowCount)
        {
            return;
        }

        // Range modes select cell blocks: a row click is a click on the current column's cell.
        if (IsRangeMode)
        {
            var kind = (ctrl, shift) switch
            {
                (true, true) => CellSelectKind.AddExtend,
                (true, false) => CellSelectKind.Add,
                (false, true) => CellSelectKind.Extend,
                _ => CellSelectKind.Replace,
            };
            int previousRow = selectedRowIdx;
            ((ITabularCellGrid)this).SelectCell(row, currentCol, kind);
            if (previousRow == row)
            {
                NotifyRowSelected(row);
            }

            return;
        }

        if (cellSelectionModeValue == CellSelectionMode.Single && !TabularCellNavigation.IsVisibleColumn(this, currentCol))
        {
            currentCol = TabularCellNavigation.FirstColumn(this);
            anchorCol = currentCol;
        }

        if (shift && anchorRow >= 0)
        {
            // The rows between anchor and row as they appear on screen: grouped, that is not the
            // display-index range (groups interleave display rows), and collapsed rows are skipped.
            // With Ctrl as well they are added to what is selected.
            if (!ctrl)
            {
                selectedRows.Clear();
            }

            TabularNavigation.AddVisualRange(this, anchorRow, row, selectedRows);
            selectedRowIdx = row;
        }
        else if (ctrl)
        {
            if (!selectedRows.Add(row))
            {
                selectedRows.Remove(row);
            }
            selectedRowIdx = row;
            anchorRow = row;
        }
        else
        {
            selectedRows.Clear();
            selectedRows.Add(row);
            selectedRowIdx = row;
            anchorRow = row;
        }

        TellSelectedRows();
        int dataRow = MapRow(row);
        if (dataRow >= 0 && dataRow < items.Count)
        {
            T item = items[dataRow];
            if (selectedBinding is { } binding)
            {
                binding.OnChange(item);
            }

            onSelectHandler?.Invoke(item);
        }
    }

    /// <summary>
    /// Makes the bound value the selection before rows are painted. See
    /// <see cref="DataTable{T}"/>'s implementation for the reasoning; this mirrors it, with the
    /// grid's extra filtered-index mapping.
    /// </summary>
    void ITabularDataNode.SyncSelectionFromBinding()
    {
        ShowGivenRows();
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
                ResetCellBlocks();
            }

            return;
        }

        int dataIndex = DataRowOf(wanted);
        if (dataIndex < 0)
        {
            return;
        }

        // Inverse of MapRow: which display row currently shows this data index. A filtered-out
        // item has no display row and is left unselected.
        int displayRow;
        if (sortedIndices is not null)
        {
            displayRow = Array.IndexOf(sortedIndices, dataIndex);
        }
        else if (filteredIndices is not null)
        {
            displayRow = Array.IndexOf(filteredIndices, dataIndex);
        }
        else
        {
            displayRow = dataIndex;
        }

        // The current row may have moved away from the selected one, with Ctrl and an arrow.
        if (displayRow < 0 || displayRow == selectedRowIdx || (selectedRows.Contains(displayRow) && !selectedRows.Contains(selectedRowIdx)))
        {
            return;
        }

        selectedRows.Clear();
        selectedRows.Add(displayRow);
        selectedRowIdx = displayRow;
        anchorRow = displayRow;
        ResetCellBlocks();
        if (IsRangeMode)
        {
            currentCol = TabularCellNavigation.Clamp(this, currentCol);
            anchorCol = currentCol;
            cellBlocks.Add(new CellBlock([displayRow], currentCol, currentCol));
        }
    }

    /// <summary>
    /// Where an item is in <see cref="Items"/>, or -1. This runs before every paint, so the selected row is
    /// looked at first and the caller's <see cref="FindRow"/> is used when there is one.
    /// </summary>
    private int DataRowOf(T wanted)
    {
        var items = Items.Value;
        if (findRow is not null)
        {
            int found = findRow(wanted);
            return (uint)found < (uint)items.Count ? found : -1;
        }

        var comparer = EqualityComparer<T>.Default;
        if ((uint)selectedRowIdx < (uint)((ITabularDataNode)this).RowCount)
        {
            int selected = MapRow(selectedRowIdx);
            if (comparer.Equals(items[selected], wanted))
            {
                return selected;
            }
        }

        for (int i = 0; i < items.Count; i++)
        {
            if (comparer.Equals(items[i], wanted))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Moves the selection <paramref name="delta"/> rows in the order they appear on screen —
    /// grouped, that is group by group with collapsed groups skipped, not display index + delta.
    /// </summary>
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
            return default;
        }

        var column = Columns[col];
        return new ColumnSizing(
            Fixed: column.widthValue,
            Override: WidthOverride(col),
            Min: column.minWidthValue,
            Max: column.maxWidthValue,
            Visible: ((ITabularDataNode)this).GetColumnVisible(col),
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

    /// <summary>Widths the user dragged. See <see cref="ITabularDataNode.ColumnWidthOverrides"/>.</summary>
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
            ThenSorts: thenSorts,
            SelectedRowIndex: selectedRowIdx,
            AnchorRow: anchorRow,
            SelectedRows: selectedRows.Count > 0 ? new RowRangeSet(selectedRows) : null,
            ScrollOffsetY: scrollOffsetY,
            ScrollOffsetX: scrollOffsetX,
            Cells: CaptureCellState(),
            GlobalFilterText: globalFilterBinding?.Value ?? "");

    void ITabularDataNode.RestoreInteractionState(TabularInteractionState state)
    {
        int rowCount = ((ITabularDataNode)this).RowCount;

        if (state.SortColumnIndex >= 0 && state.SortColumnIndex < Columns.Count)
        {
            sortColumnIdx = state.SortColumnIndex;
            currentSortDirection = state.SortDirection;
            thenSorts = state.ThenSorts ?? [];
            RebuildSortedIndices();
            RebuildGroupedRows();
        }

        // Another search shows other rows: the numbers mean nothing any more.
        scrollOffsetX = Math.Max(0f, state.ScrollOffsetX);
        if (!IsFilteredByCaller && state.GlobalFilterText != (globalFilterBinding?.Value ?? ""))
        {
            return;
        }

        selectedRowIdx = state.SelectedRowIndex < rowCount ? state.SelectedRowIndex : -1;
        anchorRow = state.AnchorRow < rowCount ? state.AnchorRow : -1;

        selectedRows.Clear();
        if (state.SelectedRows is { } rows)
        {
            selectedRows.CopyFrom(rows, rowCount);
        }

        // Assigned to the fields, not through the clamping setters: the replacement node has not
        // been painted yet, so viewportHeight is still 0 and MaxScrollOffsetY would clamp any
        // offset to zero — snapping the grid back to the top on every re-render. The painter
        // clamps on the next frame, once it knows the viewport.
        scrollOffsetY = Math.Max(0f, state.ScrollOffsetY);
        scrollOffsetX = Math.Max(0f, state.ScrollOffsetX);

        if (state.Cells is { } cells)
        {
            RestoreCellState(cells);
        }
    }

    string ITabularDataNode.GetCellText(int row, int col)
    {
        int dataRow = MapRow(row);
        int colCount = Columns.Count;
        var items = Items.Value;

        // Another number of rows (rows added or deleted) starts it anew; that is rare.
        var cache = cellTextCache;
        if (cache == null || !cache.Fits(items.Count, colCount))
        {
            cache = new CellTextCache(items.Count, colCount);
            cellTextCache = cache;
        }

        if (cache.Get(row, dataRow, col) is { } hit)
        {
            return hit;
        }

        var item = items[dataRow];
        var column = Columns[col];
        string text;

        if (column.textGetter != null)
        {
            text = column.textGetter(item);
        }
        else if (column.objectGetter != null)
        {
            var val = column.objectGetter(item);
            text = column.formatString != null
                ? string.Format(column.ComposedFormat, val)
                : val?.ToString() ?? "";
        }
        else if (column.boolGetter != null)
        {
            text = column.boolGetter(item) ? "true" : "false";
        }
        else if (column.ratingGetter is not null)
        {
            text = RatingText(column.ratingGetter(item));
        }
        else if (column.progressGetter is not null)
        {
            text = ProgressText(column.progressGetter(item));
        }
        else if (column.computeFunc != null)
        {
            var val = column.computeFunc(item);
            text = column.formatString != null
                ? string.Format(column.ComposedFormat, val)
                : val?.ToString() ?? "";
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
    /// is unchanged. Invalidated on edit commit, add/delete row.
    /// </summary>
    internal CellTextCache? cellTextCache;

    CellTextCache? ITabularDataNode.CellTextCache
    {
        get => cellTextCache;
        set => cellTextCache = value;
    }

    object? ITabularDataNode.CellTextCacheKey => Items.Value;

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
    /// <param name="dataRow">Index into <see cref="Items"/>'s value list.</param>
    public void InvalidateCellCache(int dataRow)
    {
        cellTextCache?.ClearRow(dataRow);
    }
}

/// <summary>
/// A column definition for <see cref="DataGrid{T}"/>.
/// </summary>
/// <typeparam name="T">The row data type.</typeparam>
public sealed class DataGridColumn<T>
{
    private DataGridColumn(string header)
    {
        Header = header;
    }

    /// <summary>Column header text.</summary>
    public string Header { get; }

    // ── Internal state ────────────────────────────────────────────────

    internal DataColumnKind kind;
    internal Func<T, string>? textGetter;
    internal Action<T, string>? textSetter;
    internal Func<T, object>? objectGetter;
    internal Action<T, object>? objectSetter;
    internal Func<T, bool>? boolGetter;
    internal Action<T, bool>? boolSetter;
    internal Func<T, object>? computeFunc;
    internal Func<T, float?>? ratingGetter;
    internal Action<IReadOnlyList<T>, float?>? ratingSetter;
    internal int starCount;
    internal Func<T, string>? editRead;
    internal Action<IReadOnlyList<T>, string>? editWrite;
    internal Func<string, string?>? editProblem;
    internal Func<string, string?>? editCompletion;
    internal Func<T, bool>? editAllowed;
    internal Func<T, float>? progressGetter;
    internal Func<T, Icon?>? iconGetter;
    internal Func<T, bool>? mutedGetter;
    internal bool shortensStart;
    internal Func<T, Node>? displayRenderer;
    internal Func<T, Node>? editorRenderer;
    internal IReadOnlyList<object>? selectOptions;
    internal object? minValue;
    internal string? formatString;
    // Cached "{0:format}" template, built lazily once per column. Avoids
    // allocating a fresh interpolation string on every GetCellText call
    // (DataGrid's paint loop hits this once per visible cell per paint).
    private string? composedFormat;
    internal string ComposedFormat => composedFormat ??= formatString is null
        ? "{0}"
        : string.Concat("{0:", formatString, "}");
    internal bool isReadOnly;
    internal bool isMultiLine;
    internal float? widthValue;
    internal DataColumnWidth? widthStrategy;
    internal float? minWidthValue;
    internal float? maxWidthValue;
    internal bool? sortableValue;
    internal bool? resizableValue;
    internal ColumnPin? pinValue;
    internal ColumnAlignment? alignValue;
    internal bool visibleValue = true;
    internal Func<object, ValidationResult>? cellValidator;

    // ── Factory methods ───────────────────────────────────────────────

    /// <summary>Creates an editable text column.</summary>
    public static DataGridColumn<T> Text(string header, Func<T, string> get, Action<T, string> set)
    {
        return new DataGridColumn<T>(header)
        {
            kind = DataColumnKind.Text,
            textGetter = get,
            textSetter = set,
            alignValue = ColumnAlignment.Left,
        };
    }

    /// <summary>Creates an editable numeric column.</summary>
    public static DataGridColumn<T> Number(string header, Func<T, object> get, Action<T, object> set, object? min = null, string? format = null)
    {
        return new DataGridColumn<T>(header)
        {
            kind = DataColumnKind.Number,
            objectGetter = get,
            objectSetter = set,
            minValue = min,
            formatString = format,
            alignValue = ColumnAlignment.Right,
        };
    }

    /// <summary>Creates an editable date column.</summary>
    public static DataGridColumn<T> Date(string header, Func<T, object> get, Action<T, object> set)
    {
        return new DataGridColumn<T>(header)
        {
            kind = DataColumnKind.Date,
            objectGetter = get,
            objectSetter = set,
        };
    }

    /// <summary>Creates an editable select (dropdown) column.</summary>
    public static DataGridColumn<T> Select(string header, Func<T, object> get, Action<T, object> set, IReadOnlyList<object> options)
    {
        return new DataGridColumn<T>(header)
        {
            kind = DataColumnKind.Select,
            objectGetter = get,
            objectSetter = set,
            selectOptions = options,
        };
    }

    /// <summary>Creates an editable boolean (toggle) column.</summary>
    public static DataGridColumn<T> Bool(string header, Func<T, bool> get, Action<T, bool> set)
    {
        return new DataGridColumn<T>(header)
        {
            kind = DataColumnKind.Bool,
            boolGetter = get,
            boolSetter = set,
            alignValue = ColumnAlignment.Center,
        };
    }

    /// <summary>Creates an editable multi-line text column.</summary>
    public static DataGridColumn<T> MultiLine(string header, Func<T, string> get, Action<T, string> set)
    {
        return new DataGridColumn<T>(header)
        {
            kind = DataColumnKind.Text,
            textGetter = get,
            textSetter = set,
            isMultiLine = true,
            alignValue = ColumnAlignment.Left,
        };
    }

    /// <summary>Creates a read-only computed column.</summary>
    public static DataGridColumn<T> Computed(string header, Func<T, object> compute, string? format = null)
    {
        return new DataGridColumn<T>(header)
        {
            kind = DataColumnKind.Computed,
            computeFunc = compute,
            formatString = format,
            isReadOnly = true,
        };
    }

    /// <summary>
    /// Creates a column of stars, half ones included. A click or a drag gives a row its stars, and the same
    /// click again takes them away; on the current cell a digit does it, and plus and minus go by halves.
    /// </summary>
    /// <param name="get">The stars of an item, or null when it has none given.</param>
    /// <param name="set">
    /// Called with the items and their stars, null for none: one item for the pointer, every selected one for a key.
    /// Null makes the column read-only. Changes come back into view when the items do, or with <see cref="DataGrid{T}.InvalidateCellCache()"/>.
    /// </param>
    /// <param name="stars">How many there are.</param>
    public static DataGridColumn<T> Rating(string header, Func<T, float?> get, Action<IReadOnlyList<T>, float?>? set = null, int stars = 5)
    {
        ArgumentNullException.ThrowIfNull(get);
        ArgumentOutOfRangeException.ThrowIfLessThan(stars, 1);
        return new DataGridColumn<T>(header)
        {
            kind = DataColumnKind.Computed,
            ratingGetter = get,
            ratingSetter = set,
            starCount = stars,
            isReadOnly = true,
            widthValue = RatingCell.Width(stars),
        };
    }

    /// <summary>
    /// Lets the cells of this column be typed in, whatever it shows: one that is computed too. The rows an edit is
    /// for come together, one or every selected one (with <see cref="DataGrid{T}.BatchEdit"/>), so that a store
    /// can take them as one change. With <see cref="DataGrid{T}.UndoEnabled"/> off, undoing is the store's as well.
    /// </summary>
    /// <param name="read">The text to begin with. Where the selected rows differ, the cell begins empty and says so.</param>
    /// <param name="write">Called with the items and what was typed for them.</param>
    /// <param name="problem">What is wrong with a text, or null when nothing is. It is said beside the cell, and the text isn't taken.</param>
    /// <param name="complete">
    /// The whole of what a text may be the beginning of, or null. While typing at the end, the rest is filled in,
    /// selected, so that typing on replaces it and Delete takes it away.
    /// </param>
    /// <param name="isAllowed">Asked before the cell of an item is edited. False leaves it as it is, and F2 to the app, which may say why.</param>
    public DataGridColumn<T> Editable(Func<T, string> read, Action<IReadOnlyList<T>, string> write,
        Func<string, string?>? problem = null, Func<string, string?>? complete = null, Func<T, bool>? isAllowed = null)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(write);
        editRead = read;
        editWrite = write;
        editProblem = problem;
        editCompletion = complete;
        editAllowed = isAllowed;
        return this;
    }

    /// <summary>Creates a read-only column of bars.</summary>
    /// <param name="get">How far an item is, from 0 to 1, or <see cref="float.NaN"/> for no bar.</param>
    public static DataGridColumn<T> Progress(string header, Func<T, float> get)
    {
        ArgumentNullException.ThrowIfNull(get);
        return new DataGridColumn<T>(header)
        {
            kind = DataColumnKind.Computed,
            progressGetter = get,
            isReadOnly = true,
        };
    }

    /// <summary>Creates a custom column with separate display and edit renderers.</summary>
    public static DataGridColumn<T> Custom(string header, Func<T, object> get, Action<T, object> set, Func<T, Node> render, Func<T, Node> editor)
    {
        return new DataGridColumn<T>(header)
        {
            kind = DataColumnKind.Custom,
            objectGetter = get,
            objectSetter = set,
            displayRenderer = render,
            editorRenderer = editor,
        };
    }

    // ── Column options (fluent) ───────────────────────────────────────

    /// <summary>Sets fixed column width in logical pixels.</summary>
    public DataGridColumn<T> Width(float width)
    {
        widthValue = width;
        widthStrategy = null;
        return this;
    }

    /// <summary>Sets column width strategy (Fill or Auto).</summary>
    public DataGridColumn<T> Width(DataColumnWidth width)
    {
        widthStrategy = width;
        widthValue = null;
        return this;
    }

    /// <summary>Sets minimum column width.</summary>
    public DataGridColumn<T> MinWidth(float minWidth)
    {
        minWidthValue = minWidth;
        return this;
    }

    /// <summary>Sets maximum column width.</summary>
    public DataGridColumn<T> MaxWidth(float maxWidth)
    {
        maxWidthValue = maxWidth;
        return this;
    }

    /// <summary>Enables or disables sorting on this column.</summary>
    public DataGridColumn<T> Sortable(bool enabled)
    {
        sortableValue = enabled;
        return this;
    }

    /// <summary>Enables or disables column resizing.</summary>
    public DataGridColumn<T> Resizable(bool enabled)
    {
        resizableValue = enabled;
        return this;
    }

    /// <summary>
    /// Shows an icon in place of the cell's text for the items it is given one for. The text is still
    /// what is copied and what a screen reader says, so let it say the same.
    /// </summary>
    public DataGridColumn<T> CellIcon(Func<T, Icon?> icon)
    {
        ArgumentNullException.ThrowIfNull(icon);
        iconGetter = icon;
        return this;
    }

    /// <summary>
    /// Draws the cell's text fainter for some items: what only is there for completeness beside what
    /// matters, such as values that stay the same in a list of changes. Asked at each frame, so it should be quick.
    /// </summary>
    public DataGridColumn<T> MutedCells(Func<T, bool> isMuted)
    {
        ArgumentNullException.ThrowIfNull(isMuted);
        mutedGetter = isMuted;
        return this;
    }

    /// <summary>
    /// Cuts a text that is too long at its start: "…\Album\01 Song.mp3". For paths and other texts whose
    /// end tells them apart.
    /// </summary>
    public DataGridColumn<T> ShortenStart(bool enabled = true)
    {
        shortensStart = enabled;
        return this;
    }

    /// <summary>Pins (freezes) the column to the left or right edge.</summary>
    public DataGridColumn<T> Pinned(ColumnPin pin)
    {
        pinValue = pin;
        return this;
    }

    /// <summary>Sets cell content alignment.</summary>
    public DataGridColumn<T> Align(ColumnAlignment alignment)
    {
        alignValue = alignment;
        return this;
    }

    /// <summary>Sets initial column visibility.</summary>
    public DataGridColumn<T> Visible(bool visible)
    {
        visibleValue = visible;
        return this;
    }

    /// <summary>Adds per-cell validation.</summary>
    public DataGridColumn<T> Validate(Func<object, ValidationResult> validator)
    {
        cellValidator = validator;
        return this;
    }
}

/// <summary>
/// Identifies the type of data a <see cref="DataGridColumn{T}"/> holds.
/// </summary>
internal enum DataColumnKind
{
    Text,
    Number,
    Date,
    Select,
    Bool,
    Computed,
    Custom,
}

/// <summary>
/// How cells enter edit mode in a <see cref="DataGrid{T}"/>.
/// </summary>
public enum GridEditMode
{
    /// <summary>Single click enters edit mode (default).</summary>
    ClickToEdit,

    /// <summary>Double click enters edit mode.</summary>
    DoubleClick,

    /// <summary>
    /// A click on a cell of the only selected row enters edit mode, once it is clear that it was not the first of
    /// a double click; as names are changed in Explorer. A double click is left to <see cref="DataGrid{T}.OnActivate"/>,
    /// and F2 edits the column that was clicked last, in every selected row with <see cref="DataGrid{T}.BatchEdit"/>.
    /// </summary>
    SecondClick,

    /// <summary>All cells show editors at all times (spreadsheet style).</summary>
    AlwaysEditing
}

/// <summary>
/// Cell selection mode for <see cref="DataGrid{T}"/>.
/// </summary>
public enum CellSelectionMode
{
    /// <summary>One cell at a time (default).</summary>
    Single,

    /// <summary>Click and drag or Shift+click to select a rectangular block.</summary>
    Range,

    /// <summary>Ctrl+click to add non-contiguous ranges (Excel-style).</summary>
    MultiRange,

    /// <summary>Entire rows only — disables cell selection.</summary>
    RowOnly
}

/// <summary>
/// Position for new rows added to a <see cref="DataGrid{T}"/>.
/// </summary>
public enum RowAddPosition
{
    /// <summary>New row added at the bottom.</summary>
    Bottom,

    /// <summary>New row added at the top.</summary>
    Top
}

/// <summary>
/// Expand behavior for row detail panels.
/// </summary>
public enum RowDetailMode
{
    /// <summary>Only one row expanded at a time (default).</summary>
    Single,

    /// <summary>Multiple rows can be expanded simultaneously.</summary>
    Multi
}

/// <summary>
/// Export format for data grid export.
/// </summary>
public enum GridExportFormat
{
    /// <summary>Comma-separated values.</summary>
    Csv,

    /// <summary>Open XML spreadsheet format.</summary>
    Xlsx
}

/// <summary>
/// Scope of rows included in a data grid export.
/// </summary>
public enum GridExportScope
{
    /// <summary>All rows (respecting current filters).</summary>
    All,

    /// <summary>Only selected rows.</summary>
    SelectedRows,

    /// <summary>Current page (server-side pagination).</summary>
    CurrentPage
}

/// <summary>
/// Position of an aggregate (summary) row.
/// </summary>
public enum AggregatePosition
{
    /// <summary>Aggregate row at the top of the grid.</summary>
    Top,

    /// <summary>Aggregate row at the bottom of the grid.</summary>
    Bottom
}

/// <summary>
/// Sort order for grouped rows in a <see cref="DataGrid{T}"/>.
/// </summary>
public enum GroupOrder
{
    /// <summary>Groups sorted ascending by key.</summary>
    Ascending,

    /// <summary>Groups sorted descending by key.</summary>
    Descending,

    /// <summary>Groups presented in data source order.</summary>
    Preserve
}

/// <summary>
/// Position of per-group aggregate rows.
/// </summary>
public enum GroupAggregatePosition
{
    /// <summary>Aggregate row at the top of the group.</summary>
    Top,

    /// <summary>Aggregate row at the bottom of the group.</summary>
    Bottom
}

/// <summary>
/// An aggregate computation for a single column.
/// </summary>
/// <typeparam name="T">The row data type.</typeparam>
public sealed class ColumnAggregate<T>
{
    /// <summary>Creates a column aggregate.</summary>
    /// <param name="columnHeader">The header of the column to aggregate.</param>
    /// <param name="compute">
    /// Aggregate function, or null to skip this column in the aggregate row.
    /// </param>
    /// <param name="format">Display format string for the result.</param>
    public ColumnAggregate(string columnHeader, Func<IReadOnlyList<T>, object>? compute, string? format = null)
    {
        ColumnHeader = columnHeader;
        Compute = compute;
        Format = format;
    }

    /// <summary>The header of the column.</summary>
    public string ColumnHeader { get; }

    /// <summary>The aggregate function.</summary>
    public Func<IReadOnlyList<T>, object>? Compute { get; }

    /// <summary>Display format string.</summary>
    public string? Format { get; }
}

/// <summary>
/// Export options for data grid CSV/XLSX export.
/// </summary>
public sealed class GridExportOptions
{
    /// <summary>Include column headers in the export. Default: true.</summary>
    public bool IncludeHeaders { get; init; } = true;

    /// <summary>Include hidden columns. Default: false.</summary>
    public bool IncludeHiddenCols { get; init; }

    /// <summary>Include group headers. Default: true.</summary>
    public bool IncludeGroupHeaders { get; init; } = true;

    /// <summary>CSV delimiter character. Default: comma.</summary>
    public char Delimiter { get; init; } = ',';

    /// <summary>XLSX sheet name. Default: "Sheet1".</summary>
    public string SheetName { get; init; } = "Sheet1";

    /// <summary>Freeze the header row in XLSX. Default: true.</summary>
    public bool FreezeHeaderRow { get; init; } = true;

    /// <summary>Auto-fit column widths in XLSX. Default: true.</summary>
    public bool AutoFitColumns { get; init; } = true;

    /// <summary>Apply column format strings as number formats. Default: true.</summary>
    public bool NumberFormats { get; init; } = true;
}

/// <summary>
/// Serializable grid layout state for persistence of column order, widths,
/// visibility, sort state, and group configuration.
/// </summary>
public sealed class GridLayoutState
{
    /// <summary>Column order as an array of column header strings.</summary>
    public required string[] ColumnOrder { get; init; }

    /// <summary>Column visibility map.</summary>
    public required IReadOnlyDictionary<string, bool> ColumnVisibility { get; init; }

    /// <summary>Column widths map.</summary>
    public required IReadOnlyDictionary<string, float> ColumnWidths { get; init; }

    /// <summary>Current sort column header, or null if unsorted.</summary>
    public string? SortColumn { get; init; }

    /// <summary>Current sort direction.</summary>
    public SortDirection? SortDirectionValue { get; init; }

    /// <summary>
    /// Everything the rows are sorted by, the most significant first, beginning with <see cref="SortColumn"/>.
    /// Empty when unsorted, and in a layout saved before there could be more than one; then <see cref="SortColumn"/> counts.
    /// </summary>
    public IReadOnlyList<GridSort> Sort { get; init; } = [];
}
