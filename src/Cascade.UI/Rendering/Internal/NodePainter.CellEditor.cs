namespace Cascade.UI;

internal sealed partial class NodePainter
{
    /// <summary>The text field in a cell being edited: what is selected, the text, moved so that the caret can be seen, and what is wrong with it.</summary>
    /// <param name="table">Where the table is.</param>
    /// <param name="cell">The field, inside the cell.</param>
    private void PaintCellEditor(ITabularDataNode tdn, Rect table, Rect cell, float openness)
    {
        const float fontSize = InputDispatcher.CellEditorFontSize;
        const float padding = InputDispatcher.CellEditorPadding;
        ColorSet colors = theme.Colors;
        string? problem = tdn.EditProblem;
        ctx.DrawRect(cell, colors.Background, radius: 3f);
        if (openness > 0.05f)
        {
            ctx.DrawRect(cell, stroke: new Stroke(problem is null ? colors.Primary : colors.Danger, 2f * openness), radius: 3f);
        }

        tdn.EditorBounds = new Rect(cell.X - table.X, cell.Y - table.Y, cell.Width, cell.Height);
        string text = tdn.EditBuffer;
        float room = cell.Width - (2f * padding);
        float To(int place) => place <= 0 ? 0f : ctx.MeasureText(text[..Math.Min(place, text.Length)], fontSize).Width;

        float caret = To(tdn.EditCursorPos);
        float whole = To(text.Length);
        float scroll = Math.Clamp(tdn.EditScroll, Math.Max(0f, caret - room), Math.Max(0f, caret));
        scroll = Math.Min(scroll, Math.Max(0f, whole - room));
        tdn.EditScroll = scroll;

        float height = ctx.MeasureText("0", fontSize).Height;
        float textX = cell.X + padding - scroll;
        float textY = MathF.Round(cell.Y + ((cell.Height - height) / 2f));
        using (ctx.PushClip(new Rect(cell.X + 2f, cell.Y, Math.Max(0f, cell.Width - 4f), cell.Height)))
        {
            if (tdn.Editor is { HasSelection: true } editor)
            {
                float from = To(editor.SelectionStart);
                ctx.DrawRect(new Rect(textX + from, cell.Y + 4f, To(editor.SelectionEnd) - from, cell.Height - 8f), colors.Primary.Opacity(0.3f));
            }

            if (text.Length > 0)
            {
                ctx.DrawText(text, textX, textY, fontSize, colors.Text);
            }
            else if (tdn.EditPlaceholder is { Length: > 0 } placeholder)
            {
                ctx.DrawText(placeholder, textX, textY, fontSize, colors.TextMuted);
            }

            DrawCaretLine(new Point(textX + caret, cell.Y + 4f), new Point(textX + caret, cell.Bottom - 4f), colors.Text, 1.5f);
        }

        if (problem is not null)
        {
            var onScreen = new Rect(absoluteX + cell.X - table.X, absoluteY + cell.Y - table.Y, cell.Width, cell.Height);
            (deferredOverlays ??= []).Add(() => PaintTooltipOverlay(problem, onScreen));
        }
    }
}
