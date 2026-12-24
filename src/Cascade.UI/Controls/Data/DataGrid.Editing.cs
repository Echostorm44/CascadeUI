namespace Cascade.UI;

/// <summary>The text typed into a cell, and columns that take one for all the rows it is meant for.</summary>
public sealed partial class DataGrid<T>
{
    private bool batchEditInMenu = true;
    private LineEditor editor = new();

    /// <summary>The text the current edit started from; an edit that ends on it changes nothing.</summary>
    internal string editOriginal = "";

    /// <summary>The rows being edited have different texts, and the cell began empty.</summary>
    private bool isEditMixed;
    private bool isEditTouched;
    private float editScroll;
    private Rect editorBounds;
    private string? pointedColumn;

    internal string editBuffer
    {
        get => editor.Text;
        set
        {
            editor.Text = value;
            isEditTouched = true;
        }
    }

    internal int editCursorPos
    {
        get => editor.Caret;
        set => editor.Caret = value;
    }

    LineEditor ITabularDataNode.Editor => editor;

    string? ITabularDataNode.EditProblem => EditProblem;

    string ITabularDataNode.EditStart => editOriginal;

    string ITabularDataNode.EditPlaceholder => isEditMixed ? "Several values" : "";

    bool ITabularDataNode.AsksBeforeCommit => batchEditEnabled && !IsEditUnchanged && selectedRows.Contains(editingRow) && selectedRows.Count >= batchEditConfirmFromRows;

    Rect ITabularDataNode.EditorBounds
    {
        get => editorBounds;
        set => editorBounds = value;
    }

    float ITabularDataNode.EditScroll
    {
        get => editScroll;
        set => editScroll = value;
    }

    int ITabularDataNode.PointedColumn
    {
        get => pointedColumn is null ? -1 : ColumnAt(pointedColumn);
        set => pointedColumn = (uint)value < (uint)Columns.Count ? Columns[value].Header : null;
    }

    /// <summary>Emptied by hand, a cell that stood for different texts means that they are all to go.</summary>
    private bool IsEditUnchanged => string.Equals(editor.Text, editOriginal, StringComparison.Ordinal) && !(isEditMixed && isEditTouched);

    private string? EditProblem => (uint)editingCol < (uint)Columns.Count && !IsEditUnchanged ? Columns[editingCol].editProblem?.Invoke(editor.Text) : null;

    void ITabularDataNode.AfterTyping(bool isAddition)
    {
        isEditTouched = true;
        if (!isAddition || editor.HasSelection || editor.Caret != editor.Text.Length || editor.Text.Length == 0
            || (uint)editingCol >= (uint)Columns.Count || Columns[editingCol].editCompletion is not { } complete)
        {
            return;
        }

        string typed = editor.Text;
        if (complete(typed) is { } whole && whole.Length > typed.Length && whole.StartsWith(typed, StringComparison.CurrentCultureIgnoreCase))
        {
            // What was typed stays as it was typed.
            editor.Text = string.Concat(typed, whole.AsSpan(typed.Length));
            editor.Select(editor.Text.Length, typed.Length);
        }
    }

    private void AfterTyping(bool isAddition) => ((ITabularDataNode)this).AfterTyping(isAddition);

    private bool BeginEditOfText(int row, int col)
    {
        var read = Columns[col].editRead!;
        var items = Items.Value;
        if (Columns[col].editAllowed?.Invoke(items[MapRow(row)]) == false)
        {
            return false;
        }

        string text = read(items[MapRow(row)]);
        bool isMixed = false;
        if (batchEditEnabled && selectedRows.Count > 1 && selectedRows.Contains(row))
        {
            foreach (int selected in selectedRows)
            {
                int data = MapRow(selected);
                if ((uint)data < (uint)items.Count && !string.Equals(read(items[data]), text, StringComparison.Ordinal))
                {
                    isMixed = true;
                    break;
                }
            }
        }

        editingRow = row;
        editingCol = col;
        editor.Text = isMixed ? "" : text;
        editor.SelectAll();
        editOriginal = editor.Text;
        isEditMixed = isMixed;
        isEditTouched = false;
        editScroll = 0f;
        return true;
    }

    /// <summary>Hands all the rows to the column's writer together, and once more with what each had before when it is undone.</summary>
    private void WriteAtOnce(DataGridColumn<T> column, InlineEditTarget[] targets, string value)
    {
        var write = column.editWrite!;
        var items = Array.ConvertAll(targets, target => target.Item);
        void Apply()
        {
            write(items, value);
            InvalidateCellCache();
        }

        if (!undoEnabledValue)
        {
            Apply();
            return;
        }

        var before = items.GroupBy(column.editRead!, StringComparer.Ordinal).Select(group => (Text: group.Key, Items: group.ToArray())).ToArray();
        EnsureUndoStack();
        undoStack!.Execute(UndoCommand.Create(
            targets.Length == 1 ? $"Edit {column.Header}" : $"Edit {column.Header} on {targets.Length} rows",
            Apply,
            () =>
            {
                foreach (var (text, group) in before)
                {
                    write(group, text);
                }

                InvalidateCellCache();
            }));
    }

    void ITabularDataNode.AdoptEdit(ITabularDataNode old)
    {
        if (old is not DataGrid<T> before)
        {
            return;
        }

        // Rendering again must not take away what can be undone, as long as it is about these items.
        if (undoEnabledValue && (findRow is not null || ReferenceEquals(Items.Value, before.Items.Value)))
        {
            undoStack ??= before.undoStack;
        }

        if (before.editingRow < 0)
        {
            return;
        }

        // The same items keep their rows; in others the row is looked for.
        int row = ReferenceEquals(Items.Value, before.Items.Value) ? before.editingRow
            : findRow is not null && ShowsItemsAsTheyAre && before.ShowsItemsAsTheyAre ? RowNow(before, before.editingRow) : -1;
        int col = ColumnNow(before, before.editingCol);
        if ((uint)row >= (uint)((ITabularDataNode)this).RowCount || !((ITabularDataNode)this).IsColumnEditable(col))
        {
            return;
        }

        // Filtered or sorted otherwise, the same place is another row.
        if (ReferenceEquals(Items.Value, before.Items.Value) && MapRow(row) != before.MapRow(row))
        {
            return;
        }

        editingRow = row;
        editingCol = col;
        editor = before.editor;
        editOriginal = before.editOriginal;
        isEditMixed = before.isEditMixed;
        isEditTouched = before.isEditTouched;
        editScroll = before.editScroll;
        editorBounds = before.editorBounds;
    }
}
