#pragma warning disable CA2000

using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Cascade.UI.Tests.Controls.Selection;

/// <summary>An open list of options: where it opens, and how keys go through it.</summary>
[NotInParallel]
public class SelectKeyboardTests
{
    private static readonly string[] names = [.. Enumerable.Range(0, 30).Select(index => $"{(char)('A' + (index % 15))} option {index}")];

    private int chosen = 20;
    private InputDispatcher dispatcher = null!;
    private NodePainter painter = null!;
    private Select<int> select = null!;

    private ISelectNode Node => select;

    [Before(Test)]
    public void SetUp()
    {
        ControlStateAnimator.Reset();
        ControlStateAnimator.ReducedMotion = true;
        FocusManager.Reset();
        select = new Select<int>(new Bindable<int>(chosen, value => chosen = value), [.. names.Select((name, index) => new SelectOption<int>(index, name))]);
        select.LayoutData.Bounds = new Rect(20, 20, 200, 32);
        select.LayoutData.IsVisible = true;
        dispatcher = new InputDispatcher { ViewportSize = new Size(600, 700) };
        painter = new NodePainter(new DrawContext { Size = new Size(600, 700), PixelRatio = 1f }, new FluentTheme());
        dispatcher.SetRoot(select);
        painter.Paint(select);
        FocusManager.RequestFocus(select);
        Press(Key.Down);
        // As the painter leaves them once the list has opened: ten options on show.
        Node.DropdownBounds = new Rect(20, 56, 200, 320);
        Node.DropdownItemHeight = 32f;
    }

    [After(Test)]
    public void TearDown()
    {
        ControlStateAnimator.Reset();
        FocusManager.Reset();
    }

    [Test]
    public async Task ItOpensAtWhatIsChosen()
    {
        await Assert.That((Node.IsOpen, Node.HighlightedIndex)).IsEqualTo((true, 20));
        await Assert.That(Node.ScrollOffset).IsEqualTo(17);
        Press(Key.Enter);
        await Assert.That((Node.IsOpen, chosen)).IsEqualTo((false, 20));
    }

    [Test]
    public async Task KeysGoToTheEndsAndByPagesAndLetters()
    {
        Press(Key.Down);
        await Assert.That(Node.HighlightedIndex).IsEqualTo(21);
        Press(Key.Home);
        await Assert.That((Node.HighlightedIndex, Node.ScrollOffset)).IsEqualTo((0, 0));
        Press(Key.PageUp);
        await Assert.That(Node.HighlightedIndex).IsEqualTo(0);
        Press(Key.PageDown);
        int page = Node.HighlightedIndex;
        await Assert.That(page).IsEqualTo(9);
        Press(Key.PageDown);
        await Assert.That(Node.HighlightedIndex).IsEqualTo(page * 2);
        Press(Key.End);
        await Assert.That(Node.HighlightedIndex).IsEqualTo(29);
        await Assert.That(Node.ScrollOffset).IsGreaterThan(0);
        // From the last one on, a letter begins again at the top, and then finds the next.
        Press(Key.C, 'c');
        await Assert.That(Node.HighlightedIndex).IsEqualTo(2);
        Press(Key.C, 'c');
        await Assert.That(Node.HighlightedIndex).IsEqualTo(17);
        Press(Key.Z, 'z');
        await Assert.That(Node.HighlightedIndex).IsEqualTo(17);
        Press(Key.Enter);
        await Assert.That(chosen).IsEqualTo(17);
    }

    private void Press(Key key, char? character = null) => dispatcher.HandleKeyEvent(new NativeKeyEvent { Key = key, Type = NativeKeyEventType.KeyDown, Character = character });
}
