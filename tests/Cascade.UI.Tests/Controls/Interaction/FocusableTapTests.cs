#pragma warning disable CA2000 // harnesses are disposed by using

using Cascade.UI.Tests.Rendering;

namespace Cascade.UI.Tests;

/// <summary>A row made focusable that does something when tapped is a button: to the keyboard, to screen readers, and to the eye.</summary>
[NotInParallel]
public sealed class FocusableTapTests
{
    private sealed class Rows : Component
    {
        internal readonly NodeRef<Row>[] Refs = [new(), new(), new()];
        internal readonly List<string> Tapped = [];
        internal int Stop;

        protected override Node Render() => new KeyHandler(new ScrollView(new Column(children:
        [
            Make(0).Focusable(Stop == 0 ? TabIndex.Natural : TabIndex.Skip),
            Make(1).Focusable(Stop == 1 ? TabIndex.Natural : TabIndex.Skip),
            Make(2),
        ])))
        {
            KeyDown = key =>
            {
                if (key.Key != Cascade.UI.Key.Down)
                {
                    return false;
                }
                Stop = 1;
                FocusManager.RequestFocus(Refs[1].Node!);
                Invalidate();
                return true;
            },
        };

        private Row Make(int index) => new Row(children: [new Label($"row {index}")]).Width(200).Height(30).Background(ColorValue.FromRgba(1f, 1f, 1f)).Key($"{index}").Ref(Refs[index])
            .OnTap(() =>
            {
                Tapped.Add($"{index}");
                Invalidate();
            });
    }

    private static void Press(RenderHarness app, Key key)
    {
        app.Input.HandleKeyEvent(new NativeKeyEvent { Type = NativeKeyEventType.KeyDown, Key = key });
        app.Input.HandleKeyEvent(new NativeKeyEvent { Type = NativeKeyEventType.KeyUp, Key = key });
        app.Tick();
    }

    /// <summary>The left edge of the second row, where nothing but a ring is drawn.</summary>
    private static byte[] RowTwo(RenderHarness app)
    {
        byte[] frame = app.Frame().Rgba;
        return [.. Enumerable.Range(38, 14).SelectMany(y => frame.AsSpan(((y * (int)RenderHarness.Width) + 1) * 4, 4).ToArray())];
    }

    [Before(Test)]
    [After(Test)]
    public void Forget()
    {
        FocusManager.Reset();
        ControlStateAnimator.Reset();
    }

    [Test]
    public async Task EnterAndSpaceTapIt_AndItKeepsTheFocusWhenShownAnew()
    {
        var rows = new Rows();
        using var app = new RenderHarness(() => rows);
        app.Tick();
        Press(app, Key.Tab);
        await Assert.That(FocusManager.FocusedElement).IsSameReferenceAs((Node)rows.Refs[0].Node!);
        Press(app, Key.Enter);
        Press(app, Key.Space);
        await Assert.That(string.Join(" ", rows.Tapped)).IsEqualTo("0 0");
        await Assert.That(FocusManager.FocusedElement).IsSameReferenceAs((Node)rows.Refs[0].Node!);
    }

    /// <summary>As along a list: Tab stops at one row, and the arrow keys take the stop with them.</summary>
    [Test]
    public async Task ARowThatTabSkipped_IsPressedAndShownOnceTheAppMovesThere()
    {
        var rows = new Rows();
        using var app = new RenderHarness(() => rows);
        app.Tick();
        FocusManager.RequestFocus(rows.Refs[0].Node!);
        await Assert.That(FocusManager.LastFocusWasKeyboard).IsFalse().Because("nobody pressed a key");
        app.Tick();
        byte[] before = RowTwo(app);
        Press(app, Key.Down);
        app.Tick();
        await Assert.That(FocusManager.FocusedElement).IsSameReferenceAs((Node)rows.Refs[1].Node!);
        await Assert.That(FocusManager.LastFocusWasKeyboard).IsTrue();
        await Assert.That(RowTwo(app).AsSpan().SequenceEqual(before)).IsFalse().Because("the ring is drawn, also where a scroll view keeps a picture of the rows");
        await Assert.That((rows.Refs[0].Node!.LayoutData.FocusData!.IsFocusable, rows.Refs[1].Node!.LayoutData.FocusData!.IsFocusable)).IsEqualTo((false, true));
        Press(app, Key.Enter);
        await Assert.That(string.Join(" ", rows.Tapped)).IsEqualTo("1");
    }

    [Test]
    public async Task ItIsAButtonToScreenReaders_OnlyWhenItWasMadeFocusable()
    {
        var rows = new Rows();
        using var app = new RenderHarness(() => rows);
        app.Tick();
        await Assert.That(AccessibilityTreeBuilder.ResolveRole(rows.Refs[0].Node!)).IsEqualTo(AccessibleRole.Button);
        await Assert.That(AccessibilityTreeBuilder.ResolveRole(rows.Refs[1].Node!)).IsEqualTo(AccessibleRole.Button).Because("the arrow keys reach it");
        await Assert.That(AccessibilityTreeBuilder.ResolveRole(rows.Refs[2].Node!)).IsEqualTo(AccessibleRole.None);
    }

    private sealed class LongList : Component
    {
        internal readonly NodeRef<ScrollView> Outer = new();
        internal readonly NodeRef<ScrollView> Inner = new();

        protected override Node Render() => new ScrollView(new Column(children:
        [
            new Row(children: []).Height(300),
            new ScrollView(new Column(children: [.. Enumerable.Range(0, 20).Select(index => new Button($"b{index}", () => { }).Height(40))])).Ref(Inner).Height(120).Width(200),
            new Row(children: []).Height(300),
        ])).Ref(Outer).Height(200).Width(300);
    }

    /// <summary>In a scroll view within a scroll view, there and back again.</summary>
    [Test]
    public async Task WhatAKeyMovesTheFocusTo_IsScrolledIntoView()
    {
        var list = new LongList();
        using var app = new RenderHarness(() => list);
        app.Tick();
        for (int step = 0; step < 45; step++)
        {
            app.Press(Key.Tab, step < 25 ? ModifierKeys.None : ModifierKeys.Shift);
            app.Tick();
            await Assert.That(app.Input.TryGetAbsoluteBounds(FocusManager.FocusedElement!, out Rect at)).IsTrue();
            await Assert.That(at.Y).IsGreaterThanOrEqualTo(-0.01f).Because($"step {step}");
            await Assert.That(at.Bottom).IsLessThanOrEqualTo(200.01f).Because($"step {step}");
        }
        await Assert.That(list.Outer.Node!.Control.Position.Y).IsGreaterThan(0f);
    }

    [Test]
    public async Task AClickDoesNotScroll()
    {
        var list = new LongList();
        using var app = new RenderHarness(() => list);
        app.Tick();
        list.Outer.Node!.Control.MoveTo(0f, 110f);
        app.Tick();
        app.Click(50f, 195f);
        await Assert.That(FocusManager.FocusedElement).IsTypeOf<Button>();
        await Assert.That(list.Outer.Node!.Control.Position.Y).IsEqualTo(110f).Because("it is half in view, and was clicked where it is");
    }
}
