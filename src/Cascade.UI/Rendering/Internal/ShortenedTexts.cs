namespace Cascade.UI;

/// <summary>
/// Texts cut to a width with "…" at the end, or at the start, remembered so that a table showing the same long titles
/// frame after frame cuts each of them once. It holds a few screens' worth and begins again when full.
/// </summary>
internal sealed class ShortenedTexts
{
    private const string Ellipsis = "…";
    private const int MostTexts = 4096;

    private readonly Dictionary<(string Text, float Width, float FontSize, bool KeepsEnd), string> cut = [];

    /// <summary>As much of <paramref name="text"/> as fits in <paramref name="width"/> with an ellipsis after it.</summary>
    /// <param name="measure">How wide a text is at a font size.</param>
    /// <param name="keepsEnd">Whether it is the end that is kept, after the ellipsis.</param>
    internal string Fit(string text, float width, float fontSize, Func<string, float, float> measure, bool keepsEnd = false)
    {
        if (cut.TryGetValue((text, width, fontSize, keepsEnd), out string? known))
        {
            return known;
        }

        if (cut.Count >= MostTexts)
        {
            cut.Clear();
        }

        // The longest piece that fits: this many characters do, and that many don't.
        int fits = 0;
        int tooMany = text.Length;
        while (tooMany - fits > 1)
        {
            int middle = (fits + tooMany) / 2;
            if (measure(Shorten(text, middle, keepsEnd), fontSize) <= width)
            {
                fits = middle;
            }
            else
            {
                tooMany = middle;
            }
        }

        string shortened = Shorten(text, fits, keepsEnd);
        cut.Add((text, width, fontSize, keepsEnd), shortened);
        return shortened;
    }

    private static string Shorten(string text, int length, bool keepsEnd)
    {
        if (keepsEnd)
        {
            int start = text.Length - length;
            return string.Concat(Ellipsis, text.AsSpan(start < text.Length && char.IsLowSurrogate(text[start]) ? start + 1 : start).TrimStart());
        }

        // Never half of a character that takes two.
        if (length > 0 && char.IsHighSurrogate(text[length - 1]))
        {
            length--;
        }

        return string.Concat(text.AsSpan(0, length).TrimEnd(), Ellipsis);
    }
}
