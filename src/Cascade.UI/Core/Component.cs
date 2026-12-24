namespace Cascade.UI;

/// <summary>
/// Base class for stateful UI components. Subclasses declare reactive fields,
/// override <see cref="Render"/> to produce the visual tree, and optionally
/// override lifecycle hooks for mount/unmount behavior.
/// </summary>
/// <remarks>
/// <para>
/// Fields in a Component subclass are reactive by default when they are
/// non-readonly, read inside Render(), and written anywhere in the class.
/// The source generator infers reactivity automatically. The readonly keyword
/// opts a field out of reactivity — see <see cref="ReadonlySemantics"/>.
/// </para>
/// <para>
/// Render() must be pure — no side effects, no signal writes. Writing a
/// reactive field inside Render() is a compile error (CS-CASCADE-001).
/// </para>
/// </remarks>
public abstract class Component : Node, IDisposable
{
    private readonly LifetimeToken lifetime = new();
    private Rect bounds;

    // ── Rendering ─────────────────────────────────────────────────────

    /// <summary>
    /// Produces the visual tree for this component. Called on first mount
    /// and whenever any reactive field read during the previous render changes.
    /// Must be pure — no side effects, no signal writes.
    /// </summary>
    protected abstract Node Render();

    // ── Lifecycle hooks ───────────────────────────────────────────────

    /// <summary>
    /// Called once after the first render and layout. Bounds are valid,
    /// child nodes are in the tree, and <see cref="NodeRef{T}"/> instances
    /// are populated.
    /// </summary>
    /// <returns>
    /// A task that the framework awaits and tracks for cancellation via
    /// <see cref="LifetimeToken"/>. Return <see cref="Task.CompletedTask"/>
    /// if no async work is needed.
    /// </returns>
    protected virtual Task OnMounted()
    {
        return Task.CompletedTask;
    }

    /// <summary>
    /// Called once when the component is removed from the visual tree
    /// (or after its AnimatePresence exit animation completes).
    /// <see cref="LifetimeToken"/> is already cancelled when this runs.
    /// </summary>
    protected virtual void OnUnmounted()
    {
    }

    /// <summary>
    /// Called on first mount AND whenever this page becomes the top of a
    /// navigation stack again (e.g., after a pop). Use this to refresh data
    /// that may have changed while the page was covered.
    /// </summary>
    /// <remarks>
    /// Unlike <see cref="OnMounted"/>, which fires only on first mount,
    /// OnAppearing fires every time the page becomes visible — including
    /// the first time. For non-navigated components, it behaves identically
    /// to OnMounted.
    /// </remarks>
    protected virtual void OnAppearing()
    {
    }

    /// <summary>
    /// Called once, when layout has given this component its first bounds. They are not known yet
    /// in <see cref="OnMounted"/> or the first <see cref="Render"/>, so a component that adapts to
    /// its size decides here how it begins, and calls <see cref="Invalidate"/> if that is different
    /// from what it rendered. Later changes come to <see cref="OnBoundsChanged"/>.
    /// </summary>
    /// <param name="bounds">The component's first bounds.</param>
    protected virtual void OnFirstBounds(Rect bounds)
    {
    }

    /// <summary>
    /// Called whenever this component's layout bounds change after the first ones, which come to
    /// <see cref="OnFirstBounds"/>.
    /// </summary>
    /// <param name="previousBounds">The bounds before the change.</param>
    /// <param name="currentBounds">The new bounds after the change.</param>
    protected virtual void OnBoundsChanged(Rect previousBounds, Rect currentBounds)
    {
    }

    // ── Layout ────────────────────────────────────────────────────────

    /// <summary>
    /// This component's current layout bounds. Valid after <see cref="OnMounted"/>
    /// has been called.
    /// </summary>
    protected Rect Bounds => bounds;

    // ── Lifetime ──────────────────────────────────────────────────────

    /// <summary>
    /// Cancelled the moment the component begins unmounting — before
    /// <see cref="OnUnmounted"/> is called. Pass this to every async
    /// operation started in <see cref="OnMounted"/>: animations,
    /// database queries, HTTP requests — anything that should stop
    /// when the component leaves the tree.
    /// </summary>
    protected CancellationToken LifetimeToken => lifetime.Token;

    // ── Convenience helpers ───────────────────────────────────────────

    /// <summary>
    /// Creates a page container with a navigation bar. Pages declare their
    /// title, trailing actions, and bar style via this factory. The Navigator
    /// renders the bar, manages the back button, and transitions titles
    /// between pages automatically.
    /// </summary>
    /// <param name="title">Text shown in the navigation bar. Reactive.</param>
    /// <param name="content">The page's content node.</param>
    /// <param name="trailingBar">Optional action buttons on the right side of the bar.</param>
    /// <param name="largeTitle">When true, title starts large and collapses on scroll.</param>
    /// <param name="barStyle">Navigation bar appearance: Default, Transparent, or Hidden.</param>
    protected static Node Page(
        string title,
        Node content,
        IReadOnlyList<Node>? trailingBar = null,
        bool largeTitle = false,
        NavigationBarStyle barStyle = NavigationBarStyle.Default)
    {
        return new PageHost
        {
            Title = title,
            Content = content,
            TrailingBar = trailingBar ?? [],
            LargeTitle = largeTitle,
            BarStyle = barStyle,
        };
    }

    /// <summary>
    /// Awaits all tasks concurrently, propagating cancellation cleanly.
    /// A convenience wrapper around <see cref="Task.WhenAll(Task[])"/>
    /// that respects the component lifetime.
    /// </summary>
    protected static async Task Parallel(CancellationToken ct, params Task[] tasks)
    {
        ct.ThrowIfCancellationRequested();
        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    /// <summary>
    /// A convenience delay that respects the provided cancellation token.
    /// Use in <see cref="OnMounted"/> for staggered animations.
    /// </summary>
    /// <param name="duration">The delay duration.</param>
    /// <param name="ct">
    /// Cancellation token — typically <see cref="LifetimeToken"/>.
    /// </param>
    protected static Task Delay(Duration duration, CancellationToken ct)
    {
        return Task.Delay(duration.ToTimeSpan(), ct);
    }

    // ── Overlays ──────────────────────────────────────────────────────

    /// <summary>
    /// The dialog, bottom sheet or popover this component is rendered in. Close it with
    /// <c>DialogContext.Close(value)</c> (the awaiting <c>ShowAsync</c> call receives
    /// <c>value</c>) or <c>DialogContext.Close()</c> (it receives null). Outside an overlay
    /// the context is not open and <c>Close</c> throws.
    /// </summary>
    protected DialogContext DialogContext => OverlayEntry?.Context ?? DialogContext.None;

    /// <summary>
    /// The overlay this component belongs to: set on an overlay's chrome before it mounts and
    /// inherited by every component mounted under it (see <see cref="ComponentHost"/>).
    /// </summary>
    internal OverlayEntry? OverlayEntry { get; set; }

    // ── Internal framework hooks ──────────────────────────────────────

    /// <summary>
    /// Action that marks this component's host as dirty, triggering a re-render
    /// on the next frame. Set by <see cref="ComponentHost"/> during mounting.
    /// </summary>
    internal Action? InvalidateCallback { get; set; }

    /// <summary>
    /// Notifies the framework that this component's state has changed and a
    /// re-render is needed. Call this in event handlers after modifying fields:
    /// <code>
    /// new Button("Click", () => { count++; Invalidate(); })
    /// </code>
    /// Two-way <see cref="Bindable{T}"/> bindings created with <c>Bind()</c>
    /// re-render automatically (their setter invalidates for you). A plain field
    /// write in a handler does not — call <see cref="Invalidate"/> after it, as
    /// every example in this repository does.
    /// </summary>
    protected void Invalidate()
    {
        InvalidateCallback?.Invoke();
    }

    /// <summary>
    /// Creates a two-way <see cref="Bindable{T}"/> for a control's <c>value:</c> parameter.
    /// Pass the field's current value and a setter; the setter runs and then the component
    /// re-renders automatically:
    /// <code>
    /// new TextInput(Bind(name, v => name = v))
    /// </code>
    /// </summary>
    protected Bindable<T> Bind<T>(T value, Action<T> setter)
    {
        ArgumentNullException.ThrowIfNull(setter);
        return new Bindable<T>(value, v => { setter(v); Invalidate(); });
    }

    /// <summary>
    /// Invokes the <see cref="Render"/> method. Called by <see cref="ComponentHost"/>.
    /// </summary>
    internal Node InvokeRender()
    {
        return Render();
    }

    /// <summary>
    /// Invokes the <see cref="OnMounted"/> hook. Called by <see cref="ComponentHost"/>.
    /// </summary>
    internal Task InvokeOnMounted()
    {
        OnAppearing();
        return OnMounted();
    }

    /// <summary>
    /// Invokes the <see cref="OnUnmounted"/> hook. Called by <see cref="ComponentHost"/>.
    /// </summary>
    internal void InvokeOnUnmounted()
    {
        OnUnmounted();
    }

    /// <summary>
    /// Invokes the <see cref="OnAppearing"/> hook directly. Called by
    /// <see cref="Navigator"/> when a page becomes the top of the stack
    /// after a pop (back-navigation).
    /// </summary>
    internal void InvokeOnAppearing()
    {
        OnAppearing();
    }

    /// <summary>
    /// Invokes the <see cref="OnBoundsChanged"/> hook. Called by <see cref="ComponentHost"/>.
    /// </summary>
    internal void InvokeOnBoundsChanged(Rect previousBounds, Rect currentBounds)
    {
        OnBoundsChanged(previousBounds, currentBounds);
    }

    /// <summary>
    /// Invokes the <see cref="OnFirstBounds"/> hook. Called by <c>ComponentHost</c>.
    /// </summary>
    internal void InvokeOnFirstBounds(Rect bounds)
    {
        OnFirstBounds(bounds);
    }

    /// <summary>
    /// Cancels the <see cref="LifetimeToken"/>. Called by <see cref="ComponentHost"/>
    /// before <see cref="OnUnmounted"/> during the unmount sequence.
    /// </summary>
    internal void CancelLifetime()
    {
        lifetime.Cancel();
    }

    /// <summary>
    /// Gets the current bounds. Used by <see cref="ComponentHost"/>.
    /// </summary>
    internal Rect GetBounds()
    {
        return bounds;
    }

    /// <summary>
    /// Sets the current bounds. Used by <see cref="ComponentHost"/>
    /// after layout computes the position.
    /// </summary>
    internal void SetBounds(Rect value)
    {
        bounds = value;
    }

    /// <summary>
    /// The host that mounted this component, while it is mounted. The frame publishes each
    /// component's laid-out bounds through it. A stand-in (see <see cref="StandsInFor"/>) reports
    /// the live instance's host.
    /// </summary>
    internal ComponentHost? Host
    {
        get => standsInFor?.Host ?? host;
        set => host = value;
    }

    private ComponentHost? host;
    private Component? standsInFor;
    private Node? renderedTree;

    /// <summary>
    /// When a parent re-renders it builds a new instance of each child component, but the child
    /// that is already mounted - with its state - is the one that lives on. The new instance stays
    /// in the parent's tree, carrying the parent's fresh modifiers, and stands in for the live one:
    /// its <see cref="RenderedTree"/> and <see cref="Host"/> are the live instance's, so layout,
    /// paint, hit testing and bounds reach the real content. Without this a nested component
    /// rendered nothing after its parent's first re-render.
    /// </summary>
    internal Component? StandsInFor
    {
        get => standsInFor;
        set => standsInFor = ReferenceEquals(value, this) ? null : value?.standsInFor ?? value;
    }

    /// <summary>
    /// Called on the live instance when its parent re-renders, with the new instance the parent
    /// built: the live one takes the new one's inputs (its readonly fields set from constructor
    /// parameters, copied by generated code, see <see cref="ComponentInputs"/>), so it does not keep
    /// rendering what its first instance was built with.
    /// </summary>
    internal virtual void AdoptInputsFrom(Component newer)
    {
        ComponentInputs.Adopt(this, newer);
    }

    /// <summary>
    /// Called by <see cref="ComponentHost"/> whenever layout gives this component new bounds,
    /// the first time included. For framework components whose output depends on their own
    /// size, such as <see cref="ContainerQuery"/>.
    /// </summary>
    internal virtual void OnLayoutBoundsUpdated(Rect current)
    {
    }

    /// <summary>
    /// The rendered node tree for this component, set by <see cref="ComponentHost"/>
    /// after each render pass. Used by the layout solver to measure through
    /// Component nodes in the tree.
    /// </summary>
    internal Node? RenderedTree
    {
        get => standsInFor is { } live ? live.RenderedTree : renderedTree;
        set => renderedTree = value;
    }

    // ── Disposal ──────────────────────────────────────────────────────

    /// <summary>
    /// Releases the resources used by this component. Called by the
    /// framework after <see cref="OnUnmounted"/> completes. Application
    /// code should not call this directly — the framework manages
    /// component disposal through the tree lifecycle.
    /// </summary>
    /// <param name="disposing">
    /// True when called from <see cref="Dispose()"/>, false from a finalizer.
    /// </param>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            lifetime.Dispose();
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }
}
