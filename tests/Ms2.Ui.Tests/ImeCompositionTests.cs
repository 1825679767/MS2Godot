using System;
using System.Collections.Generic;
using System.IO;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Inline OS IME preedit composition and caret candidate-popup rectangle tracking (IMEManager::HandleFocus,
/// sfr_as3_20.cpp:395-446; GFxManager::GetImeCompositionString / UpdateJapaneseImeComposition, gfxmanager.cpp:582-613).
/// </summary>
public class ImeCompositionTests
{
    [Test]
    public void InsertsPreeditAtCaretAndTracksClauseAndVisualCaret()
    {
        var ime = new ImeComposition();
        Assert.That(ime.Active, Is.False);

        // Hangul syllable U+D55C at end of "hi "
        Assert.That(ime.Update("\uD55C", 0, 1), Is.True);
        Assert.That(ime.Active, Is.True);
        string shown = ime.Compose("hi ", 3, 3, out int cs, out int ce, out int caret, out int cl0, out int cl1);
        Assert.That(shown, Is.EqualTo("hi \uD55C"));
        Assert.That((cs, ce, caret, cl0, cl1), Is.EqualTo((3, 4, 4, 3, 4)));

        // Japanese two-char preedit with second char selected as active clause in the middle of "ab"
        Assert.That(ime.Update("\u304B\u3093", 1, 1), Is.True);
        shown = ime.Compose("ab", 1, 1, out cs, out ce, out caret, out cl0, out cl1);
        Assert.That(shown, Is.EqualTo("a\u304B\u3093b"));
        Assert.That((cs, ce, caret, cl0, cl1), Is.EqualTo((1, 3, 3, 2, 3)));
    }

    [Test]
    public void ReplacesForwardOrBackwardSelectionAndClearsOnCommitOrCancel()
    {
        var ime = new ImeComposition();
        ime.Update("\u4E2D", 0, 1);   // CJK character U+4E2D

        string fwd = ime.Compose("hello world", 0, 5, out int cs, out int ce, out int caret, out _, out _);
        Assert.That(fwd, Is.EqualTo("\u4E2D world"));
        Assert.That((cs, ce, caret), Is.EqualTo((0, 1, 1)));

        string bwd = ime.Compose("hello world", 11, 6, out cs, out ce, out caret, out _, out _);
        Assert.That(bwd, Is.EqualTo("hello \u4E2D"));
        Assert.That((cs, ce, caret), Is.EqualTo((6, 7, 7)));

        Assert.That(ime.Clear(), Is.True);
        Assert.That(ime.Active, Is.False);
        Assert.That(ime.Clear(), Is.False, "redundant clear is a no-op");
        string after = ime.Compose("hello \u4E2D", 7, 7, out cs, out ce, out caret, out int cl0, out int cl1);
        Assert.That(after, Is.EqualTo("hello \u4E2D"));
        Assert.That((cs, ce, caret, cl0, cl1), Is.EqualTo((0, 0, 7, 0, 0)));
    }

    [Test]
    public void ClampsCandidateRectInsideWindowBounds()
    {
        Assert.That(ImeComposition.ClampImeRect(120.4f, 340.6f, 1f, 18f, 1280, 720), Is.EqualTo((120, 341, 1, 18)));
        Assert.That(ImeComposition.ClampImeRect(-20f, -10f, 0f, 0f, 1280, 720), Is.EqualTo((0, 0, 1, 1)));
        Assert.That(ImeComposition.ClampImeRect(2000f, 900f, 10f, 20f, 1280, 720), Is.EqualTo((1270, 700, 10, 20)));
    }

    [Test]
    public void DroppingACompositionKeepsTheInputMethodOn()
    {
        var active = new List<bool>();
        int rects = 0;
        var w = new WindowIme(active.Add);
        w.Drop();
        Assert.That(active, Is.Empty, "off: nothing to drop");
        w.Sync(true, () => false);
        w.SyncRect(1, 2, 1, 16, (_, _) => { }, (_, _, _, _) => rects++);
        w.Drop();
        Assert.That(active, Is.EqualTo(new[] { true, false, true }));
        w.SyncRect(1, 2, 1, 16, (_, _) => { }, (_, _, _, _) => rects++);
        Assert.That(rects, Is.EqualTo(2), "the system forgot the place with it");
    }

    [Test]
    public void WindowImeSyncRectDeduplicatesAndResetsOnBlurOrDeactivate()
    {
        var active = new List<bool>();
        var pos = new List<(int X, int Y)>();
        var rects = new List<(int X, int Y, int W, int H)>();
        var w = new WindowIme(active.Add);

        // Inactive: SyncRect does nothing
        w.SyncRect(10, 20, 1, 16, (x, y) => pos.Add((x, y)), (x, y, rw, rh) => rects.Add((x, y, rw, rh)));
        Assert.That(pos, Is.Empty);

        // Active: emits bottom-left pos and rect once, deduplicates identical frames
        w.Sync(true, () => false);
        w.SyncRect(10, 20, 1, 16, (x, y) => pos.Add((x, y)), (x, y, rw, rh) => rects.Add((x, y, rw, rh)));
        w.SyncRect(10, 20, 1, 16, (x, y) => pos.Add((x, y)), (x, y, rw, rh) => rects.Add((x, y, rw, rh)));
        Assert.That(pos, Is.EqualTo(new[] { (10, 36) }));
        Assert.That(rects, Is.EqualTo(new[] { (10, 20, 1, 16) }));

        // Caret moved: emits again
        w.SyncRect(24, 20, 1, 16, (x, y) => pos.Add((x, y)), (x, y, rw, rh) => rects.Add((x, y, rw, rh)));
        Assert.That(pos, Has.Count.EqualTo(2));

        // Focus lost then regained: re-emits even at same coordinates
        w.WindowFocusChanged();
        w.Sync(true, () => false);
        w.SyncRect(24, 20, 1, 16, (x, y) => pos.Add((x, y)), (x, y, rw, rh) => rects.Add((x, y, rw, rh)));
        Assert.That(pos, Has.Count.EqualTo(3));
    }

    /// <summary>Android's display server has no window IME and prints a warning for each call: none is made.</summary>
    [Test]
    public void ADisplayServerWithoutAWindowImeIsAskedNothing()
    {
        int asked = 0;
        var w = new WindowIme(_ => asked++, supported: false);
        w.Sync(true, () => false);
        for (int i = 0; i <= WindowIme.ConfirmFrames; i++)
        {
            w.Sync(true, () => false, mousePressed: i == 3);
            w.SyncRect(10 + i, 20, 1, 16, (_, _) => asked++, (_, _, _, _) => asked++);
        }
        w.Drop();
        w.Sync(false, () => false);
        Assert.That(asked, Is.Zero);

        var view = File.ReadAllText(Path.Combine(Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "..")), "game", "ui", "As3View.cs"));
        Assert.That(view, Does.Contain("DisplayServer.HasFeature(DisplayServer.Feature.Ime)"), "the view asks the display server for it");
    }

    [Test]
    public void IdleImePathAllocatesNothing()
    {
        var ime = new ImeComposition();
        var win = new WindowIme(_ => { });
        win.Sync(true, () => false);
        Action<int, int> setPos = (_, _) => { };
        Action<int, int, int, int> setRect = (_, _, _, _) => { };
        win.SyncRect(100, 200, 1, 16, setPos, setRect);
        ime.Update("", 0, 0);
        ime.Compose("hello", 5, 5, out _, out _, out _, out _, out _);

        long bytes = Ms2Godot.Tests.Alloc.Least(() =>
        {
            for (int i = 0; i < 10_000; i++)
            {
                ime.Update("", 0, 0);
                ime.Compose("hello", 5, 5, out _, out _, out _, out _, out _);
                win.SyncRect(100, 200, 1, 16, setPos, setRect);
            }
        });
        Assert.That(bytes, Is.EqualTo(0), $"idle IME path allocated {bytes} B");
    }

    [Test]
    public void As3ViewAndCaretWireOsImeTransformFocusGuardAndHudGate()
    {
        var root = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        var view = File.ReadAllText(Path.Combine(root, "game", "ui", "As3View.cs"));
        Assert.That(view, Does.Contain("NotificationOsImeUpdate"));
        Assert.That(view, Does.Contain("DisplayServer.ImeGetText()"));
        Assert.That(view, Does.Contain("DisplayServer.ImeGetSelection()"));
        Assert.That(view, Does.Contain("DisplayServer.WindowSetImePosition"));
        Assert.That(view, Does.Contain("DisplayServer.WindowSetImeRect"));
        int focusedIdx = view.IndexOf("static AsTextField FocusedImeField()", StringComparison.Ordinal);
        Assert.That(focusedIdx, Is.GreaterThan(0));
        string focusedBody = view.Substring(focusedIdx, Math.Min(350, view.Length - focusedIdx));
        Assert.That(focusedBody, Does.Contain("UiFocus.IsTyping"), "Godot native text controls must yield FocusedImeField");

        var caret = File.ReadAllText(Path.Combine(root, "game", "ui", "TextCaret.cs"));
        Assert.That(caret, Does.Contain("GetViewport().GetFinalTransform()"), "IME screen rect must include viewport final transform");
        int measuredIdx = caret.IndexOf("MeasuredCursor(", StringComparison.Ordinal);
        Assert.That(measuredIdx, Is.GreaterThan(0));
        Assert.That(caret, Does.Contain("composedLines"), "FieldNode fallback cursor must measure active IME composition text");

        var hud = File.ReadAllText(Path.Combine(root, "game", "ui", "HudScene.cs"));
        int imeGuard = hud.IndexOf("As3View.ImeComposing", StringComparison.Ordinal);
        int chatKeys = hud.IndexOf("if (ChatKeys(e))", StringComparison.Ordinal);
        int cubeEnter = hud.IndexOf("if (CubePaletteEnterKey(e))", StringComparison.Ordinal);
        Assert.That(imeGuard, Is.GreaterThan(0).And.LessThan(cubeEnter), "IME composing guard must run before CubePaletteEnterKey");
        Assert.That(imeGuard, Is.LessThan(chatKeys), "IME composing guard must run before ChatKeys");
    }
}
