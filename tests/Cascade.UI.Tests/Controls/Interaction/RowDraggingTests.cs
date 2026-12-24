#pragma warning disable CA2000 // harnesses are disposed by using

using Cascade.UI.Tests.Rendering;

namespace Cascade.UI.Tests;

/// <summary>Rows, items and files dragged onto drop targets: what is taken, where it lands, and what a press without a drag still does.</summary>
[NotInParallel]
public sealed class RowDraggingTests
{
    private const float RowHeight = 20f;
    private const float FirstRow = RowHeight + 4f;

    /// <summary>A grid on the left and a list on the right, 200 wide each, that take rows and files.</summary>
    private sealed class Songs(int count) : Component
    {
        internal readonly string[] Names = [.. Enumerable.Range(0, count).Select(index => $"song {index}")];
        internal readonly List<(object Data, int Index)> Dropped = [];
        internal readonly List<int> Clicked = [];
        internal bool TakesNothingInside;
        internal int Outside;
        internal Func<IReadOnlyList<string>, OsDragExport>? Export;
        internal ITabularDataNode Grid = null!;
        internal IListViewNode List = null!;

        protected override Node Render()
        {
            var grid = new DataGrid<string>(new Bindable<IReadOnlyList<string>>(Names, _ => { }), [DataGridColumn<string>.Computed("Name", name => name).Width(150)])
                .RowHeight(RowHeight)
                .Sortable(true)
                .DragRows(rows => rows, Export)
                .Width(200).Height(200)
                .DropTarget(data => !TakesNothingInside, (data, at) => Dropped.Add((data, at.Index)))
                .DropFeedback(DragFeedbackKind.InsertionLine);
            var list = new ListView<int>([.. Enumerable.Range(0, 50)], item => new Label($"{item}"), SelectionMode.Single, selected: new Bindable<int>(-1, _ => { }))
                .ItemHeight(RowHeight)
                .OnItemClick(item => Clicked.Add(item))
                .DragItems(item => $"item {item}")
                .Width(200).Height(200)
                .DropTarget(data => !TakesNothingInside, (data, at) => Dropped.Add((data, at.Index)))
                .DropFeedback(DragFeedbackKind.InsertionLine);
            Grid = grid;
            List = list;
            return new Row(children: [grid, list]).DropTarget(_ => true, (_, _) => Outside++);
        }
    }

    private static void Mouse(RenderHarness app, NativeMouseEventType type, float x, float y, ModifierKeys modifiers = ModifierKeys.None) =>
        app.Input.HandleMouseEvent(new NativeMouseEvent { X = x, Y = y, Type = type, Button = NativeMouseButton.Left, Modifiers = modifiers });

    private static void Click(RenderHarness app, float x, float y, ModifierKeys modifiers = ModifierKeys.None)
    {
        Mouse(app, NativeMouseEventType.MouseDown, x, y, modifiers);
        Mouse(app, NativeMouseEventType.MouseUp, x, y, modifiers);
        app.Tick();
    }

    private static float Row(int row) => FirstRow + (row * RowHeight) + 10f;

    [Before(Test)]
    [After(Test)]
    public void Forget()
    {
        DragState.Reset();
        FocusManager.Reset();
        ControlStateAnimator.Reset();
    }

    [Test]
    public async Task ARowThatIsntSelected_IsSelectedAndTaken()
    {
        var songs = new Songs(30);
        using var app = new RenderHarness(() => songs);
        app.Drag(50, Row(3), 250, 45);

        await Assert.That(songs.Dropped.Count).IsEqualTo(1);
        await Assert.That(((IReadOnlyList<string>)songs.Dropped[0].Data).Single()).IsEqualTo("song 3");
        await Assert.That(songs.Grid.IsRowSelected(3)).IsTrue();
        await Assert.That(FocusManager.FocusedElement).IsSameReferenceAs((Node)songs.Grid);
        await Assert.That(DragState.IsDragging).IsFalse();
        await Assert.That(InputDispatcher.IsDragDropActive).IsFalse();
    }

    [Test]
    public async Task ASelectedRow_TakesTheOthersAlong_InTheOrderShown()
    {
        var songs = new Songs(30);
        using var app = new RenderHarness(() => songs);
        songs.Grid.ApplySort(0);
        songs.Grid.ApplySort(0);
        app.Tick();
        string[] shown = [songs.Grid.GetCellText(1, 0), songs.Grid.GetCellText(4, 0), songs.Grid.GetCellText(5, 0)];
        Click(app, 50, Row(1));
        Click(app, 50, Row(4), ModifierKeys.Ctrl);
        Click(app, 50, Row(5), ModifierKeys.Ctrl);
        app.Drag(50, Row(4), 250, 45);

        await Assert.That(string.Join(",", (IReadOnlyList<string>)songs.Dropped.Single().Data)).IsEqualTo(string.Join(",", shown));
        await Assert.That(songs.Grid.SelectedRowCount).IsEqualTo(3);

        await Assert.That(((RowItems<string>)songs.Dropped[0].Data).Indices.Select(index => songs.Names[index]).SequenceEqual(shown)).IsTrue();

        // Let go where it was pressed, it is a click like any other.
        Click(app, 50, Row(4));
        await Assert.That(songs.Grid.SelectedRowCount).IsEqualTo(1);
        await Assert.That(songs.Dropped.Count).IsEqualTo(1);
    }

    [Test]
    public async Task HalfAMillionRows_AreTakenWithoutLookingAtOne()
    {
        int looked = 0;
        var grid = new DataGrid<int>(new Bindable<IReadOnlyList<int>>(new Counting(500_000, () => looked++), _ => { }), [DataGridColumn<int>.Computed("N", number => $"{number}")])
            .DragRows(rows => rows);
        ITabularDataNode table = grid;
        table.SelectRow(0, ctrl: false, shift: false);
        table.SelectRow(499_999, ctrl: false, shift: true);
        looked = 0;

        long before = GC.GetAllocatedBytesForCurrentThread();
        var cargo = ((IRowDragSource)grid).TakeRow(250_000);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        var rows = (IReadOnlyList<int>)cargo.Data;

        await Assert.That(looked).IsEqualTo(0);
        await Assert.That(allocated).IsLessThan(10_000);
        await Assert.That(rows.Count).IsEqualTo(500_000);
        await Assert.That(rows[499_999]).IsEqualTo(499_999);
    }

    private sealed class Counting(int count, Action looked) : IReadOnlyList<int>
    {
        public int Count => count;

        public int this[int index]
        {
            get
            {
                looked();
                return index;
            }
        }

        public IEnumerator<int> GetEnumerator() => Enumerable.Range(0, count).Select(index => this[index]).GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Test]
    public async Task ItemsOfSeveralRanges_AreFoundByNumber()
    {
        RowRangeSet rows = new();
        rows.AddRange(2, 5);
        rows.AddRange(9, 10);
        rows.AddRange(20, 23);
        var items = new RowItems<int>([.. Enumerable.Range(0, 30).Select(row => row * 10)], rows, null);

        int[] expected = [20, 30, 40, 90, 200, 210, 220];
        await Assert.That(items.SequenceEqual(expected)).IsTrue();
        await Assert.That(Enumerable.Range(0, items.Count).Select(index => items[index]).SequenceEqual(expected)).IsTrue();
        await Assert.That(string.Join(' ', items.Indices)).IsEqualTo("2 3 4 9 20 21 22");
        await Assert.That(() => items[7]).Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task WhatIsDropped_LandsAtTheLine_ScrolledOrNot()
    {
        var songs = new Songs(30);
        using var app = new RenderHarness(() => songs);
        foreach ((float y, int expected) in new[] { (1f, 0), (9f, 0), (12f, 1), (45f, 2), (55f, 3) })
        {
            app.Drag(50, Row(0), 250, y);
            await Assert.That(songs.Dropped[^1].Index).IsEqualTo(expected);
        }

        app.Wheel(250, 50, -1f);
        float offset = songs.List.OffsetY;
        await Assert.That(offset).IsGreaterThan(0f);
        app.Drag(50, Row(0), 250, 100);
        await Assert.That(songs.Dropped[^1].Index).IsEqualTo((int)MathF.Round((100 + offset) / RowHeight));

        app.Drag(250, 50, 50, FirstRow + (4 * RowHeight) - 3f);
        await Assert.That(songs.Dropped[^1].Index).IsEqualTo(4);
    }

    [Test]
    public async Task PastTheLastRow_IsAfterIt()
    {
        var songs = new Songs(3);
        using var app = new RenderHarness(() => songs);
        app.Drag(250, 50, 50, 180);
        await Assert.That(songs.Dropped.Single().Index).IsEqualTo(3);
    }

    [Test]
    public async Task TheLineIsDrawn_BetweenTheRows_WhileDragging()
    {
        var songs = new Songs(30);
        using var app = new RenderHarness(() => songs);
        Mouse(app, NativeMouseEventType.MouseDown, 50, Row(2));
        Mouse(app, NativeMouseEventType.MouseMove, 250, 61);
        app.Frame();

        await Assert.That(InputDispatcher.DragDropInsertion!.Value.From.Y).IsEqualTo(60f);
        await Assert.That(InputDispatcher.DragDropInsertion!.Value.From.X).IsBetween(200f, 210f);
        await Assert.That(DragState.IsDragging).IsTrue();
        await Assert.That(InputDispatcher.DragDropPreview).IsNotNull();
        Mouse(app, NativeMouseEventType.MouseUp, 250, 61);
    }

    [Test]
    public async Task HeldAtTheEdge_TheListScrolls_AsFarAsItGoes()
    {
        var songs = new Songs(30);
        using var app = new RenderHarness(() => songs);
        Mouse(app, NativeMouseEventType.MouseDown, 50, Row(2));
        Mouse(app, NativeMouseEventType.MouseMove, 250, 100);
        app.Input.ScrollWhileDragging(0.1f);
        await Assert.That(songs.List.OffsetY).IsEqualTo(0f);

        Mouse(app, NativeMouseEventType.MouseMove, 250, 198);
        app.Input.ScrollWhileDragging(0.05f);
        await Assert.That(songs.List.OffsetY).IsGreaterThan(40f);
        for (int step = 0; step < 100; step++)
        {
            app.Input.ScrollWhileDragging(0.05f);
        }

        await Assert.That(songs.List.OffsetY).IsEqualTo(songs.List.MaxY);
        Mouse(app, NativeMouseEventType.MouseUp, 250, 198);
        await Assert.That(songs.Dropped.Single().Index).IsEqualTo(50);
    }

    [Test]
    public async Task EscGivesADragUp()
    {
        var songs = new Songs(30);
        using var app = new RenderHarness(() => songs);
        Mouse(app, NativeMouseEventType.MouseDown, 50, Row(2));
        Mouse(app, NativeMouseEventType.MouseMove, 250, 61);
        app.Press(Key.Escape);
        await Assert.That(DragState.IsDragging).IsFalse();
        Mouse(app, NativeMouseEventType.MouseUp, 250, 61);
        await Assert.That(songs.Dropped.Count).IsEqualTo(0);
        await Assert.That(songs.Clicked.Count).IsEqualTo(0);
    }

    [Test]
    public async Task AnItemThatCanBeDragged_IsClickedWhenLetGo_AndNotWhenDragged()
    {
        var songs = new Songs(30);
        using var app = new RenderHarness(() => songs);
        Mouse(app, NativeMouseEventType.MouseDown, 250, 30);
        await Assert.That(songs.Clicked.Count).IsEqualTo(0);
        Mouse(app, NativeMouseEventType.MouseUp, 250, 30);
        await Assert.That(songs.Clicked.Single()).IsEqualTo(1);

        app.Drag(250, 30, 50, 100);
        await Assert.That(songs.Clicked.Count).IsEqualTo(1);
        await Assert.That(songs.Dropped.Single().Data).IsEqualTo("item 1");
    }

    [Test]
    public async Task ATargetThatDoesntAcceptIt_LeavesItToTheOneAround()
    {
        var songs = new Songs(30) { TakesNothingInside = true };
        using var app = new RenderHarness(() => songs);
        app.Drag(50, Row(0), 250, 50);
        await Assert.That(songs.Dropped.Count).IsEqualTo(0);
        await Assert.That(songs.Outside).IsEqualTo(1);
    }

    [Test]
    public async Task FilesFromOtherPrograms_LandAtTheLine_AndLeaveNothingBehindWhenTheyGo()
    {
        var songs = new Songs(30);
        using var app = new RenderHarness(() => songs);
        var over = new OsFileDropData([new OsDroppedFile(@"C:\a.mp3", "a.mp3", "mp3", 0)]);
        var dropped = new OsFileDropData([new OsDroppedFile(@"C:\a.mp3", "a.mp3", "mp3", 12)]);

        await Assert.That(app.Input.OsDragOver(over, 250, 61)).IsTrue();
        await Assert.That(DragState.DraggedType).IsEqualTo(typeof(OsFileDropData));
        app.Input.OsDragLeave();
        await Assert.That(DragState.IsDragging).IsFalse();
        await Assert.That(app.Input.OsDrop(dropped)).IsFalse();

        app.Input.OsDragOver(over, 250, 61);
        await Assert.That(app.Input.OsDrop(dropped)).IsTrue();
        await Assert.That(songs.Dropped.Single()).IsEqualTo(((object)dropped, 3));
        await Assert.That(DragState.IsDragging).IsFalse();
    }

    [Test]
    public async Task RowsWithFiles_AreLeftToTheSystem_WhichAsksForThemOnlyWhenWanted()
    {
        int asked = 0;
        var songs = new Songs(30);
        songs.Export = rows =>
        {
            asked++;
            return new OsDragExport { Files = [.. rows.Select(row => new OsExportFile(row))] };
        };
        using var app = new RenderHarness(() => songs);
        Func<OsDragExport>? export = null;
        bool isTakenHere = false;
        app.Input.RequestOsDrag = (files, data) =>
        {
            export = files;
            isTakenHere = app.Input.OsDragOver(data, 250, 61) && InputDispatcher.DragDropPreview is not null && app.Input.OsDrop(data);
            return true;
        };

        app.Drag(50, Row(3), 250, 45);
        await Assert.That(isTakenHere).IsTrue();
        await Assert.That(songs.Dropped.Count).IsEqualTo(1);
        await Assert.That(asked).IsEqualTo(0);
        await Assert.That(export!().Files!.Single().Path).IsEqualTo("song 3");

        // The system wouldn't: the drag stays in the window.
        app.Input.RequestOsDrag = (_, _) => false;
        app.Drag(50, Row(3), 250, 45);
        await Assert.That(songs.Dropped.Count).IsEqualTo(2);
    }

    /// <summary>A component that isn't at its parent's edge, with one thing to drag, a place to drop it and something to scroll.</summary>
    private sealed class Aside(List<object> dropped) : Component
    {
        internal ScrollView Scroll = null!;

        protected override Node Render()
        {
            Scroll = new ScrollView(new Column(children: [new Spacer().Height(500)])).Width(100).Height(100);
            return new Column(children:
            [
                new Spacer().Width(100).Height(50).Draggable("tile"),
                new Spacer().Width(100).Height(50).DropTarget(_ => true, (data, _) => dropped.Add(data)),
                Scroll,
            ]);
        }
    }

    private sealed class Beside(Component aside) : Component
    {
        protected override Node Render() => new Row(children: [new Spacer().Width(300).Height(200), aside]);
    }

    [Test]
    public async Task AComponentAwayFromTheEdge_DragsDropsAndScrolls_WhereItIs()
    {
        List<object> dropped = [];
        var aside = new Aside(dropped);
        using var app = new RenderHarness(() => new Beside(aside));
        app.Tick();

        Mouse(app, NativeMouseEventType.MouseDown, 350, 25);
        Mouse(app, NativeMouseEventType.MouseMove, 350, 45);
        Mouse(app, NativeMouseEventType.MouseMove, 350, 75);
        Mouse(app, NativeMouseEventType.MouseUp, 350, 75);
        await Assert.That(dropped).IsEquivalentTo(new object[] { "tile" });

        app.Input.HandleScrollEvent(new NativeScrollEvent { X = 350, Y = 150, DeltaY = -1 });
        for (int frame = 0; frame < 30; frame++)
        {
            app.Tick();
        }
        await Assert.That(aside.Scroll.OffsetY).IsNotEqualTo(0f);
    }

    [Test]
    public async Task TheRowPointedAt_IsntHighlighted_WhileARowIsDragged()
    {
        var songs = new Songs(20);
        using var app = new RenderHarness(() => songs);
        app.Tick();
        Mouse(app, NativeMouseEventType.MouseMove, 50, Row(2));
        await Assert.That(songs.Grid.HoveredRowIndex).IsEqualTo(2);
        Mouse(app, NativeMouseEventType.MouseDown, 50, Row(2));
        Mouse(app, NativeMouseEventType.MouseMove, 50, Row(4));
        await Assert.That(InputDispatcher.IsDragDropActive).IsTrue();
        await Assert.That(songs.Grid.HoveredRowIndex).IsEqualTo(-1);
        Mouse(app, NativeMouseEventType.MouseUp, 50, Row(4));
    }
}
