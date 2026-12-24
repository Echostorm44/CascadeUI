namespace Cascade.UI;

/// <summary>What text fields of one line and of several have in common: undo, and keys that go by words.</summary>
internal sealed partial class InputDispatcher
{
    private readonly TextHistory textHistory = new();
    private int textHistoryFocus = -1;

    /// <summary>Gives a text field a key, and notes what it changed so that it can be taken back.</summary>
    private bool TypeInto(Node field, NativeKeyEvent evt)
    {
        TextState before = StateOf(field);
        bool isHandled = GoByWord(field, before, evt) || field switch
        {
            TextInput input => HandleTextInputKey(input, evt),
            TextArea area => HandleTextAreaKey(area, evt),
            _ => false,
        };

        // What is secret isn't kept.
        if (isHandled && field is not TextInput { InputType: InputType.Password })
        {
            HistoryOfFocused().Note(before, StateOf(field));
        }

        return isHandled;
    }

    /// <summary>Ctrl+Z, Ctrl+Y and Ctrl+Shift+Z in a text field. False when there is nothing to take back: the key is the app's.</summary>
    private bool UndoTyping(Node? field, NativeKeyEvent evt)
    {
        bool isShift = evt.Modifiers == (ModifierKeys.Ctrl | ModifierKeys.Shift);
        if (field is not (TextInput { IsDisabled: false, IsReadOnly: false } or TextArea { IsDisabled: false, IsReadOnly: false })
            || evt.Key is not (Key.Z or Key.Y) || (evt.Modifiers != ModifierKeys.Ctrl && !(isShift && evt.Key == Key.Z)))
        {
            return false;
        }

        TextState now = StateOf(field);
        TextHistory history = HistoryOfFocused();
        if ((evt.Key == Key.Y || isShift ? history.Redo(now) : history.Undo(now)) is not { } state)
        {
            return false;
        }

        CaretResetTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
        PutState(field, state);
        return true;
    }

    /// <summary>Ctrl with an arrow, Backspace or Delete goes a word at a time.</summary>
    private bool GoByWord(Node field, TextState now, NativeKeyEvent evt)
    {
        bool isShift = evt.Modifiers.HasFlag(ModifierKeys.Shift);
        if (!evt.Modifiers.HasFlag(ModifierKeys.Ctrl) || evt.Modifiers.HasFlag(ModifierKeys.Alt)
            || evt.Key is not (Key.Left or Key.Right or Key.Backspace or Key.Delete)
            // Where words begin in a password is nobody's business, and a mask knows only its own characters.
            || field is TextInput { InputType: InputType.Password } or TextInput { MaskPatternValue: not null } or TextInput { CustomMaskValue: not null })
        {
            return false;
        }

        LineEditor editor = new() { Text = now.Text };
        editor.Select(now.Anchor, now.Caret);
        editor.Press(evt.Key, isCtrl: true, isShift);
        CaretResetTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
        PutState(field, new TextState(editor.Text, editor.Caret, editor.Anchor));
        return true;
    }

    private TextHistory HistoryOfFocused()
    {
        if (textHistoryFocus != FocusManager.Moves)
        {
            textHistoryFocus = FocusManager.Moves;
            textHistory.Clear();
        }

        return textHistory;
    }

    private TextState StateOf(Node field)
    {
        (string? text, int caret, int anchor) = field switch
        {
            TextInput input => (textInputBuffer ?? input.Value.Value, TextInputCaretIndex, TextInputSelectionAnchor),
            TextArea area => (TextAreaEditBuffer ?? area.Value.Value, TextAreaCaretIndex, TextAreaSelectionAnchor),
            _ => ("", 0, 0),
        };
        text ??= "";
        return new TextState(text, Math.Clamp(caret, 0, text.Length), Math.Clamp(anchor, 0, text.Length));
    }

    private void PutState(Node field, TextState state)
    {
        bool isChanged = StateOf(field).Text != state.Text;
        if (field is TextInput input)
        {
            textInputBuffer = ActiveEditBuffer = state.Text;
            (TextInputCaretIndex, TextInputSelectionAnchor) = (state.Caret, state.Anchor);
            if (isChanged)
            {
                input.Value.OnChange(state.Text);
                RaiseOnChange(input.OnChangeHandler, input.DebounceDelay, state.Text);
            }
        }
        else if (field is TextArea area)
        {
            TextAreaEditBuffer = state.Text;
            (TextAreaCaretIndex, TextAreaSelectionAnchor) = (state.Caret, state.Anchor);
            if (isChanged)
            {
                area.Value.OnChange(state.Text);
                RaiseOnChange(area.OnChangeHandler, area.DebounceDelay, state.Text);
            }
        }
    }
}
