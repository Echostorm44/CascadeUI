namespace Cascade.UI;

/// <summary>
/// Where the tiles of a <see cref="ListView{T}"/> are: rows of equal tiles, with a panel the width of the
/// list open under one of the rows, or none. All positions are in content coordinates (before scrolling).
/// </summary>
internal readonly record struct TileGeometry(
    int Count, int Columns, float TileWidth, float TileHeight, float Spacing, float Padding, int ExpandedRow, float ExpandedHeight)
{
    internal static TileGeometry For(
        int count, float width, float minWidth, Func<float, float> heightForWidth, float spacing, float padding,
        int expandedIndex, float expandedHeight)
    {
        float inner = MathF.Max(1f, width - (2f * padding));
        int columns = Math.Max(1, (int)((inner + spacing) / (minWidth + spacing)));
        // Whole pixels, so every tile's edges are equally sharp; what is left over is at most a pixel a tile.
        float tileWidth = MathF.Max(1f, MathF.Floor((inner - (spacing * (columns - 1))) / columns));
        return new TileGeometry(count, columns, tileWidth, MathF.Max(1f, heightForWidth(tileWidth)), spacing, padding,
            expandedIndex >= 0 && expandedIndex < count ? expandedIndex / columns : -1, expandedHeight);
    }

    /// <summary>From the top of one row to the top of the next.</summary>
    internal float Pitch => TileHeight + Spacing;

    internal int Rows => (Count + Columns - 1) / Columns;

    // The room the open panel takes from the rows below it.
    private float PanelRoom => ExpandedRow >= 0 ? ExpandedHeight + Spacing : 0f;

    internal float Height => (2f * Padding) + (Rows * Pitch) - Spacing + PanelRoom;

    internal float RowTop(int row) => Padding + (row * Pitch) + (ExpandedRow >= 0 && row > ExpandedRow ? PanelRoom : 0f);

    internal Rect TileBounds(int index) =>
        new(Padding + (index % Columns * (TileWidth + Spacing)), RowTop(index / Columns), TileWidth, TileHeight);

    /// <summary>The row at <paramref name="y"/>, held to the rows there are; the open panel belongs to its own row.</summary>
    internal int RowNear(float y)
    {
        float along = y - Padding;
        if (ExpandedRow >= 0)
        {
            float panelTop = (ExpandedRow + 1) * Pitch;
            if (along >= panelTop)
            {
                along = along < panelTop + PanelRoom ? panelTop - 1f : along - PanelRoom;
            }
        }
        return Math.Clamp((int)MathF.Floor(along / Pitch), 0, Math.Max(0, Rows - 1));
    }

    /// <summary>The tile at a point, or -1 between tiles, in the open panel or past the last tile.</summary>
    internal int IndexAt(float x, float y)
    {
        if (Count == 0 || x < Padding)
        {
            return -1;
        }
        int column = (int)((x - Padding) / (TileWidth + Spacing));
        int index = (RowNear(y) * Columns) + column;
        return column < Columns && index < Count && TileBounds(index).Contains(new Point(x, y)) ? index : -1;
    }
}

public sealed partial class ListView<T>
{
    // Rows of tiles built beyond each edge of the view, so their pictures are there when they scroll in.
    private const int TileRowsBeyondView = 2;

    private float tileMinWidth;
    private Func<float, float>? tileHeightForWidth;
    private float tileSpacing;
    private float tilePadding;
    private int expandedIndex = -1;
    private Node expandedDetail = Node.Empty;

    // What the tiles were laid out as last, carried from node to node by the reconciler.
    private TileGeometry tiles;
    private int lastExpandedIndex = -1;

    // This node has been laid out: until then `tiles` is empty, or another node's with other items.
    private bool tilesArranged;

    // The rows in contentNode, and the tiles in them by index: scrolling a row on builds one row.
    private int firstBuiltRow = -1;
    private int lastBuiltRow = -1;
    private TileGeometry builtFor;
    private Dictionary<int, Node> builtTiles = [];

    /// <summary>
    /// Lays the items out as a grid of tiles (album covers, photos) in place of a column of rows: as many
    /// as fit side by side, sharing the width between them. Only the tiles near the view are built,
    /// whatever the number of items, and the arrow keys move in both directions. For the pictures, use an
    /// <see cref="Image"/> that loads itself, so that only those near the view are held in memory.
    /// </summary>
    /// <param name="minWidth">The narrowest a tile may be. Tiles are widened equally to fill the list.</param>
    /// <param name="heightForWidth">A tile's height at a width: <c>w => w + 40</c> for a square picture over two lines of text.</param>
    /// <param name="spacing">The gap between tiles, both ways.</param>
    /// <param name="padding">The gap round the grid. It scrolls with the tiles.</param>
    public ListView<T> Tiles(float minWidth, Func<float, float> heightForWidth, float spacing = 0f, float padding = 0f)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(minWidth);
        ArgumentNullException.ThrowIfNull(heightForWidth);
        ArgumentOutOfRangeException.ThrowIfNegative(spacing);
        ArgumentOutOfRangeException.ThrowIfNegative(padding);
        tileMinWidth = minWidth;
        tileHeightForWidth = heightForWidth;
        tileSpacing = spacing;
        tilePadding = padding;
        return this;
    }

    /// <summary>
    /// Opens a panel the width of the grid under the row of tile <paramref name="index"/> (an album's
    /// songs under its cover), as tall as its content; -1 opens none. The rows below move down for it, the
    /// tile stays where it was on screen, and the panel is scrolled into view when it opens. Only with
    /// <see cref="Tiles"/>.
    /// </summary>
    public ListView<T> Expand(int index, Node detail)
    {
        ArgumentNullException.ThrowIfNull(detail);
        expandedIndex = index;
        expandedDetail = detail;
        return this;
    }

    private bool IsTiled => tileHeightForWidth is not null && Sections is null && Items.Count > 0;

    private bool IsExpanded => IsTiled && expandedIndex >= 0 && expandedIndex < Items.Count && !expandedDetail.IsLayoutEmpty;

    bool IListViewNode.IsTiled => IsTiled;
    int IListViewNode.Columns => IsTiled && tilesArranged ? tiles.Columns : 1;
    float IListViewNode.TilePadding => tilePadding;
    Node? IListViewNode.Detail => IsExpanded ? expandedDetail : null;
    bool IListViewNode.IsDetailBuilt => IsExpanded && tiles.ExpandedRow >= firstBuiltRow && tiles.ExpandedRow <= lastBuiltRow;

    void IListViewNode.AdoptTiles(IListViewNode previous)
    {
        if (previous is ListView<T> old)
        {
            tiles = old.tiles;
            lastExpandedIndex = old.lastExpandedIndex;
        }
    }

    void IListViewNode.ArrangeTiles(float width, float viewport)
    {
        float detailHeight = 0f;
        if (IsExpanded)
        {
            float inner = MathF.Max(1f, width - (2f * tilePadding));
            detailHeight = LayoutSolver.MeasureChild(expandedDetail, new LayoutConstraints(inner, inner, 0f, float.PositiveInfinity)).Height;
        }

        TileGeometry before = tiles;
        tilesArranged = true;
        tiles = TileGeometry.For(Items.Count, width, tileMinWidth, tileHeightForWidth!, tileSpacing, tilePadding,
            IsExpanded ? expandedIndex : -1, detailHeight);
        int nowExpanded = IsExpanded ? expandedIndex : -1;
        bool opened = nowExpanded >= 0 && nowExpanded != lastExpandedIndex;
        lastExpandedIndex = nowExpanded;

        viewportHeight = float.IsPositiveInfinity(viewport) ? tiles.Height : viewport;
        totalContentHeight = tiles.Height;
        maxY = MathF.Max(0f, tiles.Height - viewportHeight);

        float offset = offsetY;
        if (before.Count == tiles.Count && before != tiles)
        {
            // The window was resized or a panel opened or closed: what was looked at stays where it was.
            int held = before.RowNear(offset + before.Padding) * before.Columns;
            if (opened && before.TileBounds(nowExpanded) is var tile && tile.Bottom > offset && tile.Y < offset + viewportHeight)
            {
                held = nowExpanded;
            }
            offset += tiles.TileBounds(held).Y - before.TileBounds(held).Y;
        }
        if (opened)
        {
            float top = tiles.RowTop(tiles.ExpandedRow);
            offset = MathF.Min(top, LayoutSolver.ScrollToReveal(offset, top, tiles.Pitch + detailHeight, viewportHeight));
        }
        if (scrollIntoViewIndex >= 0 && scrollIntoViewIndex < Items.Count && scrollIntoViewIndex != lastScrolledIntoView)
        {
            offset = LayoutSolver.ScrollToReveal(offset, tiles.TileBounds(scrollIntoViewIndex).Y, tiles.TileHeight, viewportHeight);
            lastScrolledIntoView = scrollIntoViewIndex;
        }
        offsetY = Math.Clamp(offset, 0f, maxY);
    }

    // The rows of tiles near the view, reusing those already built.
    private Node BuildTiles()
    {
        if (!tilesArranged)
        {
            return Node.Empty;
        }

        int first = Math.Max(0, tiles.RowNear(offsetY) - TileRowsBeyondView);
        int last = Math.Min(tiles.Rows - 1, tiles.RowNear(offsetY + viewportHeight) + TileRowsBeyondView);
        contentOffsetY = tiles.RowTop(first) - offsetY;
        if (contentNode is not null && first == firstBuiltRow && last == lastBuiltRow && tiles == builtFor)
        {
            return contentNode;
        }

        var kept = new Dictionary<int, Node>((last - first + 1) * tiles.Columns);
        var rows = new List<Node>(last - first + 2);
        for (int row = first; row <= last; row++)
        {
            int start = row * tiles.Columns;
            var inRow = new Node[Math.Min(tiles.Columns, Items.Count - start)];
            for (int i = 0; i < inRow.Length; i++)
            {
                int index = start + i;
                Node tile = builtTiles.TryGetValue(index, out var built) ? built : Highlight(Items[index], Render(Items[index]));
                inRow[i] = tile.Width(tiles.TileWidth).Height(tiles.TileHeight);
                kept.Add(index, inRow[i]);
            }
            rows.Add(new Row(spacing: tiles.Spacing, children: inRow));
            if (row == tiles.ExpandedRow)
            {
                rows.Add(expandedDetail);
            }
        }

        builtTiles = kept;
        builtFor = tiles;
        firstBuiltRow = first;
        lastBuiltRow = last;
        return contentNode = new Column(spacing: tiles.Spacing, children: [.. rows]);
    }
}
