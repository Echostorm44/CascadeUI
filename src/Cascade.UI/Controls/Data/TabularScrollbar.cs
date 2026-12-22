namespace Cascade.UI;

/// <summary>
/// A scrollbar of a <see cref="DataTable{T}"/> or <see cref="DataGrid{T}"/>, at its right edge or along its
/// bottom: where the painter last put it, and a drag in progress. Coordinates are relative to the
/// table's top-left corner. The reconciler hands it to the node that replaces the table's, so a drag
/// goes on across a re-render.
/// </summary>
internal sealed class TabularScrollbar(ITabularDataNode owner, bool isHorizontal = false)
{
    /// <summary>How deep the strip at the table's edge is that takes the pointer; the bar drawn in it is narrower.</summary>
    internal const float HitWidth = 10f;

    private const float SmallestThumb = 20f;

    // From the pointer to the start of the thumb while it is dragged.
    private float grabbedAt;

    /// <summary>The table it scrolls.</summary>
    internal ITabularDataNode Owner { get; set; } = owner;

    /// <summary>Where the thumb can go: along the data area, at the table's edge.</summary>
    internal Rect Track { get; private set; }

    /// <summary>The thumb's top, or its left end.</summary>
    internal float ThumbStart { get; private set; }

    internal float ThumbLength { get; private set; }

    internal bool IsHovered { get; set; }

    internal bool IsDragged { get; private set; }

    /// <summary>Works out the thumb from what the table shows now.</summary>
    internal void Place(Rect track)
    {
        Track = track;
        ThumbLength = Math.Min(TrackLength, Math.Max(SmallestThumb, TrackLength * (TrackLength / (TrackLength + MaxOffset))));
        ThumbStart = TrackStart + ((TrackLength - ThumbLength) * (Offset / MaxOffset));
    }

    internal bool Contains(float relX, float relY) => MaxOffset > 0f && Track.Contains(new Point(relX, relY));

    private float TrackStart => isHorizontal ? Track.X : Track.Y;

    private float TrackLength => isHorizontal ? Track.Width : Track.Height;

    private float MaxOffset => isHorizontal ? Owner.MaxScrollOffsetX : Owner.MaxScrollOffsetY;

    private float Offset
    {
        get => isHorizontal ? Owner.ScrollOffsetX : Owner.ScrollOffsetY;
        set
        {
            if (isHorizontal)
            {
                Owner.ScrollOffsetX = value;
            }
            else
            {
                Owner.ScrollOffsetY = value;
            }
        }
    }

    /// <summary>Takes hold of the thumb. Beside it, the thumb's middle comes to the pointer first.</summary>
    internal void BeginDrag(float relX, float relY)
    {
        float at = isHorizontal ? relX : relY;
        IsDragged = true;
        bool isOnThumb = at >= ThumbStart && at < ThumbStart + ThumbLength;
        grabbedAt = isOnThumb ? at - ThumbStart : ThumbLength / 2f;
        if (!isOnThumb)
        {
            DragTo(relX, relY);
        }
    }

    /// <summary>Scrolls so that the thumb follows the pointer. Returns whether anything moved.</summary>
    internal bool DragTo(float relX, float relY)
    {
        float range = TrackLength - ThumbLength;
        if (range <= 0f)
        {
            return false;
        }

        float before = Offset;
        Offset = Math.Clamp(((isHorizontal ? relX : relY) - grabbedAt - TrackStart) / range, 0f, 1f) * MaxOffset;
        return Offset != before;
    }
    internal void EndDrag() => IsDragged = false;
}
