#pragma warning disable CA2000 // harnesses are disposed by using
#pragma warning disable CASCADEA11Y002 // test pictures need no alt text

using System.Diagnostics;
using Cascade.UI.Tests.Rendering;

namespace Cascade.UI.Tests;

/// <summary>Pictures that give way to each other and move, at times the tests name.</summary>
[NotInParallel(["ThemeSwitcher", "FocusManager", nameof(LayoutSolver.DefaultFontPath), "Toast"])]
public class BackdropTests
{
    private static readonly Rect Bounds = new(0, 0, 200, 100);

    private static long Seconds(double seconds) => 1_000_000 + (long)(seconds * Stopwatch.Frequency);

    private static ImageSource Solid(byte r, byte g, byte b, int width = 40, int height = 20)
    {
        var rgba = new byte[width * height * 4];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            (rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]) = (r, g, b, 255);
        }
        return ImageSource.FromPixels(rgba, width, height);
    }

    // As a re-render does: another node that takes over what the last one showed.
    private static Backdrop After(Backdrop last, Image? picture, double drift = 0)
    {
        Backdrop next = new Backdrop(picture).CrossFade(TimeSpan.FromSeconds(1)).Drift(TimeSpan.FromSeconds(drift));
        ((IPumpedNode)next).AdoptFrom(last);
        return next;
    }

    private static Backdrop First(Image? picture, double drift = 0) => After(new Backdrop(null), picture, drift);

    [Test]
    public async Task WithoutAGpuAFadeTakesThirtyStepsASecond()
    {
        Backdrop one = First(new Image(Solid(255, 0, 0)));
        one.LayersAt(Seconds(0), Bounds, reducedMotion: false, standsStill: true);
        one.LayersAt(Seconds(2), Bounds, false, true);
        Backdrop two = After(one, new Image(Solid(0, 0, 255)));
        two.LayersAt(Seconds(3), Bounds, false, true);
        var seen = new List<float>();
        for (int frame = 0; frame < 144; frame++)
        {
            seen.Add(two.LayersAt(Seconds(3 + (frame / 144.0)), Bounds, false, true).Shown.Opacity);
        }
        await Assert.That(seen.Distinct().Count()).IsEqualTo(30);
        await Assert.That(seen.Zip(seen.Skip(1)).All(pair => pair.Second >= pair.First)).IsTrue();
        await Assert.That(two.IsFading).IsTrue();
        await Assert.That(two.LayersAt(Seconds(4.01), Bounds, false, true).Shown.Opacity).IsEqualTo(1f);
        await Assert.That(two.IsFading).IsFalse();
    }
    [Test]
    public async Task APictureFadesOverTheLast_WhichStaysWholeUnderIt()
    {
        ImageSource red = Solid(255, 0, 0), blue = Solid(0, 0, 255);
        Backdrop one = First(new Image(red));
        one.LayersAt(Seconds(0), Bounds, reducedMotion: false);
        await Assert.That(one.LayersAt(Seconds(2), Bounds, false).Shown.Opacity).IsEqualTo(1f);
        await Assert.That(one.IsFading).IsFalse();

        Backdrop two = After(one, new Image(blue));
        two.LayersAt(Seconds(3), Bounds, false);
        var half = two.LayersAt(Seconds(3.5), Bounds, false);
        await Assert.That(ReferenceEquals(half.Leaving.Source, red) && ReferenceEquals(half.Shown.Source, blue)).IsTrue();
        await Assert.That(half.Leaving.Opacity).IsEqualTo(1f);
        await Assert.That(half.Shown.Opacity).IsBetween(0.49f, 0.51f);
        await Assert.That(two.IsFading).IsTrue();
        var over = two.LayersAt(Seconds(4.1), Bounds, false);
        await Assert.That(over.Leaving.Source).IsNull();
        await Assert.That(over.Shown.Opacity).IsEqualTo(1f);
        await Assert.That(two.IsFading).IsFalse();
    }

    [Test]
    public async Task TheSamePictureAgain_ChangesNothing()
    {
        ImageSource red = Solid(255, 0, 0);
        Backdrop one = First(new Image(red));
        one.LayersAt(Seconds(0), Bounds, false);
        one.LayersAt(Seconds(2), Bounds, false);
        Backdrop again = After(one, new Image(red));
        await Assert.That(again.LayersAt(Seconds(3), Bounds, false).Leaving.Source).IsNull();
        await Assert.That(again.IsFading).IsFalse();
    }

    [Test]
    public async Task AskedForNothing_ItFadesOut()
    {
        Backdrop one = First(new Image(Solid(255, 0, 0)));
        one.LayersAt(Seconds(0), Bounds, false);
        one.LayersAt(Seconds(2), Bounds, false);
        Backdrop none = After(one, null);
        none.LayersAt(Seconds(3), Bounds, false);
        var going = none.LayersAt(Seconds(3.25), Bounds, false);
        await Assert.That(going.Leaving.Opacity).IsBetween(0.74f, 0.76f);
        await Assert.That(going.Shown.Source).IsNull();
        await Assert.That(none.LayersAt(Seconds(5), Bounds, false).Leaving.Source).IsNull();
        await Assert.That(none.NextMove(0)).IsEqualTo(0L);
    }

    [Test]
    public async Task APictureThatIsLoadingOrBroken_LeavesTheOldOneOnShow()
    {
        ImageSource red = Solid(255, 0, 0), blue = Solid(0, 0, 255);
        var arrives = new TaskCompletionSource<ImageSource?>();
        string key = Guid.NewGuid().ToString("N");
        Backdrop one = First(new Image(red));
        one.LayersAt(Seconds(0), Bounds, false);
        one.LayersAt(Seconds(2), Bounds, false);

        Backdrop broken = After(one, new Image(key + "-broken", _ => Task.FromResult<ImageSource?>(null)));
        broken.LayersAt(Seconds(3), Bounds, false);
        await Task.Delay(50);
        await Assert.That(ReferenceEquals(broken.LayersAt(Seconds(4), Bounds, false).Shown.Source, red)).IsTrue();

        var coming = new Image(key, _ => arrives.Task);
        Backdrop waiting = After(broken, coming);
        await Assert.That(ReferenceEquals(waiting.LayersAt(Seconds(5), Bounds, false).Shown.Source, red)).IsTrue();
        await Assert.That(waiting.IsFading).IsFalse();
        arrives.SetResult(blue);
        for (int i = 0; i < 200 && coming.ResolveSource() is null; i++)
        {
            await Task.Delay(10);
        }
        // Rendered again while it fades, as another part of the app asks to be: the fade goes on.
        waiting.LayersAt(Seconds(6), Bounds, false);
        Backdrop rendered = After(waiting, new Image(key, _ => arrives.Task));
        await Assert.That(rendered.LayersAt(Seconds(6.5), Bounds, false).Shown.Opacity).IsBetween(0.49f, 0.51f);
    }

    [Test]
    public async Task ADriftingPicture_CoversItsPlaceAtEveryMoment_AndMovesEvenly()
    {
        Backdrop last = new(null);
        for (int picture = 0; picture < 5; picture++)
        {
            Backdrop drifting = After(last, new Image(Solid((byte)(50 * picture), 0, 0, 30, 30)), drift: 20);
            Rect before = default;
            float largest = 0;
            for (int step = 0; step <= 1200; step++)
            {
                Rect place = drifting.LayersAt(Seconds((picture * 100) + (step / 30.0)), Bounds, false).Shown.Place;
                bool covers = place.X <= 0.001f && place.Y <= 0.001f && place.Right >= 199.999f && place.Bottom >= 99.999f;
                await Assert.That(covers).IsTrue();
                if (step > 0)
                {
                    await Assert.That(Math.Abs(place.X - before.X) + Math.Abs(place.Right - before.Right)).IsLessThan(0.2f);
                }
                before = place;
                largest = Math.Max(largest, place.Width);
            }
            await Assert.That(largest).IsBetween(223.9f, 224.1f);
            await Assert.That(before.Width).IsEqualTo(200f).Within(0.01f).Because("it came back");
            last = drifting;
        }
    }

    [Test]
    public async Task WhoWantsLessMotion_SeesPicturesThatStandStillAndChangeAtOnce()
    {
        ImageSource blue = Solid(0, 0, 255);
        Backdrop one = First(new Image(Solid(255, 0, 0)), drift: 20);
        one.LayersAt(Seconds(0), Bounds, reducedMotion: true);
        await Assert.That(one.LayersAt(Seconds(10), Bounds, true).Shown.Place).IsEqualTo(Bounds);
        Backdrop two = After(one, new Image(blue), drift: 20);
        var layers = two.LayersAt(Seconds(11), Bounds, true);
        await Assert.That(ReferenceEquals(layers.Shown.Source, blue) && layers.Shown.Opacity == 1f && layers.Leaving.Source is null).IsTrue();
        await Assert.That(two.IsFading).IsFalse();
    }

    [Test]
    public async Task ItFillsItsPlaceBehindTheRest_UnderItsShade()
    {
        using var app = new RenderHarness(() => new Stack(children:
        [
            new Backdrop(new Image(Solid(255, 0, 0))).CrossFade(TimeSpan.Zero).Shade(ColorValue.FromRgba(0f, 0f, 0f, 0.5f)),
            new Label("Hi").Color(ColorValue.FromRgba(1f, 1f, 1f)),
        ]).Width(200).Height(100));
        app.Frame();
        var frame = app.Frame();
        await Assert.That(frame.Count(p => p.X is > 150 and < 198 && p.Y is > 2 and < 98 && p.R is > 100 and < 200 && p.G < 5)).IsGreaterThan(4000);
        await Assert.That(frame.Count(p => p.X > 202 && p.R > 100 && p.G < 5)).IsEqualTo(0);
    }

    [Test]
    public async Task ButtonsOnPictures_HaveTheirOwnColour()
    {
        ColorValue green = ColorValue.FromRgba(0f, 1f, 0f);
        using var app = new RenderHarness(() => new Row(children:
        [
            new IconButton(Icons.Heart, () => { }).Variant("ghost").Color(green),
            new Button("Hello", () => { }).Variant("ghost").Color(green),
            new IconButton(Icons.Heart, () => { }).Variant("ghost"),
        ]));
        app.Frame();
        var frame = app.Frame();
        await Assert.That(frame.Count(p => p.X < 40 && p.G > 200 && p.R < 60 && p.B < 60)).IsGreaterThan(10);
        await Assert.That(frame.Count(p => p.X > 45 && p.G > 200 && p.R < 60 && p.B < 60)).IsGreaterThan(20);
    }

    [Test]
    public async Task Drawing_AllocatesNothingPerFrame()
    {
        Backdrop drifting = First(new Image(Solid(255, 0, 0)), drift: 20);
        for (int i = 0; i < 200; i++)
        {
            drifting.LayersAt(Seconds(i / 30.0), Bounds, false);
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 200; i < 1200; i++)
        {
            drifting.LayersAt(Seconds(i / 30.0), Bounds, false);
        }
        await Assert.That(GC.GetAllocatedBytesForCurrentThread() - before).IsEqualTo(0L);
    }
}
