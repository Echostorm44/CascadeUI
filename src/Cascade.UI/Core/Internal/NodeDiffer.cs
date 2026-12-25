using System.Diagnostics.CodeAnalysis;

namespace Cascade.UI;

/// <summary>
/// Structural comparison of node trees. Compares old vs new nodes by type
/// and key, identifying insertions, deletions, moves, and updates.
/// Produces a <see cref="DiffPlan"/> consumed by <see cref="Reconciler"/>.
/// </summary>
internal static class NodeDiffer
{
    /// <summary>
    /// Computes the diff between an old rendered tree and a new rendered tree.
    /// Returns a plan describing the minimal set of operations needed to
    /// transform the old tree into the new tree while reusing existing
    /// component instances.
    /// </summary>
    internal static DiffPlan Diff(Node? oldTree, Node newTree)
    {
        var plan = new DiffPlan();
        DiffNode(oldTree, newTree, plan, index: 0);
        return plan;
    }

    private static void DiffNode(Node? oldNode, Node newNode, DiffPlan plan, int index)
    {
        if (oldNode is null || oldNode is EmptyNodeMarker)
        {
            if (newNode is not EmptyNodeMarker)
            {
                plan.Add(new DiffOperation(DiffKind.Insert, index, null, newNode));
            }

            return;
        }

        if (newNode is EmptyNodeMarker)
        {
            plan.Add(new DiffOperation(DiffKind.Delete, index, oldNode, null));
            return;
        }

        if (!IsSameType(oldNode, newNode))
        {
            plan.Add(new DiffOperation(DiffKind.Replace, index, oldNode, newNode));
            return;
        }

        if (newNode is Component newComponent)
        {
            plan.Add(new DiffOperation(DiffKind.ReuseComponent, index, oldNode, newComponent));
            return;
        }

        plan.Add(new DiffOperation(DiffKind.Update, index, oldNode, newNode));
        DiffChildren(oldNode, newNode, plan);
    }

    private static void DiffChildren(Node oldNode, Node newNode, DiffPlan plan)
    {
        var oldChildren = GetChildren(oldNode);
        var newChildren = GetChildren(newNode);

        if (oldChildren.Count == 0 && newChildren.Count == 0)
        {
            return;
        }

        if (HasKeyedChildren(newChildren))
        {
            DiffKeyedChildren(oldChildren, newChildren, plan);
        }
        else
        {
            DiffPositionalChildren(oldChildren, newChildren, plan);
        }
    }

    private static void DiffPositionalChildren(
        IReadOnlyList<Node> oldChildren,
        IReadOnlyList<Node> newChildren,
        DiffPlan plan)
    {
        // Where one appeared or went, those after it are still the same ones: they keep the focus, and what is in them.
        int last = oldChildren.Count == newChildren.Count ? 0 : CommonTail(oldChildren, newChildren);
        int oldLength = oldChildren.Count - last;
        int newLength = newChildren.Count - last;
        int commonLength = Math.Min(oldLength, newLength);

        for (int i = 0; i < commonLength; i++)
        {
            DiffNode(oldChildren[i], newChildren[i], plan, i);
        }

        for (int i = commonLength; i < newLength; i++)
        {
            plan.Add(new DiffOperation(DiffKind.Insert, i, null, newChildren[i]));
        }

        for (int i = commonLength; i < oldLength; i++)
        {
            plan.Add(new DiffOperation(DiffKind.Delete, i, oldChildren[i], null));
        }

        for (int i = 0; i < last; i++)
        {
            DiffNode(oldChildren[oldLength + i], newChildren[newLength + i], plan, newLength + i);
        }
    }

    /// <summary>
    /// How many at the end are of the same types in both, after those that already are at the start.
    /// A component ends it: without a key it is known by its place, and that is another one.
    /// </summary>
    private static int CommonTail(IReadOnlyList<Node> oldChildren, IReadOnlyList<Node> newChildren)
    {
        int shorter = Math.Min(oldChildren.Count, newChildren.Count);
        int first = 0;
        while (first < shorter && IsSameType(oldChildren[first], newChildren[first]))
        {
            first++;
        }

        int last = 0;
        while (last < shorter - first && newChildren[^(last + 1)] is not Component && IsSameType(oldChildren[^(last + 1)], newChildren[^(last + 1)]))
        {
            last++;
        }
        return last;
    }

    private static void DiffKeyedChildren(
        IReadOnlyList<Node> oldChildren,
        IReadOnlyList<Node> newChildren,
        DiffPlan plan)
    {
        var oldKeyMap = BuildKeyMap(oldChildren);
        // Children without a key go by their order among those: one with a key beside them doesn't make them new.
        int[] oldKeyless = [.. Enumerable.Range(0, oldChildren.Count).Where(i => oldChildren[i].ReconciliationKey is null)];
        int keyless = 0;

        var matchedOldIndices = new HashSet<int>();

        for (int newIdx = 0; newIdx < newChildren.Count; newIdx++)
        {
            var newChild = newChildren[newIdx];
            var key = newChild.ReconciliationKey;

            if (key is not null && oldKeyMap.TryGetValue(key, out int oldIdx))
            {
                matchedOldIndices.Add(oldIdx);
                var oldChild = oldChildren[oldIdx];

                if (oldIdx != newIdx)
                {
                    plan.Add(new DiffOperation(DiffKind.Move, newIdx, oldChild, newChild));
                }

                // One that moved is still the same one: it keeps the focus, and what is inside it.
                DiffNode(oldChild, newChild, plan, newIdx);
            }
            else if (key is null && keyless < oldKeyless.Length && IsStill(oldKeyless[keyless], newIdx))
            {
                int place = oldKeyless[keyless++];
                matchedOldIndices.Add(place);
                DiffNode(oldChildren[place], newChild, plan, newIdx);
            }
            else
            {
                keyless += key is null ? 1 : 0;
                plan.Add(new DiffOperation(DiffKind.Insert, newIdx, null, newChild));
            }
        }

        for (int i = 0; i < oldChildren.Count; i++)
        {
            if (!matchedOldIndices.Contains(i))
            {
                plan.Add(new DiffOperation(DiffKind.Delete, i, oldChildren[i], null));
            }
        }

        // A component without a key is known by its place (Reconciler.GetComponentKey), so in another place it is another one.
        bool IsStill(int oldIdx, int newIdx) => oldIdx == newIdx || (oldChildren[oldIdx] is not Component && newChildren[newIdx] is not Component);
    }

    private static Dictionary<string, int> BuildKeyMap(IReadOnlyList<Node> children)
    {
        var map = new Dictionary<string, int>(children.Count);
        for (int i = 0; i < children.Count; i++)
        {
            var key = children[i].ReconciliationKey;
            if (key is not null)
            {
                map[key] = i;
            }
        }

        return map;
    }

    private static bool HasKeyedChildren(IReadOnlyList<Node> children)
    {
        for (int i = 0; i < children.Count; i++)
        {
            if (children[i].ReconciliationKey is not null)
            {
                return true;
            }
        }

        return false;
    }

    [SuppressMessage("Design", "CA1024:Use properties where appropriate", Justification = "Method performs work based on runtime node type.")]
    // A field's prefix and suffix that are set.
    internal static IReadOnlyList<Node> Adornments(Node prefix, Node suffix) =>
        (prefix.IsLayoutEmpty, suffix.IsLayoutEmpty) switch
        {
            (false, false) => [prefix, suffix],
            (false, true) => [prefix],
            (true, false) => [suffix],
            _ => [],
        };

    internal static IReadOnlyList<Node> GetChildren(Node node)
    {
        return node switch
        {
            Row row => row.Children,
            Column col => col.Children,
            Stack stack => stack.Children,
            Grid grid => grid.Children,
            Center center => [center.Child],
            ScrollView scroll => scroll.PullToRefreshIndicator is { IsLayoutEmpty: false } indicator ? [scroll.Content, indicator] : [scroll.Content],
            SplitView split => [split.First, split.Second],
            Badge badge => [badge.Child],
            AnimatePresence ap => [ap.Child],
            Card card => [card.Content, card.Header, card.Footer, card.Media],
            Expander exp => [exp.HeaderNode, exp.Content],
            Accordion acc => acc.Sections,
            FormValidator fv => [fv.Content],
            KeyHandler kh => [kh.Content],
            StatusBar sb => [sb.Left, sb.Center, sb.Right],
            IRadioGroup rg => [rg.Content],
            IRadioButton rb when !rb.NodeLabel.IsLayoutEmpty => [rb.NodeLabel],
            IToggleGroup tg => SegmentLayout.ToggleOptionNodes(tg),
            ToolBar tb => tb.CustomNodes,
            Markdown md => [md.Tree],
            NavigationBar navBar => [navBar.Tree],
            NavItem navItem => [navItem.Content],
            IListViewNode { Detail: { } detail } => [detail],
            Image picture when !picture.PlaceholderNode.IsLayoutEmpty || !picture.ErrorNode.IsLayoutEmpty => Adornments(picture.PlaceholderNode, picture.ErrorNode),
            QrCode { HasLogo: true, LogoNode.IsLayoutEmpty: false } qrLogo => [qrLogo.LogoNode],
            TextInput adorned when !adorned.PrefixNode.IsLayoutEmpty || !adorned.SuffixNode.IsLayoutEmpty => Adornments(adorned.PrefixNode, adorned.SuffixNode),
            INumberInput number when !number.PrefixContent.IsLayoutEmpty || !number.SuffixContent.IsLayoutEmpty => Adornments(number.PrefixContent, number.SuffixContent),
            TextArea area when !area.PrefixNode.IsLayoutEmpty || !area.SuffixNode.IsLayoutEmpty => Adornments(area.PrefixNode, area.SuffixNode),
            // Only the incoming page is a live, reconcilable child — it must be
            // mounted/rendered during the transition so it paints (not just at
            // completion). The outgoing tree is a frozen snapshot painted with a
            // transform; it is not reconciled.
            NavigationTransitionHost nth when nth.IncomingPage is not null => [nth.IncomingPage],
            Component comp when comp.RenderedTree is not null => [comp.RenderedTree],
            _ => []
        };
    }

    private static bool IsSameType(Node old, Node @new)
    {
        if (old.GetType() != @new.GetType())
        {
            return false;
        }

        if (old.ReconciliationKey is not null || @new.ReconciliationKey is not null)
        {
            return old.ReconciliationKey == @new.ReconciliationKey;
        }

        return true;
    }

    /// <summary>
    /// Marker interface for identifying Node.Empty instances during diffing.
    /// </summary>
    internal interface EmptyNodeMarker;
}

/// <summary>
/// The kind of diff operation to apply during reconciliation.
/// </summary>
internal enum DiffKind
{
    /// <summary>A new node needs to be inserted at this position.</summary>
    Insert,

    /// <summary>An existing node needs to be removed from this position.</summary>
    Delete,

    /// <summary>A keyed node moved from one position to another.</summary>
    Move,

    /// <summary>A node of the same type exists and its properties should be updated.</summary>
    Update,

    /// <summary>A node of a different type replaced the old node. Unmount old, mount new.</summary>
    Replace,

    /// <summary>An existing Component instance should be reused (same type and key match).</summary>
    ReuseComponent
}

/// <summary>
/// A single diff operation describing one change between old and new trees.
/// </summary>
internal readonly record struct DiffOperation(
    DiffKind Kind,
    int Index,
    Node? OldNode,
    Node? NewNode);

/// <summary>
/// An ordered list of diff operations that describes how to transform
/// an old node tree into a new one.
/// </summary>
internal sealed class DiffPlan
{
    private readonly List<DiffOperation> operations = [];

    internal void Add(DiffOperation op)
    {
        operations.Add(op);
    }

    internal IReadOnlyList<DiffOperation> Operations => operations;

    internal int Count => operations.Count;

    internal bool HasChanges => operations.Count > 0;
}
