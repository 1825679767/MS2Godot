using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>How far the picture goes up for a field under the system's keyboard (<see cref="KeyboardLift"/>).</summary>
public class KeyboardLiftTests
{
    [TestCase(100, 130, 0, 0)]        // no keyboard
    [TestCase(100, 130, 300, 0)]      // the field is clear of it
    [TestCase(500, 530, 300, 118)]    // the field's lower edge and the margin end where the keyboard begins
    [TestCase(690, 720, 300, 308)]    // at the screen's lower edge
    [TestCase(100, 700, 300, 92)]     // too tall: its top stays in sight
    [TestCase(4, 700, 300, 0)]        // already at the top
    public void TheFieldStandsOverTheKeyboard(double top, double bottom, double keyboard, double up) =>
        Assert.That(KeyboardLift.For(top, bottom, 720, keyboard), Is.EqualTo(up));

    /// <summary>A window that makes room itself does so a frame after the keyboard came: the picture must not jump up and back.</summary>
    [Test]
    public void AWindowThatMakesRoomItselfIsNotLifted()
    {
        var lift = new KeyboardLift();
        Assert.That(lift.Tick(680, 710, 720, 300), Is.False);
        for (int i = 0; i < 10; i++) Assert.That(lift.Tick(380, 400, 720, 300), Is.False);
        Assert.That(lift.Up, Is.EqualTo(0));
        Assert.That(lift.Clear(), Is.False);
    }

    [Test]
    public void TheLiftComesOnceAndGoesWithTheKeyboard()
    {
        var lift = new KeyboardLift();
        int changes = 0;
        for (int i = 0; i < 20; i++) if (lift.Tick(500, 530, 720, 300)) changes++;
        Assert.That(changes, Is.EqualTo(1));
        Assert.That(lift.Up, Is.EqualTo(118));
        Assert.That(lift.Clear(), Is.True);
        Assert.That(lift.Up, Is.EqualTo(0));
        Assert.That(lift.Clear(), Is.False);
    }

    /// <summary>The next field under the same keyboard takes the picture from where it is.</summary>
    [Test]
    public void TheNextFieldMovesThePicture()
    {
        var lift = new KeyboardLift();
        for (int i = 0; i < KeyboardLift.Settle; i++) lift.Tick(500, 530, 720, 300);
        for (int i = 0; i < KeyboardLift.Settle; i++) lift.Tick(600, 630, 720, 300);
        Assert.That(lift.Up, Is.EqualTo(218));
        for (int i = 0; i < KeyboardLift.Settle; i++) lift.Tick(100, 130, 720, 300);
        Assert.That(lift.Up, Is.EqualTo(0));
    }
}
