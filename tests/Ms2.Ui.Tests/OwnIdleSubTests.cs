using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>StateIdle's MyPC bore timer (UpdateIdleTimers, stateidle.cpp:638-670) and the equip-change poses
/// (UIInventoryDialog::vfunc_26) on the own PC.</summary>
public class OwnIdleSubTests
{
    const int Delay = 20000;

    static OwnIdleSub Standing()
    {
        var s = new OwnIdleSub();
        s.Enter(runX: false, onWater: false);
        s.Frame(false, false, false, false, false);
        return s;
    }

    [Test]
    public void BorePickedAfterTheDelay()
    {
        var s = Standing();
        s.UpdateTimers(0, false, false, false, Delay, () => 1);      // the timer starts
        Assert.That(s.Sub, Is.EqualTo(OwnIdleSub.Stand));
        s.UpdateTimers(Delay - 1, false, false, false, Delay, () => 1);
        Assert.That(s.Sub, Is.EqualTo(OwnIdleSub.Stand));
        s.UpdateTimers(Delay, false, false, false, Delay, () => 1);
        Assert.That(s.Sub, Is.EqualTo(3), "entry 1 = sub 3");
        Assert.That(s.IsBore);
    }

    [TestCase(-1, 2, TestName = "EmptyListClampsTo2")]
    [TestCase(7, 5, TestName = "PastFourClampsTo5")]
    public void BoreSubClamped(int index, int sub)
    {
        var s = Standing();
        s.UpdateTimers(0, false, false, false, Delay, () => index);
        s.UpdateTimers(Delay, false, false, false, Delay, () => index);
        Assert.That(s.Sub, Is.EqualTo(sub));
    }

    [Test]
    public void BattleStanceResetsTheTimer()
    {
        var s = Standing();
        s.UpdateTimers(0, false, false, false, Delay, () => 0);
        s.UpdateTimers(Delay - 10, true, false, false, Delay, () => 0);   // battle: reset, no pick
        s.UpdateTimers(Delay, false, false, false, Delay, () => 0);       // starts again here
        Assert.That(s.Sub, Is.EqualTo(OwnIdleSub.Stand));
        s.UpdateTimers(2 * Delay, false, false, false, Delay, () => 0);
        Assert.That(s.Sub, Is.EqualTo(2));
    }

    [Test]
    public void CinematicHoldsTheBore()
    {
        var s = Standing();
        s.UpdateTimers(0, false, false, false, Delay, () => 0);
        s.UpdateTimers(Delay * 3, false, true, false, Delay, () => 0);
        Assert.That(s.Sub, Is.EqualTo(OwnIdleSub.Stand));
    }

    [Test]
    public void LookingRestartsWithoutAPick()
    {
        var s = Standing();
        s.UpdateTimers(0, false, false, false, Delay, () => 0);
        s.UpdateTimers(Delay, false, false, true, Delay, () => 0);   // expired, looking: no pick, the timer starts again
        Assert.That(s.Sub, Is.EqualTo(OwnIdleSub.Stand));
        s.UpdateTimers(2 * Delay - 1, false, false, false, Delay, () => 0);
        Assert.That(s.Sub, Is.EqualTo(OwnIdleSub.Stand));
        s.UpdateTimers(2 * Delay, false, false, false, Delay, () => 0);
        Assert.That(s.Sub, Is.EqualTo(2));
    }

    [Test]
    public void BoreEndIsStandAndEnterResets()
    {
        var s = Standing();
        s.UpdateTimers(0, false, false, false, Delay, () => 0);
        s.UpdateTimers(Delay, false, false, false, Delay, () => 0);
        Assert.That(s.IsBore);
        s.Frame(false, false, false, false, false);
        Assert.That(s.Sub, Is.EqualTo(2), "the bore sub lasts past the frame");
        s.SequenceEnded(true);
        Assert.That(s.Sub, Is.EqualTo(OwnIdleSub.Stand));
        s.Enter(false, true);
        Assert.That(s.Sub, Is.EqualTo(OwnIdleSub.Water));
    }

    [TestCase(0xd, 0x4c)]
    [TestCase(0x10, 0x51)]
    [TestCase(0x12, 0x52)]
    [TestCase(0x11, 0x53)]
    [TestCase(0xe, 0x4e)]
    [TestCase(0xf, 0x4e)]
    [TestCase(0x16, 0x4e)]
    [TestCase(0x1, 0)]
    public void PoseOfSubtype(int subtype, int pose) => Assert.That(OwnIdleSub.PoseOf(subtype), Is.EqualTo(pose));

    [Test]
    public void PoseOnlyOverIdleAAndEndsToStand()
    {
        var s = Standing();
        Assert.That(s.EquipPose(0xd, idleAPlaying: false), Is.False);
        Assert.That(s.Sub, Is.EqualTo(OwnIdleSub.Stand));
        Assert.That(s.EquipPose(0x11, idleAPlaying: true), Is.True);
        Assert.That(s.Sub, Is.EqualTo(OwnIdleSub.PoseShoes));
        Assert.That(OwnIdleSub.PoseName(s.Sub), Is.EqualTo("Equip_Change_Shoes_A"));
        s.Frame(false, false, false, false, false);
        Assert.That(s.Sub, Is.EqualTo(OwnIdleSub.PoseShoes), "the pose lasts past the frame");
        s.SequenceEnded(false);
        Assert.That(s.Sub, Is.EqualTo(OwnIdleSub.Stand));
    }

    [Test]
    public void FrameKeepsTheStatelessRules()
    {
        var s = Standing();
        s.Frame(true, false, false, false, false);
        Assert.That(s.Sub, Is.EqualTo(OwnIdleSub.Stunt));
        s.Frame(false, true, true, false, false);
        Assert.That(s.Sub, Is.EqualTo(OwnIdleSub.Stand), "a water runner's water is none");
        s.Frame(false, true, false, false, false);
        Assert.That(s.Sub, Is.EqualTo(OwnIdleSub.Water));
        s.Frame(false, false, false, true, false);
        Assert.That(s.Sub, Is.EqualTo(9));
    }
}
