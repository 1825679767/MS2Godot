using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// On-screen virtual keyboard sync (<see cref="PadVirtualKeyboard"/>) for gamepad text entry (Steam Deck / OS virtual
/// keyboard): shows on text field focus while the pad is in use, re-shows with updated password/multiline type when focus
/// moves to another field, hides on blur or pad disconnect, does nothing when the pad is not in use, and allocates 0 B/frame
/// in steady state.
/// </summary>
public class PadVirtualKeyboardTests
{
    static Player Movie()
    {
        var rt = new Runtime();
        var layout = new JsonObject
        {
            ["movie"] = "t",
            ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 },
            ["symbols"] = new JsonObject(),
            ["root"] = new JsonObject(),
        };
        return new Player(rt, layout);
    }

    static AsTextField Field(Player p, string text = "", bool password = false, bool multiline = false, int maxChars = 0)
    {
        var tf = (AsTextField)p.RT.GetClass("flash.text.TextField").Construct();
        tf.type = "input";
        tf.text = text;
        tf.displayAsPassword = password;
        tf.multiline = multiline;
        tf.maxChars = maxChars;
        p.Stage.addChild(tf);
        return tf;
    }

    [Test]
    public void AFieldForDigitsOnlyHasTheNumberKeyboardWhateverItTakes()
    {
        var f = (AsTextField)new Player(1280, 720).RT.GetClass("flash.text.TextField").Construct();
        Assert.That(PadVirtualKeyboard.ForTextField(f).Numeric, Is.False);
        f.KeyboardDigits = true;
        Assert.That(PadVirtualKeyboard.ForTextField(f).Numeric, Is.True);
    }

    [Test]
    public void AKeyboardWithACopyOfTheTextIsShownAgainWhenTheTextChangedWithoutIt()
    {
        var shown = new List<PadVirtualKeyboard.Target>();
        var osk = new PadVirtualKeyboard(t => shown.Add(t), () => { });
        var p = Movie();
        var f = Field(p, "one");
        PadVirtualKeyboard.Target Read() => PadVirtualKeyboard.ForTextField(f);
        void Frame(int version) { osk.Sync(true, f, Read); osk.Follow(f, version, Read); }
        Frame(4); Frame(4);
        Assert.That(shown.Count, Is.EqualTo(1), "just shown with the text as it is");
        f.text = "two";
        Frame(5); Frame(5);
        Assert.That((shown.Count, shown[^1].Text), Is.EqualTo((2, "two")));
        osk.Sync(true, null, Read);
        osk.Follow(null, 0, Read);
        Frame(9);
        Assert.That(shown.Count, Is.EqualTo(3), "shown anew once, not twice");
    }

    [Test]
    public void ShowsOnFocusWithPadHidesOnBlurAndDoesNothingWithoutPad()
    {
        var shown = new List<PadVirtualKeyboard.Target>();
        int hides = 0;
        var osk = new PadVirtualKeyboard(t => shown.Add(t), () => hides++);

        var p = Movie();
        var idField = Field(p, "hero", password: false, multiline: false, maxChars: 16);
        var pwField = Field(p, "pw", password: true, multiline: false, maxChars: 24);
        var chatField = Field(p, "hi", password: false, multiline: true, maxChars: 0);

        // Keyboard/mouse only (padInUse == false): focusing and blurring never calls show or hide
        osk.Sync(false, idField, () => PadVirtualKeyboard.ForTextField(idField));
        osk.Sync(false, null, () => PadVirtualKeyboard.ForTextField(idField));
        Assert.That((shown.Count, hides, osk.Shown), Is.EqualTo((0, 0, false)), "no virtual keyboard without pad");

        // Focus ID field with pad in use -> shows once
        osk.Sync(true, idField, () => PadVirtualKeyboard.ForTextField(idField));
        osk.Sync(true, idField, () => PadVirtualKeyboard.ForTextField(idField));   // steady frame: no duplicate show
        Assert.That((shown.Count, hides, osk.Shown), Is.EqualTo((1, 0, true)));
        Assert.That((shown[0].Text, shown[0].Password, shown[0].Multiline, shown[0].MaxLength), Is.EqualTo(("hero", false, false, 16)));

        // Switch focus to password field -> re-shows with Password = true
        osk.Sync(true, pwField, () => PadVirtualKeyboard.ForTextField(pwField));
        Assert.That((shown.Count, hides, osk.Shown), Is.EqualTo((2, 0, true)));
        Assert.That((shown[1].Text, shown[1].Password, shown[1].MaxLength), Is.EqualTo(("pw", true, 24)));

        // Switch focus to multiline field -> re-shows with Multiline = true, MaxLength = -1
        osk.Sync(true, chatField, () => PadVirtualKeyboard.ForTextField(chatField));
        Assert.That((shown.Count, hides, osk.Shown), Is.EqualTo((3, 0, true)));
        Assert.That((shown[2].Multiline, shown[2].MaxLength), Is.EqualTo((true, -1)));

        // Blur -> hides once
        osk.Sync(true, null, () => PadVirtualKeyboard.ForTextField(chatField));
        osk.Sync(true, null, () => PadVirtualKeyboard.ForTextField(chatField));
        Assert.That((shown.Count, hides, osk.Shown), Is.EqualTo((3, 1, false)));

        // Re-focus, then pad disconnects -> hides once
        osk.Sync(true, idField, () => PadVirtualKeyboard.ForTextField(idField));
        Assert.That((shown.Count, osk.Shown), Is.EqualTo((4, true)));
        osk.Sync(false, idField, () => PadVirtualKeyboard.ForTextField(idField));
        Assert.That((hides, osk.Shown), Is.EqualTo((2, false)));
    }

    [Test]
    public void SteadySyncAllocatesNothing()
    {
        int shows = 0, hides = 0;
        var osk = new PadVirtualKeyboard(_ => shows++, () => hides++);
        var p = Movie();
        var tf = Field(p, "abc");
        Func<PadVirtualKeyboard.Target> read = () => PadVirtualKeyboard.ForTextField(tf);

        // Warm up both focused and unfocused paths
        osk.Sync(true, tf, read);
        osk.Sync(true, tf, read);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) osk.Sync(true, tf, read);
        long focusedBytes = GC.GetAllocatedBytesForCurrentThread() - before;

        osk.Sync(false, null, read);
        before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) osk.Sync(false, null, read);
        long idleBytes = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.That((shows, hides), Is.EqualTo((1, 1)));
        Assert.That(focusedBytes, Is.EqualTo(0), "steady focused sync must allocate 0 B/frame");
        Assert.That(idleBytes, Is.EqualTo(0), "steady unfocused sync must allocate 0 B/frame");
    }
}
