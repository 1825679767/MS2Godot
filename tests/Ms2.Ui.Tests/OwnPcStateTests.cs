using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Guide;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public class OwnPcStateTests
{
    [TestCase(6, 6, TestName = "Jump")]
    [TestCase(5, 5, TestName = "Fall")]
    [TestCase(27, 27, TestName = "Swim")]
    [TestCase(29, 29, TestName = "Climb")]
    [TestCase(1, 1, TestName = "Idle")]
    [TestCase(2, 2, TestName = "Walk")]
    public void AMoveStateIsItsOwnId(int move, int expected) =>
        Assert.That(OwnPcState.CurStateId(1, false, false, move), Is.EqualTo(expected));

    [Test]
    public void TheSkillStateIsSixteen() =>
        Assert.That(OwnPcState.CurStateId(0, false, true, 1), Is.EqualTo(0x10));

    [Test]
    public void RidingIsThirtyThree() =>
        Assert.That(OwnPcState.CurStateId(1, true, true, 6), Is.EqualTo(0x21));

    [Test]
    public void AServerStateIsKept() =>
        Assert.That(OwnPcState.CurStateId(0xc, false, true, 6), Is.EqualTo(0xc));

    /// <summary>The fall the server sends at every field entry held the state at 5 until the body's landing left it
    /// (MyCharacter.LeaveFallOnGround): until then the gates that want the standing state refused, the interact objects
    /// and npcs, the reactors and the ride item (StateAllowsInteraction) and the lift put-down (state 1).</summary>
    [Test]
    public void TheFieldEntryFallHoldsTheIdleGatesUntilTheBodyStands()
    {
        var me = new MyCharacter();
        var u = new FieldAddUser { ObjectId = 9, User = new UserBlock { Name = "a" } };
        u.Stats[0].Health = 500; u.Stats[2].Health = 500;
        me.Apply(u);
        me.ApplyUserState(9, 5);
        int falling = OwnPcState.CurStateId(me.State, false, false, 1);
        Assert.That((falling, LiveInteractObjects.StateAllowsInteraction(falling)), Is.EqualTo((5, false)), "the server's fall: refused");
        me.LeaveFallOnGround(true);
        int standing = OwnPcState.CurStateId(me.State, false, false, 1);
        Assert.That((standing, LiveInteractObjects.StateAllowsInteraction(standing)), Is.EqualTo((1, true)), "on the ground: the body's idle");
    }

    sealed class StateWorld(int state) : GuideWorld
    {
        public override bool HasPlayer => true;
        public override int PlayerState => state;
    }

    /// <summary>CStateCondition reads MyPC::GetCurStateId: 1 while the body stands. The guide now reads the state id the
    /// client has (the session's OwnCurStateId over <see cref="OwnPcState.CurStateId"/>), not the last state the server
    /// set, which is 0 after the field entry and never matched a "state 1" condition.</summary>
    [Test]
    public void AStateOneGuideConditionMatchesWhileIdle()
    {
        var me = new MyCharacter();
        var u = new FieldAddUser { ObjectId = 9, User = new UserBlock { Name = "a" } };
        u.Stats[0].Health = 500; u.Stats[2].Health = 500;
        me.Apply(u);
        var condition = new StateCondition { Value = 1 };
        var idle = new GuideManager(new StateWorld(OwnPcState.CurStateId(me.State, false, false, 1)));
        Assert.That(condition.Check(idle), Is.EqualTo(1), "idle: state 1");
        var raw = new GuideManager(new StateWorld(me.State));
        Assert.That((me.State, condition.Check(raw)), Is.EqualTo((0, 0)), "the server's state after the field entry is 0: no match");
        var walking = new GuideManager(new StateWorld(OwnPcState.CurStateId(me.State, false, false, 2)));
        Assert.That(condition.Check(walking), Is.EqualTo(0), "walking: state 2");
    }

    /// <summary>StateIdle::vfunc_9 (stateidle.cpp:320-334): the own land idle's sub id, which the sync record carries, is 9 in
    /// the cube mode 1 and 8 with a held lift; it goes back to 1 after the craft, and water keeps 7.</summary>
    [Test]
    public void TheCraftIdleSubIsNineInCubeModeOneAndEightWithALift()
    {
        Assert.That(OwnPcState.IdleSub(runX: false, onWater: false, waterRunner: false, cubeMode1: true), Is.EqualTo(9), "UGC_CRAFT_IDLE");
        Assert.That(OwnPcState.IdleSub(runX: true, onWater: false, waterRunner: false, cubeMode1: true), Is.EqualTo(9), "the cube mode wins over RunX");
        Assert.That(OwnPcState.IdleSub(runX: false, onWater: false, waterRunner: false, holdsLift: true), Is.EqualTo(8), "CRAFT_IDLE");
        Assert.That(OwnPcState.IdleSub(runX: false, onWater: false, waterRunner: false, cubeMode1: true, holdsLift: true), Is.EqualTo(9), "mode 1 first");
        Assert.That(OwnPcState.IdleSub(runX: false, onWater: true, waterRunner: false, cubeMode1: true), Is.EqualTo(7), "water first");
        Assert.That(OwnPcState.CraftIdleSub(9, cubeMode1: false, holdsLift: false), Is.EqualTo(1), "after the craft: 9 back to 1");
        Assert.That(OwnPcState.CraftIdleSub(8, cubeMode1: false, holdsLift: false), Is.EqualTo(1), "8 back to 1");
        Assert.That(OwnPcState.CraftIdleSub(0xc, cubeMode1: false, holdsLift: false), Is.EqualTo(0xc), "RunX stays");
    }
}
