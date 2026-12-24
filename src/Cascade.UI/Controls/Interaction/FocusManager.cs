using System.Collections.Generic;

namespace Cascade.UI;

/// <summary>
/// Tracks the currently focused node and provides programmatic focus traversal.
/// </summary>
public static class FocusManager
{
    private static readonly object focusLock = new();
    private static readonly List<WeakReference<Node>> focusableNodes = new();
    private static long registrationCounter;
    private static Node? focusedElement;

    /// <summary>
    /// True when the most recent focus change was caused by keyboard navigation (Tab/Shift+Tab).
    /// Used by the animation system to show focus rings only for keyboard users.
    /// </summary>
    public static bool LastFocusWasKeyboard { get; internal set; }

    /// <summary>The node that currently holds focus, or null when nothing is focused.</summary>
    public static Node? FocusedElement
    {
        get
        {
            lock (focusLock)
            {
                return focusedElement;
            }
        }
    }

    /// <summary>
    /// Whether what has the focus takes letters: a text field of any kind, a number, a cell being edited. An app whose
    /// shortcuts are keys that type (Space, a letter), or keys that edit text (Ctrl+Z), leaves them alone meanwhile.
    /// </summary>
    public static bool IsTyping => InputDispatcher.IsCaretActive || FocusedElement is INumberInput or IComboboxNode;

    /// <summary>Goes up whenever the focus goes to another node, and not when a new view takes the place of the focused one.</summary>
    internal static int Moves { get; private set; }

    // The first AutoFocus / InitialFocus target laid out this frame; focused after layout.
    private static Node? pendingMountFocus;
    private static INodeRefInternal? pendingMountFocusRef;

    /// <summary>
    /// Called by layout for a node whose focus data asks for focus on mount (AutoFocus, or a focus
    /// trap's InitialFocus). Layout only visits nodes in the live tree, so a node from a render the
    /// reconciler discarded never takes focus. The first request in document order wins.
    /// </summary>
    internal static void NoteMountFocus(Node node, FocusNodeData data)
    {
        data.MountFocusApplied = true;
        if (pendingMountFocus is not null || pendingMountFocusRef is not null)
        {
            return;
        }
        if (data.InitialFocus is { } target)
        {
            pendingMountFocusRef = target;
        }
        else
        {
            pendingMountFocus = node;
        }
    }

    /// <summary>Focuses the node <see cref="NoteMountFocus"/> recorded during layout. Returns true if focus moved.</summary>
    internal static bool ApplyMountFocus()
    {
        Node? target = pendingMountFocus ?? pendingMountFocusRef?.TargetNode;
        pendingMountFocus = null;
        pendingMountFocusRef = null;
        if (target is null || ReferenceEquals(FocusedElement, target))
        {
            return false;
        }
        RequestFocus(target);
        return true;
    }

    /// <summary>Requests focus for the specified node.</summary>
    public static void RequestFocus(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);

        Node? previous;
        lock (focusLock)
        {
            previous = focusedElement;
            focusedElement = node;
            Moves += ReferenceEquals(previous, node) ? 0 : 1;
            RegisterFocusableUnsafe(node);
        }

        // Asked for by a key, the ring shows where focus went; after a click the user knows.
        LastFocusWasKeyboard = InputDispatcher.IsHandlingKey;

        NotifyFocusChanged(previous, false);
        if (!ReferenceEquals(previous, node))
        {
            NotifyFocusChanged(node, true);
            InputDispatcher.NotifyFocusMoved(previous, node);
        }
    }

    /// <summary>Clears focus, notifying the previously focused node if necessary.</summary>
    public static void ClearFocus()
    {
        Node? previous;
        lock (focusLock)
        {
            previous = focusedElement;
            focusedElement = null;
            Moves++;
        }

        NotifyFocusChanged(previous, false);
        if (previous is not null)
        {
            InputDispatcher.NotifyFocusMoved(previous, null);
        }
    }

    /// <summary>
    /// Moves focus in the specified direction. Returns true when a new node is focused.
    /// </summary>
    public static bool MoveFocus(FocusDirection direction)
    {
        Node? target;

        lock (focusLock)
        {
            var ordered = GetOrderedFocusableNodesUnsafe();
            if (ordered.Count == 0)
            {
                return false;
            }

            var current = focusedElement;
            target = direction switch
            {
                FocusDirection.Previous or FocusDirection.Up or FocusDirection.Left
                    => GetPreviousNode(ordered, current),
                _ => GetNextNode(ordered, current)
            };
        }

        if (target is null)
        {
            return false;
        }

        LastFocusWasKeyboard = true;
        RequestFocusInternal(target);
        return true;
    }

    internal static void RegisterFocusable(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);

        lock (focusLock)
        {
            RegisterFocusableUnsafe(node);
        }
    }

    /// <summary>
    /// Internal focus request that does not reset <see cref="LastFocusWasKeyboard"/>.
    /// Used by <see cref="MoveFocus"/> which sets the flag before calling this.
    /// </summary>
    private static void RequestFocusInternal(Node node)
    {
        Node? previous;
        lock (focusLock)
        {
            previous = focusedElement;
            focusedElement = node;
            Moves += ReferenceEquals(previous, node) ? 0 : 1;
            RegisterFocusableUnsafe(node);
        }

        NotifyFocusChanged(previous, false);
        if (!ReferenceEquals(previous, node))
        {
            NotifyFocusChanged(node, true);
        }
    }

    internal static void Reset()
    {
        lock (focusLock)
        {
            focusedElement = null;
            Moves++;
            focusableNodes.Clear();
            registrationCounter = 0;
        }
    }

    /// <summary>
    /// Called by the reconciler when a node instance is replaced by a new instance
    /// of the same type at the same tree position. Transfers focus and focusable
    /// registration from the old node to the replacement so that focus survives
    /// tree rebuilds triggered by <see cref="Component.Invalidate"/>.
    /// </summary>
    internal static void NotifyNodeReplaced(Node oldNode, Node replacement)
    {
        lock (focusLock)
        {
            if (ReferenceEquals(focusedElement, oldNode))
            {
                focusedElement = replacement;
            }

            if (oldNode.LayoutData.FocusData is not { } before)
            {
                return; // it was never one of them
            }

            // What the new view says of the node counts; it keeps its place in the order.
            if (replacement.LayoutData.FocusData is { } now && !ReferenceEquals(now, before))
            {
                now.RegistrationOrder = before.RegistrationOrder;
                now.MountFocusApplied |= before.MountFocusApplied;
            }
            else
            {
                replacement.LayoutData.FocusData = before;
            }
            focusableNodes.RemoveAll(reference => reference.TryGetTarget(out var target) && ReferenceEquals(target, replacement));
            int place = focusableNodes.FindIndex(reference => reference.TryGetTarget(out var target) && ReferenceEquals(target, oldNode));
            if (place >= 0)
            {
                focusableNodes[place] = new WeakReference<Node>(replacement);
            }
        }
    }

    private static void RegisterFocusableUnsafe(Node node)
    {
        CleanupUnsafe();

        foreach (var reference in focusableNodes)
        {
            if (reference.TryGetTarget(out var existing) && ReferenceEquals(existing, node))
            {
                EnsureFocusData(node).RegistrationOrder = ++registrationCounter;
                return;
            }
        }

        focusableNodes.Add(new WeakReference<Node>(node));
        EnsureFocusData(node).RegistrationOrder = ++registrationCounter;
    }

    private static void CleanupUnsafe()
    {
        focusableNodes.RemoveAll(reference => !reference.TryGetTarget(out _));
    }

    private static List<Node> GetOrderedFocusableNodesUnsafe()
    {
        CleanupUnsafe();

        var result = new List<Node>();
        foreach (var reference in focusableNodes)
        {
            if (!reference.TryGetTarget(out var node))
            {
                continue;
            }

            var data = node.LayoutData.FocusData;
            if (data is null || !data.IsFocusable)
            {
                continue;
            }

            result.Add(node);
        }

        result.Sort(CompareFocusOrder);
        return result;
    }

    private static int CompareFocusOrder(Node left, Node right)
    {
        var leftData = left.LayoutData.FocusData;
        var rightData = right.LayoutData.FocusData;

        var leftValue = leftData?.TabIndexValue ?? TabIndex.Natural.Value;
        var rightValue = rightData?.TabIndexValue ?? TabIndex.Natural.Value;

        var leftPriority = leftValue > 0 ? 0 : 1;
        var rightPriority = rightValue > 0 ? 0 : 1;

        if (leftPriority != rightPriority)
        {
            return leftPriority.CompareTo(rightPriority);
        }

        if (leftValue != rightValue)
        {
            return leftValue.CompareTo(rightValue);
        }

        var leftOrder = leftData?.RegistrationOrder ?? 0;
        var rightOrder = rightData?.RegistrationOrder ?? 0;
        return leftOrder.CompareTo(rightOrder);
    }

    private static Node? GetNextNode(IReadOnlyList<Node> nodes, Node? current)
    {
        if (nodes.Count == 0)
        {
            return null;
        }

        if (current is null)
        {
            return nodes[0];
        }

        var index = IndexOf(nodes, current);
        if (index < 0)
        {
            return nodes[0];
        }

        if (nodes.Count == 1)
        {
            return nodes[0];
        }

        var nextIndex = (index + 1) % nodes.Count;
        return nodes[nextIndex];
    }

    private static Node? GetPreviousNode(IReadOnlyList<Node> nodes, Node? current)
    {
        if (nodes.Count == 0)
        {
            return null;
        }

        if (nodes.Count == 1)
        {
            return nodes[0];
        }

        if (current is null)
        {
            return nodes[^1];
        }

        var index = IndexOf(nodes, current);
        if (index < 0)
        {
            return nodes[^1];
        }

        var previousIndex = (index - 1 + nodes.Count) % nodes.Count;
        return nodes[previousIndex];
    }

    private static int IndexOf(IReadOnlyList<Node> nodes, Node target)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            if (ReferenceEquals(nodes[i], target))
            {
                return i;
            }
        }

        return -1;
    }

    private static void NotifyFocusChanged(Node? node, bool isFocused)
    {
        if (node is null)
        {
            return;
        }

        var data = node.LayoutData.FocusData;
        data?.FocusChanged?.Invoke(isFocused);
    }

    private static FocusNodeData EnsureFocusData(Node node)
    {
        node.LayoutData.FocusData ??= new FocusNodeData();
        return node.LayoutData.FocusData;
    }
}

/// <summary>
/// Represents a tab-order value for focus traversal.
/// </summary>
public readonly record struct TabIndex
{
    /// <summary>The numeric tab order value.</summary>
    public int Value { get; }

    /// <summary>Creates a tab index with the specified order value.</summary>
    public TabIndex(int value)
    {
        Value = value;
    }

    /// <summary>Removes the node from the tab order entirely.</summary>
    public static TabIndex Skip { get; } = new(-1);

    /// <summary>Default tab order following document order.</summary>
    public static TabIndex Natural { get; } = new(0);

    /// <summary>Implicit conversion from int for convenient inline usage.</summary>
#pragma warning disable CA2225
    public static implicit operator TabIndex(int value)
#pragma warning restore CA2225
    {
        return new TabIndex(value);
    }
}

/// <summary>
/// A binding between a keyboard shortcut and an action handler. <paramref name="AllowRepeat"/>:
/// whether holding the keys fires it repeatedly (auto-repeat). A key-down that fires a binding
/// does not also type its character into a focused text field.
/// </summary>
public record KeyBinding(Hotkey Hotkey, Action Handler, bool When = true, bool AllowRepeat = true);

/// <summary>
/// A layout-transparent wrapper that captures keyboard shortcuts. Shortcuts fire
/// when focus is anywhere within the wrapped content — the innermost matching handler wins —
/// or, when nothing has focus, from any handler in document order.
/// </summary>
public sealed class KeyHandler : Node
{
    public KeyHandler(Node content, params KeyBinding[] bindings)
    {
        Content = content;
        Bindings = bindings;
    }

    /// <summary>The wrapped content node that scopes the keyboard shortcuts.</summary>
    public Node Content { get; }

    /// <summary>The keyboard shortcut bindings active within this scope.</summary>
    public IReadOnlyList<KeyBinding> Bindings { get; }

    /// <summary>
    /// Raw key-down in this scope, before <see cref="Bindings"/>. Return true to consume the key
    /// (its character is then not typed into a focused text field).
    /// </summary>
    public Func<KeyEvent, bool>? KeyDown { get; init; }

    /// <summary>Key-up in this scope. Every handler in scope sees it.</summary>
    public Action<KeyEvent>? KeyUp { get; init; }
}

/// <summary>
/// Extension methods for focus management on any <see cref="Node"/>.
/// </summary>
public static class FocusExtensions
{
    /// <summary>Sets the tab order for this node in focus traversal.</summary>
    public static T TabIndex<T>(this T node, TabIndex index) where T : Node
    {
        ArgumentNullException.ThrowIfNull(node);
        var data = EnsureFocusData(node);
        data.TabIndexValue = index.Value;
        FocusManager.RegisterFocusable(node);
        return node;
    }

    /// <summary>Automatically focuses this node when it is mounted.</summary>
    public static T AutoFocus<T>(this T node, bool autoFocus = true) where T : Node
    {
        ArgumentNullException.ThrowIfNull(node);
        var data = EnsureFocusData(node);
        data.AutoFocus = autoFocus;
        if (autoFocus)
        {
            FocusManager.RegisterFocusable(node);
        }

        return node;
    }

    /// <summary>
    /// Traps keyboard focus within this node's subtree. While focus is inside it, Tab and
    /// Shift+Tab cycle through the subtree's tab stops (wrapping at the ends) rather than
    /// escaping to the rest of the page; with nested traps the innermost one applies.
    /// </summary>
    /// <remarks>
    /// The trap constrains Tab once focus is inside; it does not pull focus in. Pair it with
    /// <see cref="InitialFocus{T, TRef}"/> (or <see cref="AutoFocus{T}"/> on a child) to move
    /// focus in when the node mounts. A pointer press outside the trap still moves focus there,
    /// and <see cref="FocusManager.MoveFocus"/> (registration order) ignores it. Dialogs, sheets
    /// and popovers trap focus on their own and do not need this modifier.
    /// </remarks>
    public static T FocusTrap<T>(this T node, bool trap = true) where T : Node
    {
        ArgumentNullException.ThrowIfNull(node);
        var data = EnsureFocusData(node);
        data.FocusTrap = trap;
        return node;
    }

    /// <summary>Sets the element that receives focus when a focus trap activates.</summary>
    public static T InitialFocus<T, TRef>(this T node, NodeRef<TRef> initialFocus)
        where T : Node
        where TRef : Node
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(initialFocus);

        var data = EnsureFocusData(node);
        data.InitialFocus = initialFocus;
        return node;
    }

    /// <summary>
    /// Marks the node as focusable with an optional tab index override. One with an <c>OnTap</c> handler is then a
    /// button to the keyboard and to screen readers: Enter and Space tap it, and a ring shows when it has focus.
    /// </summary>
    public static T Focusable<T>(this T node, TabIndex? index = null) where T : Node
    {
        ArgumentNullException.ThrowIfNull(node);
        var data = EnsureFocusData(node);
        var resolvedIndex = index ?? global::Cascade.UI.TabIndex.Natural;
        data.TabIndexValue = resolvedIndex.Value;
        FocusManager.RegisterFocusable(node);
        return node;
    }

    /// <summary>Controls visibility of the focus ring for this node.</summary>
    public static T FocusRing<T>(this T node, bool visible = true) where T : Node
    {
        ArgumentNullException.ThrowIfNull(node);
        var data = EnsureFocusData(node);
        data.FocusRingVisible = visible;
        return node;
    }

    /// <summary>Registers a callback invoked whenever this node's focus state changes.</summary>
    public static T OnFocusChanged<T>(this T node, Action<bool> callback) where T : Node
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(callback);

        var data = EnsureFocusData(node);
        data.FocusChanged = callback;
        FocusManager.RegisterFocusable(node);
        return node;
    }

    private static FocusNodeData EnsureFocusData(Node node)
    {
        node.LayoutData.FocusData ??= new FocusNodeData();
        return node.LayoutData.FocusData;
    }
}

internal sealed class FocusNodeData
{
    internal int TabIndexValue = global::Cascade.UI.TabIndex.Natural.Value;
    internal long RegistrationOrder;
    internal bool AutoFocus;

    /// <summary>AutoFocus / InitialFocus already applied for this node (carried across re-renders).</summary>
    internal bool MountFocusApplied;
    internal bool FocusTrap;
    internal bool FocusRingVisible = true;
    internal INodeRefInternal? InitialFocus;
    internal Action<bool>? FocusChanged;

    internal bool IsFocusable => TabIndexValue != global::Cascade.UI.TabIndex.Skip.Value;
}
