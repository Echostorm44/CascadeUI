namespace Cascade.UI;

/// <summary>
/// A button under the picture of the window that Windows shows when the pointer rests on its taskbar
/// button: play, pause, next. See <see cref="AppWindow.TaskbarButtons"/>.
/// </summary>
/// <param name="icon">Drawn in the taskbar's own text colour.</param>
/// <param name="tooltip">What it does; also its name for screen readers.</param>
/// <param name="onClick">Runs on the UI thread.</param>
public sealed class TaskbarButton(Icon icon, string tooltip, Action onClick)
{
    /// <summary>The picture on the button.</summary>
    public Icon Icon { get; } = icon;

    /// <summary>What it does.</summary>
    public string Tooltip { get; } = tooltip ?? throw new ArgumentNullException(nameof(tooltip));

    /// <summary>What happens on a click.</summary>
    public Action OnClick { get; } = onClick ?? throw new ArgumentNullException(nameof(onClick));

    /// <summary>Whether it can be clicked.</summary>
    public bool IsEnabled { get; init; } = true;
}
