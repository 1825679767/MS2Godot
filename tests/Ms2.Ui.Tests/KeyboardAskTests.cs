using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>Which field with the focus gets a phone's keyboard (<see cref="KeyboardAsk"/>).</summary>
public class KeyboardAskTests
{
    readonly object id = new(), password = new();
    readonly KeyboardAsk ask = new();

    [SetUp]
    public void Start() => ask.Clear();

    object Wait(object focused, int frames)
    {
        object last = null;
        for (int i = 0; i < frames; i++) last = ask.Tick(focused, FieldPress.None, false);
        return last;
    }

    [Test]
    public void AFieldAWindowGaveTheFocusIsQuietUntilItIsTapped()
    {
        Assert.That(Wait(id, 100), Is.Null);
        Assert.That(ask.Tick(id, FieldPress.Beside, false), Is.Null);
        Assert.That(ask.Tick(id, FieldPress.On, false), Is.SameAs(id));
        Assert.That(Wait(id, 100), Is.SameAs(id));
    }

    [Test]
    public void AWindowForOneTextNeedsNoTap()
    {
        Assert.That(ask.Tick(id, FieldPress.Beside, true), Is.SameAs(id));
        Assert.That(Wait(id, 100), Is.SameAs(id));
    }

    [Test]
    public void TheKeyboardGoesAlongFromFieldToField([Values(0, 1, KeyboardAsk.CarryFrames)] int between)
    {
        ask.Tick(id, FieldPress.On, false);
        Wait(null, between);
        Assert.That(Wait(password, 1), Is.SameAs(password));
    }

    [Test]
    public void AFieldThatComesLaterIsQuiet()
    {
        ask.Tick(id, FieldPress.On, false);
        Wait(null, KeyboardAsk.CarryFrames + 1);
        Assert.That(Wait(id, 1), Is.Null);
    }

    /// <summary>A quiet field hands no keyboard on.</summary>
    [Test]
    public void TabFromAQuietFieldIsQuiet()
    {
        Wait(id, 3);
        Assert.That(Wait(password, 3), Is.Null);
    }

    /// <summary>A button beside the field opened a window that has a field with the focus.</summary>
    [Test]
    public void APressedButtonsWindowIsQuiet()
    {
        ask.Tick(id, FieldPress.On, false);
        Assert.That(ask.Tick(password, FieldPress.Beside, false), Is.Null);
    }

    [Test]
    public void EnterEndsTheEntryOfAFieldThatStays()
    {
        ask.Tick(id, FieldPress.On, false);
        ask.Enter();
        Assert.That(Wait(id, KeyboardAsk.EnterFrames - 1), Is.SameAs(id));
        Assert.That(Wait(id, 1), Is.Null);
        Assert.That(ask.Tick(id, FieldPress.On, false), Is.SameAs(id));
        Assert.That(Wait(id, 100), Is.SameAs(id));
    }

    /// <summary>A chat empties its line and is shown the keyboard again.</summary>
    [Test]
    public void EnterInAChatKeepsTheKeyboard()
    {
        ask.Tick(id, FieldPress.None, true);
        ask.Enter();
        Wait(id, 3);
        ask.Shown();
        Assert.That(Wait(id, 100), Is.SameAs(id));
    }

    [Test]
    public void EnterThatMovesTheFocusTakesTheKeyboardAlong()
    {
        ask.Tick(id, FieldPress.On, false);
        ask.Enter();
        Wait(id, 2);
        Assert.That(Wait(password, 100), Is.SameAs(password));
    }

    [Test]
    public void OnRealKeysTheFieldStaysQuiet()
    {
        ask.Tick(id, FieldPress.On, false);
        ask.Quiet();
        Assert.That(Wait(id, 100), Is.Null);
    }

    /// <summary>The field had the focus already: the keyboard moves the picture, so it waits until the movie has read the press.</summary>
    [TestCase(1ul, 8ul, FieldPress.None)]
    [TestCase(1ul, 100ul, FieldPress.None)]
    [TestCase(20ul, 60ul, FieldPress.None)]
    [TestCase(5ul, 80ul, FieldPress.On)]
    [TestCase(40ul, 200ul, FieldPress.On)]
    [TestCase(8ul, 900ul, FieldPress.On)]
    [TestCase(40ul, 300ul, FieldPress.None)]
    public void ATapOnTheFieldWithTheFocusCountsWhenTheWindowHasIt(ulong frames, ulong ms, FieldPress counts)
    {
        Wait(id, 5);
        Assert.That(ask.Press(id, FieldPress.On, frames, ms), Is.EqualTo(counts));
    }

    [Test]
    public void ATapThatGaveTheFieldTheFocusCountsAtOnce()
    {
        Wait(id, 5);
        Assert.That(ask.Press(password, FieldPress.On, 1, 8), Is.EqualTo(FieldPress.On));
        Assert.That(ask.Press(password, FieldPress.Beside, 1, 8), Is.EqualTo(FieldPress.Beside));
    }

    [Test]
    public void AFrameAllocatesNothing()
    {
        ask.Tick(id, FieldPress.On, false);
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) ask.Tick(id, FieldPress.None, false);
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - bytes, Is.Zero);
    }
}
