#pragma warning disable CA2000, CA1812

using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Cascade.UI.Tests.Controls;

/// <summary>Stars, bars and icons in a grid's cells: given with the pointer and with keys, read aloud, and drawn for nothing.</summary>
[NotInParallel]
public class DataGridRichCellTests
{
    private const float RowHeight = 28f;
    private const float FirstRow = RowHeight + 4f;

    private sealed class Song(string title, float? stars)
    {
        public string Title { get; } = title;
        public float? Stars { get; set; } = stars;
    }

    private readonly List<string> given = [];
    private readonly Song[] songs = [new("Airbag", 4.5f), new("Creep", null), new("Lucky", 3f), new("Hunter", 5f)];
    private InputDispatcher dispatcher = null!;
    private NodePainter painter = null!;
    private DataGrid<Song> grid = null!;

    private ITabularDataNode Table => grid;
    private ITabularRatings Ratings => grid;

    private DataGrid<Song> Build(bool isReadOnly = false)
    {
        var built = new DataGrid<Song>(new Bindable<IReadOnlyList<Song>>(songs, _ => { }),
            [
                DataGridColumn<Song>.Rating("Rating", song => song.Stars, isReadOnly ? null : Rate),
                DataGridColumn<Song>.Computed("Title", song => song.Title).Width(200).CellIcon(song => song.Title == "Lucky" ? Icons.Play : null),
                DataGridColumn<Song>.Progress("Played", song => song.Title.Length / 10f).Width(100),
            ])
            .RowHeight(RowHeight).Sortable(true).MutedRows(song => song.Title == "Creep");
        built.LayoutData.Bounds = new Rect(0, 0, 600, 400);
        built.LayoutData.IsVisible = true;
        return built;
    }

    private void Rate(IReadOnlyList<Song> rated, float? stars)
    {
        given.Add($"{string.Join('+', rated.Select(song => song.Title))}={stars?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none"}");
        foreach (Song song in rated)
        {
            song.Stars = stars;
        }
    }

    [Before(Test)]
    public void SetUp()
    {
        ControlStateAnimator.Reset();
        FocusManager.Reset();
        grid = Build();
        dispatcher = new InputDispatcher { ViewportSize = new Size(600, 400) };
        painter = new NodePainter(new DrawContext { Size = new Size(600, 400), PixelRatio = 1f }, new FluentTheme());
        dispatcher.SetRoot(grid);
        painter.Paint(grid);
    }

    private void Show(DataGrid<Song> shown)
    {
        grid = shown;
        dispatcher.SetRoot(grid);
        painter.Paint(grid);
    }

    private void Mouse(NativeMouseEventType type, float x, int row, ModifierKeys modifiers = ModifierKeys.None) =>
        dispatcher.HandleMouseEvent(new NativeMouseEvent
        {
            X = x, Y = FirstRow + (row * RowHeight) + 10f, Type = type, Button = NativeMouseButton.Left, Modifiers = modifiers, ClickCount = 1,
        });

    private void Click(float x, int row, ModifierKeys modifiers = ModifierKeys.None)
    {
        Mouse(NativeMouseEventType.MouseDown, x, row, modifiers);
        Mouse(NativeMouseEventType.MouseUp, x, row, modifiers);
        painter.Paint(grid);
    }

    /// <summary>The middle of a half of a star: 0.5 is the left half of the first, 1 its right half.</summary>
    private static float At(float stars) => RatingCell.Padding + (((stars * 2f) - 0.5f) * RatingCell.Step / 2f);

    [Test]
    [Arguments(0f, 0f)]
    [Arguments(7.9f, 0f)]
    [Arguments(8f, 0.5f)]
    [Arguments(15.4f, 0.5f)]
    [Arguments(15.6f, 1f)]
    [Arguments(82f, 5f)]
    [Arguments(500f, 5f)]
    public async Task EveryPlaceHasItsStars(float x, float stars) => await Assert.That(RatingCell.StarsAt(x, 5)).IsEqualTo(stars);

    [Test]
    public async Task AClickGivesStarsAndTheSameClickTakesThemAway()
    {
        Click(At(3.5f), 1);
        Click(At(3.5f), 1);
        Click(At(2f), 0);
        await Assert.That(given).IsEquivalentTo(["Creep=3.5", "Creep=none", "Airbag=2"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(Table.SelectedRowIndex).IsEqualTo(-1).Because("giving stars isn't choosing a row");

        // Beside the stars it is a row like any other.
        Click(300, 2);
        await Assert.That(Table.SelectedRowIndex).IsEqualTo(2);
        await Assert.That(given.Count).IsEqualTo(3);
    }

    [Test]
    public async Task ATextCutOffIsSaidWholeWhenThePointerRests()
    {
        Show(new DataGrid<Song>(new Bindable<IReadOnlyList<Song>>(songs, _ => { }),
            [DataGridColumn<Song>.Computed("Title", song => new string('W', song.Title == "Creep" ? 200 : 2)).Width(100).ShortenStart().MutedCells(song => song.Title == "Lucky")])
            .RowHeight(RowHeight));
        grid.LayoutData.Bounds = new Rect(0, 0, 600, 400);
        grid.LayoutData.IsVisible = true;
        await Assert.That(Table.ShortensStart(0)).IsTrue();
        await Assert.That((Table.IsCellMuted(1, 0), Table.IsCellMuted(2, 0))).IsEqualTo((false, true));

        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        Mouse(NativeMouseEventType.MouseMove, 20, 1);
        long since = Table.HoveredSince;
        await Assert.That(since).IsGreaterThanOrEqualTo(start);
        NodePainter.NextRepaintDue = 0;
        painter.Paint(grid);
        // Not yet, but it asks to be painted again when it is time.
        await Assert.That(NodePainter.NextRepaintDue).IsGreaterThan(since);

        // Within the cell it goes on resting; in another it begins again.
        Mouse(NativeMouseEventType.MouseMove, 30, 1);
        await Assert.That(Table.HoveredSince).IsEqualTo(since);
        Mouse(NativeMouseEventType.MouseMove, 30, 2);
        await Assert.That(Table.HoveredSince).IsGreaterThan(since);
        // What is whole has nothing to add.
        NodePainter.NextRepaintDue = 0;
        painter.Paint(grid);
        await Assert.That(NodePainter.NextRepaintDue).IsEqualTo(0L);
    }

    [Test]
    public async Task HoveringShowsWhatAClickWouldGive()
    {
        Mouse(NativeMouseEventType.MouseMove, At(4f), 1);
        await Assert.That(Ratings.Preview).IsEqualTo(new RatingPreview(1, 0, 4f));
        Mouse(NativeMouseEventType.MouseMove, At(1.5f), 2);
        await Assert.That(Ratings.Preview).IsEqualTo(new RatingPreview(2, 0, 1.5f));
        Mouse(NativeMouseEventType.MouseMove, 300, 2);
        await Assert.That(Ratings.Preview).IsNull();
        await Assert.That(given).IsEmpty();
    }

    [Test]
    public async Task ADragStaysWithItsRowAndLandsWhereItIsLetGo()
    {
        Mouse(NativeMouseEventType.MouseDown, At(1f), 1);
        Mouse(NativeMouseEventType.MouseMove, At(3f), 1);
        Mouse(NativeMouseEventType.MouseMove, At(4.5f), 3);
        await Assert.That(Ratings.Preview).IsEqualTo(new RatingPreview(1, 0, 4.5f));

        // The view renders again in the middle of it.
        DataGrid<Song> next = Build();
        new Reconciler(new RenderScheduler()).Reconcile(grid, next, [], [], 0);
        Show(next);
        await Assert.That(given).IsEmpty();
        Mouse(NativeMouseEventType.MouseUp, At(4.5f), 3);
        await Assert.That(given).IsEquivalentTo(["Creep=4.5"]);
        await Assert.That(Ratings.Preview).IsNull();
        await Assert.That(Table.GetCellText(1, 0)).IsEqualTo(DataGrid<Song>.RatingText(4.5f)).Because("the text kept from before is forgotten");

        // To the left of the first star is none.
        Mouse(NativeMouseEventType.MouseDown, At(2f), 0);
        Mouse(NativeMouseEventType.MouseMove, 2f, 0);
        Mouse(NativeMouseEventType.MouseUp, 2f, 0);
        await Assert.That(given[^1]).IsEqualTo("Airbag=none");
    }

    [Test]
    public async Task KeysRateEverySelectedRow()
    {
        Table.SelectRow(1, ctrl: false, shift: false);
        Table.SelectRow(3, ctrl: false, shift: true);
        ((ITabularCellGrid)grid).SelectCell(1, 0, CellSelectKind.Replace);
        FocusManager.RequestFocus(grid);

        void Press(Key key, ModifierKeys modifiers = ModifierKeys.None) => dispatcher.HandleKeyEvent(new NativeKeyEvent { Key = key, Modifiers = modifiers, Type = NativeKeyEventType.KeyDown });

        Press(Key.D4);
        Press(Key.Minus);
        Press(Key.Equals, ModifierKeys.Shift);
        Press(Key.Equals, ModifierKeys.Shift);
        Press(Key.D0);
        Press(Key.D7);
        await Assert.That(given).IsEquivalentTo(["Creep=4", "Creep=3.5", "Creep=4", "Creep=4.5", "Creep=none"], TUnit.Assertions.Enums.CollectionOrdering.Matching);

        given.Clear();
        Table.SelectRow(1, ctrl: false, shift: false);
        Table.SelectRow(2, ctrl: true, shift: false);
        await Assert.That(Table.SelectedRowCount).IsEqualTo(2);
        Ratings.Rate(2, 0, 5f, wholeSelection: true);
        Ratings.Rate(0, 0, 1f, wholeSelection: true);
        await Assert.That(given).IsEquivalentTo(["Creep+Lucky=5", "Airbag=1"], TUnit.Assertions.Enums.CollectionOrdering.Matching).Because("a row outside the selection is rated alone");
    }

    [Test]
    public async Task ItIsReadAloudCopiedAndSorted()
    {
        await Assert.That(TabularAccessibility.SpokenText(Table, 2, 0)).IsEqualTo("3 of 5 stars");
        await Assert.That(TabularAccessibility.SpokenText(Table, 1, 0)).IsEqualTo("Not rated");
        await Assert.That(TabularAccessibility.SpokenText(Table, 2, 1)).IsEqualTo("Lucky");
        await Assert.That(Table.GetProgress(1, 2)).IsEqualTo(0.5f);
        await Assert.That(Table.IsRowMuted(1)).IsTrue();
        await Assert.That(Table.IsRowMuted(0)).IsFalse();
        await Assert.That(Table.GetCellIcon(2, 1)).IsNotNull();
        await Assert.That(Table.GetCellIcon(1, 1)).IsNull();
        Table.ApplySort(0);
        await Assert.That(Enumerable.Range(0, 4).Select(row => Table.GetCellText(row, 1))).IsEquivalentTo(["Creep", "Lucky", "Airbag", "Hunter"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task WithoutASetterTheStarsAreOnlyShown()
    {
        Show(Build(isReadOnly: true));
        Mouse(NativeMouseEventType.MouseMove, At(4f), 1);
        await Assert.That(Ratings.Preview).IsNull();
        Click(At(4f), 1);
        await Assert.That(given).IsEmpty();
        await Assert.That(Table.SelectedRowIndex).IsEqualTo(1);
    }

    [Test]
    public async Task DrawingThemAllocatesNothing()
    {
        Mouse(NativeMouseEventType.MouseMove, At(4f), 1);
        long least = long.MaxValue;
        for (int group = 0; group < 6; group++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int frame = 0; frame < 50; frame++)
            {
                painter.Paint(grid);
            }

            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        await Assert.That(least).IsEqualTo(0);
    }
}
