namespace Cascade.UI;

/// <summary>What has been typed to find a row of a grid.</summary>
internal sealed partial class InputDispatcher
{
    /// <summary>So long after the last letter, the next begins another word.</summary>
    private const long TypeAheadPause = 1000;

    private string typedAhead = "";
    private long typedAheadAt;
    private ITabularDataNode? typedAheadIn;

    /// <summary>In milliseconds; tests set it.</summary>
    internal Func<long> TypingClock { get; set; } = static () => Environment.TickCount64;

    /// <summary>Whether a word is being typed, so that a space belongs to it.</summary>
    private bool IsTypingAhead(ITabularDataNode tdn) =>
        typedAhead.Length > 0 && ReferenceEquals(typedAheadIn?.Latest, tdn.Latest) && TypingClock() - typedAheadAt < TypeAheadPause;

    private bool TypeAhead(ITabularDataNode tdn, ITabularCellGrid cells, char typed)
    {
        if (!cells.HasTypeAhead || char.IsControl(typed) || (typed == ' ' && !IsTypingAhead(tdn)))
        {
            return false;
        }

        string text = IsTypingAhead(tdn) ? typedAhead + typed : typed.ToString();
        typedAhead = text;
        typedAheadAt = TypingClock();
        typedAheadIn = tdn;

        // One letter, however often, goes to the next row with it; more of a word may be the row it is on.
        bool isOneLetter = text.All(letter => char.ToUpperInvariant(letter) == char.ToUpperInvariant(text[0]));
        int row = tdn.SelectedRowIndex;
        int found = -1;
        if (isOneLetter)
        {
            int next = TabularNavigation.Step(tdn, row, 1);
            found = cells.FindTyped(text[..1], next == row ? TabularNavigation.First(tdn) : next);
        }

        // "aa" may also be how a name begins.
        if (text.Length > 1 && (!isOneLetter || found < 0 || found == row))
        {
            int whole = cells.FindTyped(text, row);
            found = whole >= 0 ? whole : found;
        }

        if (found >= 0 && !(found == row && tdn.SelectedRowCount == 1 && tdn.IsRowSelected(row)))
        {
            tdn.SelectRow(found, ctrl: false, shift: false);
            AfterTabularNavigation(tdn);
        }

        return true;
    }
}