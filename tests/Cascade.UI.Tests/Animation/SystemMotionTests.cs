namespace Cascade.UI.Tests.Animation;

/// <summary>With animations turned off in the system's settings, everything is where it goes at once, under every theme.</summary>
[NotInParallel]
public class SystemMotionTests
{
    [After(Test)]
    public void PutBack()
    {
        SystemMotion.IsReduced = false;
        ControlStateAnimator.Reset();
        ControlStateAnimator.ReducedMotion = false;
    }

    [Test]
    public async Task AnAnimatedValue_IsAtItsTargetAtOnce_AndSaysItIsDone()
    {
        SystemMotion.IsReduced = true;
        var value = new AnimatedValue<float>(0f) { Scheduler = new AnimationScheduler() };
        int completed = 0;
        value.Completed += () => completed++;

        value.AnimateTo(10f, AnimationModel.Spring.Standard);

        await Assert.That(value.Current).IsEqualTo(10f);
        await Assert.That(value.IsAnimating).IsFalse();
        await Assert.That(completed).IsEqualTo(1);
    }

    [Test]
    public async Task WaitingForAnAnimation_EndsToo()
    {
        SystemMotion.IsReduced = true;
        var value = new AnimatedValue<float>(0f) { Scheduler = new AnimationScheduler() };

        Task waiting = value.AnimateToAsync(1f, AnimationModel.Spring.Standard, CancellationToken.None);

        await Assert.That(waiting.IsCompletedSuccessfully).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ControlsMove_UnlessTheUserDoesNotWantThemTo(bool isReduced)
    {
        SystemMotion.IsReduced = isReduced;
        var painter = new NodePainter(new DrawContext { Size = new Size(200, 100), PixelRatio = 1f }, new FluentTheme());

        painter.Paint(new Label("Still"));

        await Assert.That(ControlStateAnimator.ReducedMotion).IsEqualTo(isReduced);
    }
}
