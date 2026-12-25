using TUnit.Core;

namespace Cascade.UI.Tests;

/// <summary>A contrast theme the user has turned on in the system colours the whole app, and leaves it as it was.</summary>
[NotInParallel]
public sealed class SystemContrastTests
{
    private static readonly ColorValue[] colors = [new("#101010"), new("#FFFF00"), new("#00FFFF"), new("#000080"), new("#8080FF"), new("#A0A0A0")];

    private static ColorValue Color(int index) => index switch { 5 => colors[0], 8 => colors[1], 13 => colors[2], 14 => colors[3], 26 => colors[4], _ => colors[5] };

    [Before(Test)]
    public void Start()
    {
        SystemContrast.Override = null;
        ThemeSwitcher.Reset();
    }

    [After(Test)]
    public void End() => Start();

    [Test]
    public async Task TheUsersColoursAreOnControlsAndWhatIsDrawnBesideThem()
    {
        ThemeSwitcher.Apply(new AppleTheme(ThemeMode.Light));
        int told = 0;
        using IDisposable subscription = ThemeSwitcher.Subscribe(() => told++);
        SystemContrast.Override = Color;
        ThemeSwitcher.FollowSystem();

        await Assert.That(told).IsEqualTo(1);
        await Assert.That(ThemeSwitcher.ActiveColors.Text).IsEqualTo(colors[1]);
        await Assert.That(ThemeSwitcher.Current.Colors).IsEqualTo(ThemeSwitcher.ActiveColors);
        await Assert.That(ThemeSwitcher.IsDarkMode).IsTrue();
        await Assert.That(ThemeSwitcher.UseHighContrast).IsTrue();
        ToggleTheme toggle = ThemeSwitcher.Current.Toggle;
        await Assert.That(new[] { toggle.TrackOnColor, toggle.TrackOffColor, toggle.ThumbColor }.Distinct().Count()).IsEqualTo(3);

        ThemeSwitcher.FollowSystem();
        await Assert.That(told).IsEqualTo(1);

        SystemContrast.Override = null;
        ThemeSwitcher.FollowSystem();
        await Assert.That(told).IsEqualTo(2);
        await Assert.That(ThemeSwitcher.ActiveColors).IsEqualTo(AppleTokens.LightColors);
        await Assert.That(ThemeSwitcher.IsDarkMode).IsFalse();
        await Assert.That(ThemeSwitcher.UseHighContrast).IsFalse();
    }

    [Test]
    public async Task AThemeAppliedMeanwhileIsInThoseColoursToo()
    {
        SystemContrast.Override = Color;
        ThemeSwitcher.Apply(new FluentTheme(ThemeMode.Light));
        await Assert.That(ThemeSwitcher.Current.Colors.Surface).IsEqualTo(colors[0]);
        ThemeSwitcher.Apply(new Material3Theme(ThemeMode.Dark));
        await Assert.That(ThemeSwitcher.Current.Colors.Surface).IsEqualTo(colors[0]);
    }

    [Test]
    public async Task AThemeThatIsNotMadeForItKeepsItsOwnColoursEverywhere()
    {
        SystemContrast.Override = Color;
        ThemeSwitcher.Apply(new Plain());
        await Assert.That(ThemeSwitcher.ActiveColors).IsEqualTo(AppleTokens.LightColors);
        await Assert.That(ThemeSwitcher.Current.Colors).IsEqualTo(AppleTokens.LightColors);
        await Assert.That(ThemeSwitcher.UseHighContrast).IsFalse();
    }

    private sealed class Plain : AppleTheme;
}