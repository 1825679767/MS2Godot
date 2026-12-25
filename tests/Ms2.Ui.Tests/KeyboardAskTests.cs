using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>Which field with the focus gets a phone's keyboard (<see cref="KeyboardAsk"/>).</summary>
public class KeyboardAskTests
{
    readonly object id = new(), password = new();
    readonly KeyboardAsk ask = new();

    ulong now;

    [SetUp]
    public void Start() => ask.Clear();

    /// <summary>A frame, 16 ms long where nothing else is said.</summary>
    object Tick(object focused, FieldPress press, bool opens, uint frame = 16)
    {
        ask.Look(focused, now += frame);
        return ask.Tick(focused, press, opens && ask.IsNew(focused));       // the caller asks the window of a new field only
    }

    object Wait(object focused, int frames, uint frame = 16)
    {
        object last = null;
        for (int i = 0; i < frames; i++) last = Tick(focused, FieldPress.None, false, frame);
        return last;
    }

    [Test]
    public void AFieldAWindowGaveTheFocusIsQuietUntilItIsTapped()
    {
        Assert.That(Wait(id, 100), Is.Null);
        Assert.That(Tick(id, FieldPress.Beside, false), Is.Null);
        Assert.That(Tick(id, FieldPress.On, false), Is.SameAs(id));
        Assert.That(Wait(id, 100), Is.SameAs(id));
    }

    [Test]
    public void AWindowForOneTextNeedsNoTap()
    {
        Assert.That(Tick(id, FieldPress.Beside, true), Is.SameAs(id));
        Assert.That(Wait(id, 100), Is.SameAs(id));
    }

    [Test]
    public void TheKeyboardGoesAlongFromFieldToField([Values(0, 1, 6)] int between)
    {
        Tick(id, FieldPress.On, false);
        Wait(null, between);
        Assert.That(Wait(password, 1), Is.SameAs(password));
    }

    [Test]
    public void TheKeyboardWaitsForTheNextField()
    {
        Tick(id, FieldPress.On, false);
        Assert.That(ask.Carries, Is.False);
        Tick(null, FieldPress.None, false);
        Assert.That(ask.Carries, Is.True);
        Tick(password, FieldPress.None, false);
        Assert.That(ask.Carries, Is.False);
        Wait(null, 20);
        Assert.That(ask.Carries, Is.False, "no field came");
        Tick(id, FieldPress.None, false);
        Tick(null, FieldPress.None, false);
        Assert.That(ask.Carries, Is.False, "a quiet field has no keyboard to keep");
    }

    [Test]
    public void AFieldThatComesLaterIsQuiet()
    {
        Tick(id, FieldPress.On, false);
        Wait(null, KeyboardAsk.CarryMs / 16 + 2);
        Assert.That(Wait(id, 1), Is.Null);
    }

    /// <summary>With long frames a few of them are a moment, a few more are another window's time; with short ones the time counts.</summary>
    [TestCase(KeyboardAsk.CarryFrames, 150u, true)]
    [TestCase(KeyboardAsk.CarryFrames + 1, 150u, false)]
    [TestCase(20, 4u, true)]
    [TestCase(40, 4u, false)]
    public void TheWayFromFieldToFieldIsShortAtEverySpeed(int between, uint frame, bool goesAlong)
    {
        Tick(id, FieldPress.On, false);
        Wait(null, between, frame);
        Assert.That(Wait(password, 1, frame), goesAlong ? Is.SameAs(password) : Is.Null);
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
        Tick(id, FieldPress.On, false);
        Assert.That(Tick(password, FieldPress.Beside, false), Is.Null);
    }

    [Test]
    public void EnterEndsTheEntryOfAFieldThatStays()
    {
        Tick(id, FieldPress.On, false);
        ask.Enter();
        Assert.That(Wait(id, KeyboardAsk.EnterFrames - 1), Is.SameAs(id));
        Assert.That(Wait(id, 1), Is.Null);
        Assert.That(Tick(id, FieldPress.On, false), Is.SameAs(id));
        Assert.That(Wait(id, 100), Is.SameAs(id));
    }

    /// <summary>A closed keyboard takes the focus along, and the next tap gives it back. A box for one text opens the keyboard again,
    /// however long the focus was away.</summary>
    [Test]
    public void AFieldThatNeedsNoTapNeedsNoneWhenItComesBack([Range(1, 12)] int away, [Values(16u, 27u, 40u, 120u)] uint frame)
    {
        Tick(id, FieldPress.None, true);
        for (int i = 0; i < away; i++) Tick(null, FieldPress.None, false, frame);
        Assert.That(Tick(id, FieldPress.None, true, frame), Is.SameAs(id));
        Assert.That(Wait(id, 20), Is.SameAs(id));
    }

    /// <summary>A chat empties its line and is shown the keyboard again.</summary>
    [Test]
    public void EnterInAChatKeepsTheKeyboard()
    {
        Tick(id, FieldPress.None, true);
        ask.Enter();
        Wait(id, 3);
        ask.Shown();
        Assert.That(Wait(id, 100), Is.SameAs(id));
    }

    [Test]
    public void EnterThatMovesTheFocusTakesTheKeyboardAlong()
    {
        Tick(id, FieldPress.On, false);
        ask.Enter();
        Wait(id, 2);
        Assert.That(Wait(password, 100), Is.SameAs(password));
    }

    [Test]
    public void OnRealKeysTheFieldStaysQuiet()
    {
        Tick(id, FieldPress.On, false);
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
        Tick(id, FieldPress.On, false);
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) Tick(id, FieldPress.None, false);
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - bytes, Is.Zero);
    }
}
