#pragma warning disable CA2000, CA1812

using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Cascade.UI.Tests.Controls;

/// <summary>Columns as the user arranges them: the header's menu, size to fit, several columns to sort by, and all of it kept.</summary>
[NotInParallel(["ContextMenu", "FocusManager"])]
public class DataGridLayoutTests
{
    private sealed record Song(string Title, string Artist, int Year);

    private static readonly IReadOnlyList<Song> Songs =
    [
        new("Airbag", "Radiohead", 1997), new("Creep", "Radiohead", 1993), new("Army of Me", "Björk", 1995),
        new("Hunter", "Björk", 1997), new("Lucky", "Radiohead", 1997),
    ];

    private readonly List<GridLayoutState> saved = [];

    private DataGrid<Song> Grid(IReadOnlyList<Song>? songs = null, params string[] headers)
    {
        songs ??= Songs;
        DataGridColumn<Song>[] all =
        [
            DataGridColumn<Song>.Computed("Title", song => song.Title).Width(200),
            DataGridColumn<Song>.Computed("Artist", song => song.Artist).Width(150),
            DataGridColumn<Song>.Computed("Year", song => song.Year).Width(80),
        ];
        var grid = new DataGrid<Song>(new Bindable<IReadOnlyList<Song>>(songs, _ => { }),
                headers.Length == 0 ? all : [.. all.Where(column => headers.Contains(column.Header))])
            .RowHeight(28f).Sortable(true).HeaderMenu().ColumnReordering(true).HorizontalScroll().OnLayoutChange(saved.Add);
        grid.LayoutData.Bounds = new Rect(0, 0, 600, 400);
        grid.LayoutData.IsVisible = true;
        return grid;
    }

    private static string Headers(ITabularDataNode table) =>
        string.Join(' ', Enumerable.Range(0, table.ColumnCount).Select(c => table.GetColumnVisible(c) ? table.GetColumnHeader(c) : $"({table.GetColumnHeader(c)})"));

    private static string Titles(ITabularDataNode table)
    {
        int title = Enumerable.Range(0, table.ColumnCount).First(c => table.GetColumnHeader(c) == "Title");
        return string.Join(' ', Enumerable.Range(0, table.RowCount).Select(r => table.GetCellText(r, title).Split(' ')[0]));
    }

    private static void Choose(ITabularDataNode table, int col, string label) =>
        table.GetHeaderMenu(col).Single(item => item.Label == label).OnClick!();

    private static T Rendered<T>(T from, T to) where T : Node
    {
        new Reconciler(new RenderScheduler()).Reconcile(from, to, [], [], 0);
        return to;
    }

    [Test]
    public async Task TheBottomScrollbarHasRoomUnderTheLastRow()
    {
        // The three columns take 430: room enough at 600, not at 300
        float wide = LayoutSolver.Measure(Grid(), LayoutConstraints.Loose(new Size(600f, 2000f))).Height;
        float narrow = LayoutSolver.Measure(Grid(), LayoutConstraints.Loose(new Size(300f, 2000f))).Height;

        await Assert.That(narrow - wide).IsEqualTo(TabularScrollbar.HitWidth);
    }

    [Test]
    public async Task ShiftAddsAColumnToTheOrder()
    {
        ITabularDataNode table = Grid();
        table.ApplySort(1);
        table.ApplySort(2, isAdding: true);
        await Assert.That(Titles(table)).IsEqualTo("Army Hunter Creep Airbag Lucky");
        await Assert.That(table.SortedColumnCount).IsEqualTo(2);
        await Assert.That(table.GetSortPlace(1, out _)).IsEqualTo(1);
        await Assert.That(table.GetSortPlace(2, out _)).IsEqualTo(2);
        await Assert.That(table.GetSortPlace(0, out _)).IsEqualTo(0);

        table.ApplySort(2, isAdding: true);
        await Assert.That(Titles(table)).IsEqualTo("Hunter Army Airbag Lucky Creep");
        await Assert.That(table.GetSortPlace(2, out SortDirection direction)).IsEqualTo(2);
        await Assert.That(direction).IsEqualTo(SortDirection.Descending);

        // The third time it goes, and the first column stays; what is alike stays as the data has it.
        table.ApplySort(2, isAdding: true);
        await Assert.That(Titles(table)).IsEqualTo("Army Hunter Airbag Creep Lucky");
        await Assert.That(table.SortedColumnCount).IsEqualTo(1);

        // Without Shift a column is on its own.
        table.ApplySort(2, isAdding: true);
        table.ApplySort(2);
        await Assert.That(table.SortedColumnCount).IsEqualTo(1);
        await Assert.That(Titles(table)).IsEqualTo("Creep Army Airbag Hunter Lucky");
    }

    [Test]
    public async Task ACallerThatSortsIsAskedForAllOfIt()
    {
        List<IReadOnlyList<GridSort>> asked = [];
        ITabularDataNode table = Grid().ExternalSort([new GridSort("Artist", SortDirection.Ascending)], asked.Add);
        table.ApplySort(2, isAdding: true);
        table.ApplySort(1, isAdding: true);
        table.ApplySort(1);
        await Assert.That(asked[0]).IsEquivalentTo([new GridSort("Artist", SortDirection.Ascending), new GridSort("Year", SortDirection.Ascending)]);
        await Assert.That(asked[1]).IsEquivalentTo([new GridSort("Artist", SortDirection.Descending)]);
        await Assert.That(asked[2]).IsEquivalentTo([new GridSort("Artist", SortDirection.Descending)]);
        await Assert.That(saved).IsEmpty().Because("the order is the caller's to keep");
    }

    [Test]
    public async Task TheMenuShowsHidesFitsAndResets()
    {
        ITabularDataNode table = Grid();
        await Assert.That(string.Join('|', table.GetHeaderMenu(0).Select(item => item.IsSeparator ? "-" : item.Label)))
            .IsEqualTo("Size to Fit|Size All to Fit|Reset Columns|-|Title|Artist|Year");
        await Assert.That(table.GetHeaderMenu(-1)[0].Label).IsEqualTo("Size All to Fit");

        Choose(table, 0, "Artist");
        await Assert.That(Headers(table)).IsEqualTo("Title (Artist) Year");
        await Assert.That(table.GetHeaderMenu(0).Single(item => item.Label == "Artist").IsChecked).IsFalse();
        await Assert.That(saved[^1].ColumnVisibility["Artist"]).IsFalse();

        Choose(table, 0, "Size to Fit");
        float width = saved[^1].ColumnWidths["Title"];
        await Assert.That(width).IsGreaterThanOrEqualTo(40f).And.IsLessThan(200f);
        await Assert.That(saved[^1].ColumnWidths.ContainsKey("Year")).IsFalse();
        Choose(table, 0, "Size All to Fit");
        await Assert.That(saved[^1].ColumnWidths.ContainsKey("Year")).IsTrue();
        await Assert.That(saved[^1].ColumnWidths.ContainsKey("Artist")).IsFalse().Because("a hidden column has no size to fit");

        table.ReorderColumn(0, 2);
        await Assert.That(Headers(table)).IsEqualTo("(Artist) Year Title");
        await Assert.That(saved[^1].ColumnWidths["Title"]).IsEqualTo(width).Because("a width goes with its column");
        table.ApplySort(2);
        Choose(table, 0, "Reset Columns");
        await Assert.That(Headers(table)).IsEqualTo("Title Artist Year");
        await Assert.That(saved[^1].ColumnWidths).IsEmpty();
        await Assert.That(table.GetColumnWidth(0, 600)).IsEqualTo(200f);
        await Assert.That(table.SortColumnIndex).IsEqualTo(0).Because("the order of the rows isn't the columns'");
    }

    [Test]
    public async Task TheLastColumnCannotBeHidden()
    {
        ITabularDataNode table = Grid();
        Choose(table, 0, "Artist");
        Choose(table, 0, "Year");
        await Assert.That(table.GetHeaderMenu(0).Single(item => item.Label == "Title").Disabled).IsTrue();
    }

    [Test]
    public async Task FittingReadsASampleAndNotEveryRow()
    {
        var songs = new CountingList(500_000);
        ITabularDataNode table = Grid(songs);
        table.ViewportHeight = 300f;
        table.ScrollOffsetY = 28f * 1000;
        Choose(table, 0, "Size All to Fit");
        await Assert.That(songs.Reads).IsLessThan(2000);

        // The long title is on screen, where the sample alone wouldn't have found it.
        await Assert.That(saved[^1].ColumnWidths["Title"]).IsGreaterThan(saved[^1].ColumnWidths["Artist"] + 50f);
    }

    [Test]
    public async Task AnArrangementOutlivesARenderAndTheMenuThatWasOpen()
    {
        var first = Grid();
        ITabularDataNode table = first;
        table.ReorderColumn(2, 0);
        table.ApplySort(0);
        table.ApplySort(1, isAdding: true);
        table.SetColumnWidth(1, 333f);
        await Assert.That(Titles(table)).IsEqualTo("Creep Army Airbag Hunter Lucky");
        IReadOnlyList<ContextMenuItem> open = table.GetHeaderMenu(0);

        ITabularDataNode next = Rendered(first, Grid());
        await Assert.That(Headers(next)).IsEqualTo("Year Title Artist");
        await Assert.That(next.GetColumnWidth(1, 600)).IsEqualTo(333f);
        await Assert.That(Titles(next)).IsEqualTo("Creep Army Airbag Hunter Lucky");
        await Assert.That(next.SortedColumnCount).IsEqualTo(2);
        await Assert.That(next.GetCellText(0, 0)).IsEqualTo("1993");

        open.Single(item => item.Label == "Artist").OnClick!();
        await Assert.That(Headers(next)).IsEqualTo("Year Title (Artist)");

        // Other rows, same columns.
        ITabularDataNode others = Rendered((DataGrid<Song>)next, Grid([new Song("Joga", "Björk", 1997)]));
        await Assert.That(Headers(others)).IsEqualTo("Year Title (Artist)");
        await Assert.That(others.GetCellText(0, 1)).IsEqualTo("Joga");
    }

    [Test]
    public async Task OtherColumnsAreShownAsDeclared()
    {
        var first = Grid();
        ITabularDataNode table = first;
        table.ReorderColumn(2, 0);
        table.SetColumnWidth(0, 333f);
        await Assert.That(table.GetCellText(0, 0)).IsEqualTo("1997");
        ITabularDataNode next = Rendered(first, Grid(null, "Title", "Artist"));
        await Assert.That(Headers(next)).IsEqualTo("Title Artist");
        await Assert.That(next.GetCellText(0, 0)).IsEqualTo("Airbag");
        await Assert.That(next.GetColumnWidth(0, 600)).IsEqualTo(200f);
    }

    [Test]
    public async Task ASavedLayoutIsWhereTheGridBegins()
    {
        ITabularDataNode table = Grid();
        table.ReorderColumn(2, 0);
        table.ToggleColumnVisibility(2);
        table.SetColumnWidth(0, 99f);
        table.ApplySort(1);
        table.ApplySort(0, isAdding: true);
        GridLayoutState state = saved[^1];

        var begun = Grid().RestoreLayout(state);
        ITabularDataNode restored = begun;
        await Assert.That(Titles(restored)).IsEqualTo("Airbag Army Creep Hunter Lucky");
        await Assert.That(Headers(restored)).IsEqualTo("Year Title (Artist)");
        await Assert.That(restored.GetColumnWidth(0, 600)).IsEqualTo(99f);
        await Assert.That(restored.SortedColumnCount).IsEqualTo(2);

        // Rendering again with the same saved layout doesn't undo what was done since.
        restored.ReorderColumn(0, 1);
        ITabularDataNode next = Rendered(begun, Grid().RestoreLayout(state));
        await Assert.That(Headers(next)).IsEqualTo("Title Year (Artist)");

        // A column that came later is shown at the end; one that is gone is no trouble.
        ITabularDataNode fewer = Grid(null, "Title", "Artist").RestoreLayout(state);
        await Assert.That(Headers(fewer)).IsEqualTo("Title (Artist)");
        await Assert.That(Titles(fewer)).IsEqualTo("Airbag Army Creep Hunter Lucky");
        var older = new GridLayoutState { ColumnOrder = ["Artist"], ColumnVisibility = new Dictionary<string, bool>(), ColumnWidths = new Dictionary<string, float>(), SortColumn = "Title", SortDirectionValue = SortDirection.Descending };
        ITabularDataNode more = Grid().RestoreLayout(older);
        await Assert.That(Headers(more)).IsEqualTo("Artist Title Year");
        await Assert.That(Titles(more)).IsEqualTo("Lucky Hunter Creep Army Airbag");
    }

    [Test]
    public async Task TheMouseDoesAllThatOnTheHeader()
    {
        ControlStateAnimator.Reset();
        FocusManager.Reset();
        var dispatcher = new InputDispatcher { ViewportSize = new Size(600, 400) };
        var grid = Grid();
        ITabularDataNode table = grid;
        var painter = new NodePainter(new DrawContext { Size = new Size(600, 400), PixelRatio = 1f }, new FluentTheme());
        dispatcher.SetRoot(grid);
        painter.Paint(grid);

        void Mouse(NativeMouseEventType type, float x, NativeMouseButton button = NativeMouseButton.Left, ModifierKeys modifiers = ModifierKeys.None, int clicks = 1) =>
            dispatcher.HandleMouseEvent(new NativeMouseEvent { X = x, Y = 10, Type = type, Button = button, Modifiers = modifiers, ClickCount = clicks });

        void Click(float x, NativeMouseButton button = NativeMouseButton.Left, ModifierKeys modifiers = ModifierKeys.None, int clicks = 1)
        {
            Mouse(NativeMouseEventType.MouseDown, x, button, modifiers, clicks);
            Mouse(NativeMouseEventType.MouseUp, x, button, modifiers, clicks);
            painter.Paint(grid);
        }

        Click(250);
        Click(100, modifiers: ModifierKeys.Shift);
        await Assert.That(table.SortedColumnCount).IsEqualTo(2);
        await Assert.That(Titles(table)).IsEqualTo("Army Hunter Airbag Creep Lucky");
        Click(100);
        await Assert.That(table.SortedColumnCount).IsEqualTo(1);

        // One drag is one change, however many moves it takes; a click on the border is none.
        saved.Clear();
        float border = table.GetColumnWidth(0, 600) + 8f;
        Click(border);
        await Assert.That(saved).IsEmpty();
        Mouse(NativeMouseEventType.MouseDown, border);
        Mouse(NativeMouseEventType.MouseMove, border + 20);
        Mouse(NativeMouseEventType.MouseMove, border + 50);
        Mouse(NativeMouseEventType.MouseUp, border + 50);
        await Assert.That(saved.Count).IsEqualTo(1);
        await Assert.That(saved[0].ColumnWidths["Title"]).IsEqualTo(250f);
        painter.Paint(grid);
        Click(border + 50, clicks: 2);
        await Assert.That(saved[^1].ColumnWidths["Title"]).IsLessThan(200f);

        Click(20, NativeMouseButton.Right);
        await Assert.That(dispatcher.IsMenuOpen).IsTrue();
    }

    /// <summary>Counts what is read of it. The row on screen has a long title.</summary>
    private sealed class CountingList(int count) : IReadOnlyList<Song>
    {
        public int Reads { get; private set; }

        public int Count => count;

        public Song this[int index]
        {
            get
            {
                Reads++;
                return new Song(index == 1003 ? "A title that is much longer than any other there is" : "Short", "Someone", 2000);
            }
        }

        public IEnumerator<Song> GetEnumerator() => throw new InvalidOperationException("The list was enumerated.");

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
