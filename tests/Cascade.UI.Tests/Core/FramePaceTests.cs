#pragma warning disable CA2000 // harnesses are disposed by using

using System.Diagnostics;
using Cascade.UI.Backend.Etch;

namespace Cascade.UI.Tests;

/// <summary>What moves, but not with every refresh of the display, has frames as often as it needs and no more.</summary>
[NotInParallel(["ThemeSwitcher", "FocusManager", nameof(LayoutSolver.DefaultFontPath), "Toast"])]
public class FramePaceTests
{
    [Test]
    [Arguments(60, 75, 60)]
    [Arguments(75, 75, 75)]
    [Arguments(120, 75, 60)]
    [Arguments(144, 75, 72)]
    [Arguments(165, 75, 82.5)]
    [Arguments(240, 75, 80)]
    [Arguments(144, 30, 28.8)]
    [Arguments(60, 30, 30)]
    [Arguments(60, 200, 60)]
    public async Task FramesComeAtAWholeNumberOfRefreshes(double refreshes, float wanted, double expected)
    {
        // As the clock does: at each vertical blank, whether enough has passed since the last frame.
        long gap = FramePace.MinimumGap(1f / wanted);
        long last = 0;
        int frames = 0;
        for (int blank = 1; blank <= refreshes * 10; blank++)
        {
            long now = (long)(blank / refreshes * Stopwatch.Frequency);
            if (now - last >= gap)
            {
                last = now;
                frames++;
            }
        }
        await Assert.That(Math.Abs((frames / 10.0) - expected)).IsLessThanOrEqualTo(0.2);
    }

    [Test]
    public async Task ACanvasWithALimitIsCalledThatOften_WithAllTheTimeThatPassed()
    {
        var calls = new List<float>();
        var canvas = (CanvasNode)CanvasFactory.Canvas(new Size(10, 10), static (_, _) => { }, calls.Add, maxFramesPerSecond: 75);
        for (int frame = 0; frame < 145; frame++)
        {
            canvas.Advance(1f / 144);
        }
        // The first at once, then every second refresh.
        await Assert.That(calls.Count).IsEqualTo(73);
        await Assert.That(calls.Skip(1).All(seconds => MathF.Abs(seconds - (2f / 144)) < 1e-4f)).IsTrue();
    }

    [Test]
    public async Task ACanvasWithoutALimitIsCalledInEveryFrame()
    {
        int calls = 0;
        var canvas = (CanvasNode)CanvasFactory.Canvas(new Size(10, 10), static (_, _) => { }, _ => calls++);
        for (int frame = 0; frame < 144; frame++)
        {
            canvas.Advance(1f / 144);
        }
        await Assert.That(calls).IsEqualTo(144);
    }

    [Test]
    public async Task ALimitThatMakesNoSenseIsRefused()
    {
        foreach (float limit in new[] { -1f, float.NaN, float.PositiveInfinity })
        {
            await Assert.That(() => CanvasFactory.Canvas(new Size(10, 10), static (_, _) => { }, static _ => { }, limit)).Throws<ArgumentOutOfRangeException>();
        }
    }

    [Test]
    public async Task TheClockIsSlowedWhileOnlyThatMoves_AndNotForAnythingElse()
    {
        using var provider = new EtchBackendProvider();
        float pace = -1;
        bool running = false;
        using var orchestrator = new FrameOrchestrator(() => { running = true; }, () => { running = false; })
        {
            RenderBackend = provider.Backend,
            ScheduleWake = _ => { },
            CancelWake = () => { },
            SetFramePace = interval => { pace = interval; },
        };
        orchestrator.BeginFrameCallback = () => provider.BeginFrame(200, 100);
        orchestrator.PresentFrameCallback = (frame, background) => { provider.PresentFrame(frame, background); };
        orchestrator.EndFrameCallback = frame => { provider.EndFrame(frame); };
        orchestrator.MountRoot<Moving>(200, 100);
        Moving moving = Moving.Last!;
        for (int frame = 0; frame < 5; frame++)
        {
            orchestrator.Tick();
        }
        await Assert.That(running).IsTrue();
        await Assert.That(pace).IsEqualTo(1f / 75);

        // Something was clicked, say: the next refresh shows it.
        moving.Say("Hello");
        await Assert.That(pace).IsEqualTo(0f);
        orchestrator.Tick();
        orchestrator.Tick();
        await Assert.That(pace).IsEqualTo(1f / 75);

        // When it stands still there are no more frames.
        moving.Stop();
        for (int frame = 0; frame < 5; frame++)
        {
            orchestrator.Tick();
        }
        await Assert.That(running).IsFalse();
        await Assert.That(pace).IsEqualTo(0f);
    }

    private sealed class Moving : Component
    {
        private bool isMoving = true;
        private string text = "";

        public Moving()
        {
            Last = this;
        }

        public static Moving? Last { get; private set; }

        public void Say(string said)
        {
            text = said;
            Invalidate();
        }

        public void Stop()
        {
            isMoving = false;
            Invalidate();
        }

        protected override Node Render() => new Column(children:
        [
            new Label(text),
            CanvasFactory.Canvas(new Size(50, 50), static (_, _) => { }, isMoving ? static _ => { } : null, maxFramesPerSecond: 75),
        ]);
    }
}
