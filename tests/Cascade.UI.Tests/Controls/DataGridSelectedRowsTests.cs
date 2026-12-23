#pragma warning disable CA2000, CA1812

using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Cascade.UI.Tests.Controls;

/// <summary>A selection of several rows that the caller of a grid holds.</summary>
// Global focus and hover state: run alone.
[NotInParallel]
public class DataGridSelectedRowsTests
{
    private const float RowHeight = 28f;
    private const float FirstRow = RowHeight + 4f;

    private readonly List<string> told = [];
    private readonly string[] names = ["All", "Pop", "Rock", "Jazz", "Folk"];
    private InputDispatcher dispatcher = null!;
    private NodePainter painter = null!;
    private DataGrid<string> grid = null!;

    /// <summary>What the caller holds.</summary>
    private IReadOnlyCollection<int> kept = [];

    private DataGrid<string> Build(IReadOnlyCollection<int> selected, CellSelectionMode mode = CellSelectionMode.RowOnly)
    {
        var built = new DataGrid<string>(new Bindable<IReadOnlyList<string>>(names, _ => { }),
            [DataGridColumn<string>.Computed("Name", name => name).Width(200)])
            .RowHeight(RowHeight)
            .Sortable(true)
            .CellSelection(mode)
            .SelectedRows(selected, Keep);
        built.LayoutData.Bounds = new Rect(0, 0, 300, 400);
        built.LayoutData.IsVisible = true;
        return built;
    }

    private void Keep(IReadOnlyCollection<int> rows)
    {
        told.Add(string.Join(' ', rows));
        kept = rows;
    }

    [Before(Test)]
    public void SetUp()
    {
        ControlStateAnimator.Reset();
        FocusManager.Reset();
        told.Clear();
        kept = [];
        dispatcher = new InputDispatcher { ViewportSize = new Size(300, 400) };
        painter = new NodePainter(new DrawContext { Size = new Size(300, 400), PixelRatio = 1f }, new FluentTheme());
    }

    private void Show(DataGrid<string> shown)
    {
        grid = shown;
        dispatcher.SetRoot(grid);
        painter.Paint(grid);
    }

    private void RenderAgain(IReadOnlyCollection<int> selected)
    {
        DataGrid<string> next = Build(selected);
        new Reconciler(new RenderScheduler()).Reconcile(grid, next, [], [], 0);
        Show(next);
    }

    private string Selected() => string.Join(' ', Enumerable.Range(0, names.Length).Where(((ITabularDataNode)grid).IsRowSelected));

    private void Click(int row, ModifierKeys modifiers = ModifierKeys.None)
    {
        foreach (NativeMouseEventType type in new[] { NativeMouseEventType.MouseDown, NativeMouseEventType.MouseUp })
        {
            dispatcher.HandleMouseEvent(new NativeMouseEvent
            {
                X = 60, Y = FirstRow + (row * RowHeight) + 10f, Type = type, Button = NativeMouseButton.Left, Modifiers = modifiers, ClickCount = 1,
            });
        }
    }

    private void Press(Key key, ModifierKeys modifiers = ModifierKeys.None) =>
        dispatcher.HandleKeyEvent(new NativeKeyEvent { Key = key, Type = NativeKeyEventType.KeyDown, Modifiers = modifiers });

    [Test]
    public async Task TheCallersRowsAreSelectedAndTheUsersAreTold()
    {
        Show(Build([3, 1, 99]));
        await Assert.That(Selected()).IsEqualTo("1 3");
        await Assert.That(told).IsEmpty().Because("the caller knows");

        Click(2);
        Click(4, ModifierKeys.Ctrl);
        Click(2, ModifierKeys.Ctrl);
        Click(2, ModifierKeys.Shift);
        Press(Key.Down);
        Press(Key.Down, ModifierKeys.Shift);
        Press(Key.A, ModifierKeys.Ctrl);
        await Assert.That(string.Join('|', told)).IsEqualTo("2|2 4|4|2|3|3 4|0 1 2 3 4");
        await Assert.That(Selected()).IsEqualTo("0 1 2 3 4");
    }

    [Test]
    public async Task TheCallerHasTheLastWord()
    {
        Show(Build([0]));
        Click(3);
        RenderAgain(kept);
        await Assert.That(Selected()).IsEqualTo("3");

        // Taking the last one away means all of them, to this caller.
        Click(3, ModifierKeys.Ctrl);
        await Assert.That(kept).IsEmpty();
        RenderAgain([0]);
        await Assert.That(Selected()).IsEqualTo("0");
        Press(Key.Down);
        await Assert.That(told[^1]).IsEqualTo("1").Because("the keys go on from there");
        await Assert.That(told.Count).IsEqualTo(3);
    }

    [Test]
    public async Task RowsAreCountedInTheDataHoweverTheGridSortsThem()
    {
        Show(Build([2, 3]));
        ((ITabularDataNode)grid).ApplySort(0);
        painter.Paint(grid);
        // All, Folk, Jazz, Pop, Rock.
        await Assert.That(Selected()).IsEqualTo("2 4");
        await Assert.That(told).IsEmpty();
        Click(1);
        await Assert.That(told[^1]).IsEqualTo("4");
    }

    [Test]
    public async Task ItWorksWithCellsToo()
    {
        Show(Build([1, 2], CellSelectionMode.MultiRange));
        await Assert.That(Selected()).IsEqualTo("1 2");
        Click(4);
        Click(2, ModifierKeys.Shift);
        await Assert.That(told[^1]).IsEqualTo("2 3 4");
    }
}
