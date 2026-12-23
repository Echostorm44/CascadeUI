using System.Globalization;

namespace Cascade.UI;

/// <summary>Typing the beginning of a name to go to it.</summary>
public sealed partial class DataGrid<T>
{
    private const CompareOptions Alike = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreWidth | CompareOptions.IgnoreKanaType;

    private Func<string, int, int>? findTyped;
    private bool isTypeAheadOff;

    /// <summary>
    /// Typing goes to the next row that begins with what is typed, in the column the rows are sorted by or else
    /// the first one, as in a list of files. It is on by default wherever typing doesn't edit a cell.
    /// The same letter again goes to the next one with it, and a pause of a second begins anew.
    /// </summary>
    public DataGrid<T> TypeAhead(bool enabled = true)
    {
        isTypeAheadOff = !enabled;
        findTyped = null;
        return this;
    }

    /// <summary>
    /// Leaves the search to the caller, who knows the data: with very many rows, or when "The Beatles" are listed
    /// under B.
    /// </summary>
    /// <param name="find">
    /// Given what is typed and the index in <see cref="Items"/> to begin at; returns the index of the first row from
    /// there on that begins with it, going on from the start after the last one, or -1. For rows the grid
    /// sorts or filters itself, use <see cref="TypeAhead(bool)"/>.
    /// </param>
    public DataGrid<T> TypeAhead(Func<string, int, int> find)
    {
        ArgumentNullException.ThrowIfNull(find);
        isTypeAheadOff = false;
        findTyped = find;
        return this;
    }

    bool ITabularCellGrid.HasTypeAhead => !isTypeAheadOff;

    int ITabularCellGrid.FindTyped(string text, int from)
    {
        int rowCount = ((ITabularDataNode)this).RowCount;
        if (rowCount == 0)
        {
            return -1;
        }

        int start = Math.Clamp(TabularNavigation.PositionOf(this, from, out _), 0, rowCount - 1);
        if (findTyped is not null && ShowsItemsAsTheyAre)
        {
            int found = findTyped(text, start);
            return found < rowCount ? found : -1;
        }

        int column = ShownSortColumn >= 0 ? ShownSortColumn : TabularCellNavigation.FirstColumn(this);
        if (column < 0)
        {
            return -1;
        }

        var items = Items.Value;
        int visible = TabularNavigation.VisibleRowCount(this);
        CompareInfo compare = CultureInfo.CurrentCulture.CompareInfo;
        for (int step = 0; step < visible; step++)
        {
            int row = TabularNavigation.RowAt(this, (start + step) % visible);
            if (compare.IsPrefix(CellValue(items[MapRow(row)], Columns[column])?.ToString() ?? "", text, Alike))
            {
                return row;
            }
        }

        return -1;
    }

    /// <summary>Moves to a row without selecting it, as Ctrl with an arrow does.</summary>
    void ITabularCellGrid.GoToRow(int row)
    {
        if ((uint)row < (uint)((ITabularDataNode)this).RowCount)
        {
            selectedRowIdx = row;
        }
    }
}