#pragma warning disable CA2000 // harnesses are disposed by using

using Cascade.UI.Tests.Rendering;

namespace Cascade.UI.Tests.Controls;

/// <summary>A list as it is on screen, where the pointer hits what is in the row and not the row.</summary>
[NotInParallel]
public class ListViewRowContentTests
{
    private sealed class Songs : Component
    {
        internal string? Selected;
        internal List<string> Activated { get; } = [];

        protected override Node Render() => new ListView<string>(["one", "two", "three", "four"],
                song => new Row(children: [new Label(song).Grow(1), new Button("more", () => { })]).Height(40),
                SelectionMode.Single,
                selected: new Bindable<string>(Selected!, song => { Selected = song; Invalidate(); }))
            .ItemHeight(40)
            .Reorderable(true)
            .OnActivate(Activated.Add);
    }

    [Test]
    public async Task AClickOnTheLabelOfARowLeavesTheKeysWithTheList()
    {
        var songs = new Songs();
        using var app = new RenderHarness(() => songs);
        app.Frame();

        app.Click(20f, 60f);
        app.Frame();
        await Assert.That(songs.Selected).IsEqualTo("two");
        app.Press(Key.Enter);
        app.Press(Key.Down);
        app.Frame();
        app.Press(Key.Enter);
        await Assert.That(string.Join(' ', songs.Activated)).IsEqualTo("two three");
    }
}
