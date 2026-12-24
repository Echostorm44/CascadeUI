using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Cascade.UI.Tests.Rendering;

/// <summary>A tooltip too long for one line goes on in another, and loses nothing.</summary>
public class TooltipLinesTests
{
    [Test]
    [Arguments("Play", "Play")]
    [Arguments("one two three four", "one two|three four")]
    [Arguments("a wonderfulword b", "a|wonderfulword|b")]
    [Arguments("one\r\ntwo", "one|two")]
    [Arguments("", "")]
    public async Task BrokenBetweenWords(string text, string expected) =>
        await Assert.That(string.Join('|', NodePainter.BreakIntoLines(text, 10f, line => line.Length))).IsEqualTo(expected);
}
