using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Cascade.UI.Tests.Core;

/// <summary>One line of text while it is typed. In what is expected, | is the caret and [ the other end of what is selected.</summary>
public class LineEditorTests
{
    private static string Shown(LineEditor editor)
    {
        string text = editor.Text.Insert(editor.Caret, "|");
        return editor.HasSelection ? text.Insert(editor.Anchor + (editor.Anchor > editor.Caret ? 1 : 0), "[") : text;
    }

    [Test]
    [Arguments(Key.Left, false, false, "The Cur|e")]
    [Arguments(Key.Left, true, false, "The |Cure")]
    [Arguments(Key.Left, false, true, "The Cur|e[")]
    [Arguments(Key.Left, true, true, "The |Cure[")]
    [Arguments(Key.Home, false, false, "|The Cure")]
    [Arguments(Key.Home, false, true, "|The Cure[")]
    [Arguments(Key.Backspace, false, false, "The Cur|")]
    [Arguments(Key.Backspace, true, false, "The |")]
    [Arguments(Key.Right, false, false, "The Cure|")]
    [Arguments(Key.Delete, false, false, "The Cure|")]
    public async Task FromTheEnd(Key key, bool isCtrl, bool isShift, string expected)
    {
        var editor = new LineEditor { Text = "The Cure" };
        await Assert.That(editor.Press(key, isCtrl, isShift)).IsTrue();
        await Assert.That(Shown(editor)).IsEqualTo(expected);
    }

    [Test]
    [Arguments(Key.Right, false, false, "T|he Cure")]
    [Arguments(Key.Right, true, false, "The |Cure")]
    [Arguments(Key.Right, true, true, "[The |Cure")]
    [Arguments(Key.End, false, true, "[The Cure|")]
    [Arguments(Key.Delete, false, false, "|he Cure")]
    [Arguments(Key.Delete, true, false, "|Cure")]
    [Arguments(Key.Backspace, false, false, "|The Cure")]
    public async Task FromTheStart(Key key, bool isCtrl, bool isShift, string expected)
    {
        var editor = new LineEditor { Text = "The Cure", Caret = 0 };
        editor.Press(key, isCtrl, isShift);
        await Assert.That(Shown(editor)).IsEqualTo(expected);
    }

    [Test]
    public async Task WhatIsSelectedIsReplacedLeftAndDeletedWhole()
    {
        var editor = new LineEditor { Text = "The Cure" };
        editor.SelectWordAt(5);
        await Assert.That(Shown(editor)).IsEqualTo("The [Cure|");
        await Assert.That(editor.SelectedText).IsEqualTo("Cure");
        editor.Press(Key.Left);
        await Assert.That(Shown(editor)).IsEqualTo("The |Cure");
        editor.Select(4, 8);
        editor.Insert("Who");
        await Assert.That(Shown(editor)).IsEqualTo("The Who|");
        editor.SelectAll();
        editor.Press(Key.Delete);
        await Assert.That(Shown(editor)).IsEqualTo("|");
    }

    [Test]
    public async Task ALetterWithItsAccentIsOneAndSoIsAnEmoji()
    {
        var editor = new LineEditor { Text = "e\u0301\U0001F3B5" };
        editor.Press(Key.Left);
        await Assert.That(editor.Caret).IsEqualTo(2);
        editor.Press(Key.Backspace);
        await Assert.That(editor.Text).IsEqualTo("\U0001F3B5");
        editor.Press(Key.Delete);
        await Assert.That(editor.Text).IsEqualTo("");
    }

    [Test]
    public async Task PastedLinesBecomeOne()
    {
        var editor = new LineEditor { Text = "" };
        editor.Paste("one\r\ntwo\tthree\r\n");
        await Assert.That(editor.Text).IsEqualTo("one two three");
    }
}
