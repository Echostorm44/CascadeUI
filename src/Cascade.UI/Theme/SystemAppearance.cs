namespace Cascade.UI;

/// <summary>
/// Whether the operating system asks apps to be dark, for a theme in <see cref="ThemeMode.System"/>.
/// Known on Windows; elsewhere it is light.
/// </summary>
internal static class SystemAppearance
{
    /// <summary>Set by tests, which can't change the machine's setting.</summary>
    internal static bool? Override { get; set; }

    /// <summary>Windows' "default app mode": HKCU …\Personalize\AppsUseLightTheme = 0.</summary>
    internal static bool IsDark
    {
        get
        {
            if (Override is { } set)
            {
                return set;
            }

            if (!OperatingSystem.IsWindows())
            {
                return false;
            }

            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
        }
    }
}
