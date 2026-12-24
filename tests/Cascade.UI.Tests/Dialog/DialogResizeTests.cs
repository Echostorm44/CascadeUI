#pragma warning disable CA2000, CA1812

using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;
using static Cascade.UI.Tests.OverlayTestKit;

namespace Cascade.UI.Tests;

/// <summary>
/// Dialogs whose edges the user drags: which edges the pointer takes hold of, how far they go, what
/// fills the room, and who is told.
/// </summary>
[NotInParallel("Dialog")]
public sealed class DialogResizeTests
{
    private sealed class Page : Component
    {
        protected override Node Render()
        {
            return new Button("Page", () => { }).Width(120).Height(32);
        }
    }

    private sealed class ListDialog : Component
    {
        protected override Node Render()
        {
            return new Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children:
            [
                new Label("Title").Height(20),
                new Column(children: []).AccessibleLabel("list").Grow(1f),
                new Button("Done", () => { DialogContext.Close(); }).Height(30),
            ]).Padding(20);
        }
    }

    private sealed class SmallDialog : Component
    {
        protected override Node Render()
        {
            return new Button("Small", () => { }).Width(300).Height(220);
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

    private static float ListHeight(FrameOrchestrator orch)
    {
        return Find<Column>(Top(orch).Tree!, c => c.LayoutData.GrowFactor == 1f && c.Children.Count == 0).LayoutData.Bounds.Height;
    }

    [Test]
    public async Task Content_FillsAResizableDialogWithAHeight()
    {
        using var orch = Mount<Page>();
        var task = Dialog.ShowAsync<ListDialog>(new DialogOptions { Resizable = true, Size = DialogSize.Custom(400f, 300f) });
        orch.Tick();

        await Assert.That(Top(orch).PanelBounds).IsEqualTo(new Rect(200f, 150f, 400f, 300f));
        await Assert.That(ListHeight(orch)).IsEqualTo(300f - 40f - 50f);
        Dialog.Dismiss();
        await Within(task);
    }

    [Test]
    public async Task Corner_MovesTwoEdges_TheOthersStay_AndTheSizeIsTold()
    {
        using var orch = Mount<Page>();
        List<Size> told = [];
        var task = Dialog.ShowAsync<ListDialog>(new DialogOptions { Resizable = true, Size = DialogSize.Custom(400f, 300f), OnResized = told.Add });
        orch.Tick();

        Drag(orch, new Point(598f, 448f), new Point(698f, 498f));

        await Assert.That(Top(orch).PanelBounds).IsEqualTo(new Rect(200f, 150f, 500f, 350f));
        await Assert.That(ListHeight(orch)).IsEqualTo(350f - 40f - 50f);
        await Assert.That(told).IsEquivalentTo([new Size(500f, 350f)]);
        await Assert.That(task.IsCompleted).IsFalse();

        // What is inside works as before.
        ClickInTop(orch, "Done");
        await Within(task);
    }

    [Test]
    public async Task LeftEdge_StopsAtTheLeastSize_AndAtTheWindowsMargin()
    {
        using var orch = Mount<Page>();
        var task = Dialog.ShowAsync<ListDialog>(new DialogOptions { Resizable = true, Size = DialogSize.Custom(400f, 300f), MinSize = new Size(350f, 200f) });
        orch.Tick();

        Drag(orch, new Point(201f, 300f), new Point(500f, 300f));
        await Assert.That(Top(orch).PanelBounds).IsEqualTo(new Rect(250f, 150f, 350f, 300f));

        Drag(orch, new Point(251f, 300f), new Point(-90f, 300f));
        await Assert.That(Top(orch).PanelBounds).IsEqualTo(new Rect(OverlayManager.DialogMargin, 150f, 600f - OverlayManager.DialogMargin, 300f));
        Dialog.Dismiss();
        await Within(task);
    }

    [Test]
    public async Task ContentSized_KeepsItsSizeUntilDragged()
    {
        using var orch = Mount<Page>();
        var task = Dialog.ShowAsync<SmallDialog>(new DialogOptions { Resizable = true });
        orch.Tick();
        var before = Top(orch).PanelBounds;
        await Assert.That(before.Size).IsEqualTo(new Size(300f, 220f));

        Drag(orch, new Point(before.Center.X, before.Bottom - 1f), new Point(before.Center.X, before.Bottom + 59f));
        await Assert.That(Top(orch).PanelBounds).IsEqualTo(before with { Height = 280f });
        Dialog.Dismiss();
        await Within(task);
    }

    [Test]
    public async Task NotResizable_OrAwayFromTheEdge_StaysAsItIs()
    {
        using var orch = Mount<Page>();
        var task = Dialog.ShowAsync<ListDialog>(new DialogOptions { Size = DialogSize.Custom(400f, 300f) });
        orch.Tick();
        Drag(orch, new Point(598f, 448f), new Point(698f, 498f));
        await Assert.That(Top(orch).PanelBounds).IsEqualTo(new Rect(200f, 150f, 400f, 300f));
        Dialog.Dismiss();
        await Within(task);

        orch.Tick();
        var second = Dialog.ShowAsync<ListDialog>(new DialogOptions { Resizable = true, Size = DialogSize.Custom(400f, 300f) });
        orch.Tick();
        Drag(orch, new Point(570f, 300f), new Point(690f, 300f));
        await Assert.That(Top(orch).PanelBounds).IsEqualTo(new Rect(200f, 150f, 400f, 300f));
        Dialog.Dismiss();
        await Within(second);
    }

    [Test]
    public async Task SmallerWindow_KeepsItInside_AndALargerOneGivesItsSizeBack()
    {
        using var orch = Mount<Page>();
        var task = Dialog.ShowAsync<ListDialog>(new DialogOptions { Resizable = true, Size = DialogSize.Custom(400f, 300f) });
        orch.Tick();
        Drag(orch, new Point(599f, 449f), new Point(749f, 549f));
        var dragged = Top(orch).PanelBounds;
        await Assert.That(dragged).IsEqualTo(new Rect(200f, 150f, 550f, 400f));

        orch.Overlays.Layout(new Size(500f, 360f), 1f);
        await Assert.That(Top(orch).PanelBounds).IsEqualTo(new Rect(16f, 16f, 468f, 328f));
        orch.Overlays.Layout(new Size(800f, 600f), 1f);
        await Assert.That(Top(orch).PanelBounds).IsEqualTo(dragged);
        Dialog.Dismiss();
        await Within(task);
    }

    [Test]
    public async Task Cursor_SaysWhatCanBeDragged()
    {
        using var orch = Mount<Page>();
        int cursor = 0;
        orch.Input.RequestCursorChange = kind => cursor = kind;
        var task = Dialog.ShowAsync<ListDialog>(new DialogOptions { Resizable = true, Size = DialogSize.Custom(400f, 300f) });
        orch.Tick();

        await Assert.That(At(201f, 300f)).IsEqualTo(1);
        await Assert.That(At(400f, 151f)).IsEqualTo(2);
        await Assert.That(At(599f, 449f)).IsEqualTo(6);
        await Assert.That(At(599f, 151f)).IsEqualTo(7);
        await Assert.That(At(400f, 300f)).IsEqualTo(0);
        await Assert.That(At(602f, 300f)).IsEqualTo(1);
        await Assert.That(At(700f, 300f)).IsEqualTo(0);
        Dialog.Dismiss();
        await Within(task);

        int At(float x, float y)
        {
            Mouse(orch, NativeMouseEventType.MouseMove, new Point(x, y));
            return cursor;
        }
    }
}
