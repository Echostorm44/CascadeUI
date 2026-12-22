namespace Cascade.UI;

/// <summary>
/// The scrollbar at the right edge of a <see cref="DataTable{T}"/> or <see cref="DataGrid{T}"/>: where the
/// painter last put it, and a drag in progress. Coordinates are relative to the table's top-left
/// corner. The reconciler hands it to the node that replaces the table's, so a drag goes on across a
/// re-render.
/// </summary>
internal sealed class TabularScrollbar(ITabularDataNode owner)
{
    /// <summary>The strip at the table's right edge that takes the pointer; the bar drawn in it is narrower.</summary>
    internal const float HitWidth = 10f;

    private const float SmallestThumb = 20f;

    // From the pointer to the thumb's top while it is dragged.
    private float grabbedAt;

    /// <summary>The table it scrolls.</summary>
    internal ITabularDataNode Owner { get; set; } = owner;

    /// <summary>Where the thumb can go: the height of the data area, at the table's right edge.</summary>
    internal Rect Track { get; private set; }

    internal float ThumbTop { get; private set; }

    internal float ThumbHeight { get; private set; }

    internal bool IsHovered { get; set; }

    internal bool IsDragged { get; private set; }

    /// <summary>Works out the thumb from what the table shows now.</summary>
    internal void Place(Rect track)
    {
        Track = track;
        ThumbHeight = Math.Min(track.Height, Math.Max(SmallestThumb, track.Height * (track.Height / Owner.TotalContentHeight)));
        ThumbTop = track.Y + ((track.Height - ThumbHeight) * (Owner.ScrollOffsetY / Owner.MaxScrollOffsetY));
    }

    internal bool Contains(float relX, float relY) => Owner.MaxScrollOffsetY > 0f && Track.Contains(new Point(relX, relY));

    /// <summary>Takes hold of the thumb. Beside it, the thumb's middle comes to the pointer first.</summary>
    internal void BeginDrag(float relY)
    {
        IsDragged = true;
        bool isOnThumb = relY >= ThumbTop && relY < ThumbTop + ThumbHeight;
        grabbedAt = isOnThumb ? relY - ThumbTop : ThumbHeight / 2f;
        if (!isOnThumb)
        {
            DragTo(relY);
        }
    }

    /// <summary>Scrolls so that the thumb follows the pointer. Returns whether anything moved.</summary>
    internal bool DragTo(float relY)
    {
        float range = Track.Height - ThumbHeight;
        if (range <= 0f)
        {
            return false;
        }

        float before = Owner.ScrollOffsetY;
        Owner.ScrollOffsetY = Math.Clamp((relY - grabbedAt - Track.Y) / range, 0f, 1f) * Owner.MaxScrollOffsetY;
        return Owner.ScrollOffsetY != before;
    }

    internal void EndDrag() => IsDragged = false;
}
