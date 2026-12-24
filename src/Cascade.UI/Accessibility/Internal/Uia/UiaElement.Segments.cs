namespace Cascade.UI;

/// <summary>
/// A <see cref="SegmentedControl{T}"/> or <see cref="ToggleGroup{T}"/> for UI Automation: the control is a group with
/// the Selection pattern, and its painted parts are its children, radio buttons addressed by index.
/// </summary>
internal sealed partial class UiaElement
{
    private Dictionary<int, UiaElement>? segments;

    /// <summary>The element for one part of this control.</summary>
    internal UiaElement Segment(int position)
    {
        segments ??= [];
        if (!segments.TryGetValue(position, out UiaElement? element))
        {
            element = new UiaElement(Context, UiaElementKind.Segment, null, this, position, null, -1);
            segments[position] = element;
        }

        return element;
    }

    /// <summary>The control this part belongs to.</summary>
    private SegmentStrip Strip => SegmentStrip.Of(list!.node)!.Value;

    private int ResolveSegment(AccessibleTree tree)
    {
        int control = list!.Resolve(tree);
        return control != AccessibleTree.None && SegmentStrip.Of(list.node) is { } strip && index < strip.Count ? control : AccessibleTree.None;
    }

    private UiaFragment? NavigateSegment(int direction) => direction switch
    {
        UiaIds.NavigateDirection_Parent => list,
        UiaIds.NavigateDirection_NextSibling => index + 1 < Strip.Count ? list!.Segment(index + 1) : null,
        UiaIds.NavigateDirection_PreviousSibling => index > 0 ? list!.Segment(index - 1) : null,
        _ => null,
    };

    /// <summary>The part at a point of the window, given where the control is.</summary>
    internal UiaElement? SegmentAt(SegmentStrip strip, Point point, Rect control)
    {
        for (int at = 0; at < strip.Count; at++)
        {
            if (strip.Bounds(at, control).Contains(point))
            {
                return Segment(at);
            }
        }

        return null;
    }

    /// <summary>Chooses the part, as a click on it does, and gives the control the focus when asked.</summary>
    private void SelectSegment(bool takesFocus)
    {
        if (!IsEnabled())
        {
            throw new UiaException("The control is disabled.", UiaIds.UIA_E_ELEMENTNOTENABLED);
        }

        Input.AutomationSelectSegment(list!.node!, index, takesFocus);
    }
}
