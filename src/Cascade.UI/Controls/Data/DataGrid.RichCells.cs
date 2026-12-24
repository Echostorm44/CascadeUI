using System.Globalization;

namespace Cascade.UI;

/// <summary>
/// Cells that show more than text: stars that are clicked or dragged, how far something is, and an icon
/// in place of a value. They are drawn, not built of nodes, so scrolling through them costs nothing.
/// </summary>
public sealed partial class DataGrid<T> : ITabularRatings
{
    private Func<T, bool>? mutedRow;
    private long hoveredSince;

    /// <summary>
    /// Rows whose texts are drawn fainter: what is there but can't be used now, such as a file that is
    /// missing. Asked for each row shown, at each frame, so it should be quick.
    /// </summary>
    public DataGrid<T> MutedRows(Func<T, bool> isMuted)
    {
        ArgumentNullException.ThrowIfNull(isMuted);
        mutedRow = isMuted;
        return this;
    }

    bool ITabularDataNode.IsRowMuted(int row) => mutedRow is not null && mutedRow(Items.Value[MapRow(row)]);

    bool ITabularDataNode.IsCellMuted(int row, int col) => columns[col].mutedGetter is { } muted && muted(Items.Value[MapRow(row)]);

    bool ITabularDataNode.ShortensStart(int col) => columns[col].shortensStart;

    long ITabularDataNode.HoveredSince => hoveredSince;

    Icon? ITabularDataNode.GetCellIcon(int row, int col) => columns[col].iconGetter is { } icon ? icon(Items.Value[MapRow(row)]) : null;

    float? ITabularDataNode.GetProgress(int row, int col) => columns[col].progressGetter is { } progress ? progress(Items.Value[MapRow(row)]) : null;

    bool ITabularDataNode.IsProgressColumn(int col) => columns[col].progressGetter is not null;

    int ITabularRatings.StarCount(int col) => (uint)col < (uint)columns.Count && columns[col].ratingGetter is not null ? columns[col].starCount : 0;

    bool ITabularRatings.CanRate(int col) => (uint)col < (uint)columns.Count && columns[col].ratingSetter is not null;

    float? ITabularRatings.GetRating(int row, int col) => columns[col].ratingGetter!(Items.Value[MapRow(row)]);

    /// <summary>What the pointer would give, shown in place of what the cell has.</summary>
    RatingPreview? ITabularRatings.Preview { get; set; }

    void ITabularRatings.Rate(int row, int col, float? stars, bool wholeSelection)
    {
        if (!((ITabularRatings)this).CanRate(col) || (uint)row >= (uint)((ITabularDataNode)this).RowCount)
        {
            return;
        }

        var items = Items.Value;
        T[] rated;
        if (wholeSelection && selectedRows.Count > 1 && selectedRows.Contains(row))
        {
            rated = new T[selectedRows.Count];
            int next = 0;
            foreach (int selected in selectedRows)
            {
                int dataRow = MapRow(selected);
                rated[next++] = items[dataRow];
                InvalidateCellCache(dataRow);
            }
        }
        else
        {
            rated = [items[MapRow(row)]];
            InvalidateCellCache(MapRow(row));
        }

        columns[col].ratingSetter!(rated, stars);
    }

    internal static string RatingText(float? stars) => stars is { } given ? given.ToString("0.#", CultureInfo.CurrentCulture) : "";

    internal static string ProgressText(float part) => float.IsNaN(part) ? "" : Math.Clamp(part, 0f, 1f).ToString("P0", CultureInfo.CurrentCulture);
}

/// <summary>Columns of stars in a table.</summary>
internal interface ITabularRatings
{
    /// <summary>How many stars a column has, or 0 when it isn't a column of stars.</summary>
    int StarCount(int col);

    bool CanRate(int col);

    /// <summary>Null when it isn't rated.</summary>
    float? GetRating(int row, int col);

    void Rate(int row, int col, float? stars, bool wholeSelection);

    RatingPreview? Preview { get; set; }
}

/// <param name="Stars">0 for taking the rating away.</param>
internal readonly record struct RatingPreview(int Row, int Col, float Stars);

/// <summary>Where the stars of a cell are: the painter and the pointer ask the same.</summary>
internal static class RatingCell
{
    internal const float Padding = 8f;

    /// <summary>A star and the gap after it.</summary>
    internal const float Step = 15f;

    internal const float StarSize = 13f;

    internal static float Width(int stars) => (stars * Step) + (2f * Padding);

    /// <summary>
    /// Half a star at a time, the left half of a star being the half. Left of the first star is none,
    /// right of the last is all.
    /// </summary>
    /// <param name="x">From the left edge of the cell.</param>
    internal static float StarsAt(float x, int stars)
    {
        float along = x - Padding;
        return along < 0f ? 0f : Math.Min((MathF.Floor(along / (Step / 2f)) + 1f) / 2f, stars);
    }
}
