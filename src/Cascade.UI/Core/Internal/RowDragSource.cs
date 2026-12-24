namespace Cascade.UI;

/// <summary>What a drag carries: the app's own data, what stands at the pointer, and the files other programs get.</summary>
internal sealed record DragCargo(object Data, Node? Preview, Func<OsDragExport>? Export);

/// <summary>A control whose rows can be dragged (<see cref="DataGrid{T}.DragRows"/>, <see cref="ListView{T}.DragItems"/>).</summary>
internal interface IRowDragSource
{
    bool CanDragRows { get; }

    /// <summary>Takes hold of a row, and of the other selected ones when it is among them.</summary>
    DragCargo TakeRow(int row);
}

