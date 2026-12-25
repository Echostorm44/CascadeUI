using TUnit.Core;

namespace Cascade.UI.Tests;

/// <summary>
/// A list that is scrolled lays out every text that comes into view, so a layout may leave behind
/// only what it returns and what is kept in the caches.
/// </summary>
[NotInParallel]
public sealed class TextLayoutAllocationTests
{
    [Test]
    [Arguments(1000f)]
    [Arguments(60f)]
    public async Task ALayoutKeepsOnlyItsResult(float maxWidth)
    {
        var options = new TextLayoutOptions
        {
            FontPath = System.IO.Path.Combine(AppContext.BaseDirectory, "fonts", "InterVariable.ttf"),
            FontSize = 14f,
            MaxWidth = maxWidth,
            NoWrap = true,
            Overflow = TextOverflow.Ellipsis,
        };
        const int Count = 200;
        string[] texts = [.. Enumerable.Range(0, Count * 2).Select(i => $"The name of song number {i:D4}")];
        for (int i = 0; i < Count; i++)
        {
            TextLayoutEngine.Layout(texts[i], options);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = Count; i < Count * 2; i++)
        {
            TextLayoutEngine.Layout(texts[i], options);
        }
        long each = (GC.GetAllocatedBytesForCurrentThread() - before) / Count;

        await Assert.That(each).IsLessThan(1400);
    }

    [Test]
    public async Task MarkingRightToLeftGlyphsLeavesTheShapedOnesAlone()
    {
        var options = new TextLayoutOptions
        {
            FontPath = System.IO.Path.Combine(AppContext.BaseDirectory, "fonts", "InterVariable.ttf"),
            FontSize = 14.25f,
        };
        const string Hebrew = "\u05E9\u05DC\u05D5\u05DD";
        var first = TextLayoutEngine.Layout(Hebrew, options);
        var other = TextLayoutEngine.Layout(Hebrew, options with { LineHeightMultiplier = 2f });

        await Assert.That(first.Lines[0].Glyphs.All(glyph => glyph.Rtl)).IsTrue();
        await Assert.That(other.Lines[0].Glyphs).IsEquivalentTo(first.Lines[0].Glyphs);
        await Assert.That(ReferenceEquals(other.Lines[0].Glyphs, first.Lines[0].Glyphs)).IsFalse();
    }
}