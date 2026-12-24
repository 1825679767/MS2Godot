using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>When an on-screen keyboard with its own copy of the text has to be given the field's text again
/// (<see cref="AsTextField.KeyboardVersion"/>).</summary>
public class TextFieldKeyboardVersionTests
{
    static (Player, AsTextField) Field(string text)
    {
        var rt = new Runtime();
        var layout = new JsonObject { ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 }, ["symbols"] = new JsonObject(), ["root"] = new JsonObject() };
        var p = new Player(rt, layout);
        Runtime.Current = rt;
        var tf = (AsTextField)rt.GetClass("flash.text.TextField").Construct();
        tf.type = "input"; tf.width = 400; tf.height = 20; tf.text = text;
        p.Stage.addChild(tf);
        p.Focus = tf;
        tf.setSelection(text.Length, text.Length);
        return (p, tf);
    }

    static int Bumps(AsTextField tf, Action act)
    {
        int was = tf.KeyboardVersion;
        act();
        return tf.KeyboardVersion - was;
    }

    static void Type(Player p, string s) { foreach (char c in s) p.Key(0, c, true); }

    [Test]
    public void ThePlayersKeysAreInTheKeyboardsCopyAlready()
    {
        var (p, tf) = Field("12");
        Assert.That(Bumps(tf, () => { Type(p, "345"); tf.Backspace(); }), Is.Zero);
        Assert.That(tf.Text, Is.EqualTo("1234"));
    }

    [Test]
    public void ATextOrACaretSetByTheGameIsNew()
    {
        var (_, tf) = Field("12");
        Assert.That(Bumps(tf, () => tf.text = "99"), Is.Positive, "another text");
        Assert.That(Bumps(tf, () => tf.setSelection(0, 2)), Is.EqualTo(1), "a selection");
        Assert.That(Bumps(tf, () => { tf.setSelection(0, 2); tf.text = "99"; }), Is.Zero, "nothing changed");
    }

    [Test]
    public void ACharacterTheFieldRefusesIsStillInTheKeyboardsCopy()
    {
        var (p, tf) = Field("");
        tf.restrict = "0-9";
        Assert.That(Bumps(tf, () => Type(p, "1")), Is.Zero);
        Assert.That(Bumps(tf, () => Type(p, "x")), Is.EqualTo(1), "restrict");
        tf.maxChars = 1;
        Assert.That(Bumps(tf, () => Type(p, "2")), Is.EqualTo(1), "length limit");
        Assert.That(tf.Text, Is.EqualTo("1"));
    }

    [Test]
    public void APressAsksForTheKeyboardAgainOnceAndADragAtItsEnd()
    {
        var (_, tf) = Field("hello hello");
        Assert.That(Bumps(tf, () => { tf.MouseDown(3, 8, 0); tf.MouseUp(); }), Is.EqualTo(1), "a tap");
        Assert.That(Bumps(tf, () => tf.MouseDown(3, 8, 5000)), Is.EqualTo(1));
        Assert.That(Bumps(tf, () => { tf.MouseMove(20, 8); tf.MouseMove(300, 8); }), Is.Zero, "while the button is held");
        Assert.That(Bumps(tf, tf.MouseUp), Is.EqualTo(1), "the caret moved");
    }
}
