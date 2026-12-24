namespace Cascade.UI;

public sealed partial class ListView<T> : IRowDragSource
{
    private (Func<T, object> Data, Func<T, OsDragExport>? ToOs, Func<T, Node>? Preview)? rowDragging;

    /// <summary>
    /// Lets the user drag an item, or a tile, onto any <c>.DropTarget()</c> in the app. A press on it then counts as a
    /// click (<see cref="OnItemClick"/>) once it is let go without having been dragged. Not together with <see cref="Reorderable"/>.
    /// </summary>
    /// <param name="data">What drop targets are given for the item.</param>
    /// <param name="toOs">The files other programs get, asked for only when one wants them. They are always copied, never moved.</param>
    /// <param name="preview">What is shown at the pointer; without it, a 1.</param>
    public ListView<T> DragItems(Func<T, object> data, Func<T, OsDragExport>? toOs = null, Func<T, Node>? preview = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        rowDragging = (data, toOs, preview);
        return this;
    }

    bool IRowDragSource.CanDragRows => rowDragging is not null && Sections is null && !((IListViewNode)this).IsReorderable;

    DragCargo IRowDragSource.TakeRow(int row)
    {
        T item = Items[row];
        var (data, toOs, preview) = rowDragging!.Value;
        return new DragCargo(data(item), preview?.Invoke(item), toOs is null ? null : () => toOs(item));
    }
}
