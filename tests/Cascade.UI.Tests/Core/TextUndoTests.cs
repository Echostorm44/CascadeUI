namespace Cascade.UI.Tests.Core;

/// <summary>What was typed into a text field can be taken back, and Ctrl goes by words.</summary>
[NotInParallel([nameof(LayoutSolver.DefaultFontPath), "FocusManager"])]
public class TextUndoTests
{
    private readonly InputDispatcher dispatcher = new();
    private string text = "";

    [Before(Test)]
    public void SetUp() => FocusManager.Reset();

    [After(Test)]
    public void TearDown() => FocusManager.Reset();

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task TypingIsTakenBackByWordsAndDoneAgain(bool isArea)
    {
        Show(isArea);
        Type("one two");
        Press(Key.Z, ModifierKeys.Ctrl);
        await Assert.That(text).IsEqualTo("one ");
        Press(Key.Z, ModifierKeys.Ctrl);
        await Assert.That(text).IsEqualTo("");
        Press(Key.Z, ModifierKeys.Ctrl);
        await Assert.That(text).IsEqualTo("");
        Press(Key.Y, ModifierKeys.Ctrl);
        await Assert.That(text).IsEqualTo("one ");
        Press(Key.Z, ModifierKeys.Ctrl | ModifierKeys.Shift);
        await Assert.That(text).IsEqualTo("one two");
        Press(Key.Y, ModifierKeys.Ctrl);
        await Assert.That(text).IsEqualTo("one two");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task WhatWasTypedOverIsBackAndSelected(bool isArea)
    {
        Show(isArea);
        Type("Daniel");
        Press(Key.A, ModifierKeys.Ctrl);
        Type("x");
        await Assert.That(text).IsEqualTo("x");
        Press(Key.Z, ModifierKeys.Ctrl);
        await Assert.That(text).IsEqualTo("Daniel");
        // Selected as it was: typing goes in its place again.
        Type("y");
        await Assert.That(text).IsEqualTo("y");
        // What was taken back is forgotten once something else was typed.
        Press(Key.Y, ModifierKeys.Ctrl);
        await Assert.That(text).IsEqualTo("y");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task CtrlGoesByWords(bool isArea)
    {
        Show(isArea);
        Type("one two three");
        Press(Key.Backspace, ModifierKeys.Ctrl);
        await Assert.That(text).IsEqualTo("one two ");
        Press(Key.Left, ModifierKeys.Ctrl);
        Type("X");
        await Assert.That(text).IsEqualTo("one Xtwo ");
        Press(Key.Home, ModifierKeys.None);
        Press(Key.Right, ModifierKeys.Ctrl | ModifierKeys.Shift);
        Press(Key.Delete, ModifierKeys.None);
        await Assert.That(text).IsEqualTo("Xtwo ");
        Press(Key.Z, ModifierKeys.Ctrl);
        Press(Key.Z, ModifierKeys.Ctrl);
        Press(Key.Z, ModifierKeys.Ctrl);
        await Assert.That(text).IsEqualTo("one two three");
    }

    [Test]
    public async Task AnotherFieldHasItsOwn()
    {
        string other = "";
        TextInput first = Field();
        var second = new TextInput(new Bindable<string>("", value => other = value));
        Row root = new(children: [first, second]);
        Place(root, first, second);
        FocusManager.RequestFocus(first);
        Type("a");
        Press(Key.Tab, ModifierKeys.None);
        await Assert.That(FocusManager.FocusedElement).IsSameReferenceAs(second);
        Press(Key.Z, ModifierKeys.Ctrl);
        await Assert.That(text).IsEqualTo("a");
        await Assert.That(other).IsEqualTo("");
    }

    [Test]
    public async Task WithNothingToTakeBackTheKeyIsTheApps()
    {
        int asked = 0;
        TextInput input = Field();
        KeyHandler root = new(input) { KeyDown = key => key is { Key: Key.Z, Modifiers: ModifierKeys.Ctrl } && ++asked > 0 };
        Place(root, input);
        FocusManager.RequestFocus(input);
        Type("a");
        Press(Key.Z, ModifierKeys.Ctrl);
        await Assert.That(asked).IsEqualTo(0);
        await Assert.That(text).IsEqualTo("");
        Press(Key.Z, ModifierKeys.Ctrl);
        await Assert.That(asked).IsEqualTo(1);
    }

    [Test]
    public async Task ASecretIsNotKept()
    {
        TextInput input = Field(InputType.Password);
        Place(input);
        FocusManager.RequestFocus(input);
        Type("secret");
        Press(Key.Z, ModifierKeys.Ctrl);
        await Assert.That(text).IsEqualTo("secret");
        Press(Key.Backspace, ModifierKeys.Ctrl);
        await Assert.That(text).IsEqualTo("secret");
    }

    [Test]
    public async Task ItSaysWhetherSomebodyIsTyping()
    {
        await Assert.That(FocusManager.IsTyping).IsFalse();
        FocusManager.RequestFocus(new Button("Go", () => { }));
        await Assert.That(FocusManager.IsTyping).IsFalse();
        FocusManager.RequestFocus(new TextArea(new Bindable<string>("", _ => { })));
        await Assert.That(FocusManager.IsTyping).IsTrue();
        FocusManager.RequestFocus(new NumberInput<int>(new Bindable<int>(1, _ => { })));
        await Assert.That(FocusManager.IsTyping).IsTrue();
    }

    [Test]
    public async Task ATextThatWasNotTypedHereForgetsWhatWas()
    {
        TextHistory history = new();
        history.Note(new("", 0, 0), new("a", 1, 1));
        await Assert.That(history.Undo(new("something else", 0, 0))).IsNull();
        await Assert.That(history.Undo(new("a", 1, 1))).IsNull();
        for (int step = 0; step < TextHistory.MostSteps + 50; step++)
        {
            history.Note(new($"{step}", 0, 0), new($"{step + 1}", 0, 0));
        }

        TextState now = new($"{TextHistory.MostSteps + 50}", 0, 0);
        int taken = 0;
        while (history.Undo(now) is { } earlier)
        {
            now = earlier;
            taken++;
        }

        await Assert.That(taken).IsEqualTo(TextHistory.MostSteps);
        await Assert.That(now.Text).IsEqualTo("50");
    }

    private TextInput Field(InputType type = InputType.Text) => new(new Bindable<string>("", value => text = value), inputType: type);

    private void Show(bool isArea)
    {
        Node field = isArea ? new TextArea(new Bindable<string>("", value => text = value)) : Field();
        Place(field);
        FocusManager.RequestFocus(field);
    }

    private void Place(Node root, params Node[] within)
    {
        foreach (Node node in (Node[])[root, .. within])
        {
            node.LayoutData.Bounds = new Rect(0, 0, 200, 30);
            node.LayoutData.IsVisible = true;
        }

        dispatcher.SetRoot(root);
    }

    private void Type(string typed)
    {
        foreach (char character in typed)
        {
            dispatcher.HandleKeyEvent(new NativeKeyEvent { Key = Key.None, Character = character, Type = NativeKeyEventType.KeyDown, Modifiers = ModifierKeys.None });
        }
    }

    private void Press(Key key, ModifierKeys modifiers) =>
        dispatcher.HandleKeyEvent(new NativeKeyEvent { Key = key, Type = NativeKeyEventType.KeyDown, Modifiers = modifiers });
}
