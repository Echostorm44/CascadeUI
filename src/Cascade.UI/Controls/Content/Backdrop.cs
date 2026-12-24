using System.Diagnostics;

namespace Cascade.UI;

/// <summary>
/// Pictures behind other content, one at a time and filling the space. Given another picture it goes on showing
/// the one it has until the new one is loaded, then fades over to it; given none, it fades out. With
/// <see cref="Drift"/> the picture moves and grows slowly. Put it first in a <see cref="Stack"/>.
/// </summary>
/// <remarks>
/// It draws only what the GPU scales, so moving costs no decoding and no memory. A drifting picture is
/// painted thirty times a second, as it moves far less than a pixel in between. It stands still where the user
/// asked for less motion, and where there is no GPU, where a fade also takes thirty steps a second.
/// </remarks>
public sealed class Backdrop : Node, IPumpedNode
{
    /// <summary>How much larger a drifting picture gets.</summary>
    private const float DriftZoom = 0.12f;

    private static readonly long DriftInterval = Stopwatch.Frequency / 30;

    /// <summary>
    /// Seconds between two steps of a fade without a GPU: each paints the whole of the pictures, and more steps
    /// than this can't be told from these.
    /// </summary>
    internal const float CpuFadeStep = 1f / 30f;

    /// <summary>Set by what presents: without a GPU, a moving picture would keep a processor busy with nothing else.</summary>
    internal static bool IsDrawnByCpu { get; set; }

    /// <summary>What is on show, which outlives the nodes of each render.</summary>
    private Showing showing = new();

    /// <summary>Shows <paramref name="picture"/>, wherever it comes from, or nothing when it is null.</summary>
    public Backdrop(Image? picture)
    {
        Picture = picture;
    }

    internal Image? Picture { get; }

    internal TimeSpan FadeTime { get; private set; } = TimeSpan.FromSeconds(1.2);

    internal TimeSpan DriftTime { get; private set; }

    internal ColorValue? ShadeColor { get; private set; }

    /// <summary>How long one picture takes to give way to the next. Default: 1.2 seconds; zero changes at once.</summary>
    public Backdrop CrossFade(TimeSpan duration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero);
        FadeTime = duration;
        return this;
    }

    /// <summary>
    /// Lets each picture move and grow slowly, for <paramref name="duration"/> one way and as long back, in another
    /// direction than the last. Default: pictures stand still.
    /// </summary>
    public Backdrop Drift(TimeSpan duration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero);
        DriftTime = duration;
        return this;
    }

    /// <summary>Lays a colour that can be seen through over the pictures, so that text on them can be read.</summary>
    public Backdrop Shade(ColorValue color)
    {
        ShadeColor = color;
        return this;
    }

    void IPumpedNode.Pump()
    {
    }

    void IPumpedNode.AdoptFrom(Node previous)
    {
        if (previous is Backdrop old)
        {
            showing = old.showing;
        }
    }

    /// <summary>Whether the last <see cref="LayersAt"/> was in the middle of a fade.</summary>
    internal bool IsFading => showing.IsFading;

    /// <summary>When a drifting picture is to be painted next, or 0 when nothing moves.</summary>
    internal long NextMove(long now) => DriftTime > TimeSpan.Zero && showing.Current is not null ? now + DriftInterval : 0;

    /// <summary>
    /// What to draw at <paramref name="now"/> (Stopwatch ticks) in <paramref name="bounds"/>: the picture that leaves,
    /// and over it the one that is shown. Asking also starts loading, and starts the fade once a picture is there.
    /// </summary>
    internal (Layer Leaving, Layer Shown) LayersAt(long now, Rect bounds, bool reducedMotion, bool standsStill = false)
    {
        TimeSpan fadeTime = reducedMotion ? TimeSpan.Zero : FadeTime;
        TimeSpan driftTime = reducedMotion || standsStill ? TimeSpan.Zero : DriftTime;
        ImageSource? wanted = Picture?.ResolveSource();
        // A picture that couldn't be read isn't one to change to: what there is stays.
        bool isReady = Picture is null || wanted is not null;
        showing.IsFading = showing.IsFading && Progress(showing.ChangedAt, now, fadeTime) < 1f;
        if (!showing.IsFading)
        {
            showing.Leaving = null;
            if (isReady && !Same(Picture, showing.Current))
            {
                showing.Leaving = showing.Current;
                showing.LeavingSince = showing.Since;
                showing.LeavingDirection = showing.Direction;
                showing.Current = Picture;
                showing.Since = now;
                showing.ChangedAt = now;
                showing.Direction++;
                showing.IsFading = fadeTime > TimeSpan.Zero;
                if (!showing.IsFading)
                {
                    showing.Leaving = null;
                }
            }
        }

        // Without a GPU the same step is painted until the next is due, so whatever else moves meanwhile costs only itself.
        long step = standsStill ? (long)(Stopwatch.Frequency * CpuFadeStep) : 1;
        float shown = showing.IsFading ? Progress(showing.ChangedAt, showing.ChangedAt + ((now - showing.ChangedAt) / step * step), fadeTime) : 1f;
        // Under a picture that comes, the old one stays whole: two half-seen ones would let the background through.
        float leaving = showing.Current is null ? 1f - shown : 1f;
        return (LayerOf(showing.Leaving, showing.LeavingSince, showing.LeavingDirection, leaving, now, bounds, driftTime),
            LayerOf(showing.Current, showing.Since, showing.Direction, shown, now, bounds, driftTime));
    }

    private static Layer LayerOf(Image? image, long since, int direction, float opacity, long now, Rect bounds, TimeSpan driftTime)
    {
        // Asked for in every frame, which also keeps it in the picture cache.
        if (image?.ResolveSource() is not { } source)
        {
            return default;
        }
        Rect fitted = Image.FitRect(image.FitMode, source.Width, source.Height, bounds);
        if (driftTime <= TimeSpan.Zero)
        {
            return new Layer(source, fitted, opacity);
        }

        // There and back, slowing down at both ends.
        double turns = (now - since) / (double)Stopwatch.Frequency / driftTime.TotalSeconds;
        float moved = (float)(0.5 - (0.5 * Math.Cos(turns * Math.PI)));
        float scale = 1f + (DriftZoom * moved);
        float width = fitted.Width * scale;
        float height = fitted.Height * scale;
        // Which point stays where it is: near one corner after another, so that no edge comes into view.
        float x = (direction & 1) == 0 ? 0.15f : 0.85f;
        float y = (direction & 2) == 0 ? 0.25f : 0.75f;
        return new Layer(source, new Rect(fitted.X - ((width - fitted.Width) * x), fitted.Y - ((height - fitted.Height) * y), width, height), opacity);
    }

    private static float Progress(long since, long now, TimeSpan duration) =>
        duration <= TimeSpan.Zero ? 1f : (float)Math.Clamp((now - since) / (double)Stopwatch.Frequency / duration.TotalSeconds, 0, 1);

    private static bool Same(Image? one, Image? other) =>
        ReferenceEquals(one, other) || (one is not null && other is not null && one.ShowsSameAs(other));

    /// <summary>A picture, where it is drawn and how much of it is seen.</summary>
    internal readonly record struct Layer(ImageSource? Source, Rect Place, float Opacity);

    private sealed class Showing
    {
        internal Image? Current;
        internal long Since;
        internal int Direction = -1;
        internal Image? Leaving;
        internal long LeavingSince;
        internal int LeavingDirection;
        internal long ChangedAt;
        internal bool IsFading;
    }
}
