namespace Cascade.UI;

/// <summary>What a <see cref="WaveformEditor"/> can do besides choosing a range. Everything may be left out.</summary>
public sealed record WaveformEditorOptions
{
    /// <summary>Where the sound is playing: a line across the waveform. None when null.</summary>
    public TimeSpan? Playhead { get; init; }

    /// <summary>Called with the moment that was clicked.</summary>
    public Action<TimeSpan>? OnSeek { get; init; }

    /// <summary>
    /// Given where an edge was let go after a drag, says where it should be instead: at the nearest zero crossing,
    /// or on a beat. The arrow keys move past it to exactly where the user wants.
    /// </summary>
    public Func<TimeSpan, TimeSpan>? SnapTo { get; init; }

    /// <summary>The part to show, with <see cref="OnViewChanged"/> keeping it. When null the control keeps it itself.</summary>
    public TimeRange? View { get; init; }

    /// <summary>Called when the user zooms or moves along, to keep the <see cref="View"/> or to get <see cref="Detail"/> for it.</summary>
    public Action<TimeRange>? OnViewChanged { get; init; }

    /// <summary>A closer look at some of the sound. Drawn instead of the outline while it covers all that is on show.</summary>
    public WaveformOutline? Detail { get; init; }

    /// <summary>The least that can be shown, and so how close the user can look. Default: 50 ms.</summary>
    public TimeSpan ShortestView { get; init; } = TimeSpan.FromMilliseconds(50);

    /// <summary>The least that can be chosen. Default: 50 ms.</summary>
    public TimeSpan ShortestSelection { get; init; } = TimeSpan.FromMilliseconds(50);

    /// <summary>What it is, for screen readers. The chosen times are added to it. Default: "Waveform".</summary>
    public LocKey Label { get; init; } = "Waveform";
}

/// <summary>
/// The waveform of a sound, of which a range is chosen by dragging its two edges. The mouse wheel zooms at the pointer;
/// dragging the waveform, or the wheel with Shift, moves along; a double click shows everything again. With the
/// keyboard: Left and Right move an edge by 10 ms (1 ms with Shift, 1 s with Ctrl), Up and Down choose the start or the
/// end, + and - zoom, Home and End go to an edge.
/// </summary>
public sealed class WaveformEditor : Component
{
    private const float Reach = 9f;
    private const float RulerHeight = 18f;
    private const float BarHeight = 8f;
    private const float ClickSlack = 3f;

    private readonly WaveformOutline outline;
    private readonly TimeRange selection;
    private readonly Action<TimeRange> changeSelection;
    private readonly WaveformEditorOptions options;

    private enum Hold
    {
        Nothing,
        Start,
        End,
        Waveform,
        Bar,
    }

    private Hold held;
    private bool hasMoved;

    /// <summary>What was chosen since the last frame, when the app's answer hasn't come yet.</summary>
    private TimeRange? latest;

    private float pressedAt;
    private float pointerAt;

    /// <summary>How far from the edge it was gripped, so that it doesn't jump to the pointer.</summary>
    private float grippedAside;

    private double pressedView;
    private bool isEndActive;
    private bool isFocused;
    private TimeRange? ownView;
    private Size drawn;

    /// <summary>Shows <paramref name="outline"/> with <paramref name="selection"/> chosen in it.</summary>
    /// <param name="outline">The whole sound.</param>
    /// <param name="selection">The chosen range.</param>
    /// <param name="changeSelection">Called with the new range on every move of an edge.</param>
    /// <param name="options">What else it can do.</param>
    public WaveformEditor(WaveformOutline outline, TimeRange selection, Action<TimeRange> changeSelection, WaveformEditorOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(outline);
        ArgumentNullException.ThrowIfNull(changeSelection);
        this.outline = outline;
        this.selection = selection;
        this.changeSelection = changeSelection;
        this.options = options ?? new WaveformEditorOptions();
    }

    private TimeRange Chosen => latest ?? selection;

    private TimeSpan ActiveEdge => isEndActive ? Chosen.End : Chosen.Start;

    /// <summary>What is on show, and how wide.</summary>
    internal WaveformView View => WaveformView.Of(options.View ?? ownView, outline.Duration, options.ShortestView, drawn.Width);

    protected override Node Render()
    {
        var canvas = new CanvasNode(Size.Fill, Draw, null) { CursorAt = CursorAt }
            .OnPointerDown(OnDown)
            .OnPointerMove(OnMove)
            .OnPointerUp(OnUp)
            .OnScroll(OnWheel)
            .OnDoubleTap(OnDoubleTap)
            .Focusable()
            .FocusRing()
            .OnFocusChanged(OnFocus)
            .AccessibleRole(AccessibleRole.Slider)
            .AccessibleLabel($"{options.Label.Resolve()}, {(isEndActive ? "end" : "start")}: from {Text(selection.Start, 2)} to {Text(selection.End, 2)}");
        return new KeyHandler(canvas) { KeyDown = OnKey };
    }

    // ── Pointer ───────────────────────────────────────────────────────

    private void OnDown(PointerEventArgs pointer)
    {
        if (pointer.Button != NativeMouseButton.Left)
        {
            return;
        }
        (pressedAt, pointerAt, hasMoved) = (pointer.Position.X, pointer.Position.X, false);
        pressedView = View.Start;
        held = HoldAt(pointer.Position);
        if (held is Hold.Start or Hold.End)
        {
            isEndActive = held == Hold.End;
            grippedAside = pointerAt - View.XOf(ActiveEdge.TotalSeconds);
            Invalidate();
        }
        else if (held == Hold.Bar)
        {
            MoveBarTo(pointer.Position.X);
        }
    }

    private void OnMove(PointerEventArgs pointer)
    {
        pointerAt = pointer.Position.X;
        hasMoved |= Math.Abs(pointerAt - pressedAt) > ClickSlack;
        if (!hasMoved)
        {
            return;
        }
        WaveformView view = View;
        switch (held)
        {
            case Hold.Start or Hold.End:
                MoveEdge(view.TimeAt(pointerAt - grippedAside));
                break;
            case Hold.Waveform:
                ShowView(view with { Start = pressedView - ((pointerAt - pressedAt) * view.SecondsPerPixel) });
                break;
            case Hold.Bar:
                MoveBarTo(pointerAt);
                break;
        }
    }

    private void OnUp(PointerEventArgs pointer)
    {
        Hold was = held;
        held = Hold.Nothing;
        if (was is Hold.Start or Hold.End && hasMoved && options.SnapTo is { } snap)
        {
            MoveEdge(snap(ActiveEdge).TotalSeconds);
        }
        else if (was == Hold.Waveform && !hasMoved)
        {
            options.OnSeek?.Invoke(TimeSpan.FromSeconds(View.TimeAt(pointer.Position.X)));
        }
    }

    private void OnWheel(Point by)
    {
        WaveformView view = View;
        if (by.X != 0 || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            float along = by.X != 0 ? by.X : -by.Y;
            ShowView(view with { Start = view.Start + (Math.Sign(along) * view.Length / 10) });
        }
        else if (by.Y != 0)
        {
            ShowView(view.ZoomedAt(pointerAt, by.Y > 0 ? 1 / 1.25 : 1.25));
        }
    }

    private void OnDoubleTap()
    {
        if (!hasMoved && HoldAt(new Point(pressedAt, 0)) == Hold.Waveform)
        {
            ShowView(View with { Start = 0, Length = outline.Duration.TotalSeconds });
        }
    }

    private Hold HoldAt(Point at)
    {
        WaveformView view = View;
        if (view.IsZoomed && at.Y > drawn.Height - BarHeight)
        {
            return Hold.Bar;
        }
        float start = Math.Abs(view.XOf(Chosen.Start.TotalSeconds) - at.X);
        float end = Math.Abs(view.XOf(Chosen.End.TotalSeconds) - at.X);
        if (Math.Min(start, end) > Reach)
        {
            return Hold.Waveform;
        }
        // Of two in one place, the one that can move towards the pointer.
        if (Math.Abs(start - end) < 1)
        {
            return at.X < view.XOf(Chosen.Start.TotalSeconds) ? Hold.Start : Hold.End;
        }
        return start < end ? Hold.Start : Hold.End;
    }

    private int CursorAt(Point at) => held is Hold.Start or Hold.End || (held == Hold.Nothing && HoldAt(at) is Hold.Start or Hold.End) ? 1 : 0;

    private void MoveBarTo(float x) => ShowView(View with { Start = (x / Math.Max(1, drawn.Width) * outline.Duration.TotalSeconds) - (View.Length / 2) });

    // ── Keyboard ──────────────────────────────────────────────────────

    private void OnFocus(bool has)
    {
        isFocused = has;
        Invalidate();
    }

    private bool OnKey(KeyEvent key)
    {
        double step = key.Modifiers switch
        {
            ModifierKeys.None => 0.01,
            ModifierKeys.Shift => 0.001,
            ModifierKeys.Ctrl => 1,
            _ => 0,
        };
        double edge = ActiveEdge.TotalSeconds;
        switch (key.Key)
        {
            case Cascade.UI.Key.Left or Cascade.UI.Key.Right when step > 0:
                Bring(MoveEdge(edge + (key.Key == Cascade.UI.Key.Left ? -step : step)));
                return true;
            case Cascade.UI.Key.Up or Cascade.UI.Key.Down when key.Modifiers == ModifierKeys.None:
                isEndActive = key.Key == Cascade.UI.Key.Down;
                Bring(ActiveEdge.TotalSeconds);
                Invalidate();
                return true;
            case Cascade.UI.Key.Home or Cascade.UI.Key.End when key.Modifiers == ModifierKeys.None:
                isEndActive = key.Key == Cascade.UI.Key.End;
                ShowView(View with { Start = ActiveEdge.TotalSeconds - (View.Length / 2) });
                Invalidate();
                return true;
            case Cascade.UI.Key.Equals or Cascade.UI.Key.NumPadAdd when step > 0:
                ZoomAtEdge(edge, 1 / 1.5);
                return true;
            case Cascade.UI.Key.Minus or Cascade.UI.Key.NumPadSubtract when step > 0:
                ZoomAtEdge(edge, 1.5);
                return true;
            default:
                return false;
        }
    }

    private void ZoomAtEdge(double edge, double by)
    {
        WaveformView view = View;
        ShowView(view.ZoomedAt(edge >= view.Start && edge <= view.End ? view.XOf(edge) : view.Width / 2, by));
    }

    /// <summary>Moves along when a moment isn't on show.</summary>
    private void Bring(double moment)
    {
        WaveformView view = View;
        if (moment < view.Start || moment > view.End)
        {
            ShowView(view with { Start = moment - (view.Length / 2) });
        }
    }

    // ── Changes ───────────────────────────────────────────────────────

    /// <summary>Moves the active edge, not past the other one, and says where it is then.</summary>
    private double MoveEdge(double to)
    {
        TimeSpan least = options.ShortestSelection < outline.Duration ? options.ShortestSelection : outline.Duration;
        TimeSpan moment = TimeSpan.FromSeconds(Math.Clamp(to, 0, outline.Duration.TotalSeconds));
        TimeRange moved;
        if (isEndActive)
        {
            TimeSpan earliest = Chosen.Start + least;
            moved = Chosen with { End = moment < earliest ? earliest : moment };
        }
        else
        {
            TimeSpan last = Chosen.End > least ? Chosen.End - least : TimeSpan.Zero;
            moved = Chosen with { Start = moment > last ? last : moment };
        }
        if (moved != Chosen)
        {
            latest = moved;
            changeSelection(moved);
        }
        return (isEndActive ? moved.End : moved.Start).TotalSeconds;
    }

    private void ShowView(WaveformView wanted)
    {
        var range = wanted.Within(options.ShortestView);
        if (options.View is null)
        {
            ownView = range;
        }
        options.OnViewChanged?.Invoke(range);
        Invalidate();
    }

    // ── Drawing ───────────────────────────────────────────────────────

    private void Draw(DrawContext context, Size size)
    {
        drawn = size;
        latest = null;
        ColorSet colors = ThemeSwitcher.ActiveColors;
        WaveformView view = View;
        float height = size.Height - RulerHeight - BarHeight;
        if (height < 8 || size.Width < 8)
        {
            return;
        }

        float start = Math.Clamp(view.XOf(selection.Start.TotalSeconds), 0, size.Width);
        float end = Math.Clamp(view.XOf(selection.End.TotalSeconds), start, size.Width);
        context.DrawRect(new Rect(0, 0, size.Width, height), colors.Surface, radius: 6);
        context.DrawRect(new Rect(start, 0, end - start, height), colors.Primary.Opacity(0.08f));
        DrawRuler(context, view, height, colors);
        WaveformOutline source = options.Detail is { } detail && detail.Covers(view.Start, view.End) ? detail : outline;
        DrawWave(context, source, view, 0, start, height, colors.TextMuted.Opacity(0.55f));
        DrawWave(context, source, view, start, end, height, colors.Primary);
        DrawWave(context, source, view, end, size.Width, height, colors.TextMuted.Opacity(0.55f));
        if (options.Playhead is { } playing && view.XOf(playing.TotalSeconds) is var x && x >= 0 && x <= size.Width)
        {
            context.DrawLine(new Point(x, 0), new Point(x, height), new Stroke(colors.Text, 1.5f));
        }
        DrawEdge(context, view.XOf(selection.Start.TotalSeconds), isEnd: false, size.Width, height, colors);
        DrawEdge(context, view.XOf(selection.End.TotalSeconds), isEnd: true, size.Width, height, colors);
        if (view.IsZoomed)
        {
            float whole = (float)outline.Duration.TotalSeconds;
            float length = Math.Max(24, (float)view.Length / whole * size.Width);
            float from = Math.Clamp((float)(view.Start + (view.Length / 2)) / whole * size.Width - (length / 2), 0, size.Width - length);
            context.DrawRect(new Rect(from, size.Height - 5, length, 4), colors.TextMuted.Opacity(0.7f), radius: 2);
        }
    }

    /// <summary>Peaks lightly, and the RMS strongly over them.</summary>
    private static void DrawWave(DrawContext context, WaveformOutline source, WaveformView view, float from, float to, float height, ColorValue color)
    {
        if (to - from < 0.5f)
        {
            return;
        }
        int count = (int)Math.Ceiling(to - from) + 1;
        var peaks = new Point[count * 2];
        var powers = new Point[count * 2];
        float middle = height / 2, tallest = middle - 4;
        for (int i = 0; i < count; i++)
        {
            float x = Math.Min(from + i, to);
            (float peak, float rms) = source.Between(view.TimeAt(x - 0.5f), view.TimeAt(x + 0.5f));
            float high = Math.Max(0.5f, Math.Min(peak, 1) * tallest);
            float strong = Math.Min(rms, 1) * tallest;
            (peaks[i], peaks[^(i + 1)]) = (new Point(x, middle - high), new Point(x, middle + high));
            (powers[i], powers[^(i + 1)]) = (new Point(x, middle - strong), new Point(x, middle + strong));
        }
        context.DrawPath(Outline(peaks), color.Opacity(0.45f));
        context.DrawPath(Outline(powers), color);
    }

    private static Path Outline(Point[] points)
    {
        var path = new PathBuilder(points.Length + 1, points.Length * 2);
        path.MoveTo(points[0]);
        for (int i = 1; i < points.Length; i++)
        {
            path.LineTo(points[i]);
        }
        return path.Close().Build();
    }

    private void DrawEdge(DrawContext context, float x, bool isEnd, float width, float height, ColorSet colors)
    {
        if (x < -1 || x > width + 1)
        {
            return;
        }
        x = Math.Clamp(x, 1, width - 1);
        context.DrawLine(new Point(x, 0), new Point(x, height), new Stroke(colors.Primary, 2));
        // The grip is on the side of what is kept.
        const float GripWidth = 9, GripHeight = 26;
        bool isActive = isFocused && isEndActive == isEnd;
        var grip = new Rect(isEnd ? x - GripWidth : x, (height - GripHeight) / 2, GripWidth, GripHeight);
        // A rim in the colour of what is behind it, as the waveform has the grip's own.
        context.DrawRect(new Rect(grip.X - 2, grip.Y - 2, grip.Width + 4, grip.Height + 4), colors.Surface, radius: 5);
        context.DrawRect(grip, isActive ? colors.Background : colors.Primary, new Stroke(colors.Primary, 2), radius: 3);
        ColorValue mark = isActive ? colors.Primary : colors.Background;
        float line = grip.X + (GripWidth / 2);
        context.DrawLine(new Point(line, grip.Y + 8), new Point(line, grip.Bottom - 8), new Stroke(mark, 1.5f));
    }

    private static void DrawRuler(DrawContext context, WaveformView view, float height, ColorSet colors)
    {
        (double step, int decimals) = view.RulerStep(90);
        for (double at = Math.Ceiling(view.Start / step) * step; at <= view.End; at += step)
        {
            float x = view.XOf(at);
            context.DrawLine(new Point(x, 0), new Point(x, height), new Stroke(colors.Border.Opacity(0.5f), 1));
            string text = Text(TimeSpan.FromSeconds(at), decimals);
            float width = context.MeasureText(text, 11).Width;
            if (x - (width / 2) >= 0 && x + (width / 2) <= view.Width)
            {
                context.DrawText(text, x - (width / 2), height + 3, 11, colors.TextMuted);
            }
        }
    }

    /// <summary>"3:07.25", with an hour in front when there is one.</summary>
    internal static string Text(TimeSpan time, int decimals)
    {
        long unit = (long)Math.Pow(10, 7 - decimals);
        long ticks = (long)Math.Round(time.Ticks / (double)unit) * unit;
        time = TimeSpan.FromTicks(ticks);
        string text = time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : $"{time.Minutes}:{time.Seconds:00}";
        return decimals == 0 ? text : $"{text}.{(ticks % TimeSpan.TicksPerSecond / unit).ToString(new string('0', decimals), System.Globalization.CultureInfo.InvariantCulture)}";
    }
}

/// <summary>Which seconds of a sound are drawn over how many pixels.</summary>
internal readonly record struct WaveformView(double Start, double Length, double Whole, float Width)
{
    public double End => Start + Length;

    public bool IsZoomed => Length < Whole * 0.9999;

    public double SecondsPerPixel => Width > 0 ? Length / Width : 0;

    public static WaveformView Of(TimeRange? wanted, TimeSpan whole, TimeSpan shortest, float width)
    {
        double all = Math.Max(whole.TotalSeconds, 1e-6);
        var view = new WaveformView(wanted?.Start.TotalSeconds ?? 0, wanted?.Length.TotalSeconds ?? all, all, width);
        TimeRange range = view.Within(shortest);
        return view with { Start = range.Start.TotalSeconds, Length = range.Length.TotalSeconds };
    }

    public float XOf(double seconds) => Length > 0 ? (float)((seconds - Start) / Length * Width) : 0;

    public double TimeAt(float x) => Start + (x * SecondsPerPixel);

    /// <summary>Shows <paramref name="by"/> times as much, with the moment at a point staying there.</summary>
    public WaveformView ZoomedAt(float x, double by)
    {
        double length = Math.Min(Length * by, Whole);
        return this with { Start = TimeAt(x) - (Width > 0 ? x / Width * length : 0), Length = length };
    }

    /// <summary>The nearest range that lies in the sound and isn't too short. Zoomed in as far as it goes, it stays round its middle.</summary>
    public TimeRange Within(TimeSpan shortest)
    {
        double length = Math.Clamp(Length, Math.Min(shortest.TotalSeconds, Whole), Whole);
        double start = Math.Clamp(Start + ((Length - length) / 2), 0, Whole - length);
        return new TimeRange(TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(start + length));
    }

    /// <summary>The smallest round step that leaves room for a time at each, and how many decimals tell the times apart.</summary>
    public (double Step, int Decimals) RulerStep(float room)
    {
        ReadOnlySpan<double> steps = [0.001, 0.002, 0.005, 0.01, 0.02, 0.05, 0.1, 0.2, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200, 18000, 36000];
        double least = room * SecondsPerPixel;
        double step = steps[^1];
        foreach (double candidate in steps)
        {
            if (candidate >= least)
            {
                step = candidate;
                break;
            }
        }
        return (step, step >= 1 ? 0 : step >= 0.1 ? 1 : step >= 0.01 ? 2 : 3);
    }
}
