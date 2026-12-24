using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The text entry of the native windows: typing, caret, selection by mouse, scroll, input method and on-screen keyboard.
/// Every character is painted 10 units wide, an ideograph or syllable 20.</summary>
public class NativeTextFieldTests
{
    const string Ga = "\uac00", Han = "\ud55c";      // two Korean syllables

    static double[] Pens(string s)
    {
        var at = new double[s.Length + 1];
        for (int i = 0; i < s.Length; i++) at[i + 1] = at[i] + (s[i] >= 0x2e80 ? 20 : 10);
        return at;
    }

    static (Player P, NativeTextField F) Make(double room = 101, int maxChars = 0, string restrict = null)
    {
        var p = new Player(new Runtime(), new JsonObject
        {
            ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 },
            ["symbols"] = new JsonObject(), ["root"] = new JsonObject(),
        });
        return (p, new NativeTextField(p, p.Stage, "m_input", maxChars, restrict) { Pens = Pens, Room = room });
    }

    static void Type(Player p, string s) { foreach (var c in s) p.Key(0, c, true); }

    [Test]
    public void KeysTypeAtTheCaretAndTheWindowHearsOfIt()
    {
        var (p, f) = Make();
        var heard = new List<string>();
        f.Changed += () => heard.Add(f.Text);
        Type(p, "x");
        Assert.That(f.Text, Is.Empty, "no focus");
        f.Focus(true);
        Type(p, "ac");
        p.Key(37, 0, true);     // left
        Type(p, "b");
        Assert.That(f.Update(null), Is.True);
        Assert.That((f.Shown, f.CaretX, f.Start), Is.EqualTo(("abc", 20.0, 0.0)));
        Assert.That(heard, Is.EqualTo(new[] { "a", "ac", "abc" }));
        f.SetText("other");
        Assert.That(heard, Has.Count.EqualTo(3), "a text set by the window is no typing");
        f.Update(null);
        Assert.That(f.CaretX, Is.EqualTo(50));
        Assert.That(p.RT.Errors, Is.Empty);
    }

    [Test]
    public void FocusIsToldOnceEachWay()
    {
        var (_, f) = Make();
        var focus = new List<bool>();
        f.FocusChanged += focus.Add;
        f.Focus(true); f.Focus(true); f.Focus(false); f.Focus(false);
        Assert.That(focus, Is.EqualTo(new[] { true, false }));
    }

    [Test]
    public void TheCaretStaysInTheRoomAndNoGapOpensAtTheEnd()
    {
        var (p, f) = Make();
        f.Focus(true);
        Type(p, "0123456789");
        f.Update(null);
        Assert.That((f.Start, f.CaretX), Is.EqualTo((0.0, 100.0)), "fills the room");
        Type(p, "abcde");
        f.Update(null);
        Assert.That((f.Start, f.CaretX), Is.EqualTo((-50.0, 100.0)));
        for (int i = 0; i < 5; i++) p.Key(37, 0, true);
        f.Update(null);
        Assert.That((f.Start, f.CaretX), Is.EqualTo((-50.0, 50.0)), "a caret in sight does not move the text");
        p.Key(36, 0, true);     // home
        f.Update(null);
        Assert.That((f.Start, f.CaretX), Is.EqualTo((0.0, 0.0)));
        p.Key(35, 0, true);     // end
        f.Update(null);
        for (int i = 0; i < 3; i++) p.Key(8, 0, true);
        f.Update(null);
        Assert.That((f.Start, f.CaretX), Is.EqualTo((-20.0, 100.0)), "the text follows its end");
        f.Focus(false);
        f.Update(null);
        Assert.That(f.Start, Is.EqualTo(0), "without the focus its beginning shows");
    }

    [Test]
    public void ANarrowTextStandsWhereItsFieldAligns()
    {
        var (_, f) = Make();
        f.SetText("1234");
        foreach (var (align, start) in new[] { (0.0, 0.0), (0.5, 30.0), (1.0, 60.0) })
        {
            f.Align = align;
            f.Update(null);
            Assert.That(f.Start, Is.EqualTo(start), $"{align}");
        }
    }

    [Test]
    public void TheMouseSetsTheCaretDragsASelectionAndPicksWords()
    {
        var (_, f) = Make(room: 301);
        f.SetText("one two three");
        f.Update(null);
        f.Press(44, false, 1000);
        f.Update(null);
        Assert.That((f.Focused, f.CaretX, f.Selected), Is.EqualTo((true, 40.0, (0, 0))));
        f.Drag(12);
        f.Update(null);
        Assert.That((f.Selected, f.CaretX, f.SelectedAt), Is.EqualTo(((1, 4), 10.0, (10.0, 40.0))), "leftwards: the caret leads");
        f.Release();
        f.Drag(200);
        f.Update(null);
        Assert.That(f.Selected, Is.EqualTo((1, 4)), "let go");
        f.Press(96, true, 2000);
        f.Release();
        f.Update(null);
        Assert.That(f.Selected, Is.EqualTo((4, 10)), "Shift extends from where the selection began");
        f.Press(52, false, 5000); f.Release();
        f.Press(52, false, 5200); f.Release();
        f.Update(null);
        Assert.That(f.Selected, Is.EqualTo((4, 7)), "second press: the word");
        f.Press(52, false, 5400); f.Release();
        f.Update(null);
        Assert.That(f.Selected, Is.EqualTo((0, 13)), "third press: all");
        f.Press(52, false, 9000);
        f.Update(null);
        Assert.That((f.Selected, f.CaretX), Is.EqualTo(((0, 0), 50.0)));
    }

    [Test]
    public void APressOnAScrolledTextFindsTheCharacterThatIsDrawnThere()
    {
        var (p, f) = Make();
        f.Focus(true);
        Type(p, "0123456789abcde");
        f.Update(null);
        f.Press(21, false, 1);
        Assert.That(f.Field.caretIndex, Is.EqualTo(7));
        f.Drag(-30);
        Assert.That(f.Field.caretIndex, Is.EqualTo(2), "a drag beside the room goes on into the text");
    }

    [Test]
    public void ACharacterOfTwoHalvesIsNeverCutByTheMouse()
    {
        var (_, f) = Make();
        f.Pens = s => { var a = Pens(s); return a; };
        f.SetText("a\ud83d\ude00b");     // a smiling face between two letters
        f.Update(null);
        f.Press(28, false, 1);     // nearest to the edge between the halves
        Assert.That(f.Field.caretIndex, Is.EqualTo(3));
    }

    [Test]
    public void ALinksNameKeepsItsColour()
    {
        var (_, f) = Make();
        f.Field.htmlText = "ab<font color=\"#50f225\">cde</font> ";
        f.Update(null);
        Assert.That((f.Shown, f.ColorCount), Is.EqualTo(("abcde ", 1)));
        Assert.That(f.ColorAt(0), Is.EqualTo((20.0, 50.0, 0x50f225u)));
        f.Room = 41;       // cut at the room's edge
        f.Update(null);
        Assert.That(f.ColorAt(0), Is.EqualTo((20.0, 41.0, 0x50f225u)));
        f.SetText("plain");
        f.Update(null);
        Assert.That(f.ColorCount, Is.Zero);
    }

    [Test]
    public void WhatIsComposedIsShownUnderlinedButNotYetText()
    {
        var (p, f) = Make();
        var comp = new ImeComposition();
        f.Focus(true);
        Type(p, "ab");
        p.Key(37, 0, true);
        comp.Update(Han, 0, 1);
        Assert.That(f.Update(comp), Is.True);
        Assert.That((f.Shown, f.Text, f.Composing), Is.EqualTo(("a" + Han + "b", "ab", true)));
        Assert.That((f.Composed, f.Clause, f.CaretX), Is.EqualTo(((10.0, 30.0), (10.0, 30.0), 30.0)));
        Assert.That(f.Update(comp), Is.False);
        // the input method commits it: the composition goes and the syllable comes as a key
        comp.Clear();
        Type(p, Han);
        f.Update(comp);
        Assert.That((f.Shown, f.Text, f.Composing, f.Composed), Is.EqualTo(("a" + Han + "b", "a" + Han + "b", false, (0.0, 0.0))));
        Assert.That(f.CaretX, Is.EqualTo(30));
    }

    [Test]
    public void SendingFinishesTheSyllableOnce()
    {
        var (p, f) = Make();
        var comp = new ImeComposition();
        f.Focus(true);
        Type(p, Ga);
        comp.Update(Han, 1, 0);
        f.Update(comp);
        Assert.That(f.Finish(comp), Is.True);
        Assert.That((f.Text, comp.Active), Is.EqualTo((Ga + Han, false)));
        Assert.That(f.Finish(comp), Is.False);
        Assert.That(comp.Repeats(Han[0]), Is.True, "the input method commits it too when it is told to drop it");
        Assert.That(comp.Repeats(Han[0]), Is.False, "the same syllable typed again");

        comp.Update(Han, 1, 0); comp.Finish();
        Assert.That(comp.Repeats('x'), Is.False);
        Assert.That(comp.Repeats(Han[0]), Is.False, "another key came first");
        comp.Update(Han, 1, 0); comp.Finish();
        for (int i = 0; i < ImeComposition.FinishFrames; i++) comp.Tick();
        Assert.That(comp.Repeats(Han[0]), Is.False, "too late to be the same one");
    }

    [Test]
    public void AComposedSyllableOverMaxCharsIsNotTaken()
    {
        var (p, f) = Make(maxChars: 2);
        var comp = new ImeComposition();
        f.Focus(true);
        Type(p, "ab");
        comp.Update(Ga, 1, 0);
        f.Finish(comp);
        Assert.That(f.Text, Is.EqualTo("ab"));
    }

    [Test]
    public void AnOnScreenKeyboardIsGivenTheTextAgainOnlyWhenItCannotKnow()
    {
        var (p, f) = Make(room: 301, maxChars: 8, restrict: "0-9");
        f.Focus(true);
        f.Update(null);
        int v = f.KeyboardVersion;
        Type(p, "1234");
        p.Key(8, 0, true);
        Assert.That(f.KeyboardVersion, Is.EqualTo(v), "it typed this itself");
        Type(p, "x");
        Assert.That(f.KeyboardVersion, Is.EqualTo(v + 1), "a refused character is still in its copy");
        Assert.That(f.KeyboardVersion, Is.EqualTo(v + 1), "told once");
        f.Update(null);
        f.Press(11, false, 1);
        Assert.That(f.KeyboardVersion, Is.EqualTo(v + 2), "the caret was put elsewhere");
        f.SetText("");
        Assert.That(f.KeyboardVersion, Is.GreaterThan(v + 2), "sent");
    }

    [Test]
    public void TheKeyboardGetsNoSelectionWhenThereIsNone()
    {
        var (_, f) = Make();
        f.SetText("word");
        var t = PadVirtualKeyboard.ForTextField(f.Field);
        Assert.That((t.Text, t.SelectionStart, t.SelectionEnd), Is.EqualTo(("word", 4, -1)));
        f.Select(3, 1);
        t = PadVirtualKeyboard.ForTextField(f.Field);
        Assert.That((t.SelectionStart, t.SelectionEnd), Is.EqualTo((1, 3)));
    }

    [Test]
    public void AStillFieldCostsNothing()
    {
        var (p, f) = Make();
        f.Focus(true);
        Type(p, "text");
        f.Update(null);
        int v = f.Version;
        long before = GC.GetAllocatedBytesForCurrentThread();
        bool changed = false;
        for (int i = 0; i < 1000; i++) changed |= f.Update(null);
        long used = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That((changed, f.Version, used), Is.EqualTo((false, v, 0L)));
    }

    [Test]
    public void AnotherTextSizeMeasuresAgain()
    {
        var (_, f) = Make(room: 401);
        f.Focus(true);
        f.SetText("abc");
        f.Update(null);
        f.Pens = s => Array.ConvertAll(Pens(s), x => x * 2);
        f.Remeasure();
        Assert.That(f.Update(null), Is.True);
        Assert.That(f.CaretX, Is.EqualTo(60));
    }

    /// <summary>The player can close the system's keyboard while the field keeps the focus; a tap on the field, empty or not, brings
    /// it back. A text put in by the window (a sent line, an older one, a removed link) is told too.</summary>
    [Test]
    public void ATapAsksForAClosedOnScreenKeyboardAgain()
    {
        var (p, f) = Make(room: 301);
        f.Focus(true);
        f.Update(null);
        int v = f.KeyboardVersion;
        f.Press(5, false, 1000); f.Release();
        Assert.That(f.KeyboardVersion, Is.EqualTo(v + 1), "an empty field: the caret goes nowhere");
        f.Press(5, false, 9000); f.Release();
        Assert.That(f.KeyboardVersion, Is.EqualTo(v + 2));
        Type(p, "ab");
        v = f.KeyboardVersion;
        f.SetHtml("");
        Assert.That((f.Text, f.KeyboardVersion), Is.EqualTo(("", v + 1)));
    }
}
