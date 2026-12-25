using System;
using System.Collections.Generic;
using System.Linq;
using Ms2.Ui.Touch;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>What the fingers on a window become (<see cref="WindowFinger"/>), at 10 pixels a millimetre, one unit of the movie two
/// pixels.</summary>
public class WindowFingerTests
{
    const float Mm = 10;

    sealed class Bench
    {
        public readonly WindowFinger Finger;
        public double Now = 1000;
        public readonly List<FingerEvent> Log = new();
        public Bench(Func<float, float, FingerPlace> at) => Finger = new WindowFinger(at) { PxPerMm = Mm };

        public Bench Frames(int n)
        {
            for (int i = 0; i < n; i++)
            {
                Now += 1000 / 60.0;
                Finger.Tick(Now);
                int before = Log.Count;
                while (Finger.Next(out var e)) Log.Add(e);
                if (Log.Count > before) Log.Add(new FingerEvent(FingerAct.Frame, 0, 0));
            }
            return this;
        }

        public Bench Down(float x, float y, int id = 0) { Finger.Down(id, x, y, Now); return Frames(1); }
        public Bench Move(float x, float y, int id = 0) { Finger.Move(id, x, y, Now); return Frames(1); }
        public Bench Up(float x, float y, int id = 0, bool lost = false) { Finger.Up(id, x, y, Now, lost); return Frames(4); }
        public Bench Tap(float x, float y) => Down(x, y).Up(x, y);
        public FingerAct[] Acts => Log.Where(e => e.Act != FingerAct.Frame).Select(e => e.Act).ToArray();
        public int Count(FingerAct act) => Log.Count(e => e.Act == act);
        public FingerEvent One(FingerAct act) => Log.Single(e => e.Act == act);
        public int Wheel => Log.Where(e => e.Act == FingerAct.Wheel).Sum(e => e.N);
    }

    static FingerPlace Button => new(FingerHit.Target, FingerSpot.Plain, Unit: 2);
    static FingerPlace Ground => new(FingerHit.None, FingerSpot.Plain, Unit: 2);
    static FingerPlace Slot => new(FingerHit.Target, FingerSpot.Slot, Row: 100, Unit: 2, Double: true, Right: true);
    static bool In(float x, float y, float l, float t, float w, float h) => x >= l && x < l + w && y >= t && y < t + h;

    [Test]
    public void ATapIsAClickThatLeavesNothingLit()
    {
        var b = new Bench((x, y) => Button).Tap(50, 60);
        Assert.That(b.Acts, Is.EqualTo(new[] { FingerAct.Away, FingerAct.Move, FingerAct.Press, FingerAct.Release, FingerAct.Away }));
        Assert.That((b.One(FingerAct.Press).X, b.One(FingerAct.Release).Y), Is.EqualTo((50f, 60f)));
        int press = b.Log.FindIndex(e => e.Act == FingerAct.Press), up = b.Log.FindIndex(e => e.Act == FingerAct.Release);
        Assert.That(b.Log.Skip(press).Take(up - press).Any(e => e.Act == FingerAct.Frame), "the movie has a frame between the press and the release");
        Assert.That(b.Finger.Busy, Is.False);
    }

    [Test]
    public void ATapTakesTheNearestButtonWithinThreeMillimetres()
    {
        FingerPlace At(float x, float y) => In(x, y, 100, 0, 50, 200) ? Button : Ground;
        Assert.That(new Bench(At).Tap(75, 100).One(FingerAct.Press).X, Is.InRange(101f, 106f));
        Assert.That(new Bench(At).Tap(65, 100).One(FingerAct.Press).X, Is.EqualTo(65f), "3.5 mm away: the press stays where the finger was");
    }

    /// <summary>A tap on a disabled button is that button's, not its neighbour's; a tap beside it still finds the one that works.</summary>
    [Test]
    public void ATapOnADisabledButtonTakesNoNeighbour()
    {
        FingerPlace Off = Ground with { Off = true };
        FingerPlace At(float x, float y) => In(x, y, 100, 0, 50, 200) ? Button : In(x, y, 40, 0, 50, 200) ? Off : Ground;
        Assert.That(new Bench(At).Tap(85, 100).One(FingerAct.Press).X, Is.EqualTo(85f), "1.5 mm from the neighbour, on the disabled one");
        Assert.That(new Bench(At).Tap(95, 100).One(FingerAct.Press).X, Is.InRange(100f, 150f), "between the two");
    }

    /// <summary>The mouse rounds the point: one on the button's very edge would press beside it. A button of a single pixel is still taken.</summary>
    [Test]
    public void ATapBesideAButtonPressesInsideItsEdge()
    {
        FingerPlace At(float x, float y) => In(x, y, 100, 0, 50, 200) ? Button : Ground;
        Assert.That(new Bench(At).Tap(80, 100).One(FingerAct.Press).X, Is.EqualTo(101f).Within(0.01f));
        FingerPlace Thin(float x, float y) => In(x, y, 100, 0, 0.5f, 200) ? Button : Ground;
        Assert.That(new Bench(Thin).Tap(80, 100).One(FingerAct.Press).X, Is.EqualTo(100f).Within(0.01f));
    }

    /// <summary>Beside a button that spends or destroys something the finger hits neither it nor what lies on its other side.</summary>
    [Test]
    public void SomethingRiskyIsOnlyHitItself()
    {
        FingerPlace At(float x, float y) => In(x, y, 100, 0, 50, 200) ? new(FingerHit.Risky, FingerSpot.Plain) : In(x, y, 40, 0, 35, 200) ? Button : Ground;
        Assert.That(new Bench(At).Tap(95, 100).One(FingerAct.Press).X, Is.EqualTo(95f));
        Assert.That(new Bench(At).Tap(110, 100).One(FingerAct.Press).X, Is.EqualTo(110f));
        Assert.That(new Bench(At).Tap(80, 100).One(FingerAct.Press).X, Is.LessThan(75f), "nearer to the other button");
    }

    [Test]
    public void TwoQuickTapsAreNoDoubleClick()
    {
        var b = new Bench((x, y) => Slot).Tap(50, 60).Tap(50, 60).Tap(50, 60);
        var x = b.Log.Where(e => e.Act == FingerAct.Press).Select(e => e.X).ToArray();
        Assert.That(x, Has.Length.EqualTo(3));
        Assert.That(Math.Abs(x[1] - x[0]), Is.GreaterThan(2f), "more than one unit of the movie apart");
        Assert.That(Math.Abs(x[2] - x[1]), Is.GreaterThan(2f));
        Assert.That(x.Max() - x.Min(), Is.LessThan(5f), "the presses do not walk away");
        b.Frames(60).Log.Clear();
        Assert.That(b.Tap(50, 60).One(FingerAct.Press).X, Is.EqualTo(50f));
    }

    [Test]
    public void AFingerThatMovesScrollsTheList()
    {
        var b = new Bench((x, y) => Slot).Down(200, 500);
        for (int i = 1; i <= 35; i++) b.Move(200, 500 - i * 10);
        Assert.That(b.Wheel, Is.EqualTo(-3), "350 pixels up are three rows of 100");
        Assert.That(b.Acts, Has.No.Member(FingerAct.Press));
        Assert.That(b.Log.Where(e => e.Act == FingerAct.Wheel).All(e => e is { X: 200, Y: 500 }), "the wheel stays on the list the finger landed on");
        b.Frames(20).Up(200, 150);
        Assert.That((b.Wheel, b.Finger.Busy), Is.EqualTo((-3, false)), "it lay still before it was lifted");
    }

    [Test]
    public void AFlickRunsOnAndATapStopsItWithoutAClick()
    {
        var b = new Bench((x, y) => Slot).Down(200, 100);
        for (int i = 1; i <= 8; i++) b.Move(200, 100 + i * 30);
        Assert.That(b.Finger.Moving, Is.True);
        b.Up(200, 340);
        int before = b.Wheel;
        Assert.That((b.Finger.Busy, b.Finger.Moving), Is.EqualTo((true, true)));
        b.Frames(6);
        Assert.That(b.Wheel, Is.GreaterThan(before));
        b.Tap(200, 300);
        int stopped = b.Wheel;
        Assert.That(b.Acts, Has.No.Member(FingerAct.Press));
        b.Frames(60);
        Assert.That((b.Wheel, b.Finger.Busy, b.Finger.Moving), Is.EqualTo((stopped, false, false)));

        var free = new Bench((x, y) => Slot).Down(200, 100);
        for (int i = 1; i <= 8; i++) free.Move(200, 100 + i * 30);
        free.Up(200, 340).Frames(600);
        Assert.That(free.Finger.Busy, Is.False, "it comes to rest by itself");
    }

    [Test]
    public void ALongPressShowsTheTooltipAndThenTheMenu()
    {
        var b = new Bench((x, y) => Slot).Down(50, 60).Frames(20);
        Assert.That(b.Acts, Is.EqualTo(new[] { FingerAct.Away }), "a third of a second is no long press");
        b.Frames(15);
        Assert.That(b.Acts, Is.EqualTo(new[] { FingerAct.Away, FingerAct.Move }));
        b.Up(50, 60);
        Assert.That(b.Acts[^1], Is.EqualTo(FingerAct.Menu));
        Assert.That(b.Acts, Has.No.Member(FingerAct.Press));

        var plain = new Bench((x, y) => Button).Down(50, 60).Frames(40).Up(50, 60);
        Assert.That(plain.Acts, Is.EqualTo(new[] { FingerAct.Away, FingerAct.Move }), "nothing more to do there: the tooltip stays");
        plain.Log.Clear();
        Assert.That(plain.Tap(400, 60).Acts[0], Is.EqualTo(FingerAct.Away), "until the next touch");
    }

    [Test]
    public void AnItemIsDraggedAfterALongPress()
    {
        var b = new Bench((x, y) => Slot).Down(50, 60).Frames(40).Move(100, 60).Move(300, 90).Up(300, 90);
        Assert.That(b.Acts, Is.EqualTo(new[] { FingerAct.Away, FingerAct.Move, FingerAct.Move, FingerAct.Press, FingerAct.Move, FingerAct.Release, FingerAct.Away }));
        Assert.That((b.One(FingerAct.Press).X, b.One(FingerAct.Release).X), Is.EqualTo((50f, 300f)));
        var still = new Bench((x, y) => Slot with { Row = 0 }).Down(50, 60).Move(300, 90).Up(300, 90);
        Assert.That(still.Acts, Is.EqualTo(new[] { FingerAct.Away }), "a slot that does not scroll keeps its item without the long press");
    }

    [Test]
    public void AScrollBarFollowsTheFingerAndAnArrowRepeats()
    {
        var bar = new FingerPlace(FingerHit.Target, FingerSpot.Handle);
        var b = new Bench((x, y) => bar).Down(50, 60).Move(50, 100).Frames(1);
        Assert.That(b.Finger.Pressed);
        Assert.That((b.One(FingerAct.Press).Y, b.Log.Last(e => e.Act == FingerAct.Move).Y), Is.EqualTo((60f, 100f)));
        var held = new Bench((x, y) => bar).Down(50, 60).Frames(12);
        Assert.That(held.Finger.Pressed, "held, not a long press");
        Assert.That(held.Up(50, 60).Acts, Has.One.EqualTo(FingerAct.Release));
    }

    [Test]
    public void AMapIsDraggedAndTwoFingersZoomIt()
    {
        var b = new Bench((x, y) => Ground).Down(50, 60).Move(100, 60);
        Assert.That((b.One(FingerAct.Press).X, b.Finger.Pressed), Is.EqualTo((50f, true)));
        var two = new Bench((x, y) => Ground).Down(100, 100).Down(200, 100, 1).Move(360, 100, 1);
        Assert.That(two.Wheel, Is.EqualTo(3), "16 mm apart from 10: one step each 5 mm");
        Assert.That(two.Move(200, 100, 1).Wheel, Is.EqualTo(0));
        Assert.That(two.Up(200, 100, 1).Up(100, 100).Acts, Has.No.Member(FingerAct.Press));
    }

    /// <summary>A figure turns with the right button. A tap there stays a click, and a second finger zooms, also one that comes late.</summary>
    [Test]
    public void AFigureIsTurnedAndTwoFingersZoomIt()
    {
        var figure = new FingerPlace(FingerHit.None, FingerSpot.Turn);
        var b = new Bench((x, y) => figure).Down(50, 60).Move(100, 60).Frames(1);
        Assert.That((b.One(FingerAct.RightPress).X, b.Log.Last(e => e.Act == FingerAct.Move).X, b.Finger.Pressed), Is.EqualTo((50f, 100f, true)));
        Assert.That(b.Up(120, 60).Acts, Is.EqualTo(new[] { FingerAct.Away, FingerAct.Move, FingerAct.RightPress, FingerAct.Move, FingerAct.Move, FingerAct.RightRelease, FingerAct.Away }));
        Assert.That(new Bench((x, y) => figure).Down(50, 60).Frames(40).Move(100, 60).Count(FingerAct.RightPress), Is.EqualTo(1), "after a rest too");
        var tap = new Bench((x, y) => figure).Tap(50, 60);
        Assert.That((tap.Count(FingerAct.Press), tap.Count(FingerAct.RightPress)), Is.EqualTo((1, 0)));
        var late = new Bench((x, y) => figure).Down(100, 100).Move(130, 100).Down(200, 100, 1).Move(330, 100, 1);
        Assert.That((late.Count(FingerAct.RightCancel), late.Wheel), Is.EqualTo((1, 2)));
        Assert.That(late.Up(330, 100, 1).Up(130, 100).Acts, Has.No.Member(FingerAct.RightRelease));
        foreach (bool all in new[] { false, true })
        {
            var lost = new Bench((x, y) => figure).Down(50, 60).Move(100, 60);
            if (all) lost.Finger.ReleaseAll(); else lost.Finger.Up(0, 100, 60, lost.Now, lost: true);
            lost.Frames(4);
            Assert.That((lost.Count(FingerAct.RightCancel), lost.Count(FingerAct.RightRelease), lost.Finger.Busy), Is.EqualTo((1, 0, false)));
        }
    }

    [Test]
    public void AFigureThatTheLeftButtonMovesIsMovedAfterALongPress()
    {
        var figure = new FingerPlace(FingerHit.None, FingerSpot.TurnMove);
        Assert.That(new Bench((x, y) => figure).Down(50, 60).Move(100, 60).Acts, Has.Member(FingerAct.RightPress).And.No.Member(FingerAct.Press));
        Assert.That(new Bench((x, y) => figure).Down(50, 60).Frames(40).Move(100, 60).Acts, Has.Member(FingerAct.Press).And.No.Member(FingerAct.RightPress));
    }

    [Test]
    public void TwoFingersScrollWhatOneWouldDrag()
    {
        var b = new Bench((x, y) => Slot).Down(100, 500).Down(200, 500, 1).Move(100, 400).Move(200, 400, 1).Move(100, 290).Move(200, 290, 1);
        Assert.That(b.Wheel, Is.EqualTo(-2));
        Assert.That(b.Up(200, 290, 1).Up(100, 290).Acts, Has.No.Member(FingerAct.Press));
    }

    [Test]
    public void BesideTheWindowsTheFingerIsTheMouse()
    {
        var b = new Bench((x, y) => new FingerPlace(FingerHit.None, FingerSpot.Raw)).Down(5, 6);
        Assert.That(b.Acts, Is.EqualTo(new[] { FingerAct.Away, FingerAct.Move, FingerAct.Press }), "at once, without waiting for the lift");
        Assert.That(b.Up(5, 6).Acts, Has.One.EqualTo(FingerAct.Release));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ALostFingerClicksNothing(bool all)
    {
        void Lose(Bench b, float x) { if (all) b.Finger.ReleaseAll(); else b.Finger.Up(0, x, 60, b.Now, lost: true); b.Frames(5); }
        var drag = new Bench((x, y) => Ground).Down(50, 60).Move(100, 60);
        Lose(drag, 100);
        Assert.That((drag.Count(FingerAct.Cancel), drag.Count(FingerAct.Release)), Is.EqualTo((1, 0)));
        var tap = new Bench((x, y) => Button).Down(50, 60);
        Lose(tap, 50);
        Assert.That(tap.Acts, Has.No.Member(FingerAct.Press));
        var held = new Bench((x, y) => Slot).Down(50, 60).Frames(40);
        Lose(held, 50);
        Assert.That(held.Acts[^1], Is.EqualTo(FingerAct.Away));
        Assert.That(drag.Finger.Busy || tap.Finger.Busy || held.Finger.Busy, Is.False);
    }

    /// <summary>The window closes between a tap's press and its release: the button goes up without a click.</summary>
    [Test]
    public void AHalfClickIsTakenBack()
    {
        var b = new Bench((x, y) => Button).Down(50, 60);
        b.Finger.Up(0, 50, 60, b.Now);
        b.Frames(1);
        Assert.That(b.Acts[^1], Is.EqualTo(FingerAct.Press));
        b.Finger.ReleaseAll();
        b.Frames(4);
        Assert.That((b.Count(FingerAct.Cancel), b.Count(FingerAct.Release)), Is.EqualTo((1, 0)));
    }

    /// <summary>The window closes on the right button's press: the button goes up without a click and is not held for ever.</summary>
    [Test]
    public void AHalfRightClickIsTakenBack()
    {
        var b = new Bench((x, y) => Slot);
        b.Finger.RightClick(50, 60);
        b.Frames(1);
        Assert.That(b.Acts[^1], Is.EqualTo(FingerAct.RightPress));
        b.Finger.ReleaseAll();
        b.Frames(4);
        Assert.That((b.Count(FingerAct.RightCancel), b.Count(FingerAct.RightRelease), b.Count(FingerAct.Cancel)), Is.EqualTo((1, 0, 0)));
    }

    [Test]
    public void TheMenuDoesTheDoubleClickAndTheRightButton()
    {
        var b = new Bench((x, y) => Slot);
        b.Finger.DoubleClick(50, 60, b.Now);
        b.Frames(3);
        Assert.That(b.Log.Where(e => e.Act == FingerAct.Press).Select(e => e.X), Is.EqualTo(new[] { 50f, 50f }));
        b.Log.Clear();
        b.Finger.RightClick(50, 60);
        Assert.That(b.Frames(4).Acts, Is.EqualTo(new[] { FingerAct.Move, FingerAct.RightPress, FingerAct.RightRelease, FingerAct.Away }));
    }

    [Test]
    public void AStalledGameMakesNoLongPress()
    {
        var b = new Bench((x, y) => Slot).Down(50, 60);
        b.Now += 900;
        b.Frames(1);
        Assert.That(b.Up(50, 60).Acts, Has.One.EqualTo(FingerAct.Press));
    }

    [Test]
    public void FingersMakeNoGarbage()
    {
        var f = new WindowFinger((x, y) => Slot) { PxPerMm = Mm };
        double now = 1000;
        void Swipe()
        {
            f.Down(0, 200, 500, now);
            for (int i = 0; i < 60; i++)
            {
                f.Move(0, 200, 500 - i * 12, now += 16);
                f.Tick(now);
                while (f.Next(out _)) { }
            }
            f.Up(0, 200, 0, now);
            for (int i = 0; i < 200; i++) { f.Tick(now += 16); while (f.Next(out _)) { } }
        }
        for (int i = 0; i < 50; i++) Swipe();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 50; i++) Swipe();
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(256));
    }

    [TestCase("m_buyBtn", true)]
    [TestCase("m_itemBreak", true)]
    [TestCase("btnOK", true)]
    [TestCase("m_sellAll", true)]
    [TestCase("m_dropDown", false)]
    [TestCase("m_dropItem", true)]
    [TestCase("m_btnCraft", true)]
    [TestCase("m_del", true)]
    [TestCase("m_createGuildButton", true)]
    [TestCase("m_send", true)]
    [TestCase("m_exitGame", true)]
    [TestCase("m_btnLock", true)]
    [TestCase("m_detail", false)]
    [TestCase("m_itemLock", false)]
    [TestCase("m_btnInvenSlotInfo", false)]
    [TestCase("m_token", false)]
    [TestCase("m_bookmark", false)]
    [TestCase("m_close", false)]
    [TestCase("", false)]
    public void TheNameSaysWhatCannotBeTakenBack(string name, bool risky) => Assert.That(WindowTargets.IsRiskyName(name), Is.EqualTo(risky));
}
