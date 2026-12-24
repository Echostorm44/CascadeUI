namespace Cascade.UI.Tests.Platform;

/// <summary>What Windows is told of the buttons under a window's picture in the taskbar, and what a click there does.</summary>
public class TaskbarButtonTests
{
    [Test]
    public async Task TheStructureIsTheOneWindowsReads()
    {
        int size;
        unsafe
        {
            size = sizeof(Win32TaskbarButtons.ThumbButton);
        }
        await Assert.That(size).IsEqualTo(552);
    }

    [Test]
    public async Task AButtonThatIsntUsedIsHidden_AndADisabledOneShownAsSuch()
    {
        var unused = Win32TaskbarButtons.Describe(3, null, 0);
        await Assert.That((unused.Id, unused.Mask, unused.Flags)).IsEqualTo((3u, 0x8u, 0x8u));
        var used = Win32TaskbarButtons.Describe(0, new TaskbarButton(Icons.Play, "Play", () => { }), 77);
        await Assert.That((used.Mask, used.Flags, (long)used.Icon)).IsEqualTo((0xEu, 0u, 77L));
        var disabled = Win32TaskbarButtons.Describe(0, new TaskbarButton(Icons.Play, "Play", () => { }) { IsEnabled = false }, 77);
        await Assert.That(disabled.Flags).IsEqualTo(1u);
    }

    [Test]
    public async Task ATooltipThatIsTooLongIsCutShort_WithItsEndMarked()
    {
        string read;
        unsafe
        {
            var told = Win32TaskbarButtons.Describe(0, new TaskbarButton(Icons.Play, new string('x', 400), () => { }), 0);
            read = new string(told.Tooltip);
        }
        await Assert.That(read.Length).IsEqualTo(259);
    }

    [Test]
    public async Task AClickRunsItsButton_AndOtherCommandsAreLeftAlone()
    {
        using var buttons = new Win32TaskbarButtons();
        List<string> clicked = [];
        buttons.Show(0,
        [
            new TaskbarButton(Icons.SkipBack, "Previous", () => clicked.Add("previous")),
            new TaskbarButton(Icons.Play, "Play", () => clicked.Add("play")) { IsEnabled = false },
        ]);
        await Assert.That(buttons.Click(0x1800_0000)).IsTrue();
        await Assert.That(buttons.Click(0x1800_0001)).IsTrue();
        await Assert.That(buttons.Click(0x1800_0002)).IsFalse();
        await Assert.That(buttons.Click(0x0000_0000)).IsFalse();
        await Assert.That(string.Join(",", clicked)).IsEqualTo("previous");
    }

    [Test]
    public async Task MoreThanSevenAreRefused()
    {
        await Assert.That(() => App.Window.TaskbarButtons = [.. Enumerable.Range(0, 8).Select(_ => new TaskbarButton(Icons.Play, "Play", () => { }))])
            .Throws<ArgumentException>();
    }
}
