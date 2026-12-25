namespace Cascade.UI;

/// <summary>
/// Manages the active theme and provides reactive notification when the
/// theme changes at runtime. Components that read <see cref="Current"/>
/// in their <c>Render()</c> method automatically re-render when the theme
/// switches.
/// </summary>
/// <remarks>
/// <para>
/// A theme in <see cref="ThemeMode.System"/> is light or dark as the system is, and changes with it
/// while the app runs. Which theme is applied is explicit: developers who want another on each
/// platform write that logic themselves:
/// </para>
/// <code>
/// ThemeSwitcher.Apply(OperatingSystem.IsMacOS()
///     ? new AppleTheme()
///     : new FluentTheme());
/// </code>
/// </remarks>
public static class ThemeSwitcher
{
    private static readonly object syncLock = new();
    private static CascadeTheme currentTheme = new FluentTheme();
    private static bool isDarkMode;

    /// <summary>The applied theme that goes with the system, whose light or dark self is current; or null.</summary>
    private static CascadeTheme? followsSystem;
    private static bool useHighContrast;

    /// <summary>The theme that was applied, before the system's contrast colours were put on it.</summary>
    private static CascadeTheme applied = currentTheme;

    /// <summary>The system's contrast colours, while the current theme is in them.</summary>
    private static ColorSet? contrast;
    private static bool isContrastDark;
    private static volatile int version;
    private static readonly List<Action> listeners = [];

    /// <summary>
    /// Monotonic counter bumped whenever the active theme, dark-mode, or
    /// high-contrast setting changes. Retained render caches (e.g. a
    /// <see cref="ScrollView"/>'s composited layer texture) compare against this
    /// to detect appearance-only changes — a theme switch recolours and restyles
    /// content without altering its structure or size, so the layout-based
    /// recapture heuristics never fire on their own. Read without locking; a
    /// stale read at worst defers a recapture by one frame.
    /// </summary>
    internal static int Version => version;

    /// <summary>
    /// The currently active theme. Reading this in <c>Render()</c> creates
    /// a reactive dependency — the component re-renders when the theme changes.
    /// </summary>
    public static CascadeTheme Current
    {
        get
        {
            lock (syncLock)
            {
                return currentTheme;
            }
        }
    }

    /// <summary>
    /// Whether dark mode is active. When true, themes should use their
    /// <c>DarkColors</c> palette.
    /// </summary>
    public static bool IsDarkMode
    {
        get
        {
            lock (syncLock)
            {
                return contrast is null ? isDarkMode : isContrastDark;
            }
        }
    }

    /// <summary>
    /// Whether high-contrast mode is active. When true, themes should use
    /// their <c>HighContrastLightColors</c> or <c>HighContrastDarkColors</c>.
    /// </summary>
    public static bool UseHighContrast
    {
        get
        {
            lock (syncLock)
            {
                return useHighContrast || contrast is not null;
            }
        }
    }

    /// <summary>
    /// Applies a new theme, notifying all listeners to re-render. One in <see cref="ThemeMode.System"/>
    /// is applied as the system is, light or dark, and follows it until another theme is applied or
    /// <see cref="SetDarkMode"/> is called.
    /// </summary>
    public static void Apply(CascadeTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        bool follows = theme.Mode == ThemeMode.System;
        bool isSystemDark = follows && SystemAppearance.IsDark;
        CascadeTheme resolved = follows ? theme.WithMode(isSystemDark ? ThemeMode.Dark : ThemeMode.Light) : theme;
        List<Action> snapshot;
        lock (syncLock)
        {
            followsSystem = follows ? theme : null;
            if (follows)
            {
                isDarkMode = isSystemDark;
            }

            applied = resolved;
            PutOnContrast(SystemContrast.Read());
            version++;
            snapshot = [.. listeners];
        }
        NotifyListeners(snapshot);
    }

    /// <summary>Called with the lock held.</summary>
    private static void PutOnContrast(ColorSet? colors)
    {
        CascadeTheme inContrast = colors is null ? applied : applied.WithContrast(colors);
        // A theme that has no such colours stays as it is, and so does all that is drawn beside it.
        contrast = ReferenceEquals(inContrast, applied) ? null : colors;
        isContrastDark = contrast is not null && SystemContrast.IsDark(contrast);
        currentTheme = inContrast;
    }

    /// <summary>
    /// Looks at the system's settings again: light or dark, for a theme that follows it, and the
    /// contrast theme. Does nothing when they are the same.
    /// </summary>
    internal static void FollowSystem()
    {
        CascadeTheme? follower;
        bool wasDark;
        lock (syncLock)
        {
            follower = followsSystem;
            wasDark = isDarkMode;
        }

        if (follower is not null && SystemAppearance.IsDark != wasDark)
        {
            Apply(follower);
            return;
        }

        List<Action> snapshot;
        ColorSet? colors = SystemContrast.Read();
        lock (syncLock)
        {
            ColorSet? before = contrast;
            CascadeTheme themeBefore = currentTheme;
            PutOnContrast(colors);
            if (before == contrast)
            {
                currentTheme = themeBefore;
                return;
            }

            version++;
            snapshot = [.. listeners];
        }
        NotifyListeners(snapshot);
    }

    /// <summary>
    /// Switches between light and dark mode, notifying all listeners.
    /// </summary>
    public static void SetDarkMode(bool dark)
    {
        List<Action> snapshot;
        lock (syncLock)
        {
            followsSystem = null;
            if (isDarkMode == dark)
            {
                return;
            }
            isDarkMode = dark;
            version++;
            snapshot = [.. listeners];
        }
        NotifyListeners(snapshot);
    }

    /// <summary>
    /// Toggles dark mode on or off.
    /// </summary>
    public static void ToggleDarkMode()
    {
        SetDarkMode(!IsDarkMode);
    }

    /// <summary>
    /// Enables or disables high-contrast mode, notifying all listeners.
    /// </summary>
    public static void SetHighContrast(bool highContrast)
    {
        List<Action> snapshot;
        lock (syncLock)
        {
            if (useHighContrast == highContrast)
            {
                return;
            }
            useHighContrast = highContrast;
            version++;
            snapshot = [.. listeners];
        }
        NotifyListeners(snapshot);
    }

    /// <summary>
    /// Returns the active <see cref="ColorSet"/> for the current theme,
    /// taking into account dark mode and high-contrast settings.
    /// </summary>
    public static ColorSet ActiveColors
    {
        get
        {
            lock (syncLock)
            {
                if (contrast is not null)
                {
                    return contrast;
                }

                if (useHighContrast)
                {
                    var hc = isDarkMode
                        ? currentTheme.HighContrastDarkColors
                        : currentTheme.HighContrastLightColors;
                    if (hc != null)
                    {
                        return hc;
                    }
                }
                return isDarkMode ? currentTheme.DarkColors : currentTheme.LightColors;
            }
        }
    }

    /// <summary>
    /// Registers a callback invoked when the theme, dark mode, or high-contrast
    /// settings change. Returns a disposable that removes the listener.
    /// </summary>
    public static IDisposable Subscribe(Action onChanged)
    {
        ArgumentNullException.ThrowIfNull(onChanged);
        lock (syncLock)
        {
            listeners.Add(onChanged);
        }
        return new ThemeSubscription(onChanged);
    }

    private static void NotifyListeners(List<Action> snapshot)
    {
        foreach (var listener in snapshot)
        {
            listener();
        }
    }

    /// <summary>Resets to defaults. For testing only.</summary>
    internal static void Reset()
    {
        lock (syncLock)
        {
            currentTheme = applied = new FluentTheme();
            contrast = null;
            isDarkMode = false;
            useHighContrast = false;
            followsSystem = null;
            version++;
            listeners.Clear();
        }
    }

    private sealed class ThemeSubscription : IDisposable
    {
        private readonly Action callback;

        public ThemeSubscription(Action callback)
        {
            this.callback = callback;
        }

        public void Dispose()
        {
            lock (syncLock)
            {
                listeners.Remove(callback);
            }
        }
    }
}
