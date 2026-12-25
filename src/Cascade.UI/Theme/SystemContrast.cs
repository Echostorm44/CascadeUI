using System.Runtime.InteropServices;

namespace Cascade.UI;

/// <summary>
/// The colours of the contrast theme the user has turned on in the system (Windows' "Contrast themes"),
/// which are theirs to choose. Known on Windows.
/// </summary>
internal static class SystemContrast
{
    /// <summary>What <c>GetSysColor</c> is asked for. The menu's are in <see cref="SystemColorIndex"/>.</summary>
    private const int Window = 5;
    private const int WindowText = 8;
    private const int HotLight = 26;

    /// <summary>Set by tests, which can't change the machine's setting.</summary>
    internal static Func<int, ColorValue>? Override { get; set; }

    /// <summary>The colours everything is drawn with while a contrast theme is on, or null.</summary>
    internal static ColorSet? Read()
    {
        if (Override is { } set)
        {
            return From(set);
        }

        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        // For looking at an app in contrast colours without changing the computer: "dark" or "light".
        switch (Environment.GetEnvironmentVariable("CASCADE_FORCE_CONTRAST"))
        {
            case "dark":
                return From(NightSky);
            case "light":
                return From(Desert);
        }

        return IsOn() ? From(SystemColor) : null;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static bool IsOn()
    {
        var contrast = new Win32Accessibility.HIGHCONTRAST { cbSize = (uint)Marshal.SizeOf<Win32Accessibility.HIGHCONTRAST>() };
        return Win32Accessibility.SystemParametersInfoHighContrast(Win32Accessibility.SPI_GETHIGHCONTRAST, contrast.cbSize, ref contrast, 0)
            && (contrast.dwFlags & Win32Accessibility.HCF_HIGHCONTRASTON) != 0;
    }

    /// <summary>
    /// The user chose few colours, and nothing may be told by another. What is good or bad has the
    /// colour of the text or of what is chosen, and is told by its words and its picture.
    /// </summary>
    internal static ColorSet From(Func<int, ColorValue> color)
    {
        ColorValue window = color(Window);
        ColorValue text = color(WindowText);
        ColorValue highlight = color(SystemColorIndex.Highlight);
        return new ColorSet
        {
            IsSystemContrast = true,
            Primary = highlight,
            PrimaryText = color(HotLight),
            TextOnPrimary = color(SystemColorIndex.HighlightText),
            Background = window,
            Surface = window,
            // Rows and controls stand out from the window a little, and text is as readable on them.
            SurfaceAlt = ColorValue.Lerp(window, text, 0.1f),
            Border = text,
            Text = text,
            TextMuted = color(SystemColorIndex.GrayText),
            Danger = highlight,
            DangerSubtle = window,
            Success = text,
            SuccessSubtle = window,
            Warning = text,
            WarningSubtle = window,
            Focus = highlight,
        };
    }

    /// <summary>A switch whose two sides differ by more than the place of its knob.</summary>
    internal static ToggleTheme Toggle(ToggleTheme toggle, ColorSet colors) => toggle with
    {
        TrackOnColor = colors.Primary,
        TrackOffColor = colors.TextMuted,
        TrackBorderColor = null,
        ThumbColor = colors.Surface,
    };

    /// <summary>Whether these are light on dark.</summary>
    internal static bool IsDark(ColorSet colors) => Lightness(colors.Surface) < Lightness(colors.Text);

    private static float Lightness(ColorValue color)
    {
        string hex = color.ToHex();
        return (0.299f * Convert.ToInt32(hex.Substring(1, 2), 16)) + (0.587f * Convert.ToInt32(hex.Substring(3, 2), 16)) + (0.114f * Convert.ToInt32(hex.Substring(5, 2), 16));
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static ColorValue SystemColor(int index)
    {
        uint colorRef = Win32.GetSysColor(index);
        return ColorValue.FromRgba((colorRef & 0xFF) / 255f, ((colorRef >> 8) & 0xFF) / 255f, ((colorRef >> 16) & 0xFF) / 255f);
    }

    /// <summary>Two of the contrast themes that Windows has.</summary>
    private static ColorValue NightSky(int index) => index switch
    {
        Window => new("#000000"),
        WindowText => new("#FFFFFF"),
        SystemColorIndex.Highlight => new("#D6B4FD"),
        SystemColorIndex.HighlightText => new("#2B2B2B"),
        HotLight => new("#8080FF"),
        _ => new("#A6A6A6"),
    };

    private static ColorValue Desert(int index) => index switch
    {
        Window => new("#FFFAEF"),
        WindowText => new("#3D3D3D"),
        SystemColorIndex.Highlight => new("#903909"),
        SystemColorIndex.HighlightText => new("#FFF5E3"),
        HotLight => new("#1C5E75"),
        _ => new("#676767"),
    };
}