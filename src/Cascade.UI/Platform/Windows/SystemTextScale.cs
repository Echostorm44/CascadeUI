namespace Cascade.UI;

/// <summary>How much larger than usual the user wants text: Windows' "Text size", 1 to 2.25.</summary>
internal static class SystemTextScale
{
    internal static float Factor
    {
        get
        {
            // For looking at an app with larger text without changing the computer: a percentage.
            string? forced = Environment.GetEnvironmentVariable("CASCADE_FORCE_TEXT_SCALE");
            if (int.TryParse(forced, System.Globalization.CultureInfo.InvariantCulture, out int percent) && percent is >= 100 and <= 225)
            {
                return percent / 100f;
            }

            return Win32Accessibility.GetTextScaleFactor() / 100f;
        }
    }
}