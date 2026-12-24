using Cascade.UI.Backend.Etch;

namespace Cascade.UI.Tests;

/// <summary>Where toasts are painted, and so where they are pressed.</summary>
[NotInParallel]
public sealed class ToastPlaceTests
{
    private const int Width = 1000;
    private const int Height = 600;

    [After(Test)]
    public void PutBack()
    {
        Toast.DismissAll();
        Toast.KeepClear = default;
    }

    [Test]
    [Arguments(ToastPosition.TopLeft, 0, 0)]
    [Arguments(ToastPosition.TopCenter, 1, 0)]
    [Arguments(ToastPosition.TopRight, 2, 0)]
    [Arguments(ToastPosition.BottomLeft, 0, 2)]
    [Arguments(ToastPosition.BottomCenter, 1, 2)]
    [Arguments(ToastPosition.BottomRight, 2, 2)]
    public async Task EachPosition_HasItsOwnStack_ThatGrowsAwayFromItsEdge(ToastPosition position, int column, int row)
    {
        ToastTheme theme = new StillTheme().Toast;
        Show("Elsewhere", position == ToastPosition.TopLeft ? ToastPosition.BottomRight : ToastPosition.TopLeft);
        Show("Older", position);
        Show("Newer", position);
        Guid older = Toast.ActiveToasts[1].Id;
        Guid newer = Toast.ActiveToasts[2].Id;

        Paint();

        Rect near = Toast.HitZones.Single(zone => zone.Id == newer).Bounds;
        Rect far = Toast.HitZones.Single(zone => zone.Id == older).Bounds;
        float x = column switch { 0 => theme.Margin, 1 => (Width - theme.Width) / 2, _ => Width - theme.Margin - theme.Width };
        await Assert.That(near.X).IsEqualTo(x).Within(0.5f);
        await Assert.That(far.X).IsEqualTo(x).Within(0.5f);
        await Assert.That(row == 0 ? near.Y : near.Bottom).IsEqualTo(row == 0 ? theme.Margin : Height - theme.Margin).Within(0.5f);
        await Assert.That(row == 0 ? far.Y - near.Bottom : near.Y - far.Bottom).IsEqualTo(theme.Gap).Within(0.5f);
    }

    [Test]
    public async Task ToastsStayOffTheEdgesTheyAreToKeepClearOf()
    {
        ToastTheme theme = new StillTheme().Toast;
        Toast.KeepClear = new EdgeInsets(10, 20, 64, 30);
        Show("Below", ToastPosition.BottomRight);
        Show("Above", ToastPosition.TopLeft);

        Paint();

        Rect below = Toast.HitZones.Single(zone => zone.Id == Toast.ActiveToasts[0].Id).Bounds;
        Rect above = Toast.HitZones.Single(zone => zone.Id == Toast.ActiveToasts[1].Id).Bounds;
        await Assert.That(below.Bottom).IsEqualTo(Height - 64 - theme.Margin).Within(0.5f);
        await Assert.That(below.Right).IsEqualTo(Width - 20 - theme.Margin).Within(0.5f);
        await Assert.That((above.X, above.Y)).IsEqualTo((30 + theme.Margin, 10 + theme.Margin));
    }

    [Test]
    public async Task WhatNoLongerFitsIsNotPainted_AndTheNewestStays()
    {
        for (int index = 0; index < 40; index++)
        {
            Show($"Number {index}", ToastPosition.BottomLeft);
        }

        Paint();

        await Assert.That(Toast.HitZones.Count).IsBetween(3, 15);
        await Assert.That(Toast.HitZones[0].Id).IsEqualTo(Toast.ActiveToasts[^1].Id);
        await Assert.That(Toast.HitZones.All(zone => zone.Bounds.Y >= 0)).IsTrue();
    }

    private static void Show(string message, ToastPosition position) =>
        Toast.Show(new ToastOptions { Message = message, Position = position, Duration = Duration.Persistent });

    private static void Paint()
    {
        ThemeSwitcher.Apply(new StillTheme());
        using var orchestrator = new FrameOrchestrator(() => { }, () => { });
        using var backend = new EtchBackend();
        orchestrator.RenderBackend = backend;
        orchestrator.BeginFrameCallback = () =>
        {
            backend.Reset();
            return (1UL, (uint)Width, (uint)Height);
        };
        orchestrator.PresentFrameCallback = (_, _) => { };
        orchestrator.MountRoot<Blank>(Width, Height);
        orchestrator.Tick();
    }

    private sealed class Blank : Component
    {
        protected override Node Render() => new Label("Beneath");
    }

    private sealed class StillTheme : FluentTheme
    {
        public StillTheme()
            : base(ThemeMode.Dark)
        {
        }

        public override MotionSet Motion => base.Motion with { ReducedMotion = true };
    }
}
