#pragma warning disable CA2000, CA1812

using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Cascade.UI.Tests.Accessibility;

/// <summary>
/// The parts of a <see cref="SegmentedControl{T}"/> and a <see cref="ToggleGroup{T}"/> through Windows UI Automation:
/// radio buttons in a group, with their names, which one is chosen, and where they are.
/// </summary>
[NotInParallel(["FocusManager", "Dialog", "ContextMenu", "AccessibilityBridge"])]
public class UiaSegmentTests
{
    private sealed class FakeHost : IUiaHost
    {
        public nint Handle => 0;

        public UiaRect ToScreen(Rect logical)
        {
            return new UiaRect { Left = 100 + (logical.X * 2), Top = 50 + (logical.Y * 2), Width = logical.Width * 2, Height = logical.Height * 2 };
        }

        public Point FromScreen(double x, double y)
        {
            return new Point((float)((x - 100) / 2), (float)((y - 50) / 2));
        }
    }

    private sealed class StripsView : Component
    {
        internal static string Shown = "songs";
        internal static int Side;
        internal static int Size;

        protected override Node Render()
        {
            return new Column(spacing: 0, crossAxisAlignment: CrossAxisAlignment.Start, children:
            [
                new SegmentedControl<string>(Bind(Shown, value => { Shown = value; Invalidate(); }), [new("songs", "Songs"), new("albums", "Albums"), new("artists", "All the artists")])
                    .AccessibleLabel("Show"),
                new ToggleGroup<int>(Bind(Side, value => { Side = value; Invalidate(); }), [new(0, "Left"), new(1, new Label("Right"))], "Side"),
                new ToggleGroup<int>(Bind(Size, _ => { }), [new(0, "Small"), new(1, "Large")]).Orientation(Orientation.Vertical).Disabled(),
            ]);
        }
    }

    /// <summary>The orchestrator with the bridge registered as App registers it, so re-renders reach the elements.</summary>
    private sealed class Mounted : IDisposable
    {
        internal Mounted(FrameOrchestrator orch)
        {
            Orch = orch;
            var bridge = new UiaProvider();
            Uia = new UiaContext(new FakeHost(), () => orch.RootHost?.RenderedTree, () => orch.Input, () => new Size(800, 400));
            bridge.Attach(Uia);
            AccessibilityTreeBuilder.SetPlatformBridge(bridge);
        }

        internal FrameOrchestrator Orch { get; }

        internal UiaContext Uia { get; }

        public void Dispose()
        {
            AccessibilityTreeBuilder.SetPlatformBridge(null);
            Orch.Dispose();
        }
    }

    private static (Mounted Orch, UiaContext Uia) Mount()
    {
        (StripsView.Shown, StripsView.Side, StripsView.Size) = ("songs", 0, 0);
        FocusManager.Reset();
        var orch = new FrameOrchestrator(() => { }, () => { });
        orch.MountRoot<StripsView>(800, 400);
        orch.Tick();
        var mounted = new Mounted(orch);
        return (mounted, mounted.Uia);
    }

    private static void Frame(Mounted orch, UiaContext uia)
    {
        orch.Orch.Tick();
        uia.Invalidate();
    }

    private static List<UiaElement> Children(UiaFragment element)
    {
        var result = new List<UiaElement>();
        for (var child = element.Navigate(UiaIds.NavigateDirection_FirstChild); child is not null; child = child.Navigate(UiaIds.NavigateDirection_NextSibling))
        {
            result.Add((UiaElement)child);
        }
        return result;
    }

    private static object? Property(UiaElement element, int propertyId)
    {
        var value = element.Property(propertyId);
        try
        {
            return value.ToObject();
        }
        finally
        {
            value.Clear();
        }
    }

    [Test]
    public async Task ItIsAGroupOfRadioButtons()
    {
        var (orch, uia) = Mount();
        using var _ = orch;

        var strips = Children(uia.Root);
        await Assert.That(string.Join("|", strips.Select(strip => strip.Name()))).IsEqualTo("Show|Side|");
        await Assert.That(strips.All(strip => strip.ControlType() == UiaIds.GroupControl && strip.SupportsPattern(UiaIds.SelectionPattern))).IsTrue();
        await Assert.That(string.Join("|", strips.SelectMany(Children).Select(part => part.Name()))).IsEqualTo("Songs|Albums|All the artists|Left|Right|Small|Large");

        var parts = Children(strips[0]);
        await Assert.That(parts.All(part => part.ControlType() == UiaIds.RadioButtonControl)).IsTrue();
        await Assert.That(parts[1].Navigate(UiaIds.NavigateDirection_Parent)).IsSameReferenceAs(strips[0]);
        await Assert.That(parts[2].Navigate(UiaIds.NavigateDirection_PreviousSibling)).IsSameReferenceAs(parts[1]);
        await Assert.That((Property(parts[1], UiaIds.PositionInSetProperty), Property(parts[1], UiaIds.SizeOfSetProperty))).IsEqualTo(((object?)2, (object?)3));
        await Assert.That(Children(strips[2]).Any(part => part.IsEnabled())).IsFalse();
    }

    [Test]
    public async Task EachPartIsWhereItIsPainted()
    {
        var (orch, uia) = Mount();
        using var _ = orch;

        foreach (UiaElement strip in Children(uia.Root))
        {
            Rect whole = strip.LogicalBounds();
            float covered = 0;
            foreach (UiaElement part in Children(strip))
            {
                Rect place = part.LogicalBounds();
                covered += place.Width * place.Height;
                await Assert.That(part.IsOffscreen()).IsFalse();
                await Assert.That(uia.Root.ElementAt(100 + (place.Center.X * 2.0), 50 + (place.Center.Y * 2.0))).IsSameReferenceAs(part);
            }

            await Assert.That(covered).IsBetween(whole.Width * whole.Height * 0.85f, whole.Width * whole.Height * 1.01f);
        }

        // Longer names have more room.
        var parts = Children(Children(uia.Root)[0]);
        await Assert.That(parts[2].LogicalBounds().Width).IsGreaterThan(parts[0].LogicalBounds().Width);
    }

    [Test]
    public async Task ChoosingAPartIsLikeAClick()
    {
        var (orch, uia) = Mount();
        using var _ = orch;
        var strips = Children(uia.Root);
        var parts = Children(strips[0]);

        await Assert.That(strips[0].Selection().Single()).IsSameReferenceAs(parts[0]);
        parts[2].SelectCore();
        Children(strips[1])[1].SelectCore();
        Frame(orch, uia);
        await Assert.That((StripsView.Shown, StripsView.Side)).IsEqualTo(("artists", 1));
        await Assert.That((parts[0].IsSelected(), parts[2].IsSelected())).IsEqualTo((false, true));
        await Assert.That(strips[0].Selection().Single()).IsSameReferenceAs(parts[2]);
        await Assert.That(parts[2].SelectionContainer()).IsSameReferenceAs(strips[0]);
        await Assert.That(FocusManager.FocusedElement).IsNull();
        // One that is disabled refuses.
        await Assert.That(Children(strips[2])[1].Select()).IsNotEqualTo(UiaIds.S_OK);
    }

    [Test]
    public async Task TheFocusIsOnTheChosenPart()
    {
        var (orch, uia) = Mount();
        using var _ = orch;
        var parts = Children(Children(uia.Root)[0]);

        parts[1].FocusCore();
        Frame(orch, uia);
        await Assert.That(StripsView.Shown).IsEqualTo("albums");
        await Assert.That(uia.FocusedElement()).IsSameReferenceAs(parts[1]);
        OverlayTestKit.Key(orch.Orch, Key.Right);
        Frame(orch, uia);
        await Assert.That(uia.FocusedElement()).IsSameReferenceAs(parts[2]);
        await Assert.That(Property(parts[2], UiaIds.HasKeyboardFocusProperty)).IsEqualTo(true);
    }
}