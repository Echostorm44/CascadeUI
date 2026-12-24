#pragma warning disable CA2000, CA1812, CA1861

using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;
using static Cascade.UI.Tests.OverlayTestKit;

namespace Cascade.UI.Tests.Controls;

/// <summary>Cells typed in for all selected rows at once, by F2 or a second click, in a grid that a store fills.</summary>
[NotInParallel]
public sealed class DataGridEditableTests
{
    private sealed record Song(int Id, string Title, string Artist, int Year);

    private sealed class Page : Component
    {
        internal static Page Shown = null!;
        internal List<Song> Songs = [];
        internal readonly List<string> Writes = [];
        internal readonly List<Song> Played = [];
        internal DataGrid<Song> Grid = null!;
        internal bool KeepsUndo;
        internal bool? Confirms = false;
        internal int Locked;
        internal int F2Left;

        public Page()
        {
            Shown = this;
        }

        internal void Refresh() => Invalidate();

        private void Write(string column, IReadOnlyList<Song> songs, string text)
        {
            Writes.Add($"{column} of {string.Join(' ', songs.Select(song => song.Id))}: {text}");
            var ids = songs.Select(song => song.Id).ToHashSet();
            Songs = [.. Songs.Select(song => !ids.Contains(song.Id) ? song : column switch
            {
                "Title" => song with { Title = text },
                "Artist" => song with { Artist = text },
                _ => song with { Year = int.Parse(text, System.Globalization.CultureInfo.InvariantCulture) },
            })];
            Invalidate();
        }

        protected override Node Render()
        {
            var songs = Songs;
            Grid = new DataGrid<Song>(new Bindable<IReadOnlyList<Song>>(songs, _ => { }),
            [
                DataGridColumn<Song>.Computed("Number", song => song.Id).Width(100),
                DataGridColumn<Song>.Computed("Title", song => song.Title).Width(150).Editable(song => song.Title, (chosen, text) => Write("Title", chosen, text), isAllowed: song => song.Id != Locked),
                DataGridColumn<Song>.Computed("Artist", song => song.Artist).Width(150).Editable(song => song.Artist, (chosen, text) => Write("Artist", chosen, text),
                    complete: typed => new[] { "Radiohead", "Ramones" }.FirstOrDefault(name => name.StartsWith(typed, StringComparison.OrdinalIgnoreCase))),
                DataGridColumn<Song>.Computed("Hidden", song => song.Id).Editable(song => "", (_, _) => { }).Visible(false),
                DataGridColumn<Song>.Computed("Year", song => $"({song.Year})").Width(100).Editable(song => $"{song.Year}", (chosen, text) => Write("Year", chosen, text),
                    text => int.TryParse(text, out _) ? null : "A year is a number."),
            ])
                .RowHeight(28)
                .CellSelection(CellSelectionMode.RowOnly)
                .EditMode(GridEditMode.SecondClick)
                .BatchEdit(true)
                .UndoEnabled(KeepsUndo)
                .FindRow(song => songs.FindIndex(other => other.Id == song.Id))
                .OnActivate(Played.Add);
            if (Confirms is { } confirms)
            {
                Grid.BatchEditConfirmation(confirms);
            }

            return new KeyHandler(Grid.Width(500).Height(300))
            {
                KeyDown = key =>
                {
                    F2Left += key.Key == Cascade.UI.Key.F2 ? 1 : 0;
                    return false;
                },
            };
        }
    }

    private FrameOrchestrator window = null!;
    private long now;

    private static Page View => Page.Shown;

    private static ITabularDataNode Table => View.Grid;

    [Before(Test)]
    public void SetUp()
    {
        window = Mount<Page>();
        now = 5000;
        window.Input.TypingClock = () => now;
        View.Songs = [new(1, "Creep", "Radiohead", 1992), new(2, "Karma Police", "Radiohead", 1997), new(3, "Fake Plastic Trees", "radio head", 1995)];
        View.Refresh();
        Settle(window);
        Paint();
    }

    /// <summary>Drawn, the grid knows where the text field is.</summary>
    private static void Paint() => new NodePainter(new DrawContext { Size = new Size(800, 600), PixelRatio = 1f }, new FluentTheme()).Paint(View.Grid);

    /// <summary>As Windows delivers it: the key and then the letter.</summary>
    private void Type(string text)
    {
        foreach (char letter in text)
        {
            window.Input.HandleKeyEvent(new NativeKeyEvent { Key = Enum.Parse<Key>(letter.ToString().ToUpperInvariant()), Type = NativeKeyEventType.KeyDown });
            window.Input.HandleKeyEvent(new NativeKeyEvent { Key = Cascade.UI.Key.None, Character = letter, Type = NativeKeyEventType.KeyDown });
        }
    }

    [After(Test)]
    public void Close() => window.Dispose();

    /// <summary>A place in the cell, that far from its left.</summary>
    private static Point In(int row, int column, float x = 20f)
    {
        var bounds = Table.AbsoluteBounds;
        float[] starts = [0f, 100f, 250f, 400f, 400f];
        return new Point(bounds.X + starts[column] + x, bounds.Y + 32f + (row * 28f) + 14f);
    }

    private void ClickAt(Point at, int count = 1, ModifierKeys modifiers = ModifierKeys.None)
    {
        foreach (var type in new[] { NativeMouseEventType.MouseMove, NativeMouseEventType.MouseDown, NativeMouseEventType.MouseUp })
        {
            window.Input.HandleMouseEvent(new NativeMouseEvent { X = at.X, Y = at.Y, Type = type, Button = NativeMouseButton.Left, ClickCount = count, Modifiers = modifiers });
        }

        window.Tick();
    }

    private void Wait(long milliseconds)
    {
        now += milliseconds;
        window.Tick();
        window.Tick();
    }

    private void Press(Key key, ModifierKeys modifiers = ModifierKeys.None)
    {
        Key(window, key, modifiers);
        window.Tick();
    }

    private static string State() => Table.IsEditing ? $"{Table.EditingRow},{Table.EditingCol}:{Table.EditBuffer}" : "";

    [Test]
    public async Task ASecondClickEditsOnceItIsNotTheFirstOfTwo()
    {
        ClickAt(In(1, 1));
        Wait(2000);
        await Assert.That(State()).IsEqualTo("").Because("the first click selects");
        ClickAt(In(1, 1));
        await Assert.That(State()).IsEqualTo("");
        Wait(InputDispatcher.DoubleClickPause + 1);
        await Assert.That(State()).IsEqualTo("1,1:Karma Police");
        await Assert.That(Table.Editor!.SelectedText).IsEqualTo("Karma Police");
        Type("Lucky");
        Press(Cascade.UI.Key.Enter);
        Settle(window);
        await Assert.That(View.Writes).IsEquivalentTo(["Title of 2: Lucky"]);
        await Assert.That(Table.GetCellText(1, 1)).IsEqualTo("Lucky");
        await Assert.That(State()).IsEqualTo("");
    }

    [Test]
    public async Task ADoubleClickPlaysAndNeverEdits()
    {
        ClickAt(In(1, 1));
        ClickAt(In(1, 1));
        now += 100;
        ClickAt(In(1, 1), count: 2);
        Wait(2000);
        await Assert.That(State()).IsEqualTo("");
        await Assert.That(View.Played.Select(song => song.Id)).IsEquivalentTo([2]);
        ClickAt(In(1, 0));
        Wait(2000);
        await Assert.That(State()).IsEqualTo("").Because("the number can't be edited");
        ClickAt(In(1, 1));
        Press(Cascade.UI.Key.Down);
        Wait(2000);
        await Assert.That(State()).IsEqualTo("").Because("the selection has gone elsewhere");
    }

    [Test]
    public async Task EverySelectedRowIsWrittenAtOnce()
    {
        ClickAt(In(0, 2));
        ClickAt(In(2, 2), modifiers: ModifierKeys.Shift);
        Press(Cascade.UI.Key.F2);
        await Assert.That(State()).IsEqualTo("2,2:").Because("the three have different artists");
        await Assert.That(Table.EditPlaceholder).IsEqualTo("Several values");
        Press(Cascade.UI.Key.Enter);
        await Assert.That(View.Writes).IsEmpty().Because("nothing was typed");
        await Assert.That(Table.SelectedRowCount).IsEqualTo(3);

        Press(Cascade.UI.Key.F2);
        Type("ra");
        await Assert.That(State()).IsEqualTo("2,2:radiohead").Because("the name is completed and what was typed kept");
        await Assert.That(Table.Editor!.SelectedText).IsEqualTo("diohead");
        Press(Cascade.UI.Key.Home);
        Press(Cascade.UI.Key.Delete);
        Type("R");
        Press(Cascade.UI.Key.Enter);
        await Assert.That(View.Writes).IsEquivalentTo(["Artist of 1 2 3: Radiohead"]);

        Press(Cascade.UI.Key.F2);
        Settle(window);
        await Assert.That(State()).IsEqualTo("2,2:Radiohead").Because("they are the same now");
    }

    [Test]
    public async Task ThreeDifferentOnesCanBeEmptied()
    {
        ClickAt(In(0, 2));
        ClickAt(In(2, 2), modifiers: ModifierKeys.Shift);
        Press(Cascade.UI.Key.F2);
        Type("x");
        Press(Cascade.UI.Key.Backspace);
        Press(Cascade.UI.Key.Enter);
        await Assert.That(View.Writes).IsEquivalentTo(["Artist of 1 2 3: "]);
    }

    [Test]
    public async Task WhatIsWrongIsSaidAndNotWritten()
    {
        ClickAt(In(0, 4));
        Press(Cascade.UI.Key.F2);
        await Assert.That(State()).IsEqualTo("0,4:1992").Because("the text to edit is not the one shown");
        Type("MCM");
        await Assert.That(Table.EditProblem).IsEqualTo("A year is a number.");
        foreach (var key in new[] { Cascade.UI.Key.Enter, Cascade.UI.Key.Tab, Cascade.UI.Key.Down })
        {
            Press(key);
            await Assert.That(State()).IsEqualTo("0,4:MCM").Because($"{key} leaves it to be put right");
        }

        ClickAt(In(1, 1));
        await Assert.That(State()).IsEqualTo("");
        await Assert.That(View.Writes).IsEmpty();
    }

    [Test]
    public async Task TabGoesAlongTheRowAndDownTheColumn()
    {
        ClickAt(In(0, 1));
        Press(Cascade.UI.Key.F2);
        Type("A");
        Press(Cascade.UI.Key.Tab);
        await Assert.That(State()).IsEqualTo("0,2:Radiohead");
        Press(Cascade.UI.Key.Tab);
        await Assert.That(State()).IsEqualTo("0,4:1992").Because("the column between is hidden");
        Press(Cascade.UI.Key.Tab, ModifierKeys.Shift);
        Press(Cascade.UI.Key.Tab, ModifierKeys.Shift);
        await Assert.That(State()).IsEqualTo("0,1:A");
        Press(Cascade.UI.Key.Down);
        await Assert.That(State()).IsEqualTo("1,1:Karma Police");
        Type("B");
        Press(Cascade.UI.Key.Down);
        Type("C");
        Press(Cascade.UI.Key.Enter);
        await Assert.That(View.Writes).IsEquivalentTo(["Title of 1: A", "Title of 2: B", "Title of 3: C"]);
        await Assert.That(Table.SelectedRowIndex).IsEqualTo(2);
    }

    [Test]
    public async Task AnEditStaysWithItsRowAndIsWrittenWhenTheFocusLeaves()
    {
        ClickAt(In(2, 1));
        Press(Cascade.UI.Key.F2);
        Type("Lu");
        View.Songs = [.. View.Songs.OrderByDescending(song => song.Id)];
        View.Refresh();
        Settle(window);
        await Assert.That(State()).IsEqualTo("0,1:Lu").Because("the songs were sorted otherwise");
        Type("cky");
        FocusManager.ClearFocus();
        await Assert.That(View.Writes).IsEquivalentTo(["Title of 3: Lucky"]);

        Settle(window);
        FocusManager.RequestFocus(View.Grid);
        Press(Cascade.UI.Key.F2);
        Type("No");
        View.Songs = [.. View.Songs.Where(song => song.Id != 3)];
        View.Refresh();
        Settle(window);
        await Assert.That(State()).IsEqualTo("").Because("the song is gone");
        await Assert.That(View.Writes.Count).IsEqualTo(1);
    }

    [Test]
    public async Task ThePointerPutsTheCaretAndSelects()
    {
        ClickAt(In(1, 1));
        Press(Cascade.UI.Key.F2);
        Paint();
        ClickAt(In(1, 1, 8f));
        await Assert.That(Table.EditCursorPos).IsEqualTo(0);
        await Assert.That(Table.Editor!.HasSelection).IsFalse();
        ClickAt(In(1, 1, 145f), modifiers: ModifierKeys.Shift);
        await Assert.That(Table.Editor!.SelectedText).IsEqualTo("Karma Police");
        ClickAt(In(1, 1, 20f), count: 2);
        await Assert.That(Table.Editor!.SelectedText).IsEqualTo("Karma");
        Mouse(window, NativeMouseEventType.MouseDown, In(1, 1, 8f));
        Mouse(window, NativeMouseEventType.MouseMove, In(1, 1, 145f));
        Mouse(window, NativeMouseEventType.MouseUp, In(1, 1, 145f));
        await Assert.That(Table.Editor!.SelectedText).IsEqualTo("Karma Police");
        await Assert.That(State()).IsEqualTo("1,1:Karma Police");
        Press(Cascade.UI.Key.Escape);
        await Assert.That(State()).IsEqualTo("");
        await Assert.That(View.Writes).IsEmpty();
    }

    [Test]
    public async Task ACellThatMayNotBeEditedLeavesTheKeyToTheApp()
    {
        View.Locked = 2;
        ClickAt(In(1, 1));
        Press(Cascade.UI.Key.F2);
        await Assert.That(State()).IsEqualTo("");
        await Assert.That(View.F2Left).IsEqualTo(1);
        ClickAt(In(0, 1));
        Press(Cascade.UI.Key.F2);
        await Assert.That(State()).IsEqualTo("0,1:Creep");
        await Assert.That(View.F2Left).IsEqualTo(1);
    }

    [Test]
    public async Task OneUndoGivesEveryRowItsOwnBack()
    {
        View.KeepsUndo = true;
        View.Refresh();
        Settle(window);
        ClickAt(In(0, 2));
        ClickAt(In(2, 2), modifiers: ModifierKeys.Shift);
        Press(Cascade.UI.Key.F2);
        Type("Blur");
        Press(Cascade.UI.Key.Enter);
        Settle(window);
        await Assert.That(View.Songs.Select(song => song.Artist)).IsEquivalentTo(["Blur", "Blur", "Blur"]);
        await Assert.That(Table.UndoEdit()).IsTrue();
        Settle(window);
        await Assert.That(View.Songs.Select(song => song.Artist)).IsEquivalentTo(["Radiohead", "Radiohead", "radio head"]);
        await Assert.That(View.Writes).IsEquivalentTo(["Artist of 1 2 3: Blur", "Artist of 1 2: Radiohead", "Artist of 3: radio head"]);
        await Assert.That(Table.UndoEdit()).IsFalse();
    }
}
