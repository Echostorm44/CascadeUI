namespace Cascade.UI.Tests.Rendering;

/// <summary>Texts too long for a table's column.</summary>
public class ShortenedTextsTests
{
    /// <summary>Every character is ten wide.</summary>
    private static float Measure(string text, float fontSize) => text.Length * 10f;

    [Test]
    [Arguments("Smoothed Out Slappy Hours", 100f, "Smoothed…")]
    [Arguments("Smoothed Out Slappy Hours", 110f, "Smoothed O…")]
    [Arguments("abc", 25f, "a…")]
    [Arguments("abc", 5f, "…")]
    [Arguments("ab\U0001F3B5cd", 45f, "ab…")]
    public async Task ItKeepsWhatFits(string text, float width, string expected) =>
        await Assert.That(new ShortenedTexts().Fit(text, width, 13f, Measure)).IsEqualTo(expected);

    [Test]
    [Arguments("Album\\01 Song.mp3", 110f, "…1 Song.mp3")]
    [Arguments("Album\\01 Song.mp3", 100f, "…Song.mp3")]
    [Arguments("ab\U0001F3B5cd", 45f, "…cd")]
    [Arguments("abc", 5f, "…")]
    public async Task ItKeepsTheEndThatFits(string text, float width, string expected) =>
        await Assert.That(new ShortenedTexts().Fit(text, width, 13f, Measure, keepsEnd: true)).IsEqualTo(expected);

    [Test]
    public async Task ATextIsCutOnce()
    {
        ShortenedTexts texts = new();
        int measured = 0;
        float Counted(string text, float fontSize)
        {
            measured++;
            return Measure(text, fontSize);
        }

        string first = texts.Fit("Smoothed Out Slappy Hours", 100f, 13f, Counted);
        int once = measured;
        await Assert.That(texts.Fit("Smoothed Out Slappy Hours", 100f, 13f, Counted)).IsSameReferenceAs(first);
        await Assert.That(measured).IsEqualTo(once);

        // Another width is another text.
        await Assert.That(texts.Fit("Smoothed Out Slappy Hours", 60f, 13f, Counted)).IsEqualTo("Smoot…");
    }
}
