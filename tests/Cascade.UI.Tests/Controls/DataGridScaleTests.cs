#pragma warning disable CA2000, CA1812

using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Cascade.UI.Tests.Controls;

/// <summary>What a <see cref="DataGrid{T}"/> over 500,000 rows costs while it is scrolled.</summary>
// Counts allocations and uses global focus and animation state: run alone.
[NotInParallel]
public class DataGridScaleTests
{
    private const int RowCount = 500_000;
    private const float RowHeight = 28f;

    private readonly record struct Handle(int Id);

    private sealed class Rows : IReadOnlyList<Handle>
    {
        public int Count => RowCount;

        public Handle this[int index] => new(index);

        public IEnumerator<Handle> GetEnumerator() => throw new InvalidOperationException("The list was enumerated.");

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private static DataGrid<Handle> BuildGrid(int columnCount, string[] texts)
    {
        var columns = new DataGridColumn<Handle>[columnCount];
        for (int c = 0; c < columnCount; c++)
        {
            int column = c;
            columns[c] = DataGridColumn<Handle>.Computed($"Column {c}", row => texts[(row.Id + column) % texts.Length]).Width(150f);
        }

        var grid = new DataGrid<Handle>(new Bindable<IReadOnlyList<Handle>>(new Rows(), _ => { }), columns)
            .RowHeight(RowHeight)
            .Striped(true)
            .ExternalSort([], _ => { });
        grid.LayoutData.Bounds = new Rect(0, 0, 1200, 800);
        grid.LayoutData.IsVisible = true;
        return grid;
    }

    [Test]
    public async Task ScrollingAllocatesNothing()
    {
        ControlStateAnimator.Reset();
        string[] texts = [.. Enumerable.Range(0, 997).Select(i => $"text {i}")];
        var grid = BuildGrid(8, texts);
        ITabularDataNode table = grid;
        table.SelectRow(40, ctrl: false, shift: false);
        var context = new DrawContext { Size = new Size(1200, 800), PixelRatio = 1f };
        var painter = new NodePainter(context, new FluentTheme());

        // Frames in groups, the best of which counts: something else in the process may allocate
        // once (a lazy table, a report after so many frames), but not in every group.
        long least = long.MaxValue;
        int frame = 0;
        for (int group = 0; group < 6; group++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++)
            {
                table.ScrollOffsetY = frame++ * 1370f;
                painter.Paint(grid);
            }

            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        await Assert.That(table.VisibleRowCount).IsGreaterThan(25);
        await Assert.That(least).IsEqualTo(0);
    }

    [Test]
    public async Task RowsNearTheEndAreExactlyWhereTheyBelong()
    {
        var grid = BuildGrid(2, ["a"]);
        ITabularDataNode table = grid;
        var painter = new NodePainter(new DrawContext { Size = new Size(1200, 800), PixelRatio = 1f }, new FluentTheme());
        painter.Paint(grid);
        table.ScrollIntoView(RowCount - 1);
        painter.Paint(grid);

        await Assert.That(table.ScrollOffsetY).IsEqualTo((RowCount * RowHeight) - table.ViewportHeight);
        float bottom = TabularRowGeometry.DataBottom(table, 800);
        await Assert.That(TabularRowGeometry.HitTest(table, bottom - 1f, 800)).IsEqualTo(new TabularHit(TabularHitKind.Row, RowCount - 1));
        await Assert.That(TabularRowGeometry.HitTest(table, bottom - RowHeight - 1f, 800)).IsEqualTo(new TabularHit(TabularHitKind.Row, RowCount - 2));
    }

    [Test]
    public async Task TheScrollbarIsDraggedFromEndToEndAndAcrossARender()
    {
        ControlStateAnimator.Reset();
        FocusManager.Reset();
        var dispatcher = new InputDispatcher { ViewportSize = new Size(1200, 800) };
        var grid = BuildGrid(2, ["a"]);
        ITabularDataNode table = grid;
        var painter = new NodePainter(new DrawContext { Size = new Size(1200, 800), PixelRatio = 1f }, new FluentTheme());
        dispatcher.SetRoot(grid);
        painter.Paint(grid);
        Rect track = table.Scrollbar!.Track;
        float x = track.X + 5f;

        void Mouse(NativeMouseEventType type, float y, float atX) =>
            dispatcher.HandleMouseEvent(new NativeMouseEvent { X = atX, Y = y, Type = type, Button = NativeMouseButton.Left });

        // Hovering shows it; the row under it is not clicked.
        Mouse(NativeMouseEventType.MouseMove, track.Y + 5f, x);
        await Assert.That(table.Scrollbar.IsHovered).IsTrue();
        Mouse(NativeMouseEventType.MouseDown, track.Y + 5f, x);
        await Assert.That(table.ScrollOffsetY).IsEqualTo(0f);
        await Assert.That(table.SelectedRowIndex).IsEqualTo(-1);

        // The pointer may leave the bar. Past the end is the end.
        Mouse(NativeMouseEventType.MouseMove, track.Y + (track.Height / 2f), 300f);
        await Assert.That(table.ScrollOffsetY).IsBetween(table.MaxScrollOffsetY * 0.45f, table.MaxScrollOffsetY * 0.55f);
        Mouse(NativeMouseEventType.MouseMove, 5000f, 300f);
        await Assert.That(table.ScrollOffsetY).IsEqualTo(table.MaxScrollOffsetY);

        // The view renders again halfway through the drag.
        var next = BuildGrid(2, ["a"]);
        ITabularDataNode nextTable = next;
        new Reconciler(new RenderScheduler()).Reconcile(
            new Column(children: [grid]), new Column(children: [next]),
            new Dictionary<string, ComponentHost>(), new Dictionary<string, ComponentHost>(), depth: 0);
        dispatcher.SetRoot(next);
        painter.Paint(next);
        Mouse(NativeMouseEventType.MouseMove, track.Y - 100f, 300f);
        Mouse(NativeMouseEventType.MouseMove, track.Y + (track.Height / 2f), 300f);
        await Assert.That(nextTable.ScrollOffsetY).IsGreaterThan(nextTable.MaxScrollOffsetY * 0.4f);

        float released = nextTable.ScrollOffsetY;
        Mouse(NativeMouseEventType.MouseUp, track.Y + (track.Height / 2f), 300f);
        Mouse(NativeMouseEventType.MouseMove, track.Y + 5f, 300f);
        await Assert.That(nextTable.ScrollOffsetY).IsEqualTo(released);

        // Beside the thumb, it comes to the pointer.
        painter.Paint(next);
        Mouse(NativeMouseEventType.MouseDown, track.Bottom - 1f, x);
        await Assert.That(nextTable.ScrollOffsetY).IsEqualTo(nextTable.MaxScrollOffsetY);
        Mouse(NativeMouseEventType.MouseUp, track.Bottom - 1f, x);
        FocusManager.Reset();
        ControlStateAnimator.Reset();
    }

    /// <summary>
    /// Ninety columns of 150 in a window of 1,200: only the ones on screen are read, and a click goes to
    /// the column that is drawn under it.
    /// </summary>
    [Test]
    public async Task ColumnsThatDontFitAreScrolledSideways()
    {
        ControlStateAnimator.Reset();
        FocusManager.Reset();
        var read = new HashSet<int>();
        var columns = new DataGridColumn<Handle>[90];
        for (int c = 0; c < columns.Length; c++)
        {
            int column = c;
            columns[c] = DataGridColumn<Handle>.Computed($"Column {c}", row =>
            {
                read.Add(column);
                return "text";
            }).Width(150f);
        }

        IReadOnlyList<GridSort> asked = [];
        Handle? activated = null;
        var grid = new DataGrid<Handle>(new Bindable<IReadOnlyList<Handle>>(new Rows(), _ => { }), columns)
            .RowHeight(RowHeight)
            .ExternalSort([], order => asked = order)
            .HorizontalScroll()
            .OnActivate(row => activated = row);
        grid.LayoutData.Bounds = new Rect(0, 0, 1200, 800);
        grid.LayoutData.IsVisible = true;
        ITabularDataNode table = grid;
        var dispatcher = new InputDispatcher { ViewportSize = new Size(1200, 800) };
        dispatcher.SetRoot(grid);
        var painter = new NodePainter(new DrawContext { Size = new Size(1200, 800), PixelRatio = 1f }, new FluentTheme());
        painter.Paint(grid);
        await Assert.That(table.MaxScrollOffsetX).IsEqualTo((90 * 150f) - 1200f);
        await Assert.That(read.Order()).IsEquivalentTo(Enumerable.Range(0, 8));

        // Shift and the wheel, and a wheel that tilts.
        dispatcher.HandleScrollEvent(new NativeScrollEvent { X = 300, Y = 300, DeltaY = -5f, Modifiers = ModifierKeys.Shift });
        dispatcher.HandleScrollEvent(new NativeScrollEvent { X = 300, Y = 300, DeltaX = 5f });
        await Assert.That((table.ScrollOffsetX, table.ScrollOffsetY)).IsEqualTo((480f, 0f));
        read.Clear();
        painter.Paint(grid);
        await Assert.That(read.Min()).IsGreaterThanOrEqualTo(3);
        await Assert.That(read.Max()).IsLessThanOrEqualTo(11);

        // 10 + 480 is in the fourth column.
        Click(10f, 10f, clicks: 1);
        await Assert.That(asked).IsEquivalentTo(new[] { new GridSort("Column 3", SortDirection.Ascending) });

        // Twice on a row, or Enter, opens it.
        Click(10f, 40f + RowHeight, clicks: 1);
        await Assert.That(activated).IsNull();
        Click(10f, 40f + RowHeight, clicks: 2);
        await Assert.That(activated).IsEqualTo(new Handle(1));
        activated = null;
        dispatcher.HandleKeyEvent(new NativeKeyEvent { Type = NativeKeyEventType.KeyDown, Key = Key.Down });
        dispatcher.HandleKeyEvent(new NativeKeyEvent { Type = NativeKeyEventType.KeyDown, Key = Key.Enter });
        await Assert.That(activated).IsEqualTo(new Handle(2));

        // By the bar along the bottom to the very end, where the last column is whole.
        Rect track = table.HorizontalScrollbar!.Track;
        Mouse(NativeMouseEventType.MouseDown, track.Right - 1f, track.Y + 5f, 1);
        Mouse(NativeMouseEventType.MouseMove, 5000f, 100f, 1);
        Mouse(NativeMouseEventType.MouseUp, 5000f, 100f, 1);
        await Assert.That(table.ScrollOffsetX).IsEqualTo(table.MaxScrollOffsetX);
        float[] widths = TabularRowGeometry.ScaledColumnWidths(table, 1200f);
        TabularRowGeometry.TryGetColumnSpan(table, widths, 89, out float left, out float width);
        await Assert.That(left + width).IsEqualTo(1200f);

        // A column that is gone to is brought on screen, and one that is there isn't moved.
        TabularRowGeometry.ScrollColumnIntoView(table, 2);
        await Assert.That(table.ScrollOffsetX).IsEqualTo(300f);
        TabularRowGeometry.ScrollColumnIntoView(table, 5);
        await Assert.That(table.ScrollOffsetX).IsEqualTo(300f);
        FocusManager.Reset();
        ControlStateAnimator.Reset();

        void Mouse(NativeMouseEventType type, float x, float y, int clicks) =>
            dispatcher.HandleMouseEvent(new NativeMouseEvent { X = x, Y = y, Type = type, Button = NativeMouseButton.Left, ClickCount = clicks });

        void Click(float x, float y, int clicks)
        {
            Mouse(NativeMouseEventType.MouseDown, x, y, clicks);
            Mouse(NativeMouseEventType.MouseUp, x, y, clicks);
        }
    }
}
