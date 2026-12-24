namespace Cascade.UI;

/// <summary>
/// Holds a typed reference to a node declared in <see cref="Component.Render"/>.
/// Provides access to the referenced node after it has been mounted and laid out.
/// </summary>
/// <typeparam name="T">The type of node being referenced.</typeparam>
/// <remarks>
/// <para>
/// Declare a NodeRef as a readonly field in a component and attach it using
/// the <see cref="Node.Ref{T}"/> fluent method in Render(). The framework
/// populates the ref after the node is mounted.
/// </para>
/// <para>
/// If the referenced node is conditional and not rendered in the current
/// render pass, <see cref="WaitForMountAsync"/> waits until a future render
/// pass includes it. The ref signals each time the node is mounted, not
/// just the first time.
/// </para>
/// </remarks>
public sealed class NodeRef<T> : INodeRefInternal where T : Node
{
    private TaskCompletionSource<Rect>? waitSource;
    private readonly Lock waitLock = new();

    /// <summary>
    /// The referenced node instance. Null until the node is mounted.
    /// </summary>
    public T? Node { get; internal set; }

    /// <summary>
    /// The layout bounds of the referenced node. Valid after the node has
    /// been mounted and laid out (i.e. after <see cref="WaitForMountAsync"/>
    /// completes or when <see cref="IsMounted"/> is true): where the node is in the window now, in logical
    /// pixels, scrolled as it is. Asked for on the UI thread; empty when it isn't in the window.
    /// </summary>
    /// <remarks>Looked up when it is read, so keep it in a local rather than reading it in a loop.</remarks>
    public Rect Bounds
    {
        get => TryFind(out Rect found) ? found : bounds;
        internal set => bounds = value;
    }

    private Rect bounds;
    private bool isMounted;

    // A ref costs nothing until it is asked: the frame doesn't stamp every node that has one.
    private bool TryFind(out Rect found)
    {
        found = default;
        return Node is { } node && InputDispatcher.Active?.TryGetAbsoluteBounds(node, out found) == true;
    }

    /// <summary>
    /// True while the referenced node is laid out in the window.
    /// </summary>
    public bool IsMounted
    {
        get => isMounted || TryFind(out _);
        internal set => isMounted = value;
    }

    bool INodeRefInternal.CompleteWait()
    {
        if (!TryFind(out Rect found))
        {
            return false;
        }
        lock (waitLock)
        {
            waitSource?.TrySetResult(found);
            waitSource = null;
        }
        return true;
    }

    /// <summary>
    /// Completes the moment the referenced node is mounted and laid out.
    /// Returns immediately if the node is already mounted. Cancelled if
    /// the provided <paramref name="ct"/> is cancelled before the node mounts.
    /// </summary>
    /// <param name="ct">
    /// Cancellation token — typically <see cref="Component.LifetimeToken"/>.
    /// </param>
    /// <returns>The bounds of the mounted node.</returns>
    public Task<Rect> WaitForMountAsync(CancellationToken ct)
    {
        if (IsMounted)
        {
            return Task.FromResult(Bounds);
        }

        lock (waitLock)
        {
            waitSource ??= new TaskCompletionSource<Rect>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        NodeRefWaits.Add(this);

        ct.Register(() =>
        {
            lock (waitLock)
            {
                waitSource?.TrySetCanceled(ct);
            }
        });

        return waitSource.Task;
    }

    Node? INodeRefInternal.TargetNode => Node;

    void INodeRefInternal.SetMounted(Rect bounds)
    {
        Bounds = bounds;
        IsMounted = true;

        lock (waitLock)
        {
            if (waitSource is not null)
            {
                waitSource.TrySetResult(bounds);
                waitSource = null;
            }
        }
    }

    void INodeRefInternal.ClearMounted()
    {
        Node = default;
        IsMounted = false;
        Bounds = default;
    }
}
