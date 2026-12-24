namespace Cascade.UI;

/// <summary>
/// How one column wants to be sized. Produced by <see cref="ITabularDataNode.GetColumnSizing"/>
/// so <see cref="TabularColumnWidths"/> can resolve widths for <see cref="DataTable{T}"/> and
/// <see cref="DataGrid{T}"/> through one implementation. A readonly struct so the per-column
/// walk during layout allocates nothing.
/// </summary>
/// <param name="Fixed">Explicit width from <c>Width(float)</c>, or null for a fill column.</param>
/// <param name="Override">Width the user produced by dragging the column border, if any. Wins
/// over <paramref name="Fixed"/> — a drag is a deliberate act by the person looking at the
/// data.</param>
/// <param name="Min">Lower clamp from <c>MinWidth</c>.</param>
/// <param name="Max">Upper clamp from <c>MaxWidth</c>.</param>
/// <param name="Visible">False for a hidden column, which resolves to zero width.</param>
/// <param name="Auto">
/// True for <see cref="DataColumnWidth.Auto"/> — sized to its content. The painter measures those
/// columns and publishes the results through <see cref="ITabularDataNode.AutoColumnWidths"/>,
/// which arrives back here as <paramref name="Measured"/>. An Auto column with no measurement yet
/// falls back to fill.
/// </param>
/// <param name="Measured">Content width for an Auto column, once the painter has measured it.</param>
internal readonly record struct ColumnSizing(
    float? Fixed,
    float? Override,
    float? Min,
    float? Max,
    bool Visible,
    bool Auto = false,
    float? Measured = null);

/// <summary>
/// What the person using the table has done to it: what they selected, how they sorted it, and
/// where they scrolled to. Captured from the outgoing node and restored onto the incoming one
/// during reconcile so an unrelated <c>Invalidate()</c> elsewhere in the view does not throw it
/// away — see <see cref="ITabularDataNode.CaptureInteractionState"/>.
/// </summary>
internal readonly record struct TabularInteractionState(
    int SortColumnIndex,
    SortDirection SortDirection,
    int SelectedRowIndex,
    int AnchorRow,
    RowRangeSet? SelectedRows,
    float ScrollOffsetY,
    float ScrollOffsetX,
    GridCellState? Cells = null,
    GridSort[]? ThenSorts = null,
    string GlobalFilterText = "");

/// <summary>
/// Resolves tabular column widths. Both tabular controls call this, so the two cannot drift:
/// before this existed <see cref="DataGrid{T}"/> distributed fill space while
/// <see cref="DataTable{T}"/> silently gave every unsized column
/// <c>availableWidth / columnCount</c>, and neither honoured <c>MaxWidth</c>.
/// </summary>
internal static class TabularColumnWidths
{
    /// <summary>
    /// Floor applied when a resizable column has no explicit <c>MinWidth</c>. Without it a drag
    /// can collapse a column to nothing, and there is no border left to grab to get it back.
    /// </summary>
    internal const float MinimumResizeWidth = 40f;

    /// <summary>What a fill column without a <c>MinWidth</c> gets at least where columns scroll sideways, and so needn't vanish.</summary>
    internal const float SmallestScrolledFill = 80f;

    /// <summary>
    /// Width for one column: a drag override wins, then an explicit width, otherwise the space
    /// left after the sized columns split evenly between the fill columns. The result is always
    /// clamped to the column's own <c>MinWidth</c>/<c>MaxWidth</c>.
    /// </summary>
    /// <param name="node">The table or grid being laid out.</param>
    /// <param name="col">Column index.</param>
    /// <param name="availableWidth">Width available to all columns together.</param>
    public static float Resolve(ITabularDataNode node, int col, float availableWidth)
    {
        ColumnSizing sizing = node.GetColumnSizing(col);
        if (!sizing.Visible)
        {
            return 0f;
        }

        if (sizing.Override is { } dragged)
        {
            return Clamp(dragged, sizing);
        }

        if (sizing.Fixed is { } fixedWidth)
        {
            return Clamp(fixedWidth, sizing);
        }

        if (sizing is { Auto: true, Measured: { } measured })
        {
            return Clamp(measured, sizing);
        }

        // Fill column: an equal share of whatever the others left behind.
        return Clamp(FillShare(node, availableWidth), sizing);
    }

    /// <summary>
    /// What each fill column gets. One whose <c>MinWidth</c> is more than that has its minimum, and the
    /// others share what is left then, so that together they are no wider than there is room for.
    /// </summary>
    private static float FillShare(ITabularDataNode node, float availableWidth)
    {
        float smallest = node.ScrollsSideways ? SmallestScrolledFill : 0f;
        float share = float.MaxValue;
        while (true)
        {
            float taken = 0f;
            int sharing = 0;
            for (int c = 0; c < node.ColumnCount; c++)
            {
                ColumnSizing sizing = node.GetColumnSizing(c);
                if (!sizing.Visible)
                {
                    continue;
                }

                if ((sizing.Override ?? sizing.Fixed ?? (sizing.Auto ? sizing.Measured : null)) is { } own)
                {
                    taken += Clamp(own, sizing);
                }
                else if (sizing.Min is { } min && min > share)
                {
                    taken += min;
                }
                else
                {
                    sharing++;
                }
            }

            // The sized columns may overflow already. Fill columns collapse then rather than going
            // negative and dragging the whole row layout with them.
            float remaining = availableWidth - taken;
            float next = sharing > 0 && remaining > 0f ? remaining / sharing : 0f;
            next = Math.Max(next, smallest);
            // The share only gets smaller, and at most once for each column that then has its minimum.
            if (sharing == 0 || next >= share)
            {
                return Math.Min(next, share);
            }

            share = next;
        }
    }

    /// <summary>
    /// Applies a column's min/max. A max below the min would make <see cref="Math.Clamp(float,
    /// float, float)"/> throw, so the min wins — a column can always show at least what it was
    /// told it must.
    /// </summary>
    internal static float Clamp(float width, ColumnSizing sizing)
    {
        if (float.IsNaN(width))
        {
            width = 0f;
        }

        float min = sizing.Min ?? 0f;
        float max = sizing.Max ?? float.MaxValue;
        if (max < min)
        {
            max = min;
        }

        return Math.Clamp(width, min, max);
    }
}
