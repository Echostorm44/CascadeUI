using System.Runtime.Versioning;

namespace Cascade.UI.Tests.Platform;

/// <summary>What an app is told when Windows shuts down: its window gets no WM_CLOSE then, and the process just ends.</summary>
[NotInParallel]
[SupportedOSPlatform("windows")]
public class SessionEndingTests
{
    [Test]
    public async Task WindowSaysThatTheSessionEnds_ButNotWhenTheShutdownWasCalledOff()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }
        // A window belongs to the thread that made it, so nothing is awaited while it is there.
        using var window = new Win32Window();
        window.Create("Session", 200, 100, WindowStyle.Normal);
        int ended = 0;
        window.SessionEnding = () => ended++;
        nint agrees = Win32.SendMessageW(window.Handle, Win32.WM_QUERYENDSESSION, 0, 0);
        int afterAsking = ended;
        Win32.SendMessageW(window.Handle, Win32.WM_ENDSESSION, 0, 0);
        int afterCallingOff = ended;
        Win32.SendMessageW(window.Handle, Win32.WM_ENDSESSION, 1, 0);
        int afterEnding = ended;

        await Assert.That(agrees).IsEqualTo((nint)1);
        await Assert.That(afterAsking).IsEqualTo(0);
        await Assert.That(afterCallingOff).IsEqualTo(0);
        await Assert.That(afterEnding).IsEqualTo(1);
    }

    [Test]
    public async Task EveryHandlerRuns_AlsoAfterOneThatFails()
    {
        int ran = 0;
        App.OnSessionEnding(() => throw new IOException("The disk is full."));
        App.OnSessionEnding(() => ran++);
        App.RunSessionEndingHandlers();
        await Assert.That(ran).IsEqualTo(1);
    }
}
