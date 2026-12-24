namespace Cascade.UI;

/// <summary>
/// The painted parts of a <see cref="SegmentedControl{T}"/> or a <see cref="ToggleGroup{T}"/> as assistive technology
/// is told of them: a group of radio buttons, one of them chosen.
/// </summary>
internal readonly struct SegmentStrip
{
    private readonly ISegmentedControl? segmented;
    private readonly IToggleGroup? group;

    private SegmentStrip(ISegmentedControl? segmented, IToggleGroup? group)
    {
        this.segmented = segmented;
        this.group = group;
    }

    /// <summary>The parts of a node, or null when it has none of this kind.</summary>
    internal static SegmentStrip? Of(Node? node) => node switch
    {
        ISegmentedControl control => new SegmentStrip(control, null),
        IToggleGroup options => new SegmentStrip(null, options),
        _ => null,
    };

    internal int Count => segmented?.SegmentCount ?? group!.OptionCount;

    /// <summary>The one chosen, or -1.</summary>
    internal int Selected => segmented?.SelectedIndex ?? group!.SelectedIndex;

    internal bool IsDisabled => segmented?.IsControlDisabled ?? group!.IsControlDisabled;

    internal string Name(int index)
    {
        if (segmented is not null)
        {
            return segmented.GetSegmentLabel(index);
        }

        return group!.GetOptionNode(index) is { IsLayoutEmpty: false } rich
            ? AccessibilityTreeBuilder.ResolveName(rich) ?? AccessibilityTreeBuilder.TextOf(rich) ?? group.GetOptionLabel(index)
            : group.GetOptionLabel(index);
    }

    internal void Select(int index)
    {
        if (segmented is not null)
        {
            segmented.SelectIndex(index);
        }
        else
        {
            group!.SelectIndex(index);
        }
    }

    /// <summary>Where a part is, given where the control is: as it is painted.</summary>
    internal Rect Bounds(int index, Rect control)
    {
        if (group is { IsVertical: true })
        {
            const float inset = 2f;
            return new Rect(control.X + inset, control.Y + inset + (index * IToggleGroup.VerticalRowHeight), control.Width - (inset * 2f), IToggleGroup.VerticalRowHeight);
        }

        float[] widths;
        if (group is not null)
        {
            widths = SegmentLayout.ToggleWidths(group, control.Width);
        }
        else
        {
            widths = new float[Count];
            for (int at = 0; at < widths.Length; at++)
            {
                widths[at] = SegmentLayout.NaturalWidth(segmented!.GetSegmentLabel(at), SegmentLayout.SegmentedPaddingH);
            }

            SegmentLayout.ScaleToFit(widths, control.Width);
        }

        float left = control.X;
        for (int at = 0; at < index; at++)
        {
            left += widths[at];
        }

        return new Rect(left, control.Y, widths[index], control.Height);
    }
}
