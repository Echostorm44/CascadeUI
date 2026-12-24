namespace Cascade.UI.Tests.Rendering;

/// <summary>Words side by side stand on one line, whichever letters they have.</summary>
public class LineCenteringTests
{
    private static string InterPath => System.IO.Path.Combine(AppContext.BaseDirectory, "fonts", "InterVariable.ttf");

    [Test]
    public async Task WordsInBoxesOfOneHeightShareABaseline()
    {
        float expected = Top("H");
        foreach (string text in new[] { "plays", "tracks", "ace", "Copy", "1,599", "Sigur Rós", "Á", "it's (all) good…", "g" })
        {
            await Assert.That(Top(text)).IsEqualTo(expected).Because(text);
        }
    }

    [Test]
    public async Task SymbolsAreCentredByTheirInk()
    {
        await Assert.That(Top("–")).IsNotEqualTo(Top("H"));
        await Assert.That(Top("_")).IsLessThan(Top("^"));
    }

    private static float Top(string text) => NodePainter.PlaceText(text, new Rect(0, 0, 400, 40), 0, 14, InterPath, 1, TextOverflow.Clip, true, 0)!.Value.Y;
}
