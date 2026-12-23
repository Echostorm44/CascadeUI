#pragma warning disable CA2000, CA1812

using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Cascade.UI.Tests.Controls;

/// <summary>A grid that selects rows, worked with the keys alone as a list of files in Windows is.</summary>
// Global focus and hover state: run alone.
[NotInParallel]
public class DataGridKeyboardTests
{
    private const float RowHeight = 28f;

    private readonly string[] names = ["Abba", "Air", "Air Supply", "Beatles", "Beck", "Björk", "Cake", "Dido", "Eels", "Zebra"];
    private InputDispatcher dispatcher = null!;
    private NodePainter painter = null!;
    private DataGrid<string> grid = null!;
    private long now;

    private ITabularDataNode Table => grid;

    private DataGrid<string> Build()
    {
        var built = new DataGrid<string>(new Bindable<IReadOnlyList<string>>(names, _ => { }),
            [DataGridColumn<string>.Computed("Name", name => name).Width(200)])
            .RowHeight(RowHeight)
            .Sortable(true)
            .CellSelection(CellSelectionMode.RowOnly);
        // The header and four rows.
        built.LayoutData.Bounds = new Rect(0, 0, 300, 5 * RowHeight + 6f);
        built.LayoutData.IsVisible = true;
        return built;
    }

    [Before(Test)]
    public void SetUp()
    {
        ControlStateAnimator.Reset();
        FocusManager.Reset();
        now = 5000;
        dispatcher = new InputDispatcher { ViewportSize = new Size(300, 400), TypingClock = () => now };
        painter = new NodePainter(new DrawContext { Size = new Size(300, 400), PixelRatio = 1f }, new FluentTheme());
        Show(Build());
    }

    private void Show(DataGrid<string> shown)
    {
        grid = shown;
        dispatcher.SetRoot(grid);
        painter.Paint(grid);
        FocusManager.RequestFocus(grid);
    }

    private void Press(Key key, ModifierKeys modifiers = ModifierKeys.None)
    {
        dispatcher.HandleKeyEvent(new NativeKeyEvent { Key = key, Type = NativeKeyEventType.KeyDown, Modifiers = modifiers });
        dispatcher.HandleKeyEvent(new NativeKeyEvent { Key = key, Type = NativeKeyEventType.KeyUp, Modifiers = modifiers });
    }

    private void Type(string text)
    {
        foreach (char letter in text)
        {
            if (letter == ' ')
            {
                Press(Key.Space);
            }

            dispatcher.HandleKeyEvent(new NativeKeyEvent { Key = Key.None, Type = NativeKeyEventType.KeyDown, Character = letter });
        }
    }

    /// <summary>The rows selected, and after the @ the current one.</summary>
    private string State() => string.Join(' ', Enumerable.Range(0, names.Length).Where(Table.IsRowSelected)) + $"@{Table.SelectedRowIndex}";

    [Test]
    [Arguments(ModifierKeys.None, "3@3", "2@2", "5@5", "2@2", "9@9", "0@0")]
    [Arguments(ModifierKeys.Shift, "2 3@3", "2@2", "2 3 4 5@5", "2@2", "2 3 4 5 6 7 8 9@9", "0 1 2@0")]
    [Arguments(ModifierKeys.Ctrl, "2@3", "2@2", "2@5", "2@2", "2@9", "2@0")]
    [Arguments(ModifierKeys.Ctrl | ModifierKeys.Shift, "2 3@3", "2 3@2", "2 3 4 5@5", "2 3 4 5@2", "2 3 4 5 6 7 8 9@9", "0 1 2 3 4 5 6 7 8 9@0")]
    public async Task EveryKeyThatMoves(ModifierKeys modifiers, string down, string up, string pageDown, string pageUp, string end, string home)
    {
        Table.SelectRow(2, ctrl: false, shift: false);
        foreach ((Key key, string expected) in new[] { (Key.Down, down), (Key.Up, up), (Key.PageDown, pageDown), (Key.PageUp, pageUp), (Key.End, end), (Key.Home, home) })
        {
            Press(key, modifiers);
            await Assert.That(State()).IsEqualTo(expected).Because($"{modifiers} {key}");
            float top = Table.SelectedRowIndex * RowHeight;
            await Assert.That(top >= Table.ScrollOffsetY && top + RowHeight <= Table.ScrollOffsetY + Table.ViewportHeight).IsTrue().Because($"{modifiers} {key} shows where it went");
        }
    }

    [Test]
    public async Task RowsHereAndThereWithoutTheMouse()
    {
        Table.SelectRow(1, ctrl: false, shift: false);
        Press(Key.Down, ModifierKeys.Ctrl);
        Press(Key.Down, ModifierKeys.Ctrl);
        Press(Key.Space, ModifierKeys.Ctrl);
        await Assert.That(State()).IsEqualTo("1 3@3");
        Press(Key.Down, ModifierKeys.Ctrl);
        Press(Key.Down, ModifierKeys.Ctrl);
        Press(Key.Down, ModifierKeys.Ctrl | ModifierKeys.Shift);
        await Assert.That(State()).IsEqualTo("1 3 4 5 6@6").Because("from the last one that was chosen");
        Press(Key.Space, ModifierKeys.Ctrl);
        await Assert.That(State()).IsEqualTo("1 3 4 5@6");
        Press(Key.Up);
        await Assert.That(State()).IsEqualTo("5@5");
        Press(Key.A, ModifierKeys.Ctrl);
        await Assert.That(State()).IsEqualTo("0 1 2 3 4 5 6 7 8 9@5");
    }

    [Test]
    public async Task TheCurrentRowStaysApartWhenTheViewRendersAgain()
    {
        Bindable<string?> chosen = new("Air", _ => { });
        Show(Build().Selected(chosen));
        Press(Key.Down, ModifierKeys.Ctrl);
        painter.Paint(grid);
        await Assert.That(State()).IsEqualTo("1@2");

        DataGrid<string> next = Build().SelectedRows([1], _ => { });
        new Reconciler(new RenderScheduler()).Reconcile(grid, next, [], [], 0);
        Show(next);
        await Assert.That(State()).IsEqualTo("1@2");
    }

    [Test]
    public async Task TypingGoesToTheNextThatBeginsWithIt()
    {
        Type("be");
        await Assert.That(State()).IsEqualTo("3@3");
        Type("c");
        await Assert.That(State()).IsEqualTo("4@4");
        now += 2000;
        Type("bjo");
        await Assert.That(State()).IsEqualTo("5@5").Because("an accent is no obstacle");
        now += 2000;
        Type("air s");
        await Assert.That(State()).IsEqualTo("2@2").Because("a space belongs to the name");
        now += 2000;
        Type("x");
        await Assert.That(State()).IsEqualTo("2@2");
    }

    [Test]
    public async Task OneLetterGoesRoundThoseThatHaveIt()
    {
        List<int> rows = [];
        for (int press = 0; press < 4; press++)
        {
            Type("b");
            rows.Add(Table.SelectedRowIndex);
        }
        await Assert.That(string.Join(' ', rows)).IsEqualTo("3 4 5 3");
        now += 2000;
        Type("z");
        Type("z");
        await Assert.That(State()).IsEqualTo("9@9");
    }

    [Test]
    public async Task TheCallerMayDoTheLookingAndItCanBeOff()
    {
        List<string> asked = [];
        Show(Build().TypeAhead((text, from) =>
        {
            asked.Add($"{text}/{from}");
            return 7;
        }));
        Type("ki");
        await Assert.That(string.Join(' ', asked)).IsEqualTo("k/0 ki/7");
        await Assert.That(State()).IsEqualTo("7@7");
        Show(Build().TypeAhead(false));
        Type("b");
        await Assert.That(State()).IsEqualTo("@-1");
    }
}
