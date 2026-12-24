namespace Cascade.UI;

/// <summary>
/// Internal node produced by <see cref="CanvasFactory.Canvas"/>. Stores the
/// draw callback, optional animation frame callback, and requested logical size.
/// The rendering pipeline recognizes this node and creates a <see cref="DrawContext"/>
/// for the draw callback.
/// </summary>
internal sealed class CanvasNode : Node
{
    internal Size RequestedSize { get; }
    internal Action<DrawContext, Size> OnDraw { get; }
    internal Action<float>? OnFrame { get; }

    /// <summary>Seconds between two calls of <see cref="OnFrame"/>, or 0 for one in every frame.</summary>
    internal float FrameInterval { get; init; }

    // Since OnFrame was last called; before the first call, long enough.
    private float waited = float.PositiveInfinity;

    /// <summary>
    /// A frame, <paramref name="deltaTime"/> seconds after the last: calls <see cref="OnFrame"/> when it is
    /// time to, with all the time since it was last called.
    /// </summary>
    internal void Advance(float deltaTime)
    {
        if (float.IsPositiveInfinity(waited))
        {
            waited = 0f;
            OnFrame!(deltaTime);
            return;
        }
        waited += deltaTime;
        if (waited + FramePace.Slack >= FrameInterval)
        {
            float since = waited;
            waited = 0f;
            OnFrame!(since);
        }
    }

    /// <summary>Which pointer to show at a point of the canvas: 0 is the arrow, 1 sideways and 2 up-and-down arrows.</summary>
    internal Func<Point, int>? CursorAt { get; init; }

    internal CanvasNode(Size size, Action<DrawContext, Size> onDraw, Action<float>? onFrame)
    {
        RequestedSize = size;
        OnDraw = onDraw;
        OnFrame = onFrame;
    }

    /// <summary>
    /// True if this canvas requests continuous frame rendering (has an onFrame callback).
    /// </summary>
    internal bool IsContinuous => OnFrame is not null;
}
