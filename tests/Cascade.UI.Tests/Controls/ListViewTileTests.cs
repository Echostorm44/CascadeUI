#pragma warning disable CA2000 // harnesses are disposed by using
#pragma warning disable CA5394 // repeatable random numbers, not secrets

using Cascade.UI.Tests.Rendering;

namespace Cascade.UI.Tests.Controls;

/// <summary>A ListView laid out as tiles: where they are, the pointer and keys on them, and the panel opened among them.</summary>
[NotInParallel]
public class ListViewTileTests
{
    // The harness is 400 wide: four 85-wide tiles with 10 between and 10 round them (85 × 4 + 30 + 20 = 390, one more won't fit).
    private sealed class Albums(int count) : Component
    {
        internal List<int> Items = Enumerable.Range(0, count).ToList();
        internal int Selected = -1;
        internal int Open = -1;
        internal int Rendered;
        internal float ListWidth = 400f;
        internal Func<Node> Detail = () => new Label("songs").Height(60);
        internal List<int> Activated { get; } = [];
        internal IListViewNode List = null!;

        protected override Node Render()
        {
            var list = new ListView<int>(Items, album => { Rendered++; return new Label($"album {album}"); }, SelectionMode.Single,
                    selected: new Bindable<int>(Selected, album => { Selected = album; Invalidate(); }))
                .Tiles(80f, width => width + 15f, spacing: 10f, padding: 10f)
                .OnActivate(Activated.Add)
                .Expand(Open, Open < 0 ? Empty : Detail())
                .Width(ListWidth).Height(200f);
            List = list;
            return list;
        }

        internal void Change(Action change)
        {
            change();
            Invalidate();
        }
    }

    [Test]
    public async Task EveryTileIsFoundWhereItIs_WhereverAPanelIsOpen()
    {
        var random = new Random(4);
        for (int round = 0; round < 300; round++)
        {
            int count = random.Next(1, 60);
            var tiles = TileGeometry.For(count, random.Next(50, 900), random.Next(20, 200), width => width + 20f,
                random.Next(0, 20), random.Next(0, 20), random.Next(-1, count), random.Next(1, 400));

            Rect previous = default;
            for (int i = 0; i < count; i++)
            {
                var bounds = tiles.TileBounds(i);
                await Assert.That(tiles.IndexAt(bounds.X, bounds.Y)).IsEqualTo(i);
                await Assert.That(tiles.IndexAt(bounds.Right - 0.5f, bounds.Bottom - 0.5f)).IsEqualTo(i);
                await Assert.That(tiles.RowNear(bounds.Center.Y)).IsEqualTo(i / tiles.Columns);
                await Assert.That(i % tiles.Columns == 0 ? bounds.Y >= previous.Bottom : bounds.X >= previous.Right).IsTrue();
                previous = bounds;
            }
            await Assert.That(tiles.Height).IsGreaterThanOrEqualTo(previous.Bottom);
            if (tiles.ExpandedRow >= 0)
            {
                float panelTop = tiles.RowTop(tiles.ExpandedRow) + tiles.Pitch;
                await Assert.That(tiles.IndexAt(tiles.Padding + 1f, panelTop + 0.5f)).IsEqualTo(-1);
                await Assert.That(tiles.RowNear(panelTop + (tiles.ExpandedHeight / 2f))).IsEqualTo(tiles.ExpandedRow);
            }
        }
    }

    [Test]
    public async Task AClickSelectsTheTileUnderIt_AndNothingBetweenTiles()
    {
        var albums = new Albums(20);
        using var app = new RenderHarness(() => albums);
        app.Frame();
        await Assert.That(albums.List.Columns).IsEqualTo(4);

        app.Click(10f + (2 * 97f) + 20f, 60f);
        await Assert.That(albums.Selected).IsEqualTo(2);

        app.Click(5f, 60f);
        await Assert.That(albums.Selected).IsEqualTo(2);
    }

    [Test]
    public async Task TheArrowsMoveBothWays_AndDownReachesAShortLastRow()
    {
        var albums = new Albums(10);
        using var app = new RenderHarness(() => albums);
        app.Frame();
        app.Click(20f, 60f);

        var seen = new List<int>();
        foreach (var key in new[] { Key.Right, Key.Down, Key.Left, Key.Up, Key.End, Key.Home, Key.Right, Key.Right, Key.Right, Key.Down, Key.Down, Key.Down, Key.Right })
        {
            app.Press(key);
            seen.Add(albums.Selected);
        }
        await Assert.That(string.Join(' ', seen)).IsEqualTo("1 5 4 0 9 0 1 2 3 7 9 9 9");

        app.Press(Key.Enter);
        await Assert.That(albums.Activated).IsEquivalentTo([9]);
        // The last row came into view with the selection.
        await Assert.That(albums.List.OffsetY).IsGreaterThan(0f);
    }

    [Test]
    public async Task OnlyTilesNearTheViewAreBuilt_AndScrollingARowBuildsOneRow()
    {
        var albums = new Albums(20_000);
        using var app = new RenderHarness(() => albums);
        app.Frame();
        await Assert.That(albums.Rendered).IsLessThanOrEqualTo(4 * 6);

        app.Wheel(100f, 100f, -50f);
        app.Frame();
        int before = albums.Rendered;
        // Three notches: 144 px, a row and a third.
        app.Wheel(100f, 100f, -1f);
        app.Wheel(100f, 100f, -1f);
        app.Wheel(100f, 100f, -1f);
        await Assert.That(albums.Rendered - before).IsLessThanOrEqualTo(8);
    }

    [Test]
    public async Task ThePanelOpensUnderItsRow_AndTheTileStaysPut()
    {
        var albums = new Albums(400);
        using var app = new RenderHarness(() => albums);
        app.Frame();
        app.Wheel(100f, 100f, -23f);
        float TileTop(int index) => albums.List.RowExtent(index)!.Value.Top - albums.List.OffsetY;
        int first = albums.List.ItemIndexAt(50f, 60f);

        float before = TileTop(first);
        albums.Change(() => albums.Open = first);
        app.Frame();
        await Assert.That(MathF.Abs(TileTop(first) - before)).IsLessThan(0.01f);
        // The row after it moved down by the panel and its gap.
        await Assert.That(TileTop(first + 4) - TileTop(first)).IsEqualTo(albums.List.RowExtent(first)!.Value.Height + 10f + 70f);

        // Another opens below while that one closes: the one clicked is again where it was, or scrolled
        // up only as far as its panel needs.
        int next = first + 4;
        float nextBefore = TileTop(next);
        albums.Change(() => albums.Open = next);
        app.Frame();
        await Assert.That(TileTop(next)).IsLessThanOrEqualTo(nextBefore + 0.01f);
        float panelBottom = TileTop(next) + albums.List.RowExtent(next)!.Value.Height + 10f + 60f;
        await Assert.That(panelBottom).IsLessThanOrEqualTo(200f + 10f);
    }

    [Test]
    public async Task ANarrowerListKeepsWhatWasLookedAt()
    {
        var albums = new Albums(4000);
        using var app = new RenderHarness(() => albums);
        app.Frame();
        app.Wheel(100f, 100f, -200f);
        int top = albums.List.ItemIndexAt(50f, 60f);
        await Assert.That(top).IsGreaterThan(100);

        albums.Change(() => albums.ListWidth = 210f);
        app.Frame();
        await Assert.That(albums.List.Columns).IsEqualTo(2);
        int now = albums.List.ItemIndexAt(50f, 60f);
        await Assert.That(Math.Abs(now - top)).IsLessThanOrEqualTo(4);
    }

    private sealed class Counter : Component
    {
        internal static int Mounted;
        internal static int Clicks;
        private int clicks;

        protected override Task OnMounted() { Mounted++; return Task.CompletedTask; }

        protected override Node Render() => new Button($"clicked {clicks}", () => { clicks++; Clicks = clicks; Invalidate(); }).Width(300).Height(40);
    }

    [Test]
    public async Task WhatIsInThePanelKeepsItsStateAndTakesClicks()
    {
        Counter.Mounted = 0;
        Counter.Clicks = 0;
        var albums = new Albums(40) { Detail = () => new Counter() };
        using var app = new RenderHarness(() => albums);
        app.Frame();
        albums.Change(() => albums.Open = 0);
        app.Frame();
        float panelTop = albums.List.RowExtent(0)!.Value.Top + albums.List.RowExtent(0)!.Value.Height + 10f - albums.List.OffsetY;

        app.Click(100f, panelTop + 10f);
        albums.Change(() => { });
        app.Frame();
        app.Click(100f, panelTop + 10f);

        await Assert.That(Counter.Mounted).IsEqualTo(1);
        await Assert.That(Counter.Clicks).IsEqualTo(2);
        await Assert.That(albums.Selected).IsEqualTo(-1);
    }

    [Test]
    public async Task AListInThePanelHasItsOwnClicksAndKeys_AndTheWheelStaysWithTheTiles()
    {
        int song = -1;
        var clicked = new List<int>();
        Albums albums = null!;
        albums = new Albums(400)
        {
            Detail = () => new ListView<int>([10, 11, 12], s => new Label($"song {s}"), SelectionMode.Single,
                    selected: new Bindable<int>(song, s => { song = s; albums.Change(() => { }); }))
                .ItemHeight(20).OnItemClick(clicked.Add).Height(60),
        };
        using var app = new RenderHarness(() => albums);
        app.Frame();
        albums.Change(() => albums.Open = 1);
        app.Frame();
        float panelTop = albums.List.RowExtent(1)!.Value.Top + albums.List.RowExtent(1)!.Value.Height + 10f - albums.List.OffsetY;

        app.Click(100f, panelTop + 25f);
        await Assert.That(song).IsEqualTo(11);
        await Assert.That(albums.Selected).IsEqualTo(-1);
        app.Press(Key.Down);
        await Assert.That(song).IsEqualTo(12);
        await Assert.That(clicked).IsEquivalentTo([11]);

        float before = albums.List.OffsetY;
        app.Wheel(100f, panelTop + 25f, -1f);
        await Assert.That(albums.List.OffsetY).IsGreaterThan(before);
    }

    [Test]
    public async Task NoItemsShowTheEmptyState_AndThenTheTiles()
    {
        var albums = new Albums(0);
        using var app = new RenderHarness(() => albums);
        app.Frame();
        await Assert.That(albums.List.IsTiled).IsFalse();
        albums.Change(() => albums.Items = [1, 2, 3]);
        app.Frame();
        app.Click(20f, 60f);
        await Assert.That(albums.Selected).IsEqualTo(1);
    }
}
