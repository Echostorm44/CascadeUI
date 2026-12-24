namespace Cascade.UI;

/// <summary>A text field's text, its caret, and the other end of what is selected in it.</summary>
internal readonly record struct TextState(string Text, int Caret, int Anchor);

/// <summary>
/// What was typed into a text field since it got the focus, to be taken back and done again. Letters typed one after
/// another are taken back a word at a time, and so are those deleted one after another.
/// </summary>
internal sealed class TextHistory
{
    /// <summary>So many steps are kept.</summary>
    internal const int MostSteps = 200;

    private enum Kind
    {
        Other,
        Typing,
        Deleting,
    }

    private readonly List<TextState> undone = [];
    private readonly List<TextState> earlier = [];
    private TextState last;
    private Kind lastKind;

    /// <summary>Forgets everything: another field, or a text that was not typed here.</summary>
    internal void Clear()
    {
        earlier.Clear();
        undone.Clear();
        last = default;
        lastKind = Kind.Other;
    }

    /// <summary>Notes what a key did. Nothing is noted when the text is as it was.</summary>
    internal void Note(TextState before, TextState after)
    {
        if (before.Text == after.Text)
        {
            return;
        }

        if (last.Text is not null && last.Text != before.Text)
        {
            Clear();
        }

        Kind kind = KindOf(before, after);
        bool isMore = kind != Kind.Other && kind == lastKind && before.Caret == last.Caret && before.Caret == before.Anchor
            && !(kind == Kind.Typing && BeginsWord(after));
        if (!isMore)
        {
            earlier.Add(before);
            if (earlier.Count > MostSteps)
            {
                earlier.RemoveAt(0);
            }
        }

        undone.Clear();
        last = after;
        lastKind = kind;
    }

    /// <summary>The text before the last step, or null when there is none for this text.</summary>
    internal TextState? Undo(TextState now) => Step(now, earlier, undone);

    /// <summary>The text after the step that was taken back last, or null when there is none for this text.</summary>
    internal TextState? Redo(TextState now) => Step(now, undone, earlier);

    private TextState? Step(TextState now, List<TextState> from, List<TextState> to)
    {
        if (from.Count == 0)
        {
            return null;
        }

        if (now.Text != last.Text)
        {
            Clear();
            return null;
        }

        TextState state = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(now);
        last = state;
        lastKind = Kind.Other;
        return state;
    }

    private static Kind KindOf(TextState before, TextState after) => (after.Text.Length - before.Text.Length) switch
    {
        1 when after.Caret == before.Caret + 1 => Kind.Typing,
        -1 when before.Caret == before.Anchor => Kind.Deleting,
        _ => Kind.Other,
    };

    private static bool BeginsWord(TextState after) =>
        after.Caret >= 2 && !char.IsWhiteSpace(after.Text[after.Caret - 1]) && char.IsWhiteSpace(after.Text[after.Caret - 2]);
}
