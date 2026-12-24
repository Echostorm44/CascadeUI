namespace Cascade.UI;

/// <summary>Dragging rows to other places in the app and to other programs.</summary>
public sealed partial class DataGrid<T> : IRowDragSource
{
    private (Func<RowItems<T>, object> Data, Func<RowItems<T>, OsDragExport>? ToOs, Func<RowItems<T>, Node>? Preview)? rowDragging;

    /// <summary>The rows selected now, in the order they are shown. It stays as it is when the selection changes.</summary>
    public RowItems<T> SelectedRowItems => ItemsOf(selectedRows);

    /// <summary>
    /// Lets the user drag rows onto any <c>.DropTarget()</c> in the app: the selected ones, or a row that isn't
    /// selected, which is selected first, as in Windows Explorer. It starts at once however many are selected.
    /// </summary>
    /// <param name="data">What drop targets are given for the items. They are looked up as they are asked for.</param>
    /// <param name="toOs">
    /// The files other programs get when the rows are dropped on them, asked for only when a program wants them.
    /// They are always copied: no program can move the originals away.
    /// </param>
    /// <param name="preview">What is shown at the pointer; without it, how many rows there are.</param>
    public DataGrid<T> DragRows(Func<RowItems<T>, object> data, Func<RowItems<T>, OsDragExport>? toOs = null, Func<RowItems<T>, Node>? preview = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        rowDragging = (data, toOs, preview);
        return this;
    }

    bool IRowDragSource.CanDragRows => rowDragging is not null;

    DragCargo IRowDragSource.TakeRow(int row)
    {
        ITabularDataNode self = this;
        if (!self.IsRowSelected(row))
        {
            self.SelectRow(row, ctrl: false, shift: false);
        }

        RowItems<T> taken = SelectedRowItems;
        if (taken.Count == 0)
        {
            // The app keeps the selection, and kept it as it was.
            RowRangeSet pressed = new();
            pressed.Add(row);
            taken = ItemsOf(pressed);
        }

        var (data, toOs, preview) = rowDragging!.Value;
        return new DragCargo(data(taken), preview?.Invoke(taken), toOs is null ? null : () => toOs(taken));
    }

    private RowItems<T> ItemsOf(RowRangeSet shownRows)
    {
        RowRangeSet rows = new();
        rows.CopyFrom(shownRows, ((ITabularDataNode)this).RowCount);
        return new RowItems<T>(Items.Value, rows, ShowsRowsInDataOrder ? null : MapRow);
    }
}
