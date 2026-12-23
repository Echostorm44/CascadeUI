#pragma warning disable CA2000, CA1812

using System.Collections;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Cascade.UI.Tests.Controls;

/// <summary>
/// A <see cref="DataGrid{T}"/> whose order and filter belong to the caller: 500,000 rows of a struct
/// in a list that refuses to be enumerated and counts what is read.
/// </summary>
// Global focus, hover and DevTools state: run alone.
[NotInParallel]
public class DataGridExternalTests
{
    private const int RowCount = 500_000;
    private const float RowHeight = 30f;
    private const float TableHeight = 600f;
    private const float ColumnWidth = 200f;

    private readonly FluentTheme theme = new();
    private readonly List<string> requests = [];
    private InputDispatcher dispatcher = null!;

    private readonly record struct Handle(int Id);

    /// <summary>Rows in some order. Reading is counted; enumerating or copying fails the test.</summary>
    private sealed class Rows(int count, Func<int, int> idAt) : IReadOnlyList<Handle>
    {
        public int Reads { get; private set; }

        public int Count => count;

        public Handle this[int index]
        {
            get
            {
                Reads++;
                return new Handle(idAt(index));
            }
        }

        public IEnumerator<Handle> GetEnumerator() => throw new InvalidOperationException("The list was enumerated.");

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Before(Test)]
    public void SetUp()
    {
        dispatcher = new InputDispatcher { ViewportSize = new Size(800, 1000) };
        FocusManager.Reset();
        ControlStateAnimator.Reset();
        requests.Clear();
    }

    [After(Test)]
    public void TearDown()
    {
        FocusManager.Reset();
        ControlStateAnimator.Reset();
    }

    private static Rows Ascending() => new(RowCount, index => index);

    private static Rows Descending() => new(RowCount, index => RowCount - 1 - index);

    private DataGrid<Handle> BuildGrid(IReadOnlyList<Handle> rows, IReadOnlyList<GridSort>? sort = null, Func<Handle, int>? find = null)
    {
        var grid = new DataGrid<Handle>(new Bindable<IReadOnlyList<Handle>>(rows, _ => { }),
            [
                DataGridColumn<Handle>.Computed("Id", row => row.Id).Width(ColumnWidth),
                DataGridColumn<Handle>.Computed("Name", row => $"name {row.Id}").Width(ColumnWidth),
            ])
            .RowHeight(RowHeight)
            .FilterRow(true)
            .CellSelection(CellSelectionMode.RowOnly)
            .ExternalSort(sort ?? [], order => requests.Add("sort " + string.Join(",", order.Select(o => $"{o.Column}:{o.Direction}"))))
            .ExternalFilter(filters => requests.Add("filter " + string.Join(",", filters.Select(f => $"{f.Column}={f.Text}"))));
        if (find is not null)
        {
            grid.FindRow(find);
        }

        Show(grid);
        return grid;
    }

    private void Show(DataGrid<Handle> grid)
    {
        grid.LayoutData.Bounds = new Rect(0, 0, ColumnWidth * 2, TableHeight);
        grid.LayoutData.IsVisible = true;
        dispatcher.SetRoot(grid);
        FocusManager.RequestFocus(grid);
    }

    private void Paint(Node node) =>
        new NodePainter(new DrawContext { Size = new Size(800, 1000), PixelRatio = 1f }, theme).Paint(node);

    private void Click(float x, float y, ModifierKeys modifiers = ModifierKeys.None)
    {
        dispatcher.HandleMouseEvent(new NativeMouseEvent { X = x, Y = y, Type = NativeMouseEventType.MouseDown, Button = NativeMouseButton.Left, Modifiers = modifiers });
        dispatcher.HandleMouseEvent(new NativeMouseEvent { X = x, Y = y, Type = NativeMouseEventType.MouseUp, Button = NativeMouseButton.Left, Modifiers = modifiers });
    }

    private void Press(Key key, ModifierKeys modifiers = ModifierKeys.None)
    {
        dispatcher.HandleKeyEvent(new NativeKeyEvent { Key = key, Type = NativeKeyEventType.KeyDown, Modifiers = modifiers });
        dispatcher.HandleKeyEvent(new NativeKeyEvent { Key = key, Type = NativeKeyEventType.KeyUp, Modifiers = modifiers });
    }

    private static void Replace(DataGrid<Handle> old, DataGrid<Handle> next) =>
        new Reconciler(new RenderScheduler()).Reconcile(
            new Column(children: [old]), new Column(children: [next]),
            new Dictionary<string, ComponentHost>(), new Dictionary<string, ComponentHost>(), depth: 0);

    [Test]
    public async Task HalfAMillionRowsArePaintedReadingOnlyTheOnesOnScreen()
    {
        Rows rows = Ascending();
        var grid = BuildGrid(rows, [new GridSort("Id", SortDirection.Ascending)]);
        ITabularDataNode table = grid;

        Paint(grid);
        await Assert.That(table.VisibleRowCount).IsGreaterThan(15);
        await Assert.That(rows.Reads).IsLessThan(500);

        int before = rows.Reads;
        table.ScrollOffsetY = 250_000 * RowHeight;
        Paint(grid);
        await Assert.That(rows.Reads - before).IsLessThan(500);
        await Assert.That(rows.Reads - before).IsGreaterThan(0);
        await Assert.That(table.GetCellText(250_000, 1)).IsEqualTo("name 250000");
    }

    [Test]
    public async Task AClickOnAHeaderAsksForAnOrderAndChangesNothing()
    {
        Rows rows = Ascending();
        var grid = BuildGrid(rows);
        ITabularDataNode table = grid;
        Paint(grid);
        table.SelectRow(3, ctrl: false, shift: false);
        int before = rows.Reads;

        Click(ColumnWidth * 1.5f, 10f);

        await Assert.That(string.Join("|", requests)).IsEqualTo("sort Name:Ascending");
        await Assert.That(rows.Reads).IsEqualTo(before);
        await Assert.That(table.SortColumnIndex).IsEqualTo(-1).Because("the arrow shows the order there is, not the one asked for");
        await Assert.That(table.SelectedRowIndex).IsEqualTo(3);
        await Assert.That(table.GetCellText(0, 0)).IsEqualTo("0");
    }

    [Test]
    public async Task TheOrderAskedForFollowsTheOrderThereIs()
    {
        var ascending = BuildGrid(Ascending(), [new GridSort("Name", SortDirection.Ascending)]);
        ITabularDataNode table = ascending;
        await Assert.That(table.SortColumnIndex).IsEqualTo(1);
        await Assert.That(table.SortDirectionValue).IsEqualTo(SortDirection.Ascending);
        table.ApplySort(1);
        table.ApplySort(0);

        ITabularDataNode descending = BuildGrid(Descending(), [new GridSort("Name", SortDirection.Descending)]);
        await Assert.That(descending.SortDirectionValue).IsEqualTo(SortDirection.Descending);
        descending.ApplySort(1);

        await Assert.That(string.Join("|", requests)).IsEqualTo("sort Name:Descending|sort Id:Ascending|sort ");
    }

    [Test]
    public async Task AFilterIsAskedForAndKeptWhenOtherRowsArrive()
    {
        Rows rows = Ascending();
        var grid = BuildGrid(rows);
        ITabularDataNode table = grid;
        Paint(grid);
        int before = rows.Reads;

        table.SetColumnFilter(1, "9");
        table.ActiveFilterCol = 1;
        table.FilterCursorPos = 1;
        await Assert.That(string.Join("|", requests)).IsEqualTo("filter Name=9");
        await Assert.That(table.RowCount).IsEqualTo(RowCount);
        await Assert.That(rows.Reads).IsEqualTo(before);

        var next = BuildGrid(new Rows(10, index => (index * 10) + 9));
        Replace(grid, next);
        ITabularDataNode nextTable = next;
        await Assert.That(nextTable.RowCount).IsEqualTo(10);
        await Assert.That(nextTable.GetColumnFilter(1)).IsEqualTo("9");
        await Assert.That(nextTable.ActiveFilterCol).IsEqualTo(1);
        await Assert.That(nextTable.FilterCursorPos).IsEqualTo(1);

        nextTable.SetColumnFilter(1, "");
        await Assert.That(requests[^1]).IsEqualTo("filter ");
    }

    [Test]
    public async Task TheSelectionStaysWithItsItemsInAnotherOrder()
    {
        var grid = BuildGrid(Ascending(), [new GridSort("Id", SortDirection.Ascending)]);
        ITabularDataNode table = grid;
        table.ScrollOffsetY = 0;
        Paint(grid);
        table.SelectRow(4, ctrl: false, shift: false);
        table.SelectRow(9, ctrl: true, shift: false);
        table.SelectRow(6, ctrl: true, shift: false);

        var next = BuildGrid(Descending(), [new GridSort("Id", SortDirection.Descending)], row => RowCount - 1 - row.Id);
        Replace(grid, next);
        ITabularDataNode nextTable = next;

        await Assert.That(nextTable.SelectedRowCount).IsEqualTo(3);
        await Assert.That(nextTable.IsRowSelected(RowCount - 1 - 4) && nextTable.IsRowSelected(RowCount - 1 - 9)).IsTrue();
        await Assert.That(nextTable.GetCellText(nextTable.SelectedRowIndex, 0)).IsEqualTo("6");

        // The row last clicked is where it was on screen.
        Paint(next);
        float top = (nextTable.SelectedRowIndex * RowHeight) - nextTable.ScrollOffsetY;
        await Assert.That(top).IsBetween(0f, nextTable.ViewportHeight - RowHeight);
    }

    [Test]
    public async Task WithoutAWayToFindRowsTheSelectionIsDropped()
    {
        var grid = BuildGrid(Ascending());
        ((ITabularDataNode)grid).SelectRow(4, ctrl: false, shift: false);
        var next = BuildGrid(Descending());
        Replace(grid, next);
        await Assert.That(((ITabularDataNode)next).SelectedRowCount).IsEqualTo(0);
        await Assert.That(((ITabularDataNode)next).SelectedRowIndex).IsEqualTo(-1);
    }

    [Test]
    public async Task RowsThatAreGoneLeaveTheSelectionAndThePlaceIsKept()
    {
        var grid = BuildGrid(Ascending());
        ITabularDataNode table = grid;
        Paint(grid);
        table.ScrollOffsetY = 1000 * RowHeight;
        table.SelectRow(100, ctrl: false, shift: false);
        table.SelectRow(200, ctrl: true, shift: false);

        // The first 150 rows are gone.
        var next = BuildGrid(new Rows(RowCount - 150, index => index + 150), find: row => row.Id - 150);
        Replace(grid, next);
        ITabularDataNode nextTable = next;
        await Assert.That(nextTable.SelectedRowCount).IsEqualTo(1);
        await Assert.That(nextTable.IsRowSelected(50)).IsTrue();
        await Assert.That(nextTable.ScrollOffsetY).IsEqualTo(850 * RowHeight);
    }

    [Test]
    [Arguments(0, 500, 0)]      // At the top it stays, though the first row is elsewhere now.
    [Arguments(1000, 995, 5)]   // The first few on screen are gone, and the next one is where it was.
    [Arguments(1000, 2000, 0)]  // Nothing on screen is left: other rows, seen from the first.
    public async Task ItGoesOnFromWhatIsStillThere(int first, int gone, int now)
    {
        var grid = BuildGrid(Ascending());
        ITabularDataNode table = grid;
        Paint(grid);
        table.ScrollOffsetY = first * RowHeight;
        var next = BuildGrid(new Rows(RowCount - gone, index => index + gone), find: row => row.Id - gone);
        Replace(grid, next);
        await Assert.That(((ITabularDataNode)next).ScrollOffsetY).IsEqualTo(now * RowHeight);

        // Rows put in front leave what is on screen where it is, but not at the top.
        var more = BuildGrid(new Rows(RowCount + 10, index => index < 10 ? RowCount + index : index - 10), find: row => row.Id >= RowCount ? row.Id - RowCount : row.Id + 10);
        Replace(grid, more);
        await Assert.That(((ITabularDataNode)more).ScrollOffsetY).IsEqualTo((first == 0 ? 0 : first + 10) * RowHeight);
    }
    [Test]
    public async Task EveryRowIsSelectedWithoutReadingAny()
    {
        Rows rows = Ascending();
        var grid = BuildGrid(rows);
        Paint(grid);
        int before = rows.Reads;

        Press(Key.A, ModifierKeys.Ctrl);

        await Assert.That(((ITabularDataNode)grid).SelectedRowCount).IsEqualTo(RowCount);
        await Assert.That(grid.selectedRows.Ranges.Count).IsEqualTo(1);
        await Assert.That(rows.Reads).IsEqualTo(before);
    }

    [Test]
    public async Task TheSelectedItemIsFoundWithoutLookingThroughTheRows()
    {
        Rows rows = Ascending();
        var grid = BuildGrid(rows, find: row => row.Id);
        grid.Selected(new Bindable<Handle>(new Handle(400_000), _ => { }));
        Paint(grid);
        await Assert.That(((ITabularDataNode)grid).SelectedRowIndex).IsEqualTo(400_000);
        await Assert.That(rows.Reads).IsLessThan(500);
    }

    [Test]
    public async Task AGlobalFilterLeavesRowsOutWithoutBeingAskedTo()
    {
        string[] names = ["apple", "pear", "grape", "plum"];
        DataGrid<string> Build(string query, bool isGrouped = false)
        {
            var grid = new DataGrid<string>(new Bindable<IReadOnlyList<string>>(names, _ => { }), [DataGridColumn<string>.Computed("Name", name => name)])
                .GlobalFilter(new Bindable<string>(query, _ => { }));
            return isGrouped ? grid.GroupBy(name => name[0]) : grid;
        }

        ITabularDataNode table = Build("ap");
        await Assert.That(table.RowCount).IsEqualTo(2);
        await Assert.That(table.GetCellText(1, 0)).IsEqualTo("grape");

        ITabularDataNode grouped = Build("ap", isGrouped: true);
        await Assert.That(grouped.IsGrouped).IsTrue();
        await Assert.That(grouped.GroupCount).IsEqualTo(2);

        // The same query keeps the selection when the view renders again; another one drops it.
        table.SelectRow(1, ctrl: false, shift: false);
        ITabularDataNode same = Build("ap");
        same.RestoreInteractionState(table.CaptureInteractionState());
        await Assert.That(same.SelectedRowIndex).IsEqualTo(1);
        ITabularDataNode other = Build("p");
        other.RestoreInteractionState(table.CaptureInteractionState());
        await Assert.That(other.RowCount).IsEqualTo(4);
        await Assert.That(other.SelectedRowIndex).IsEqualTo(-1);
    }
}
