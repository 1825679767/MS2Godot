using System.Numerics;
using Ms2.Net.Replay;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The talk branch of CNpc::ApplySyncBlock and PCBase::LookAtPoint's yaw (NpcTalkFacing).</summary>
public class NpcTalkFacingTests
{
    const byte Talk = NpcTalkFacing.TalkState;

    [Test]
    public void ATalkBlockOnATalkingNpcLooksAtThePlayerOnlyWithTheFlag()
    {
        Assert.That(NpcTalkFacing.OnBlock(Talk, Talk, NpcTalkFacing.Talking, true, true), Is.EqualTo(NpcTalkFacing.Step.LookAtPlayer));
        Assert.That(NpcTalkFacing.OnBlock(Talk, Talk, NpcTalkFacing.Talking, true, false), Is.EqualTo(NpcTalkFacing.Step.Keep));
        // phase 0x49 without a talk returns; with a talk the state is entered again (its phase becomes 0x48)
        Assert.That(NpcTalkFacing.OnBlock(Talk, Talk, NpcTalkFacing.Idle, false, true), Is.EqualTo(NpcTalkFacing.Step.Keep));
        Assert.That(NpcTalkFacing.OnBlock(Talk, Talk, NpcTalkFacing.Idle, true, true), Is.EqualTo(NpcTalkFacing.Step.Enter));
        Assert.That(NpcTalkFacing.OnBlock(Talk, Talk, NpcTalkFacing.Talking, false, true), Is.EqualTo(NpcTalkFacing.Step.Enter));
        // an npc not yet in the talk state enters it; other states are not the talk branch
        Assert.That(NpcTalkFacing.OnBlock(Talk, 0x01, 0, true, true), Is.EqualTo(NpcTalkFacing.Step.Enter));
        Assert.That(NpcTalkFacing.OnBlock(0x01, Talk, NpcTalkFacing.Talking, true, true), Is.EqualTo(NpcTalkFacing.Step.Enter));
        Assert.That(NpcTalkFacing.EnterPhase(true), Is.EqualTo(NpcTalkFacing.Talking));
        Assert.That(NpcTalkFacing.EnterPhase(false), Is.EqualTo(NpcTalkFacing.Idle));
    }

    [Test]
    public void EnteringTheTalkStatePlaysTheTalkSequenceOrIdle()
    {
        var asked = new System.Collections.Generic.List<int>();
        string Name(int a) { asked.Add(a); return a == NpcTalkFacing.TalkIdleAction ? "Talk_A" : a == NpcTalkFacing.IdleAction ? "Idle_A" : ""; }
        // with a talk open: TALK_IDLE when the body has it
        Assert.That(NpcTalkFacing.EnterSequence(true, Name, n => true), Is.EqualTo("Talk_A"));
        Assert.That(asked, Is.EqualTo(new[] { NpcTalkFacing.TalkIdleAction }));
        // a body without it, or an empty name, falls back to IDLE (each name drawn anew)
        asked.Clear();
        Assert.That(NpcTalkFacing.EnterSequence(true, Name, n => n != "Talk_A"), Is.EqualTo("Idle_A"));
        Assert.That(asked, Is.EqualTo(new[] { NpcTalkFacing.TalkIdleAction, NpcTalkFacing.IdleAction }));
        Assert.That(NpcTalkFacing.EnterSequence(true, a => a == NpcTalkFacing.IdleAction ? "Idle_A" : "", n => true), Is.EqualTo("Idle_A"));
        // without a talk: IDLE, the talk action not drawn
        asked.Clear();
        Assert.That(NpcTalkFacing.EnterSequence(false, Name, n => true), Is.EqualTo("Idle_A"));
        Assert.That(asked, Is.EqualTo(new[] { NpcTalkFacing.IdleAction }));
    }

    [Test]
    public void TheLookYawFacesTheTarget()
    {
        // the client's yaw r faces (sin r, -cos r): -y is 0, +x is 90, +y is 180, -x is 270
        var at = new Vector3(100, 200, 50);
        Assert.That(NpcTalkFacing.LookYaw(at, at + new Vector3(0, -30, 9)), Is.EqualTo(0f).Within(1e-3));
        Assert.That(NpcTalkFacing.LookYaw(at, at + new Vector3(30, 0, 0)), Is.EqualTo(90f).Within(1e-3));
        Assert.That(NpcTalkFacing.LookYaw(at, at + new Vector3(0, 30, 0)), Is.EqualTo(180f).Within(1e-3));
        Assert.That(NpcTalkFacing.LookYaw(at, at + new Vector3(-30, 0, 0)), Is.EqualTo(270f).Within(1e-3));
        Assert.That(NpcTalkFacing.LookYaw(at, at + new Vector3(30, -30, 0)), Is.EqualTo(45f).Within(1e-3));
        Assert.That(NpcTalkFacing.LookYaw(at, at with { Z = 500 }), Is.EqualTo(0f));
    }

    [Test]
    public void TheTalkSequenceRunsByItsKfCycleTypeAndNeverFallsBackToIdle()
    {
        Assert.That(NpcTalkFacing.TalkRun(0), Is.EqualTo(NpcTalkFacing.Run.Loop));
        Assert.That(NpcTalkFacing.TalkRun(1), Is.EqualTo(NpcTalkFacing.Run.BackAndForth));
        Assert.That(NpcTalkFacing.TalkRun(2), Is.EqualTo(NpcTalkFacing.Run.HoldLast));
        Assert.That(NpcTalkFacing.IsTalkSequence("Talk_A"), Is.True);
        Assert.That(NpcTalkFacing.IsTalkSequence("talk_b"), Is.True);
        Assert.That(NpcTalkFacing.IsTalkSequence("Idle_A"), Is.False);
        Assert.That(NpcTalkFacing.IsTalkSequence("Walk_A"), Is.False);
        Assert.That(NpcTalkFacing.IsTalkSequence(null), Is.False);
    }

    [Test]
    public void AnIdleTalkingNpcLooksAtTheSummonPortalOnlyWithTheFlagAndAnActiveRequest()
    {
        // :987-997 phase 0x49 without a talk: the look at the request's target portal, then the return either way
        Assert.That(NpcTalkFacing.OnBlock(Talk, Talk, NpcTalkFacing.Idle, false, true, true), Is.EqualTo(NpcTalkFacing.Step.LookAtPortal));
        Assert.That(NpcTalkFacing.OnBlock(Talk, Talk, NpcTalkFacing.Idle, false, false, true), Is.EqualTo(NpcTalkFacing.Step.Keep), "no flag, no look");
        Assert.That(NpcTalkFacing.OnBlock(Talk, Talk, NpcTalkFacing.Idle, false, true, false), Is.EqualTo(NpcTalkFacing.Step.Keep), "no request, no look");
        // the other branches do not take the portal
        Assert.That(NpcTalkFacing.OnBlock(Talk, Talk, NpcTalkFacing.Talking, true, true, true), Is.EqualTo(NpcTalkFacing.Step.LookAtPlayer));
        Assert.That(NpcTalkFacing.OnBlock(Talk, Talk, NpcTalkFacing.Idle, true, true, true), Is.EqualTo(NpcTalkFacing.Step.Enter));
    }

    [Test]
    public void TheSummonPortalStateLooksAtThePortalOnlyWithTheFlagAndAnActiveRequest()
    {
        Assert.That(NpcTalkFacing.SummonPortalState, Is.EqualTo(0x38));
        Assert.That(NpcTalkFacing.LooksAtPortalOnSummonState(0x38, true, true), Is.True);
        Assert.That(NpcTalkFacing.LooksAtPortalOnSummonState(0x38, false, true), Is.False);
        Assert.That(NpcTalkFacing.LooksAtPortalOnSummonState(0x38, true, false), Is.False);
        for (int s = 0; s < 256; s++)
            if (s != 0x38) Assert.That(NpcTalkFacing.LooksAtPortalOnSummonState((byte)s, true, true), Is.False, $"state 0x{s:x}");
        // the state itself is entered as any other: its block is not a talk-branch step
        Assert.That(NpcTalkFacing.OnBlock(0x38, Talk, NpcTalkFacing.Idle, false, true, true), Is.EqualTo(NpcTalkFacing.Step.Enter));
    }

    [Test]
    public void ThePortalSummonRequestIsActiveForTheConstantTimeByTheServerTickAndClearedByTheLocalTick()
    {
        var r = new PortalSummonRequest();
        Assert.That(r.Active(1000, 5000), Is.False, "no request");
        r.Set(77, 10_000);
        Assert.That(r.Target, Is.EqualTo(77));
        Assert.That(r.Active(9_999, 5000), Is.False, "before the request tick");
        Assert.That(r.Active(10_000, 5000), Is.True);
        Assert.That(r.Active(15_000, 5000), Is.True, "the last ms (now > tick + time is the end)");
        Assert.That(r.Active(15_001, 5000), Is.False);
        r.Expire(15_000, 5000);
        Assert.That(r.Tick, Is.EqualTo(10_000u), "not past yet");
        r.Expire(15_001, 5000);
        Assert.That(r.Tick, Is.EqualTo(0u));
        Assert.That(r.Target, Is.EqualTo(0));
        Assert.That(r.Active(10_000, 5000), Is.False, "cleared");
        r.Set(5, 0);
        Assert.That(r.Active(0, 5000), Is.False, "tick 0 is no request");
    }
}
