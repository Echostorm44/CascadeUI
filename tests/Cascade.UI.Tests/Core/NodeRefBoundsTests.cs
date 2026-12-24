#pragma warning disable CA2000 // harnesses are disposed by using

using Cascade.UI.Tests.Rendering;

namespace Cascade.UI.Tests;

/// <summary>A ref says where its node is, which it never did, and a ScrollView scrolls to it.</summary>
[NotInParallel(["ThemeSwitcher", "FocusManager", nameof(LayoutSolver.DefaultFontPath), "Toast"])]
public class NodeRefBoundsTests
{
    [Test]
    public async Task ARefKnowsWhereItsNodeIs_AndThatItIsGone()
    {
        var there = new NodeRef<Node>();
        bool isShown = false;
        var root = new Holder(() => new Column(children: [new Spacer().Height(30), isShown ? new Spacer().Height(20).Ref(there) : Node.Empty]).Padding(10));
        using var app = new RenderHarness(() => root);
        app.Frame();
        await Assert.That(there.IsMounted).IsFalse();
        Task<Rect> wait = there.WaitForMountAsync(CancellationToken.None);
        isShown = true;
        root.Again();
        app.Frame();
        Rect bounds = await wait.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.That((bounds.Y, bounds.Height)).IsEqualTo((40f, 20f));
        await Assert.That(there.Bounds).IsEqualTo(bounds);
        isShown = false;
        root.Again();
        app.Frame();
        await Assert.That(there.IsMounted).IsFalse();
        await Assert.That(there.Bounds).IsEqualTo(default(Rect));
    }

    [Test]
    public async Task ScrollIntoView_PutsANodeDeepInTheContentWhereItIsAskedFor()
    {
        var target = new NodeRef<Node>();
        var view = new NodeRef<ScrollView>();
        using var app = new RenderHarness(() => new ScrollView(new Column(children:
        [
            new Spacer().Height(1000),
            new Column(children: [new Spacer().Height(50), new Spacer().Height(20).Ref(target)]).Padding(5),
            new Spacer().Height(1000),
        ])).Height(180).Ref(view));
        app.Frame();
        ScrollViewControl control = view.Node!.Control;
        await Assert.That(target.Bounds.Y).IsEqualTo(1055f);
        _ = control.ScrollIntoViewAsync(target, ScrollIntoViewAlignment.Center, AnimationModel.None);
        app.Frame();
        await Assert.That(control.Position.Y).IsEqualTo(1055f + 10f - (control.ViewportSize.Height / 2f)).Within(0.5f);
        await Assert.That(target.Bounds.Y).IsEqualTo((control.ViewportSize.Height / 2f) - 10f).Within(0.5f);
        // Again from there it stays.
        _ = control.ScrollIntoViewAsync(target, ScrollIntoViewAlignment.Center, AnimationModel.None);
        await Assert.That(control.Position.Y).IsEqualTo(1055f + 10f - (control.ViewportSize.Height / 2f)).Within(0.5f);
    }

    private sealed class Holder(Func<Node> build) : Component
    {
        public void Again() => Invalidate();

        protected override Node Render() => build();
    }
}
