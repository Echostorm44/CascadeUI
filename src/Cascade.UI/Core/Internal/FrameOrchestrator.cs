using Cascade.UI.Backend.Etch;
using System.Diagnostics;
using Cascade.UI.Diagnostics;

namespace Cascade.UI;

/// <summary>
/// Central coordinator that connects the component lifecycle, render scheduling,
/// animation, and layout into a coherent frame loop. Created by App.Run and driven
/// by the platform message loop's frame timer.
/// </summary>
internal sealed class FrameOrchestrator : IDisposable
{
    private readonly RenderScheduler renderScheduler;
    private readonly AnimationScheduler animationScheduler;
    private readonly LayoutEngine layoutEngine;
    private readonly InputDispatcher inputDispatcher;
    private readonly OverlayManager overlays;

    private readonly Action requestFrame;
    private readonly Action cancelFrame;

    private ComponentHost? rootHost;
    private bool frameRequested;

    // Window hidden or minimized: nothing is presented. Requests made meanwhile are served on resume.
    private bool suspended;
    private long lastTickTimestamp;
    private float windowWidth;
    private float windowHeight;

    /// <summary>
    /// Logical window size. Exposed for diagnostics: frame timings are meaningless without the
    /// surface they were measured against, and comparing a run at one resolution to a run at
    /// another is how a display-scale change came to look like a performance regression
    /// (PERF-002). Multiply by <see cref="PixelRatio"/> for the physical framebuffer size.
    /// </summary>
    internal float WindowWidth => windowWidth;

    /// <inheritdoc cref="WindowWidth"/>
    internal float WindowHeight => windowHeight;
    private bool disposed;

    // The last full frame's command stream is still in the backend and was presented, so a caret
    // blink can be presented from it (see TryPresentCaretBlink). Anything that could change what that
    // stream should contain without requesting a frame clears it.
    private bool retainedFrameValid;

    // This window's frames for the picture cache: what its latest one asked for is on show.
    private readonly Imaging.ImageFrameClock imageClock = new();
    private ulong retainedFrameHandle;

    // A full repaint is due at this Stopwatch timestamp (a toast's expiry); 0 = none.
    private long repaintDue;

    // The wake most recently handed to ScheduleWake (Stopwatch ticks; 0 = none), for diagnostics.
    private long scheduledWake;

    /// <summary>Frames that ran the whole pipeline (animate, render, layout, paint, present).</summary>
    internal long FullFrameCount { get; private set; }

    /// <summary>Frames that presented a caret blink from the retained command stream.</summary>
    internal long CaretFrameCount { get; private set; }

    /// <summary>Frames delivered by <see cref="ScheduleWake"/>.</summary>
    internal long WakeFrameCount { get; private set; }

    /// <summary>Stopwatch timestamp of the pending scheduled wake; 0 when none.</summary>
    internal long ScheduledWake => scheduledWake;

    /// <summary>
    /// Frame messages the platform clock has posted: vblank-paced frames and timed wakes (Windows:
    /// Win32FrameClock). Null where the platform does not count them.
    /// </summary>
    internal Func<(long Frames, long Wakes)>? FrameClockCounters { get; set; }

    // Cached across frames to avoid per-tick allocations. The DrawContext
    // and NodePainter both hold mutable per-frame state that is refreshed
    // via BeginFrame at the start of each paint pass.
    private DrawContext? cachedDrawContext;
    private NodePainter? cachedPainter;

    /// <summary>
    /// The active theme used for painting. Reads from ThemeSwitcher.Current at paint
    /// time so that runtime theme changes propagate immediately. The setter is
    /// intentionally a no-op — App.Run sets the theme via ThemeSwitcher.Apply().
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822")]
    internal CascadeTheme? Theme
    {
        get => ThemeSwitcher.Current;
        set
        {
            // Bootstrap path: App.Run sets this before the first frame.
            // ThemeSwitcher.Apply is called separately by App.Run, so
            // we only need this for API compatibility.
        }
    }

    /// <summary>
    /// The render backend used to create DrawContexts. Set before MountRoot to enable GPU painting.
    /// When null, the paint pass is skipped.
    /// </summary>
    internal EtchBackend? RenderBackend { get; set; }

    /// <summary>
    /// The DPI scale factor used to convert logical layout coordinates to physical
    /// GPU pixels. Set to <c>window.DpiScale</c> during bootstrap. The Etch scene
    /// receives a root scale transform of <c>(PixelRatio, PixelRatio)</c> so that
    /// all layout coordinates are correctly scaled to the physical surface.
    /// Default is 1.0 (no scaling).
    /// </summary>
    internal float PixelRatio
    {
        get => pixelRatio;
        set
        {
            if (pixelRatio != value)
            {
                pixelRatio = value;
                retainedFrameValid = false;
                displaySize = null;
            }
        }
    }

    private float pixelRatio = 1f;

    // WindowContext.Current for this window, published before every render.
    private readonly WindowContextSource windowContext = new();

    // The display the window is on, re-read after a resize or scale change (it may have moved).
    private Size? displaySize;

    /// <summary>The window's state (normal, maximized, ...), read every frame. Null: Normal.</summary>
    internal Func<WindowState>? WindowStateProvider { get; set; }

    /// <summary>The size of the display the window is on, in logical pixels. Null: the window's own size.</summary>
    internal Func<Size?>? DisplaySizeProvider { get; set; }

    /// <summary>
    /// Publishes this window's size, size class, state and scale as <see cref="WindowContext.Current"/>
    /// and makes it the current window. Components that read it re-render when it changes.
    /// </summary>
    private void PublishWindowContext()
    {
        displaySize ??= DisplaySizeProvider?.Invoke();
        windowContext.Publish(new WindowContext
        {
            Size = new Size(windowWidth, windowHeight),
            SizeClass = WindowContext.SizeClassFor(windowWidth, Breakpoints.Default),
            State = WindowStateProvider?.Invoke() ?? WindowState.Normal,
            DisplayScale = PixelRatio,
            DisplaySize = displaySize ?? new Size(windowWidth, windowHeight),
        });
        WindowContextSource.Active = windowContext;
    }

    /// <summary>
    /// Callback invoked each frame to acquire a frame handle from the GPU backend.
    /// Returns (frame handle, width, height). Set by the backend initializer.
    /// When null, the built-in paint pass is skipped and PaintCallback is used instead.
    /// </summary>
    internal Func<(ulong frame, uint width, uint height)>? BeginFrameCallback { get; set; }

    /// <summary>
    /// Callback invoked after painting to present the rendered frame to the screen.
    /// Receives the frame handle and the theme background color for the GPU clear color.
    /// </summary>
    internal Action<ulong, ColorValue>? PresentFrameCallback { get; set; }

    /// <summary>
    /// Callback invoked after painting to end a frame without presenting (cleanup only).
    /// Receives the frame handle from BeginFrameCallback.
    /// </summary>
    internal Action<ulong>? EndFrameCallback { get; set; }

    /// <summary>
    /// Legacy paint callback for custom paint logic (used when BeginFrameCallback is null).
    /// Invoked after layout is complete, passing the laid-out root node tree.
    /// </summary>
    internal Action<Node>? PaintCallback { get; set; }

    /// <summary>
    /// Legacy present callback for custom present logic (used when BeginFrameCallback is null).
    /// </summary>
    internal Action? PresentCallback { get; set; }

    internal RenderScheduler Scheduler => renderScheduler;
    internal AnimationScheduler Animations => animationScheduler;
    internal LayoutEngine LayoutEngine => layoutEngine;
    internal InputDispatcher Input => inputDispatcher;
    internal OverlayManager Overlays => overlays;
    internal ComponentHost? RootHost => rootHost;
    internal bool IsFrameRequested => frameRequested;

    /// <summary>True while the window is hidden or minimized and frames are not produced.</summary>
    internal bool IsSuspended => suspended;

    /// <summary>
    /// Wakes the frame loop once at a Stopwatch timestamp while idle (set by platforms that can, e.g.
    /// Win32FrameClock.WakeAt). Without it a blinking caret keeps the loop running every vblank.
    /// </summary>
    internal Action<long>? ScheduleWake { get; set; }

    /// <summary>Drops a pending <see cref="ScheduleWake"/>.</summary>
    internal Action? CancelWake { get; set; }

    /// <summary>
    /// Has the platform's running clock leave at least so many seconds between frames; 0 for a frame every
    /// refresh. Set by platforms that can; without it frames come more often than what is painted needs.
    /// </summary>
    internal Action<float>? SetFramePace { get; set; }

    // The pace last handed to SetFramePace.
    private float framePace;

    private void PaceFrames(float interval)
    {
        if (framePace != interval)
        {
            framePace = interval;
            SetFramePace?.Invoke(interval);
        }
    }

    /// <summary>
    /// Window hidden/minimized (true) or shown again (false). While suspended no frame is produced —
    /// a tray app hidden all day renders nothing; on resume one frame brings it up to date.
    /// </summary>
    internal void SetSuspended(bool value)
    {
        if (suspended == value)
        {
            return;
        }
        suspended = value;
        if (value)
        {
            inputDispatcher.HandleWindowDeactivation();
            frameRequested = false;
            retainedFrameValid = false;
            scheduledWake = 0;
            cancelFrame();
            CancelWake?.Invoke();
        }
        else
        {
            OnFrameRequested();
        }
    }

    /// <summary>
    /// A frame delivered by <see cref="ScheduleWake"/>. When it is only a caret blink and nothing else
    /// has changed, the blink is presented from the retained command stream; otherwise it runs like a
    /// requested frame.
    /// </summary>
    internal void TickFromWake()
    {
        if (suspended || disposed)
        {
            return;
        }
        scheduledWake = 0;
        WakeFrameCount++;
        if (!frameRequested && TryPresentCaretBlink())
        {
            return;
        }
        frameRequested = true;
        Tick();
    }

    /// <summary>
    /// Presents a caret blink without re-rendering, laying out or painting: the carets the last full
    /// paint drew change colour in place and the retained command stream is presented again. On the
    /// CPU path only the tiles under the carets are re-rendered and blitted.
    /// </summary>
    private bool TryPresentCaretBlink()
    {
        if (!retainedFrameValid
            || cachedPainter is not { HasPaintedCarets: true } painter
            || PresentFrameCallback is null
            || Theme is null
            || !IsQuiescent()
            || (repaintDue != 0 && Stopwatch.GetTimestamp() >= repaintDue))
        {
            return false;
        }

        DiagnosticsHub.BeginFrame();
        // No layout runs; mark an empty layout pass so this frame reports none.
        DiagnosticsHub.BeginLayout();
        DiagnosticsHub.EndLayout();
        DiagnosticsHub.BeginPaint();
        DiagnosticsHub.MarkPhase("paint.caret_blink");
        NodePainter.NextCaretToggle = 0;
        painter.RefreshCarets();
        DiagnosticsHub.MarkPhase("paint.present");
        try
        {
            PresentFrameCallback(retainedFrameHandle, Theme.Colors.Background);
        }
        catch
        {
            retainedFrameValid = false;
            throw;
        }
        DiagnosticsHub.EndPhase();
        DiagnosticsHub.EndPaint();
        DiagnosticsHub.EndFrame();
        CaretFrameCount++;
        ScheduleNextWake();
        return true;
    }

    // Nothing animates or waits to render: the only frames needed are timed or paced ones.
    private bool IsQuiescent()
    {
        return !animationScheduler.HasActiveAnimations
            && !SharedScheduler.Instance.HasActiveAnimations
            && renderScheduler.DirtyCount == 0
            && !NodePainter.HasActiveSpinners
            && !NodePainter.HasActiveChartAnimations
            && !NodePainter.HasActiveContinuousCanvases
            && !ControlStateAnimator.HasActiveTransitions
            && !overlays.IsAnimating;
    }

    // Wakes the loop at the earlier of the next caret toggle and the next due repaint, or drops a
    // pending wake when neither is needed.
    private void ScheduleNextWake()
    {
        long caret = NodePainter.NextCaretToggle;
        long due = caret == 0 ? repaintDue : repaintDue == 0 ? caret : Math.Min(caret, repaintDue);
        if (due == 0 || ScheduleWake is null)
        {
            if (scheduledWake != 0)
            {
                scheduledWake = 0;
                CancelWake?.Invoke();
            }
            return;
        }
        scheduledWake = due;
        ScheduleWake(due);
    }

    /// <summary>
    /// Snapshot of every flag the frame loop consults to decide whether to
    /// continue ticking. Used by <c>cascade_diagnostics</c> so an agent can
    /// identify which subsystem is preventing the frame loop from idling.
    /// Cheap to read; no allocation.
    /// </summary>
    internal FrameLoopSentinels Sentinels => new(
        framesInFlight:            frameRequested,
        renderDirtyCount:          renderScheduler.DirtyCount,
        animationsActive:          animationScheduler.HasActiveAnimations,
        animationsActiveCount:     animationScheduler.ActiveCount,
        sharedAnimationsActive:    SharedScheduler.Instance.HasActiveAnimations,
        sharedAnimationsCount:     SharedScheduler.Instance.ActiveCount,
        caretActive:               InputDispatcher.IsCaretActive,
        caretBlinkPending:         NodePainter.NextCaretToggle != 0,
        spinnersActive:            NodePainter.HasActiveSpinners,
        chartAnimationsActive:     NodePainter.HasActiveChartAnimations,
        toastsActive:              NodePainter.HasActiveToasts,
        continuousCanvasesActive:  NodePainter.HasActiveContinuousCanvases || NodePainter.PacedInterval > 0f,
        stateTransitionsActive:    ControlStateAnimator.HasActiveTransitions,
        overlayAnimationsActive:   overlays.IsAnimating,
        timedWakesSupported:       ScheduleWake is not null,
        nextWakeInMs:              scheduledWake == 0 ? -1 : Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), scheduledWake).TotalMilliseconds);

    /// <param name="requestFrame">
    /// Called when the orchestrator needs the platform to start delivering frame ticks.
    /// On Windows this starts the vblank-paced <see cref="Win32FrameClock"/>.
    /// </param>
    /// <param name="cancelFrame">
    /// Called when no more frames are needed (nothing dirty, no animations).
    /// On Windows this stops the <see cref="Win32FrameClock"/>.
    /// </param>
    internal FrameOrchestrator(Action requestFrame, Action cancelFrame)
    {
        this.requestFrame = requestFrame;
        this.cancelFrame = cancelFrame;

        renderScheduler = new RenderScheduler();
        animationScheduler = new AnimationScheduler();
        layoutEngine = new LayoutEngine();
        inputDispatcher = new InputDispatcher();
        overlays = new OverlayManager(renderScheduler, inputDispatcher);
        inputDispatcher.Overlays = overlays;

        renderScheduler.FrameRequested += OnFrameRequested;
        animationScheduler.FrameRequested += OnFrameRequested;
        SharedScheduler.Instance.FrameRequested += OnFrameRequested;
        inputDispatcher.RequestRepaint = OnFrameRequested;
    }

    /// <summary>
    /// Instantiates the root component, mounts it, and triggers the first render.
    /// </summary>
    internal void MountRoot<TRoot>(float width, float height) where TRoot : Component, new()
    {
        windowWidth = width;
        windowHeight = height;

        // Make this window the one the static APIs (Dialog, ContextMenu, ...) talk to before the
        // root mounts, so OnMounted can already open a dialog.
        inputDispatcher.SetRoot(null);
        PublishWindowContext();

        var root = new TRoot();
        rootHost = new ComponentHost(root, renderScheduler, treeDepth: 0);
        rootHost.Mount();
        rootHost.CompleteMountAsync();

#if CASCADE_DEVTOOLS
        // Wire DevTools NodeTreeWalker to the live component tree
        DevTools.NodeTreeWalker.SetRoot(rootHost);
        DevTools.NodeTreeWalker.SetInputDispatcher(inputDispatcher);
#endif

        // Initial layout after first render
        PerformLayout();
        FocusManager.ApplyMountFocus();
        overlays.ApplyFocus();

        // Request a frame so the first paint happens
        OnFrameRequested();
    }

    /// <summary>
    /// Called by the platform frame timer (e.g. WM_TIMER on Windows, NSTimer on macOS,
    /// epoll timeout on Linux). Runs one complete frame: animate → re-render → layout → paint → present.
    /// </summary>
    internal void Tick()
    {
        if (disposed || rootHost == null)
        {
            return;
        }

        if (suspended)
        {
            frameRequested = false;
            cancelFrame();
            return;
        }

        long now = Stopwatch.GetTimestamp();
        float deltaTime = lastTickTimestamp == 0
            ? 0.016f
            : (float)Stopwatch.GetElapsedTime(lastTickTimestamp, now).TotalSeconds;
        lastTickTimestamp = now;

        // Clamp to prevent huge delta spikes after debugger pauses etc.
        if (deltaTime > 0.25f)
        {
            deltaTime = 0.016f;
        }

#if DEBUG
        long frameStart = Stopwatch.GetTimestamp();
#endif

        DiagnosticsHub.BeginFrame();
        FullFrameCount++;

        // 1. Advance animations
        animationScheduler.Tick(deltaTime);
        SharedScheduler.Instance.Tick(deltaTime);
        overlays.Advance(deltaTime);
        InputDispatcher.FlushPendingChange();
        InputDispatcher.Active?.EditIfPaused();
        Input.ScrollWhileDragging(deltaTime);

        // 2. Process dirty re-renders (depth-sorted). A changed window context marks its readers
        // dirty first, so they render for this frame's size.
        PublishWindowContext();
#if DEBUG
        long renderStart = Stopwatch.GetTimestamp();
#endif
        bool reRendered = renderScheduler.ProcessFrame();
#if DEBUG
        float renderTimeMs = (float)Stopwatch.GetElapsedTime(renderStart).TotalMilliseconds;
#endif

        // A re-render rebuilds content that a ScrollView may be compositing from a
        // cached retained layer. Content changes that leave the layer's size, theme,
        // focus and animation state unchanged — e.g. a card's selection border, a
        // toggled row style — otherwise never trip the layer's recapture check, so
        // the ScrollView keeps showing the stale bitmap (a 2nd selected card never
        // highlights). Forcing a recapture here re-runs the layer content; the
        // presenter then rebuilds that layer's scene (a recapture bypasses the
        // main-stream scene cache — see EtchBackendProvider). Scrolling and
        // animation frames do NOT re-render, so the cache stays intact where it
        // matters.
        if (reRendered && rootHost.RenderedTree != null)
        {
            MarkAllScrollLayersDirty(rootHost.RenderedTree);
        }

        if (reRendered)
        {
            overlays.MarkScrollLayersDirty();
        }

#if CASCADE_DEVTOOLS
        // 2.5 Rebuild DevTools node index after render commits
        DevTools.NodeTreeWalker.RebuildIndex();
#endif

        // 3. Layout the updated tree
#if DEBUG
        long layoutStart = Stopwatch.GetTimestamp();
#endif
        DiagnosticsHub.BeginLayout();
        Imaging.ImageLoader.BeginFrame(imageClock);
        PerformLayout();
        DiagnosticsHub.EndLayout();
        NodeRefWaits.Complete();
        FocusManager.ApplyMountFocus();
        overlays.ApplyFocus();
#if DEBUG
        float layoutTimeMs = (float)Stopwatch.GetElapsedTime(layoutStart).TotalMilliseconds;
#endif

        // 4. The input dispatcher's root and the window geometry menus are placed in were set
        // by PerformLayout, which lays the overlays out against them.

        NodePainter.NextCaretToggle = 0;
        NodePainter.NextRepaintDue = 0;
        retainedFrameValid = false;

        // 5. Paint the laid-out tree
#if DEBUG
        long gpuStart = Stopwatch.GetTimestamp();
#endif
        DiagnosticsHub.BeginPaint();
        if (rootHost.RenderedTree != null)
        {
            if (BeginFrameCallback is not null && RenderBackend is not null && Theme is not null)
            {
                // Full GPU paint pipeline: begin frame → paint tree → present
                DiagnosticsHub.MarkPhase("paint.begin_frame_cb");
                var (frameHandle, frameWidth, frameHeight) = BeginFrameCallback();
                try
                {
                    DiagnosticsHub.MarkPhase("paint.ctx_begin");
                    var ctx = cachedDrawContext ??= new DrawContext(RenderBackend, frameHandle);
                    ctx.BeginFrame(
                        RenderBackend,
                        frameHandle,
                        new Size(frameWidth, frameHeight),
                        PixelRatio,
                        ResolveDefaultFontPath());

                    // Apply DPI scale transform at root so that logical layout
                    // coordinates map to physical GPU pixels.
                    if (PixelRatio != 1f)
                    {
                        RenderBackend.PushTransform(frameHandle,
                            System.Numerics.Matrix3x2.CreateScale(PixelRatio, PixelRatio));
                    }

                    DiagnosticsHub.MarkPhase("paint.painter_begin");
                    var painter = cachedPainter ??= new NodePainter(ctx, Theme, deltaTime);
                    painter.BeginFrame(Theme, deltaTime);
                    painter.Overlays = overlays;
                    painter.Menu = inputDispatcher.Menu;
                    DiagnosticsHub.MarkPhase("paint.painter_paint");
                    painter.Paint(rootHost.RenderedTree);

                    if (PixelRatio != 1f)
                    {
                        RenderBackend.PopTransform(frameHandle);
                    }

                    DiagnosticsHub.MarkPhase("paint.present");
                    PresentFrameCallback?.Invoke(frameHandle, Theme.Colors.Background);
                    retainedFrameHandle = frameHandle;
                    retainedFrameValid = PresentFrameCallback is not null;
                    DiagnosticsHub.EndPhase();
                }
                catch
                {
                    // If painting fails, end the frame without presenting
                    EndFrameCallback?.Invoke(frameHandle);
                    throw;
                }
            }
            else
            {
                // Legacy callback path (for testing or custom rendering)
                PaintCallback?.Invoke(rootHost.RenderedTree);
                PresentCallback?.Invoke();
            }
        }
#if DEBUG
        float gpuTimeMs = (float)Stopwatch.GetElapsedTime(gpuStart).TotalMilliseconds;
        float frameTimeMs = (float)Stopwatch.GetElapsedTime(frameStart).TotalMilliseconds;
        DevTools.PerformancePanel.RecordFrame(frameTimeMs, layoutTimeMs, renderTimeMs, gpuTimeMs, 16.67f);
#endif
        DiagnosticsHub.EndPaint();
        Imaging.ImageLoader.EndFrame();
        DiagnosticsHub.EndFrame();

        // Screen readers: focus and state change events. Returns at once while no assistive
        // technology is connected (no allocation, no tree walk).
        AccessibilityTreeBuilder.NotifyFrameCompleted(reRendered);

        // 6. If nothing else needs a frame, stop the clock to save CPU/battery. A blinking caret needs
        // a frame only at its next toggle and a settled toast only at its expiry: where the platform
        // can wake the loop then, it sleeps until the earlier of the two (a blink is then presented
        // without repainting; see TryPresentCaretBlink). Otherwise those keep it ticking, as do
        // spinners, animations and anything waiting to render.
        // Something that moves, but not with every refresh, keeps the clock running at its own pace.
        repaintDue = NodePainter.NextRepaintDue;
        bool onlyTimedFramesNeeded = ScheduleWake is not null
            || (NodePainter.NextCaretToggle == 0 && !NodePainter.HasActiveToasts);
        bool isQuiescent = IsQuiescent();
        PaceFrames(isQuiescent ? NodePainter.PacedInterval : 0f);
        if (onlyTimedFramesNeeded && isQuiescent && NodePainter.PacedInterval == 0f)
        {
            frameRequested = false;
            cancelFrame();
            ScheduleNextWake();
        }
    }

    /// <summary>
    /// Another theme, or the same one light instead of dark: every component renders again, for any of
    /// them may have read a colour, and the whole window is laid out and painted. On the UI thread.
    /// </summary>
    internal void HandleThemeChanged()
    {
        if (disposed || rootHost is null)
        {
            return;
        }

        cachedDefaultFontPath = null;
        cachedSemiBoldFontPath = null;
        semiBoldResolved = false;
        retainedFrameValid = false;
        MarkDirtyWithChildren(rootHost);
        overlays.ForEachHost(MarkDirtyWithChildren);
        OnFrameRequested();
    }

    private void MarkDirtyWithChildren(ComponentHost host)
    {
        renderScheduler.MarkDirty(host);
        foreach (ComponentHost child in host.ChildHosts.Values)
        {
            MarkDirtyWithChildren(child);
        }
    }

    /// <summary>
    /// Called when the window is resized. Triggers a re-layout and repaint.
    /// </summary>
    internal void HandleResize(float width, float height)
    {
        windowWidth = width;
        windowHeight = height;
        retainedFrameValid = false;
        displaySize = null;

        // An open menu was placed against the old window edges; close it, as native menus do
        // when their window changes.
        inputDispatcher.CloseMenu();

        // A window resize recreates the GPU surface/swapchain, which invalidates the
        // cached retained-layer textures ScrollViews composite. Their size-based
        // recapture check does not fire when the viewport grows but the content
        // height is unchanged (a taller viewport is offset by less max-scroll, so
        // contentHeight — and thus LayerHeight — stays the same), so the ScrollView
        // would composite a now-blank texture. Mark every ScrollView layer dirty so
        // each recaptures against the new surface.
        if (rootHost?.RenderedTree != null)
        {
            MarkAllScrollLayersDirty(rootHost.RenderedTree);
        }

        overlays.MarkScrollLayersDirty();
        OnFrameRequested();
    }

    /// <summary>
    /// Recursively marks every <see cref="ScrollView"/> in the tree as needing a
    /// layer recapture. Called on resize because the GPU surface recreation can
    /// invalidate cached layer textures without changing a ScrollView's content
    /// dimensions (see <see cref="HandleResize"/>).
    /// </summary>
    internal static void MarkAllScrollLayersDirty(Node node)
    {
        if (node is ScrollView sv)
        {
            sv.IsLayerDirty = true;
        }

        foreach (var child in NodeDiffer.GetChildren(node))
        {
            MarkAllScrollLayersDirty(child);
        }
    }

    private string? cachedDefaultFontPath;
    private string? cachedSemiBoldFontPath;
    private bool semiBoldResolved;

    private static readonly Action<Component, Rect> PublishComponentBounds =
        static (component, bounds) => component.Host?.UpdateBounds(bounds);

    private void PerformLayout()
    {
        if (rootHost?.RenderedTree != null)
        {
            DiagnosticsHub.MarkPhase("layout.font_resolve");
            // Make the font path available for text measurement during layout
            LayoutSolver.DefaultFontPath = ResolveDefaultFontPath();
            LayoutSolver.SemiBoldFontPath = ResolveSemiBoldFontPath();

            DiagnosticsHub.MarkPhase("layout.theme_metrics");
            // Pass theme button metrics for accurate measurement
            if (Theme != null)
            {
                LayoutSolver.ButtonTokens = Theme.Button;
                LayoutSolver.BodyFontSize = Theme.Typography.Scale.Body.Size;
                LayoutSolver.BodyFontWeight = Theme.Typography.Scale.Body.Weight;
                LayoutSolver.SeparatorLabelFontSize = Theme.Typography.Scale.Caption.Size;
                LayoutSolver.H1FontSize = Theme.Typography.Scale.H1.Size;
                LayoutSolver.H2FontSize = Theme.Typography.Scale.H2.Size;
                LayoutSolver.H3FontSize = Theme.Typography.Scale.H3.Size;
                LayoutSolver.CardPadding = Theme.Card.Padding.Left;
                LayoutSolver.CheckboxSize = Theme.Checkbox.Size;
                LayoutSolver.CheckboxLabelGap = Theme.Checkbox.LabelGap;
                LayoutSolver.RadioSize = Theme.Radio.Size;
                LayoutSolver.RadioLabelGap = Theme.Radio.LabelGap;
                LayoutSolver.ToggleTrackWidth = Theme.Toggle.TrackWidth;
                LayoutSolver.ToggleTrackHeight = Theme.Toggle.TrackHeight;
                LayoutSolver.ToggleLabelGap = Theme.Spacing.Sm;
            }

            DiagnosticsHub.MarkPhase("layout.engine");
            var constraints = LayoutConstraints.Tight(
                new Size(windowWidth, windowHeight));
            layoutEngine.Layout(rootHost.RenderedTree, constraints);

            // Components learn where layout put them: Bounds, OnBoundsChanged and ContainerQuery
            // all depend on it. The root fills the window; the rest come from one walk.
            DiagnosticsHub.MarkPhase("layout.component_bounds");
            rootHost.UpdateBounds(new Rect(0, 0, windowWidth, windowHeight));
            HitTester.ForEachComponentBounds(rootHost.RenderedTree, 0f, 0f, PublishComponentBounds);

            // The dispatcher hit-tests this tree and places menus in this window; overlays are
            // laid out after the page so their anchors have their final positions.
            DiagnosticsHub.MarkPhase("layout.overlays");
            inputDispatcher.SetRoot(rootHost.RenderedTree);
            inputDispatcher.ViewportSize = new Size(windowWidth, windowHeight);
            inputDispatcher.PixelRatio = PixelRatio;
            if (overlays.HasEntries)
            {
                overlays.Layout(new Size(windowWidth, windowHeight), PixelRatio);
            }
            DiagnosticsHub.EndPhase();
        }
    }

    private void OnFrameRequested()
    {
        // Whatever this is for doesn't wait for a slower pace.
        PaceFrames(0f);
        if (!frameRequested && !disposed && !suspended)
        {
            frameRequested = true;
            requestFrame();
        }
    }

    /// <summary>
    /// Resolves the default font path from the active theme's font family.
    /// Caches the result since font resolution involves filesystem probing.
    /// </summary>
    private string? ResolveDefaultFontPath()
    {
        if (cachedDefaultFontPath != null)
        {
            return cachedDefaultFontPath;
        }

        cachedDefaultFontPath = ResolveFontPath(Theme);
        return cachedDefaultFontPath;
    }

    /// <summary>
    /// The regular font file of <paramref name="theme"/>'s font family: a bundled font from the app's
    /// fonts directory, else a system font covering Latin. Probes the file system; callers cache it.
    /// </summary>
    internal static string? ResolveFontPath(CascadeTheme? theme)
    {
        return theme?.Typography.FontFamily is { } family ? FontFamilyResolver.RegularPath(family) : null;
    }
    /// <summary>
    /// Resolves a semibold font variant from the default font path.
    /// Used by LayoutSolver for measuring button labels and other bold text.
    /// </summary>
    private string? ResolveSemiBoldFontPath()
    {
        if (semiBoldResolved)
        {
            return cachedSemiBoldFontPath;
        }

        semiBoldResolved = true;
        string? basePath = ResolveDefaultFontPath();
        if (basePath == null)
        {
            return null;
        }

        string resolved = FontFallback.ResolveFontForWeight(basePath, FontWeight.SemiBold);
        // Only cache if we found a different (weight-specific) font
        cachedSemiBoldFontPath = resolved != basePath ? resolved : null;
        return cachedSemiBoldFontPath;
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        imageClock.Close();

        renderScheduler.FrameRequested -= OnFrameRequested;
        animationScheduler.FrameRequested -= OnFrameRequested;
        SharedScheduler.Instance.FrameRequested -= OnFrameRequested;

        overlays.CloseAll();

        if (rootHost != null)
        {
            rootHost.Unmount();
            rootHost = null;
        }

        cancelFrame();
    }
}
