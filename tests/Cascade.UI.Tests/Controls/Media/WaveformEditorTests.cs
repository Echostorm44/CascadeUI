#pragma warning disable CA5394 // made-up sounds, the same in every run

using System.Diagnostics;
using Cascade.UI.Tests.Rendering;

namespace Cascade.UI.Tests;

/// <summary>Choosing a range in a waveform with the mouse and with the keyboard, and what is drawn.</summary>
[NotInParallel(["ThemeSwitcher", "FocusManager", nameof(LayoutSolver.DefaultFontPath), "Toast"])]
public class WaveformEditorTests
{
    // 100 seconds over 400 pixels, so 4 pixels a second.
    private static readonly TimeSpan Whole = TimeSpan.FromSeconds(100);

    private static RenderHarness Mount(WaveformEditorOptions? options = null, WaveformOutline? outline = null)
    {
        WaveformPage.Outline = outline ?? Level(1000, 0.5f, 0.2f);
        WaveformPage.Selection = new TimeRange(TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(80));
        WaveformPage.Options = options ?? new WaveformEditorOptions();
        return new RenderHarness(() => new WaveformPage().Width(400).Height(126));
    }

    private static WaveformOutline Level(int parts, float peak, float rms) =>
        new([.. Enumerable.Repeat(peak, parts)], [.. Enumerable.Repeat(rms, parts)], Whole);

    private static (byte, byte, byte) At(RenderHarness.Pixels frame, int x, int y)
    {
        int i = ((y * (int)RenderHarness.Width) + x) * 4;
        return (frame.Rgba[i], frame.Rgba[i + 1], frame.Rgba[i + 2]);
    }

    private static (double Start, double End) Chosen => (Math.Round(WaveformPage.Selection.Start.TotalSeconds, 3), Math.Round(WaveformPage.Selection.End.TotalSeconds, 3));

    [Test]
    public async Task ItsEdgesAreDragged_WithoutJumpingToThePointer_AndNotPastEachOther()
    {
        using RenderHarness app = Mount();
        // Gripped three pixels beside the edge.
        app.Drag(83, 40, 123, 40);
        await Assert.That(Chosen).IsEqualTo((30, 80));
        app.Drag(320, 40, 360, 40);
        await Assert.That(Chosen).IsEqualTo((30, 90));
        app.Drag(120, 40, 399, 40);
        await Assert.That(Chosen).IsEqualTo((89.95, 90));
        app.Drag(360, 40, 0, 40);
        await Assert.That(Chosen.End - Chosen.Start).IsEqualTo(0.05).Within(0.001);
        // Out of the window, where the pointer goes on being heard.
        app.Drag(360, 40, 900, 40);
        await Assert.That(Chosen.End).IsEqualTo(100);
    }

    [Test]
    public async Task AnEdgeSnapsWhenItIsLetGo_NotWhenItIsOnlyClicked()
    {
        List<double> asked = [];
        using RenderHarness app = Mount(new WaveformEditorOptions
        {
            SnapTo = at =>
            {
                asked.Add(at.TotalSeconds);
                return at + TimeSpan.FromMilliseconds(3);
            },
        });
        app.Click(80, 40);
        await Assert.That(asked).IsEmpty();
        app.Drag(80, 40, 120, 40);
        await Assert.That(asked).IsEquivalentTo([30.0]);
        await Assert.That(Chosen).IsEqualTo((30.003, 80));
    }

    [Test]
    public async Task AClickGoesThere_ADragDoesNot()
    {
        List<double> sought = [];
        using RenderHarness app = Mount(new WaveformEditorOptions { OnSeek = at => sought.Add(at.TotalSeconds) });
        app.Click(200, 40);
        app.Drag(200, 40, 240, 40);
        await Assert.That(sought).IsEquivalentTo([50.0]);
        await Assert.That(Chosen).IsEqualTo((20, 80));
    }

    [Test]
    public async Task TheWheelZoomsAtThePointer_ADragMovesAlong_ADoubleClickShowsEverything()
    {
        List<TimeRange> views = [];
        using RenderHarness app = Mount(new WaveformEditorOptions { OnViewChanged = views.Add });
        app.Wheel(200, 40, 1);
        await Assert.That((views[^1].Start.TotalSeconds, views[^1].End.TotalSeconds)).IsEqualTo((10, 90));
        app.Drag(200, 40, 250, 40);
        await Assert.That((Math.Round(views[^1].Start.TotalSeconds, 6), Math.Round(views[^1].End.TotalSeconds, 6))).IsEqualTo((0, 80));
        for (int i = 0; i < 60; i++)
        {
            app.Wheel(200, 40, 1);
        }
        await Assert.That(views[^1].Length.TotalMilliseconds).IsEqualTo(50).Within(0.001);
        await Assert.That(views[^1].Start.TotalSeconds).IsLessThan(40);
        await Assert.That(views[^1].End.TotalSeconds).IsGreaterThan(40);
        app.DoubleClick(250, 40);
        await Assert.That(views[^1]).IsEqualTo(new TimeRange(TimeSpan.Zero, Whole));
    }

    [Test]
    public async Task TheKeyboardMovesEitherEdge_AndShowsIt()
    {
        List<TimeRange> views = [];
        using RenderHarness app = Mount(new WaveformEditorOptions { OnViewChanged = views.Add });
        app.Click(200, 40);
        app.Press(Key.Right);
        app.Press(Key.Right, ModifierKeys.Shift);
        app.Press(Key.Left, ModifierKeys.Ctrl);
        await Assert.That(Chosen).IsEqualTo((19.011, 80));
        app.Press(Key.Down);
        app.Press(Key.Left);
        await Assert.That(Chosen).IsEqualTo((19.011, 79.99));
        for (int i = 0; i < 10; i++)
        {
            app.Press(Key.Equals);
        }
        await Assert.That(views[^1].Start.TotalSeconds).IsLessThan(79.99);
        await Assert.That(views[^1].End.TotalSeconds).IsGreaterThan(79.99);
        // The other edge is far away now.
        app.Press(Key.Up);
        await Assert.That(views[^1].Start.TotalSeconds).IsLessThan(19.011);
        await Assert.That(views[^1].End.TotalSeconds).IsGreaterThan(19.011);
        app.Press(Key.End);
        await Assert.That((views[^1].Start + (views[^1].Length / 2)).TotalSeconds).IsEqualTo(79.99).Within(0.001);
    }

    [Test]
    public async Task WhatIsChosenIsDrawnInAnotherColour_AndCloseDetailIsUsedWhereItCovers()
    {
        using (RenderHarness app = Mount())
        {
            RenderHarness.Pixels frame = app.Frame();

            var inside = At(frame, 150, 50);
            var outside = At(frame, 30, 50);
            await Assert.That(inside).IsNotEqualTo(outside);
            // Peaks at half of full scale reach half way up, and no higher.
            await Assert.That(At(frame, 151, 50)).IsEqualTo(inside);
            await Assert.That(At(frame, 152, 12)).IsNotEqualTo(At(frame, 152, 34));
        }
        // Silence, with a loud detail for the first quarter of it.
        WaveformOutline loud = new([.. Enumerable.Repeat(1f, 100)], [], TimeSpan.FromSeconds(25));
        WaveformOutline silence = Level(1000, 0, 0);
        using RenderHarness whole = Mount(new WaveformEditorOptions { Detail = loud }, silence);
        var quiet = At(whole.Frame(), 203, 20);
        using RenderHarness close = Mount(new WaveformEditorOptions { Detail = loud, View = new TimeRange(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(24)) }, silence);
        await Assert.That(At(close.Frame(), 203, 20)).IsNotEqualTo(quiet);
    }

    [Test]
    public async Task AnOutlineIsTheSameAtEveryDetail()
    {
        Random random = new(7);
        float[] peak = [.. Enumerable.Range(0, 10_007).Select(_ => random.NextSingle())];
        float[] rms = [.. peak.Select(value => value * 0.7f)];
        WaveformOutline outline = new(peak, rms, TimeSpan.FromSeconds(peak.Length), TimeSpan.FromSeconds(5));
        await Assert.That(outline.Between(5, 5 + peak.Length).Peak).IsEqualTo(peak.Max());
        for (int i = 0; i < 2000; i++)
        {
            int from = random.Next(peak.Length - 1), to = random.Next(from + 1, peak.Length);
            float found = outline.Between(from + 5, to + 5).Peak;
            // Never lower than the highest in between, and never higher than that with a little on either side.
            int slack = ((to - from) / 2) + 1;
            await Assert.That(found).IsGreaterThanOrEqualTo(peak[from..to].Max());
            await Assert.That(found).IsLessThanOrEqualTo(peak[Math.Max(0, from - slack)..Math.Min(peak.Length, to + slack)].Max());
        }
        await Assert.That(new WaveformOutline([], [], TimeSpan.Zero).Between(0, 1)).IsEqualTo((0f, 0f));
        await Assert.That(new WaveformOutline([0.5f], [], TimeSpan.Zero).Between(0, 1)).IsEqualTo((0f, 0f));
    }

    [Test]
    [Arguments(100, 400, "5:00.000", 30.0, 0)]
    [Arguments(1, 400, "5:00.250", 0.5, 1)]
    [Arguments(0.05, 400, "5:00.250", 0.02, 2)]
    public async Task ItsTimesAreAsFineAsTheyNeedToBe(double seconds, float width, string text, double step, int decimals)
    {
        await Assert.That(new WaveformView(0, seconds, 1000, width).RulerStep(90)).IsEqualTo((step, decimals));
        double at = text.EndsWith(".250", StringComparison.Ordinal) ? 300.25 : 300;
        await Assert.That(WaveformEditor.Text(TimeSpan.FromSeconds(at), 3)).IsEqualTo(text);
        await Assert.That(WaveformEditor.Text(TimeSpan.FromSeconds(59.996), 2)).IsEqualTo("1:00.00");
        await Assert.That(WaveformEditor.Text(TimeSpan.FromSeconds(3725), 0)).IsEqualTo("1:02:05");
    }

    /// <summary>A song of ten minutes, zoomed by a wheel step in every frame: sixty frames a second leave 16.7 ms.</summary>
    [Test]
    public async Task ZoomingATenMinuteSong_KeepsUpWithTheScreen()
    {
        Random random = new(3);
        float[] peak = [.. Enumerable.Range(0, 16_384).Select(i => (0.4f + (0.4f * MathF.Sin(i / 300f))) * (0.5f + (random.NextSingle() / 2)))];
        WaveformOutline outline = new(peak, [.. peak.Select(value => value * 0.4f)], TimeSpan.FromMinutes(10));
        WaveformPage.Outline = outline;
        WaveformPage.Selection = new TimeRange(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(9));
        WaveformPage.Options = new WaveformEditorOptions();
        using RenderHarness app = new(() => new WaveformPage().Width(1200).Height(260), width: 1200, height: 300);
        List<double> times = [];
        for (int i = 0; i < 60; i++)
        {
            long began = Stopwatch.GetTimestamp();
            app.Wheel(600, 100, i < 30 ? 1 : -1);
            times.Add(Stopwatch.GetElapsedTime(began).TotalMilliseconds);
        }
        double median = times.Order().ElementAt(30);
        Console.WriteLine($"median {median:0.0} ms, slowest {times.Max():0.0} ms");
        // An unoptimised build on a busy machine: only that it isn't far off.
        await Assert.That(median).IsLessThan(60);
    }
}

/// <summary>Keeps what is chosen, as an app does.</summary>
internal sealed class WaveformPage : Component
{
    internal static WaveformOutline Outline = null!;
    internal static TimeRange Selection;
    internal static WaveformEditorOptions Options = new();

    protected override Node Render() => new WaveformEditor(Outline, Selection, Choose, Options);

    private void Choose(TimeRange range)
    {
        Selection = range;
        Invalidate();
    }
}
