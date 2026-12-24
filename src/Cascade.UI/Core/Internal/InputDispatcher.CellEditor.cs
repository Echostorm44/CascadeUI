using System.Diagnostics;

namespace Cascade.UI;

/// <summary>Typing in a cell of a table, and the pointer in it.</summary>
internal sealed partial class InputDispatcher
{
    /// <summary>So long a second click may take to make a double click. In milliseconds; the platform says how the user has it.</summary>
    internal static long DoubleClickPause { get; set; } = 500;

    /// <summary>The size of the text in a table's cells, and the room before it in a cell being edited: as they are painted.</summary>
    internal const float CellEditorFontSize = 13f;
    internal const float CellEditorPadding = 6f;

    /// <summary>The cell that was clicked and is edited unless the click proves to be the first of two.</summary>
    private (int Row, int Col, long Due)? cellToEdit;
    private bool isCellEditorPressed;

    private void EditAfterPause(ITabularDataNode tdn, int row, int col)
    {
        cellToEdit = (row, col, TypingClock() + DoubleClickPause);
        ControlStateAnimator.SignalActiveTransition();
    }

    /// <summary>Called each frame: begins the edit once no second click can follow.</summary>
    internal void EditIfPaused()
    {
        if (cellToEdit is not { } cell)
        {
            return;
        }

        if (TypingClock() < cell.Due)
        {
            // Keep frames coming until then.
            ControlStateAnimator.SignalActiveTransition();
            return;
        }

        cellToEdit = null;
        if (!isMouseDown && !dragDropActive && FocusManager.FocusedElement is ITabularDataNode { IsEditing: false, SelectedRowCount: 1 } tdn && tdn.SelectedRowIndex == cell.Row)
        {
            BeginGridCellEdit(tdn, cell.Row, cell.Col);
        }
    }

    /// <summary>Writes what was typed, or forgets it when it can't be written: nobody is there any more to put it right.</summary>
    private static void EndCellEdit(ITabularDataNode tdn)
    {
        if (tdn.IsEditing && !tdn.CommitEdit())
        {
            tdn.CancelEdit();
        }
    }

    /// <summary>The keys that a text field has. Null leaves the key to the table.</summary>
    private bool? HandleCellEditorKey(ITabularDataNode tdn, LineEditor editor, NativeKeyEvent evt)
    {
        bool isCtrl = evt.Modifiers.HasFlag(ModifierKeys.Ctrl);
        bool isShift = evt.Modifiers.HasFlag(ModifierKeys.Shift);
        bool isAlt = evt.Modifiers.HasFlag(ModifierKeys.Alt);
        string before = editor.Text;
        switch (evt.Key)
        {
            case Key.A when isCtrl && !isAlt:
                editor.SelectAll();
                break;

            case Key.C or Key.Insert when isCtrl && !isAlt:
                CopyFromCell(editor);
                break;

            case Key.X when isCtrl && !isAlt:
            case Key.Delete when isShift && editor.HasSelection:
                if (editor.HasSelection)
                {
                    CopyFromCell(editor);
                    editor.Insert("");
                }

                break;

            case Key.V when isCtrl && !isAlt:
            case Key.Insert when isShift:
                var content = Clipboard.GetContentAsync().GetAwaiter().GetResult();
                if (content.HasText && content.GetTextAsync().GetAwaiter().GetResult() is { Length: > 0 } pasted)
                {
                    editor.Paste(pasted);
                }

                break;

            case Key.Z or Key.Y when isCtrl && !isAlt:
                // What was typed goes back to what the cell had, and never to an edit before it.
                editor.Text = tdn.EditStart;
                editor.SelectAll();
                break;

            default:
                if (!editor.Press(evt.Key, isCtrl, isShift))
                {
                    return null;
                }

                break;
        }

        if (before != editor.Text)
        {
            tdn.AfterTyping(isAddition: false);
        }

        RequestRepaint?.Invoke();
        return true;
    }

    private static void CopyFromCell(LineEditor editor)
    {
        if (editor.HasSelection)
        {
            _ = Clipboard.WriteTextAsync(editor.SelectedText);
        }
    }

    /// <summary>Writes the edit and goes on in the same column of the row above or below, to fill in one after another.</summary>
    private void EditNextRow(ITabularDataNode tdn, int step)
    {
        int row = tdn.EditingRow;
        int col = tdn.EditingCol;
        bool isForSeveral = tdn.IsBatchEditEnabled && tdn.SelectedRowCount > 1;
        if ((tdn.CommitEdit() || !tdn.IsEditing) && !isForSeveral)
        {
            int next = TabularNavigation.Step(tdn, row, step);
            if (next != row)
            {
                tdn.SelectRow(next, ctrl: false, shift: false);
                BeginGridCellEdit(tdn, next, col);
            }
        }

        RequestRepaint?.Invoke();
    }

    /// <summary>Writes the edit and goes on in the next column of the same row, or of the same rows.</summary>
    private bool EditNextCell(ITabularDataNode tdn, int step)
    {
        int row = tdn.EditingRow;
        int col = tdn.EditingCol;
        bool isAsking = tdn.AsksBeforeCommit;
        if ((tdn.CommitEdit() || !tdn.IsEditing) && !isAsking)
        {
            for (int next = TabularCellNavigation.Next(tdn, col, step); next >= 0; next = TabularCellNavigation.Next(tdn, next, step))
            {
                if (tdn.IsColumnEditable(next) && !tdn.IsBoolColumn(next))
                {
                    BeginGridCellEdit(tdn, row, next);
                    break;
                }
            }
        }

        RequestRepaint?.Invoke();
        return true;
    }

    /// <summary>A press in the text field of a cell: the caret goes there, and a double click selects the word.</summary>
    private bool TryPressCellEditor(Node? hitNode, NativeMouseEvent evt)
    {
        isCellEditorPressed = false;
        if (evt.Button != NativeMouseButton.Left || hitNode is not ITabularDataNode { IsEditing: true, Editor: { } editor } tdn)
        {
            return false;
        }

        var table = Live(tdn, tdn.AbsoluteBounds);
        var field = tdn.EditorBounds;
        float x = evt.X - table.X - field.X;
        float y = evt.Y - table.Y - field.Y;
        if (x < 0f || y < 0f || x >= field.Width || y >= field.Height)
        {
            return false;
        }

        int place = PlaceInCell(tdn, editor, evt.X);
        if (evt.ClickCount == 2)
        {
            editor.SelectWordAt(place);
        }
        else if (evt.ClickCount > 2)
        {
            editor.SelectAll();
        }
        else
        {
            editor.MoveTo(place, evt.Modifiers.HasFlag(ModifierKeys.Shift));
            isCellEditorPressed = true;
        }

        CaretResetTimestamp = Stopwatch.GetTimestamp();
        RequestRepaint?.Invoke();
        return true;
    }

    private void DragInCellEditor(float x)
    {
        if (FocusManager.FocusedElement is ITabularDataNode { IsEditing: true, Editor: { } editor } tdn)
        {
            editor.MoveTo(PlaceInCell(tdn, editor, x), isSelecting: true);
            CaretResetTimestamp = Stopwatch.GetTimestamp();
            RequestRepaint?.Invoke();
        }
    }

    private int PlaceInCell(ITabularDataNode tdn, LineEditor editor, float windowX)
    {
        float x = windowX - Live(tdn, tdn.AbsoluteBounds).X - tdn.EditorBounds.X - CellEditorPadding + tdn.EditScroll;
        if (x <= 0f || editor.Text.Length == 0)
        {
            return 0;
        }

        return PlaceInLine(editor.Text, CellEditorFontSize, x);
    }
}
