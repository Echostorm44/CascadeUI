using System.Globalization;

namespace Cascade.UI;

/// <summary>One line of text while it is typed: the text, the caret, and what is selected between the caret and the anchor.</summary>
internal sealed class LineEditor
{
    private string text = "";
    private int caret;
    private int anchor;

    /// <summary>The text. Setting it puts the caret after it.</summary>
    internal string Text
    {
        get => text;
        set
        {
            text = value;
            caret = anchor = value.Length;
        }
    }

    /// <summary>Before which character typing goes. Setting it selects nothing.</summary>
    internal int Caret
    {
        get => caret;
        set => caret = anchor = Math.Clamp(value, 0, text.Length);
    }

    /// <summary>Where the selection began; the caret is its other end.</summary>
    internal int Anchor => anchor;

    internal int SelectionStart => Math.Min(caret, anchor);

    internal int SelectionEnd => Math.Max(caret, anchor);

    internal bool HasSelection => caret != anchor;

    internal string SelectedText => text[SelectionStart..SelectionEnd];

    internal void Select(int from, int to)
    {
        anchor = Math.Clamp(from, 0, text.Length);
        caret = Math.Clamp(to, 0, text.Length);
    }

    internal void SelectAll() => Select(0, text.Length);

    /// <summary>Selects the word around a place, or the spaces when it is between words.</summary>
    internal void SelectWordAt(int place)
    {
        if (text.Length == 0)
        {
            return;
        }

        int at = Math.Clamp(place, 0, text.Length - 1);
        bool isSpace = char.IsWhiteSpace(text[at]);
        int start = at;
        int end = at + 1;
        while (start > 0 && char.IsWhiteSpace(text[start - 1]) == isSpace)
        {
            start--;
        }

        while (end < text.Length && char.IsWhiteSpace(text[end]) == isSpace)
        {
            end++;
        }

        Select(start, end);
    }

    /// <summary>Puts text in the place of what is selected, or at the caret.</summary>
    internal void Insert(string inserted)
    {
        int start = SelectionStart;
        text = string.Concat(text.AsSpan(0, start), inserted, text.AsSpan(SelectionEnd));
        caret = anchor = start + inserted.Length;
    }

    /// <summary>Puts pasted text on the one line: line breaks and tabs become spaces.</summary>
    internal void Paste(string pasted) =>
        Insert(pasted.TrimEnd('\r', '\n').Replace("\r\n", " ", StringComparison.Ordinal).Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' '));

    /// <summary>Moves the caret or deletes, as the key says. False for a key that does neither.</summary>
    internal bool Press(Key key, bool isCtrl = false, bool isShift = false)
    {
        switch (key)
        {
            case Key.Backspace:
                Delete(isCtrl ? WordBefore(caret) : CharacterBefore(caret));
                return true;

            case Key.Delete:
                Delete(isCtrl ? WordAfter(caret) : CharacterAfter(caret));
                return true;

            case Key.Left:
                // Without Shift an arrow first leaves the selection, on the side it points to.
                MoveTo(HasSelection && !isShift ? SelectionStart : isCtrl ? WordBefore(caret) : CharacterBefore(caret), isShift);
                return true;

            case Key.Right:
                MoveTo(HasSelection && !isShift ? SelectionEnd : isCtrl ? WordAfter(caret) : CharacterAfter(caret), isShift);
                return true;

            case Key.Home:
                MoveTo(0, isShift);
                return true;

            case Key.End:
                MoveTo(text.Length, isShift);
                return true;

            default:
                return false;
        }
    }

    internal void MoveTo(int place, bool isSelecting)
    {
        caret = Math.Clamp(place, 0, text.Length);
        if (!isSelecting)
        {
            anchor = caret;
        }
    }

    private void Delete(int to)
    {
        if (!HasSelection)
        {
            anchor = to;
        }

        Insert("");
    }

    /// <summary>What is seen as one character may be several: a letter and its accents, or an emoji.</summary>
    private int CharacterBefore(int place)
    {
        int start = 0;
        while (start < place)
        {
            int length = StringInfo.GetNextTextElementLength(text, start);
            if (start + length >= place)
            {
                break;
            }

            start += length;
        }

        return start;
    }

    private int CharacterAfter(int place) => place >= text.Length ? text.Length : place + StringInfo.GetNextTextElementLength(text, place);

    private int WordBefore(int place)
    {
        while (place > 0 && char.IsWhiteSpace(text[place - 1]))
        {
            place--;
        }

        while (place > 0 && !char.IsWhiteSpace(text[place - 1]))
        {
            place--;
        }

        return place;
    }

    private int WordAfter(int place)
    {
        while (place < text.Length && !char.IsWhiteSpace(text[place]))
        {
            place++;
        }

        while (place < text.Length && char.IsWhiteSpace(text[place]))
        {
            place++;
        }

        return place;
    }
}
