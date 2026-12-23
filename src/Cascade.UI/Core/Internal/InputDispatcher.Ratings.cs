namespace Cascade.UI;

/// <summary>Stars in tables: a preview under the pointer, a click or a drag to give them, and keys.</summary>
internal sealed partial class InputDispatcher
{
    /// <summary>The table whose stars are being given with the button held.</summary>
    private ITabularDataNode? ratingTable;

    /// <summary>The table that shows what a click would give.</summary>
    private ITabularRatings? previewingTable;

    /// <summary>What the pressed cell had: giving it again takes it away.</summary>
    private float? ratingBefore;

    /// <summary>The cell of stars at a point, or false when there isn't one that can be given stars.</summary>
    private bool TryHitRating(ITabularDataNode table, float x, float y, out int row, out int col, out float cellX)
    {
        row = -1;
        col = -1;
        cellX = 0f;
        if (table is not ITabularRatings ratings)
        {
            return false;
        }

        var bounds = Live(table, table.AbsoluteBounds);
        var hit = TabularRowGeometry.HitTest(table, y - bounds.Y, bounds.Height);
        if (hit.Kind != TabularHitKind.Row)
        {
            return false;
        }

        col = HitTestTabularColumn(table, table.HasRowDetail ? x - bounds.X - ExpandIndicatorWidth : x - bounds.X, bounds.Width);
        if (col < 0 || !ratings.CanRate(col)
            || !TabularRowGeometry.TryGetColumnSpan(table, GetScaledColumnWidths(table, bounds.Width), col, out float left, out _))
        {
            return false;
        }

        row = hit.Index;
        cellX = x - bounds.X - left;
        return true;
    }

    /// <summary>Shows what a click here would give. While dragging, the row pressed on stays the one that gets it.</summary>
    private void UpdateRatingPreview(Node? hitNode, float x, float y)
    {
        if (ratingTable is not null)
        {
            ratingTable = ratingTable.Latest;
            var dragged = (ITabularRatings)ratingTable;
            if (dragged.Preview is { } held)
            {
                var bounds = Live(ratingTable, ratingTable.AbsoluteBounds);
                if (TabularRowGeometry.TryGetColumnSpan(ratingTable, GetScaledColumnWidths(ratingTable, bounds.Width), held.Col, out float left, out _))
                {
                    ShowPreview(dragged, held with { Stars = RatingCell.StarsAt(x - bounds.X - left, dragged.StarCount(held.Col)) });
                }
            }

            return;
        }

        if (previewingTable is { } before && !ReferenceEquals(before, hitNode))
        {
            ShowPreview(before, null);
        }

        if (hitNode is ITabularRatings ratings)
        {
            ShowPreview(ratings, !isMouseDown && TryHitRating((ITabularDataNode)hitNode, x, y, out int row, out int col, out float cellX)
                && RatingCell.StarsAt(cellX, ratings.StarCount(col)) is > 0f and float stars
                && cellX < RatingCell.Width(ratings.StarCount(col))
                    ? new RatingPreview(row, col, stars)
                    : null);
        }
    }

    private void ShowPreview(ITabularRatings ratings, RatingPreview? preview)
    {
        if (ratings.Preview != preview)
        {
            ratings.Preview = preview;
            previewingTable = preview is null ? null : ratings;
            RequestRepaint?.Invoke();
        }
    }

    /// <summary>A press on the stars. Beside them, further right in a wide column, it selects the row as anywhere.</summary>
    private bool TryPressRating(Node? hitNode, NativeMouseEvent evt)
    {
        if (evt.Button != NativeMouseButton.Left || evt.Modifiers != ModifierKeys.None || hitNode is not ITabularDataNode table
            || !TryHitRating(table, evt.X, evt.Y, out int row, out int col, out float cellX))
        {
            return false;
        }

        var ratings = (ITabularRatings)table;
        int count = ratings.StarCount(col);
        if (cellX >= RatingCell.Width(count))
        {
            return false;
        }

        FinishTabularInteraction(table);
        ratingTable = table;
        ratingBefore = ratings.GetRating(row, col);
        ShowPreview(ratings, new RatingPreview(row, col, RatingCell.StarsAt(cellX, count)));
        return true;
    }

    /// <summary>The button was let go: the stars shown are the ones given.</summary>
    private bool TryReleaseRating()
    {
        if (ratingTable is null)
        {
            return false;
        }

        ITabularDataNode table = ratingTable.Latest;
        ratingTable = null;
        var ratings = (ITabularRatings)table;
        if (ratings.Preview is { } given)
        {
            ratings.Preview = null;
            ratings.Rate(given.Row, given.Col, given.Stars <= 0f || given.Stars == ratingBefore ? null : given.Stars, wholeSelection: false);
        }

        RequestRepaint?.Invoke();
        return true;
    }

    /// <summary>
    /// With a cell of stars current: a digit gives as many, 0 or Delete takes them away, plus and minus
    /// go half a star up and down. All selected rows get what this one gets.
    /// </summary>
    private bool HandleRatingKey(ITabularDataNode table, int row, int col, Key key, ModifierKeys modifiers)
    {
        if (row < 0 || table is not ITabularRatings ratings || !ratings.CanRate(col) || (modifiers & ~ModifierKeys.Shift) != ModifierKeys.None)
        {
            return false;
        }

        int most = ratings.StarCount(col);
        float now = ratings.GetRating(row, col) ?? 0f;
        float? wanted = key switch
        {
            >= Key.D0 and <= Key.D9 when modifiers == ModifierKeys.None => key - Key.D0,
            >= Key.NumPad0 and <= Key.NumPad9 => key - Key.NumPad0,
            Key.Delete => 0f,
            Key.NumPadAdd or Key.Equals => Math.Min(now + 0.5f, most),
            Key.NumPadSubtract or Key.Minus => Math.Max(now - 0.5f, 0f),
            _ => null,
        };
        if (wanted is not { } stars || stars > most)
        {
            return false;
        }

        ratings.Rate(row, col, stars > 0f ? stars : null, wholeSelection: true);
        suppressNextCharacter = true;
        RequestRepaint?.Invoke();
        return true;
    }
}
