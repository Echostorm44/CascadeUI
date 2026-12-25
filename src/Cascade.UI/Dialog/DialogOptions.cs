namespace Cascade.UI;

/// <summary>
/// Configuration options for custom dialogs opened via
/// <see cref="Dialog.ShowAsync{TComponent,TResult}"/>.
/// </summary>
public class DialogOptions
{
    /// <summary>Dialog width sizing. Default: <see cref="DialogSize.Auto"/>.</summary>
    public DialogSize Size { get; init; } = DialogSize.Auto;

    /// <summary>
    /// Whether the user can drag the dialog's edges and corners. It opens at <see cref="Size"/>; from then on, and from
    /// the beginning where that has a height, its content fills it: give <c>.Grow(1)</c> to the part that takes the room,
    /// a list say. Not for sheets, or for a dialog that fills the window. Default: false.
    /// </summary>
    public bool Resizable { get; init; }

    /// <summary>The least a <see cref="Resizable"/> dialog can be made, as long as the window has room for it. Default: 320 × 200.</summary>
    public Size MinSize { get; init; } = new(320f, 200f);

    /// <summary>Told the size of a <see cref="Resizable"/> dialog each time the user lets go of an edge, to open it so the next time.</summary>
    public Action<Size>? OnResized { get; init; }

    /// <summary>
    /// Whether the user can move the dialog by its title: by the top of it, wherever no control is there. It can be moved
    /// partly out of the window, but never so far that it can't be taken hold of again. Not for sheets, or for a dialog
    /// that fills the window. Default: false.
    /// </summary>
    public bool Movable { get; init; }

    /// <summary>Where the dialog appears. Default: <see cref="DialogPosition.Center"/>.</summary>
    public DialogPosition Position { get; init; } = DialogPosition.Center;

    /// <summary>
    /// Whether clicking the backdrop or pressing Escape dismisses the dialog (the awaiting
    /// call then receives null / false). Default: true.
    /// </summary>
    public bool Dismissable { get; init; } = true;

    /// <summary>
    /// Whether a click outside a dismissable dialog dismisses it, as Escape does. Turn it off where a stray click would
    /// lose what somebody has written. Default: true.
    /// </summary>
    public bool DismissOnBackdropClick { get; init; } = true;

    /// <summary>Whether to show a backdrop behind the dialog. Default: true.</summary>
    public bool ShowBackdrop { get; init; } = true;

    /// <summary>
    /// Opacity of the backdrop layer (0.0–1.0). Default: null, which uses the theme's
    /// <see cref="DialogTheme.BackdropColor"/> as it is (Apple 40%, Material 32%, …).
    /// </summary>
    public float? BackdropOpacity { get; init; }

    /// <summary>Enter/exit animation. Default: <see cref="DialogAnimation.Fade"/>.</summary>
    public DialogAnimation Animation { get; init; } = DialogAnimation.Fade;

    /// <summary>Optional chrome title displayed above the dialog content.</summary>
    public string? Title { get; init; }

    /// <summary>
    /// Visual style hint. <see cref="DialogStyle.Sheet"/> renders as an
    /// attached sheet on macOS, a standard modal elsewhere.
    /// </summary>
    public DialogStyle Style { get; init; } = DialogStyle.Normal;
}

/// <summary>
/// Visual style for a dialog.
/// </summary>
public enum DialogStyle
{
    /// <summary>Standard dialog appearance.</summary>
    Normal,

    /// <summary>
    /// Destructive action styling — the confirm button renders in the
    /// danger color.
    /// </summary>
    Destructive,

    /// <summary>
    /// macOS-style attached sheet. On macOS, renders as a sheet attached
    /// to the title bar. On other platforms, degrades gracefully to a
    /// standard centered modal.
    /// </summary>
    Sheet
}

/// <summary>
/// Controls which button receives default activation (Enter/Space) in
/// confirmation dialogs.
/// </summary>
public enum DialogDefault
{
    /// <summary>The confirm button is the default action.</summary>
    Confirm,

    /// <summary>The cancel button is the default action.</summary>
    Cancel
}
