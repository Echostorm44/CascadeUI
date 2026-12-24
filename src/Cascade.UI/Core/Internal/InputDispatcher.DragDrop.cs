namespace Cascade.UI;

/// <summary>
/// Drag and drop: from a node or a row to a drop target, out to other programs, and in from them. While the
/// system runs a drag, no mouse events reach the window; the platform calls <see cref="OsDragOver"/> and the
/// others here instead.
/// </summary>
internal sealed partial class InputDispatcher
{
    private const float DragThreshold = 5f;

    private bool dragDropPending;       // mouse down on draggable, threshold not yet met
    private bool dragDropActive;        // drag is in progress (threshold exceeded)
    private Node? dragDropSourceNode;   // the node that has .Draggable(), or whose row is dragged
    private int dragDropRow = -1;       // the row pressed, when it is a row
    private object? dragDropPayload;    // the data being dragged
    private float dragDropStartX;       // mouse position at drag start
    private float dragDropStartY;
    private Node? dragDropCurrentTarget; // current drop target under pointer (or null)
    private int dragDropIndex;          // between which items of the target it would land

    private bool dragDropCaptures;      // the window has the mouse, to see the release outside it
    private (object Data, Node Source, Node? Preview)? leftToOs; // what the system drags for this window

    // A press on an item that can be dragged: it is a click only once it is let go.
    private (IListViewNode List, int Index)? heldListClick;

    /// <summary>Where the pointer is in the window, for the preview the painter draws there.</summary>
    internal static Point DragDropMousePosition { get; private set; }

    /// <summary>The node being dragged, whose own preview or likeness is drawn.</summary>
    internal static Node? DragDropSourceNode { get; private set; }

    /// <summary>What is drawn at the pointer in place of the source node's own preview.</summary>
    internal static Node? DragDropPreview { get; private set; }

    /// <summary>The drop target under the pointer that accepts what is dragged.</summary>
    internal static Node? DragDropTargetNode { get; private set; }

    /// <summary>Where a line shows the place between the target's items, from its left end to its right; null for no line.</summary>
    internal static (Point From, Point To)? DragDropInsertion { get; private set; }

    /// <summary>Whether something is being dragged over the window.</summary>
    internal static bool IsDragDropActive { get; private set; }

    /// <summary>
    /// Has the system run a drag that has files to give, until it is over: it calls <see cref="OsDragOver"/> while that
    /// is over this window. False when it didn't. Null where there is no such thing.
    /// </summary>
    internal Func<Func<OsDragExport>, object, bool>? RequestOsDrag { get; set; }

    /// <summary>Whether a press here takes hold of something that can be dragged.</summary>
    private void PrepareDragDrop(Node? hitNode, NativeMouseEvent evt)
    {
        if (evt.Button != NativeMouseButton.Left || rootNode is null)
        {
            return;
        }

        if (RowToDragAt(hitNode, evt) is { } found)
        {
            dragDropSourceNode = found.Source;
            dragDropRow = found.Row;
            dragDropPayload = null;
        }
        else if (HitTester.FindDraggableAt(rootNode, evt.X, evt.Y) is { LayoutData.DragData: { IsDraggable: true } dragData } draggable)
        {
            dragDropSourceNode = draggable;
            dragDropRow = -1;
            dragDropPayload = dragData.Payload;
        }
        else
        {
            return;
        }

        dragDropPending = true;
        dragDropStartX = evt.X;
        dragDropStartY = evt.Y;
    }

    private (Node Source, int Row)? RowToDragAt(Node? hitNode, NativeMouseEvent evt)
    {
        if (hitNode is ITabularDataNode { IsEditing: false } table and IRowDragSource { CanDragRows: true })
        {
            var bounds = Live(table, table.AbsoluteBounds);
            bool isOnAction = TabularRowGeometry.TryHitRowAction(table, evt.X - bounds.X, evt.Y - bounds.Y, bounds.Height, out _, out _);
            int row = isOnAction ? -1 : HitTestTabularRow(table, evt.X, evt.Y);
            return row >= 0 ? (hitNode, row) : null;
        }

        return HitTester.FindSelectableListViewAt(rootNode!, evt.X, evt.Y) is { } list and IRowDragSource { CanDragRows: true } and Node node
            && list.ItemIndexAt(evt.X - list.ReorderBounds.X, evt.Y - list.ReorderBounds.Y) is >= 0 and int index
                ? (node, index)
                : null;
    }

    /// <summary>The mouse moved with something held that may be dragged.</summary>
    private void MoveHeldDrag(NativeMouseEvent evt)
    {
        float dx = evt.X - dragDropStartX;
        float dy = evt.Y - dragDropStartY;
        if (MathF.Sqrt((dx * dx) + (dy * dy)) < DragThreshold || dragDropSourceNode is null)
        {
            return;
        }

        heldListClick = null;
        Node dragged = dragDropSourceNode;
        object? data = dragDropPayload;
        Func<OsDragExport>? export = dragged.LayoutData.DragData?.ExportFactory;
        Node? preview = null;
        if (dragDropRow >= 0 && dragged is IRowDragSource source)
        {
            DragCargo cargo = source.TakeRow(dragDropRow);
            data = cargo.Data;
            export = cargo.Export;
            preview = cargo.Preview ?? RowsPreview(dragged);
            FocusManager.RequestFocus(dragged);
        }

        ForgetPress();
        // Nothing is pointed at now but where it may land.
        HandleMouseLeave();
        if (data is null || (export is not null && LeaveToOs(export, data, dragged, preview)))
        {
            return;
        }

        BeginDragDrop(data, dragged, preview);
        dragDropCaptures = true;
        RequestPointerCapture?.Invoke(true);
        MoveDragDrop(evt.X, evt.Y);
    }

    private bool LeaveToOs(Func<OsDragExport> export, object data, Node source, Node? preview)
    {
        if (RequestOsDrag is not { } request)
        {
            return false;
        }

        leftToOs = (data, source, preview);
        try
        {
            return request(export, data);
        }
        finally
        {
            leftToOs = null;
        }
    }

    private static Center RowsPreview(Node source)
    {
        int count = source is ITabularDataNode table ? Math.Max(1, table.SelectedRowCount) : 1;
        ColorSet colors = ThemeSwitcher.ActiveColors;
        return new Center(new Label($"{count:N0}").Color(colors.TextOnPrimary)).Padding(12, 6).Background(colors.Primary).CornerRadius(12);
    }

    /// <summary>Every mouse event while something is dragged.</summary>
    private void HandleDragDropMouse(NativeMouseEvent evt)
    {
        if (evt.Type == NativeMouseEventType.MouseMove)
        {
            MoveDragDrop(evt.X, evt.Y);
        }
        else if (evt.Type == NativeMouseEventType.MouseUp)
        {
            FinishDragDrop();
        }
    }

    private void BeginDragDrop(object data, Node? source, Node? preview)
    {
        dragDropPayload = data;
        DragDropSourceNode = source;
        DragDropPreview = preview;
        dragDropActive = true;
        IsDragDropActive = true;
        DragState.BeginDrag(dragDropPayload);
    }

    private void MoveDragDrop(float x, float y)
    {
        DragDropMousePosition = new Point(x, y);
        var target = rootNode is null || dragDropPayload is null ? null : HitTester.FindDropTargetAt(rootNode, x, y, dragDropPayload);
        if (!ReferenceEquals(target, dragDropCurrentTarget))
        {
            dragDropCurrentTarget = target;
            DragDropTargetNode = target;
            DragState.UpdateDragOver(target);
        }

        (dragDropIndex, DragDropInsertion) = target is null ? (0, null) : PlaceBetweenItems(target, y);
        RequestRepaint?.Invoke();
    }

    /// <summary>Where the rows of a list or grid are in the window: the top of the first one shown, and where they are cut off.</summary>
    private readonly record struct DropRows(Rect Bounds, float Top, float RowHeight, float Offset, float MaxOffset, int Count);

    private DropRows? RowsOf(Node target)
    {
        var bounds = Live(target, target.LayoutData.DragData!.AbsoluteBounds);
        return target switch
        {
            IListViewNode { IsTiled: false, SectionCount: 0 } list => new DropRows(bounds, bounds.Y, list.GetItemHeight(), list.OffsetY, list.MaxY, list.ItemCount),
            ITabularDataNode { IsGrouped: false, HasRowDetail: false } table => new DropRows(
                bounds, bounds.Y + TabularRowGeometry.DataTop(table), table.GetRowHeight(), table.ScrollOffsetY, table.MaxScrollOffsetY, table.RowCount),
            _ => null,
        };
    }

    /// <summary>Before which item of a list or grid the pointer is, and the line there. Other targets have no places.</summary>
    private (int Index, (Point From, Point To)? Line) PlaceBetweenItems(Node target, float y)
    {
        if (RowsOf(target) is not { RowHeight: > 0f } rows)
        {
            return (0, null);
        }

        int index = Math.Clamp((int)MathF.Round((y - rows.Top + rows.Offset) / rows.RowHeight), 0, rows.Count);
        if (target.LayoutData.DragData!.Feedback != DragFeedbackKind.InsertionLine)
        {
            return (index, null);
        }

        float top = rows.Top + 1f;
        float line = Math.Clamp(rows.Top + (index * rows.RowHeight) - rows.Offset, top, Math.Max(top, rows.Bounds.Bottom - 1f));
        return (index, (new Point(rows.Bounds.X + 4f, line), new Point(rows.Bounds.Right - 4f, line)));
    }

    /// <summary>Scrolls a list or grid while something is held near its top or bottom, faster the nearer. Called each frame.</summary>
    internal void ScrollWhileDragging(float seconds)
    {
        const float Edge = 32f;
        const float FullSpeed = 1200f;
        if (!dragDropActive || dragDropCurrentTarget is not { } target || RowsOf(target) is not { MaxOffset: > 0f } rows)
        {
            return;
        }

        float y = DragDropMousePosition.Y;
        float edge = Math.Min(Edge, (rows.Bounds.Bottom - rows.Top) / 4f);
        float depth = y < rows.Top + edge ? (y - rows.Top - edge) / edge : y > rows.Bounds.Bottom - edge ? (y - rows.Bounds.Bottom + edge) / edge : 0f;
        float offset = Math.Clamp(rows.Offset + (Math.Clamp(depth, -1f, 1f) * FullSpeed * seconds), 0f, rows.MaxOffset);
        if (offset == rows.Offset)
        {
            return;
        }

        if (target is IListViewNode list)
        {
            list.OffsetY = offset;
        }
        else
        {
            ((ITabularDataNode)target).ScrollOffsetY = offset;
        }

        (dragDropIndex, DragDropInsertion) = PlaceBetweenItems(target, y);
        ControlStateAnimator.SignalActiveTransition();
        RequestRepaint?.Invoke();
    }

    /// <returns>Whether there was a target to take it.</returns>
    private bool FinishDragDrop()
    {
        Node? target = dragDropCurrentTarget;
        object? payload = dragDropPayload;
        int index = dragDropIndex;
        var at = DragDropMousePosition;
        CancelDragDrop();
        if (target?.LayoutData.DragData is not { OnDrop: { } onDrop } dragData || payload is null)
        {
            return false;
        }

        var bounds = Live(target, dragData.AbsoluteBounds);
        onDrop(payload, new DropPosition { Point = new Point(at.X - bounds.X, at.Y - bounds.Y), Index = index });
        return true;
    }

    /// <summary>Ends the drag with nothing dropped.</summary>
    private void CancelDragDrop()
    {
        if (dragDropCaptures)
        {
            dragDropCaptures = false;
            RequestPointerCapture?.Invoke(false);
        }

        DragState.EndDrag();
        ReleaseHeldDrag();
        dragDropActive = false;
        dragDropCurrentTarget = null;
        DragDropSourceNode = null;
        DragDropTargetNode = null;
        DragDropPreview = null;
        DragDropInsertion = null;
        IsDragDropActive = false;
        ForgetPress();
        RequestRepaint?.Invoke();
    }

    /// <summary>What was pressed is dragged now, so letting go is no click.</summary>
    private void ForgetPress()
    {
        ReleaseHeldDrag();
        isMouseDown = false;
        if (pressedNode is not null)
        {
            pressedNode.IsPressed = false;
            pressedNode = null;
        }
    }

    /// <summary>Forgets what was pressed and never dragged.</summary>
    private void ReleaseHeldDrag()
    {
        dragDropPending = false;
        dragDropSourceNode = null;
        dragDropRow = -1;
        dragDropPayload = null;
    }

    /// <summary>Esc gives up a drag.</summary>
    private bool CancelDragDropByKey(NativeKeyEvent evt)
    {
        if (!dragDropActive || evt.Key != Key.Escape)
        {
            return false;
        }

        CancelDragDrop();
        return true;
    }

    /// <summary>The press on an item that can be dragged was let go in its place.</summary>
    private void FinishHeldListClick()
    {
        if (heldListClick is { } click)
        {
            heldListClick = null;
            click.List.ClickIndex(click.Index);
        }
    }

    // ── Drags the system runs ───────────────────────────────────────────

    /// <summary>Something is dragged over the window by the system: files from another program, or what left here a moment ago.</summary>
    /// <returns>Whether it could be dropped there.</returns>
    internal bool OsDragOver(object data, float x, float y)
    {
        if (!dragDropActive || !ReferenceEquals(dragDropPayload, data))
        {
            if (dragDropActive)
            {
                CancelDragDrop();
            }

            bool isOurs = leftToOs is { } left && ReferenceEquals(left.Data, data);
            BeginDragDrop(data, isOurs ? leftToOs!.Value.Source : null, isOurs ? leftToOs!.Value.Preview : null);
        }

        MoveDragDrop(x, y);
        return dragDropCurrentTarget is not null;
    }

    internal void OsDragLeave()
    {
        if (dragDropActive)
        {
            CancelDragDrop();
        }
    }

    /// <summary>It is dropped where it last was, as this data: the files dragged over the window with their sizes, say.</summary>
    /// <returns>Whether there was a target to take it.</returns>
    internal bool OsDrop(object data)
    {
        if (!dragDropActive)
        {
            return false;
        }

        dragDropPayload = data;
        return FinishDragDrop();
    }
}
