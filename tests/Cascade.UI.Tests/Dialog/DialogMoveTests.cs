#pragma warning disable CA2000, CA1812

using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;
using static Cascade.UI.Tests.OverlayTestKit;

namespace Cascade.UI.Tests;

/// <summary>Dialogs that the user moves by their title: what they are taken hold of by, how far they go, and that it goes with resizing.</summary>
[NotInParallel("Dialog")]
public sealed class DialogMoveTests
{
    private sealed class Page : Component
    {
        protected override Node Render()
        {
            return new Button("Page", () => { }).Width(120).Height(32);
        }
    }

    private sealed class Titled : Component
    {
        internal static int Pressed;

        protected override Node Render()
        {
            return new Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children:
            [
                new Row(children: [new Label("Title").Grow(1f), new Button("Help", () => { Pressed++; }).Width(60).Height(24)]).Height(24),
                new Column(children: []).Grow(1f),
                new Button("Done", () => { DialogContext.Close(); }).Height(30),
            ]).Padding(16).Width(400).Height(300);
        }
    }

    private static void Drag(FrameOrchestrator orch, Point from, Point to)
    {
        Mouse(orch, NativeMouseEventType.MouseMove, from);
        Mouse(orch, NativeMouseEventType.MouseDown, from);
        Mouse(orch, NativeMouseEventType.MouseMove, new Point((from.X + to.X) / 2f, (from.Y + to.Y) / 2f));
        orch.Tick();
        Mouse(orch, NativeMouseEventType.MouseMove, to);
        orch.Tick();
        Mouse(orch, NativeMouseEventType.MouseUp, to);
        orch.Tick();
    }

    private static DialogOptions Sized(bool resizable) => new() { Movable = true, Resizable = resizable, Size = DialogSize.Custom(400f, 300f) };

    [Test]
    public async Task Title_MovesIt_AndWhatIsInsideStillWorks()
    {
        using var orch = Mount<Page>();
        var task = Dialog.ShowAsync<Titled>(Sized(resizable: false));
        orch.Tick();
        await Assert.That(Top(orch).PanelBounds).IsEqualTo(new Rect(200f, 150f, 400f, 300f));

        Drag(orch, new Point(300f, 178f), new Point(250f, 98f));
        await Assert.That(Top(orch).PanelBounds).IsEqualTo(new Rect(150f, 70f, 400f, 300f));

        // A second time it goes on from there.
        Drag(orch, new Point(250f, 98f), new Point(260f, 108f));
        await Assert.That(Top(orch).PanelBounds).IsEqualTo(new Rect(160f, 80f, 400f, 300f));
        await Assert.That(task.IsCompleted).IsFalse();

        ClickInTop(orch, "Done");
        await Within(task);
    }

    [Test]
    public async Task ControlsInTheTitle_ThePlaceBelowIt_AndASlip_MoveNothing()
    {
        using var orch = Mount<Page>();
        Titled.Pressed = 0;
        var task = Dialog.ShowAsync<Titled>(Sized(resizable: false));
        orch.Tick();
        var before = Top(orch).PanelBounds;

        Drag(orch, new Point(560f, 178f), new Point(500f, 90f));
        Drag(orch, new Point(300f, 300f), new Point(250f, 220f));
        Drag(orch, new Point(300f, 178f), new Point(302f, 179f));
        await Assert.That(Top(orch).PanelBounds).IsEqualTo(before);

        ClickInTop(orch, "Help");
        await Assert.That(Titled.Pressed).IsEqualTo(1);
        Dialog.Dismiss();
        await Within(task);
    }

    [Test]
    public async Task NotMovable_Stays()
    {
        using var orch = Mount<Page>();
        var task = Dialog.ShowAsync<Titled>(new DialogOptions { Size = DialogSize.Custom(400f, 300f) });
        orch.Tick();
        Drag(orch, new Point(300f, 178f), new Point(250f, 98f));
        await Assert.That(Top(orch).PanelBounds).IsEqualTo(new Rect(200f, 150f, 400f, 300f));
        Dialog.Dismiss();
        await Within(task);
    }

    [Test]
    public async Task GoesPartlyOutOfTheWindow_ButNeverOutOfReach()
    {
        using var orch = Mount<Page>();
        var task = Dialog.ShowAsync<Titled>(Sized(resizable: true));
        orch.Tick();

        Drag(orch, new Point(300f, 178f), new Point(-900f, -900f));
        await Assert.That(Top(orch).PanelBounds).IsEqualTo(new Rect(OverlayManager.ReachKept - 400f, 0f, 400f, 300f));

        Drag(orch, new Point(20f, 28f), new Point(3000f, 3000f));
        await Assert.That(Top(orch).PanelBounds).IsEqualTo(new Rect(800f - OverlayManager.ReachKept, 600f - OverlayManager.TitleReach, 400f, 300f));

        // In a smaller window it can still be reached.
        orch.Overlays.Layout(new Size(500f, 360f), 1f);
        await Assert.That(Top(orch).PanelBounds.X).IsEqualTo(500f - OverlayManager.ReachKept);
        await Assert.That(Top(orch).PanelBounds.Y).IsEqualTo(360f - OverlayManager.TitleReach);
        Dialog.Dismiss();
        await Within(task);
    }

    [Test]
    public async Task MovedThenResized_AndResizedThenMoved_KeepsBoth()
    {
        using var orch = Mount<Page>();
        var task = Dialog.ShowAsync<Titled>(Sized(resizable: true));
        orch.Tick();

        Drag(orch, new Point(300f, 178f), new Point(250f, 98f));
        Drag(orch, new Point(548f, 368f), new Point(598f, 408f));
        await Assert.That(Top(orch).PanelBounds).IsEqualTo(new Rect(150f, 70f, 450f, 340f));

        // The left edge takes the corner with it.
        Drag(orch, new Point(151f, 250f), new Point(121f, 250f));
        await Assert.That(Top(orch).PanelBounds).IsEqualTo(new Rect(120f, 70f, 480f, 340f));

        Drag(orch, new Point(220f, 98f), new Point(320f, 128f));
        await Assert.That(Top(orch).PanelBounds).IsEqualTo(new Rect(220f, 100f, 480f, 340f));
        Dialog.Dismiss();
        await Within(task);
    }
}
