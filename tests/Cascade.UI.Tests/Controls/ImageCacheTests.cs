#pragma warning disable CA2000 // harnesses are disposed by using; pictures belong to the cache
#pragma warning disable CA5394 // repeatable random numbers, not secrets
#pragma warning disable CASCADEA11Y002 // test pictures need no alt text

using System.Collections.Concurrent;
using Cascade.UI.Imaging;
using Cascade.UI.Tests.Rendering;

namespace Cascade.UI.Tests.Controls;

/// <summary>
/// Pictures the app loads itself, in tiles: each tile shows its own picture and no other, loads that
/// scroll out of sight are cancelled, and memory stays within the budget.
/// </summary>
[NotInParallel]
public class ImageCacheTests
{
    private const int Side = 32;
    private const int PictureBytes = Side * Side * 4;

    // The colour that says which album a picture is of.
    private static (byte R, byte G, byte B) ColourOf(int album)
    {
        uint mixed = (uint)album * 2654435761u;
        return ((byte)(mixed >> 24 | 1), (byte)(mixed >> 16), (byte)(mixed >> 8));
    }

    private static ImageSource Picture(int album)
    {
        var (r, g, b) = ColourOf(album);
        var pixels = new byte[PictureBytes];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (r, g, b, 255);
        }
        return ImageSource.FromPixels(pixels, Side, Side);
    }

    private sealed class Covers(int count, Func<int, CancellationToken, Task<ImageSource?>> load) : Component
    {
        // Black, which no album is: a tile still waiting for its picture.
        private static readonly ColorValue Waiting = ColorValue.FromRgba(0f, 0f, 0f);
        private readonly string run = Guid.NewGuid().ToString("N");
        private readonly List<int> albums = Enumerable.Range(0, count).ToList();
        internal IListViewNode List = null!;

        protected override Node Render()
        {
            var list = new ListView<int>(albums, album =>
                    new Image($"{run}/{album}", token => load(album, token)).Fit(ImageFit.Fill).FadeIn(false)
                        .Placeholder(new Label("").Background(Waiting)))
                .Tiles(40f, width => width, spacing: 4f)
                .Plain()
                .Width(400f).Height(200f);
            List = list;
            return list;
        }

        // Tiles in view whose middle is the colour of another album; and those showing their own.
        internal (int Right, List<string> Wrong) Judge(RenderHarness.Pixels frame)
        {
            int right = 0;
            var wrong = new List<string>();
            var tiles = Enumerable.Range(0, List.ItemCount).Select(i => (Album: i, Extent: List.RowExtent(i)!.Value))
                .Where(t => t.Extent.Top - List.OffsetY >= 0f && t.Extent.Top + t.Extent.Height - List.OffsetY <= 200f);
            foreach (var (album, extent) in tiles)
            {
                var (left, width) = List.ItemSpan(album, 400f);
                int x = (int)(left + (width / 2f)), y = (int)(extent.Top - List.OffsetY + (extent.Height / 2f));
                int at = ((y * 400) + x) * 4;
                var shown = (frame.Rgba[at], frame.Rgba[at + 1], frame.Rgba[at + 2]);
                if (Near(shown, ColourOf(album)))
                {
                    right++;
                }
                else if (shown is not (0, 0, 0))
                {
                    wrong.Add($"album {album} shows {shown}, not {ColourOf(album)}");
                }
            }
            return (right, wrong);
        }

        private static bool Near((byte, byte, byte) a, (byte, byte, byte) b) =>
            Math.Abs(a.Item1 - b.Item1) <= 3 && Math.Abs(a.Item2 - b.Item2) <= 3 && Math.Abs(a.Item3 - b.Item3) <= 3;
    }

    private static async Task<RenderHarness.Pixels> UntilLoaded(RenderHarness app)
    {
        var frame = app.Frame();
        for (int i = 0; i < 500 && ImageLoader.LoadsUnderway > 0; i++)
        {
            await Task.Delay(5);
            frame = app.Frame();
        }
        return app.Frame();
    }

    [Test]
    public async Task TwentyThousandCovers_KeepToTheBudget_AndEachTileShowsItsOwn()
    {
        long budgetBefore = ImageCache.MemoryBudget;
        long budget = 150 * PictureBytes;
        try
        {
            var random = new Random(9);
            var covers = new Covers(20_000, async (album, token) =>
            {
                // Some arrive late, out of order.
                await Task.Delay(album % 7, token);
                return Picture(album);
            });
            ImageCache.MemoryBudget = budget;
            using var app = new RenderHarness(() => covers);
            app.Frame();

            int right = 0;
            long most = 0;
            var wrong = new List<string>();
            for (int step = 0; step < 400; step++)
            {
                app.Wheel(100f, 100f, random.Next(-40, 25));
                if (step % 10 == 0)
                {
                    await Task.Delay(8);
                }
                // However slow the machine, some of the time everything has arrived.
                if (step % 20 == 0)
                {
                    await UntilLoaded(app);
                }
                var judged = covers.Judge(app.Frame());
                right += judged.Right;
                wrong.AddRange(judged.Wrong);
                most = Math.Max(most, ImageCache.MemoryUsed);
            }

            var still = covers.Judge(await UntilLoaded(app));
            await Assert.That(string.Join(" | ", wrong.Concat(still.Wrong).Take(5))).IsEqualTo("");
            // At rest every tile has its picture: eight or nine across, four down.
            await Assert.That(still.Right).IsGreaterThanOrEqualTo(24);
            await Assert.That(right).IsGreaterThanOrEqualTo(20 * 24);
            // Between frames a few arrivals can stand over it until the next frame lets others go.
            await Assert.That(most).IsLessThanOrEqualTo(budget + (12 * PictureBytes));
            await Assert.That(ImageCache.MemoryUsed).IsLessThanOrEqualTo(budget);
        }
        finally
        {
            ImageCache.MemoryBudget = budgetBefore;
        }
    }

    [Test]
    public async Task WhatIsOnShowIsKept_HoweverSmallTheBudget()
    {
        long budgetBefore = ImageCache.MemoryBudget;
        try
        {
            int loads = 0;
            var covers = new Covers(2000, (album, _) => { Interlocked.Increment(ref loads); return Task.FromResult<ImageSource?>(Picture(album)); });
            ImageCache.MemoryBudget = PictureBytes;
            using var app = new RenderHarness(() => covers);
            var judged = covers.Judge(await UntilLoaded(app));
            await Assert.That(judged.Right).IsGreaterThanOrEqualTo(24);

            // And it stays: no picture is let go and fetched again while it is on show.
            int settled = loads;
            for (int i = 0; i < 20; i++)
            {
                app.Frame();
                await Task.Delay(2);
            }
            await Assert.That(loads).IsEqualTo(settled);
        }
        finally
        {
            ImageCache.MemoryBudget = budgetBefore;
        }
    }

    [Test]
    public async Task LoadsThatScrollOutOfSightAreCancelled_AndStartAgainWhenSeen()
    {
        var started = new ConcurrentDictionary<int, int>();
        var cancelled = new ConcurrentBag<int>();
        using var open = new SemaphoreSlim(0);
        var covers = new Covers(20_000, async (album, token) =>
        {
            started.AddOrUpdate(album, 1, static (_, times) => times + 1);
            try
            {
                await open.WaitAsync(token);
            }
            catch (OperationCanceledException)
            {
                cancelled.Add(album);
                throw;
            }
            return Picture(album);
        });
        using var app = new RenderHarness(() => covers);
        app.Frame();
        // As many as are loaded at once: a slow machine starts them one after another.
        await WaitFor(() => started.Count == ImageLoader.MaxAtOnce);
        int[] first = [.. started.Keys];

        app.Wheel(100f, 100f, -200f);
        app.Frame();
        await WaitFor(() => cancelled.Count == first.Length);
        await Assert.That(cancelled.Order()).IsEquivalentTo(first.Order());

        // Only a few of the thousands passed over were ever started.
        await Assert.That(started.Count).IsLessThan(40);

        app.Wheel(100f, 100f, 200f);
        open.Release(1000);
        var judged = covers.Judge(await UntilLoaded(app));
        await Assert.That(judged.Wrong).IsEmpty();
        await Assert.That(judged.Right).IsGreaterThanOrEqualTo(24);
        await Assert.That(started[first[0]]).IsEqualTo(2);
    }

    [Test]
    public async Task APictureThatFailsShowsItsErrorContent_AndIsNotTriedEveryFrame()
    {
        int tries = 0;
        string key = Guid.NewGuid().ToString("N");
        var image = new Image(key, _ => { tries++; throw new InvalidDataException("no picture here"); })
            .OnError(new Label("Couldn't load"));
        using var app = new RenderHarness(() => image.Width(100).Height(50));
        await UntilLoaded(app);
        app.Frame();
        app.Frame();
        await Assert.That(image.LoadState).IsEqualTo(ImageLoadState.Failed);
        await Assert.That(tries).IsEqualTo(1);
    }

    [Test]
    public async Task TwoByteArraysAreTwoPictures()
    {
        // Every array decoded with the same options used to share the first one's picture.
        static byte[] Png(byte r, byte g) =>
            ImageCodec.EncodePng([.. Enumerable.Range(0, 64).SelectMany(_ => new byte[] { r, g, 0, 255 })], 8, 8);
        var red = new Image(Png(255, 0), ImageFormat.Png);
        var green = new Image(Png(0, 255), ImageFormat.Png);
        await Assert.That(red.ResolveSource()!.Pixels[0]).IsEqualTo((byte)255);
        await Assert.That(green.ResolveSource()!.Pixels[1]).IsEqualTo((byte)255);
        await Assert.That(green.ResolveSource()!.Pixels[0]).IsEqualTo((byte)0);
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        for (int i = 0; i < 500 && !condition(); i++)
        {
            await Task.Delay(5);
        }
    }
}
