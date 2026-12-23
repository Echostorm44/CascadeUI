#pragma warning disable CA2000 // harnesses are disposed by using

using Cascade.UI.Tests.Rendering;

namespace Cascade.UI.Tests;

/// <summary>A slider that seeks, and a divider that stays where it was left.</summary>
[NotInParallel]
public class SliderAndSplitterTests
{
    private sealed class SeekBar : Component
    {
        internal float Value = 20f;
        internal List<float> Committed { get; } = [];

        protected override Node Render() => new Column(children:
        [
            new Slider(new Bindable<float>(Value, value => { Value = value; Invalidate(); }), 0f, 100f)
                .OnCommit(Committed.Add),
        ]);
    }

    /// <summary>It fills the 400 px of the window: its track runs from 11 to 389, half a thumb from each end.</summary>
    [Test]
    public async Task APressOnTheTrackBringsTheThumbAndLettingGoSettlesIt()
    {
        var bar = new SeekBar();
        using var app = new RenderHarness(() => bar);
        app.Frame();

        app.Click(200f, 16f);
        app.Frame();
        await Assert.That(bar.Value).IsBetween(49f, 51f);
        await Assert.That(bar.Committed.Count).IsEqualTo(1);
        await Assert.That(bar.Committed[0]).IsEqualTo(bar.Value);

        // On the thumb itself, but not in its middle: it stays.
        float settled = bar.Value;
        app.Click(205f, 16f);
        app.Frame();
        await Assert.That(bar.Value).IsEqualTo(settled);
        await Assert.That(bar.Committed.Count).IsEqualTo(1);

        // From the middle, dragged by 113.4 px, which is 30 of the 100: said once, at the end.
        app.Drag(200f, 16f, 313.4f, 16f);
        app.Frame();
        await Assert.That(bar.Value).IsBetween(79f, 81f);
        await Assert.That(bar.Committed.Count).IsEqualTo(2);
        await Assert.That(bar.Committed[1]).IsEqualTo(bar.Value);

        app.Press(Key.Home);
        app.Frame();
        await Assert.That(bar.Value).IsEqualTo(0f);
        await Assert.That(bar.Committed[^1]).IsEqualTo(0f);
    }

    [Test]
    public async Task ItSaysWhatAPressWouldChoose()
    {
        List<float> asked = [];
        float value = 20f;
        using var app = new RenderHarness(() => new Column(children:
        [
            new Slider(new Bindable<float>(value, chosen => value = chosen), 0f, 100f)
                .PointerLabel(at =>
                {
                    asked.Add(at);
                    return $"{at:0}";
                }),
        ]));
        app.Frame();
        await Assert.That(asked).IsEmpty().Because("the pointer is elsewhere");

        app.MoveMouse(294.5f, 16f);
        app.Frame();
        await Assert.That(asked[^1]).IsBetween(74f, 76f);
        app.MoveMouse(1f, 16f);
        app.Frame();
        await Assert.That(asked[^1]).IsEqualTo(0f).Because("beside the track is its end");
        await Assert.That(value).IsEqualTo(20f);
        app.Click(200f, 16f);
        await Assert.That(value).IsBetween(49f, 51f);
    }

    [Test]
    public async Task ADividerIsKeptWhereItWasLeft()
    {
        InputDispatcher.ForgetSplitViewPositions();
        string key = "test." + Guid.NewGuid().ToString("N");
        List<float> told = [];
        Node Split() => new SplitView(new Label("first"), new Label("second")).FirstSize(100).FirstMax(180).PersistLayout(key).OnResized(told.Add);
        try
        {
            using (var app = new RenderHarness(Split))
            {
                app.Frame();
                app.Drag(103f, 50f, 163f, 50f);
                app.Frame();
                await Assert.That(told).HasSingleItem();

                // Past its limit it is kept at the limit.
                app.Drag(163f, 50f, 303f, 50f);
                app.Frame();
                await Assert.That(told[^1]).IsEqualTo(180f);
            }

            var next = (SplitView)Split();
            InputDispatcher.ForgetSplitViewPositions();
            LayoutSolver.PerformLayout(next, LayoutConstraints.Tight(new Size(400, 200)));
            await Assert.That(next.First.LayoutData.Bounds.Width).IsEqualTo(180f);
        }
        finally
        {
            LocalStorage.Remove(SplitViewNodeData.StoragePrefix + key);
            InputDispatcher.ForgetSplitViewPositions();
        }
    }

    /// <summary>The divider and the thumb brighten as the pointer nears. It resting there once had every frame ask for the next.</summary>
    [Test]
    public async Task APointerAtRestNearADividerAsksForNoFrames()
    {
        InputDispatcher.ForgetSplitViewPositions();
        ControlStateAnimator.Reset();
        using var app = new RenderHarness(() => new SplitView(new Label("first"), new Slider(new Bindable<float>(0f, _ => { }), 0f, 1f)).FirstSize(100));
        app.Frame();
        int asked = 0;
        app.Input.RequestRepaint = () => asked++;

        foreach (float x in new[] { 110f, 125f })
        {
            app.MoveMouse(x, 16f);
            app.Frame();
            await Assert.That(asked).IsGreaterThan(0);
            // The hover itself may still come to rest, which takes under two seconds.
            for (int frame = 0; frame < 40 && ControlStateAnimator.HasActiveTransitions; frame++)
            {
                await Task.Delay(50);
                app.Frame();
            }

            await Assert.That(ControlStateAnimator.HasActiveTransitions).IsFalse();
            asked = 0;
        }

        // On its way out the light goes with it; from then on nothing is drawn.
        app.MoveMouse(390f, 190f);
        await Assert.That(asked).IsGreaterThan(0);
        app.Frame();
        asked = 0;
        app.MoveMouse(380f, 180f);
        await Assert.That(asked).IsEqualTo(0);
    }
}
