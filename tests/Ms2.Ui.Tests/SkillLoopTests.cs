using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public class SkillLoopTests
{
    static SkillData Continue(bool on = true) => new() { Id = 10200001, Continue = on };

    [Test]
    public void TheHoldCheckRunsForAContinueSkillUntilTheLoopEndsAndAgainFromTheNextLoopStart()
    {
        // vfunc_8 (stateskill.cpp:649): m_bA5 && m_bContinue && IsNearlyEqual(m_fChargeTime, 0); loopend sets m_fChargeTime
        // (:876), loopstart clears it (:864)
        var l = new SkillLoop();
        Assert.That((l.HoldCheckRuns(Continue()), l.HoldCheckRuns(Continue(false))), Is.EqualTo((true, false)));
        l.OnLoopEnd(1.5f, 1.5f, 1f, 1000);
        Assert.That(l.HoldCheckRuns(Continue()), Is.False);
        l.OnLoopStart(0.5f, 1100);
        Assert.That(l.HoldCheckRuns(Continue()), Is.True);
    }

    [Test]
    public void AHeldCastableSkillChargesOnlyWithBothLoopKeysAndAnUncastableOneStopsTheCheck()
    {
        // vfunc_8 :671-693: bLoop = loopstart && loopend; FUN_141765a70 true -> m_bCharging = bLoop, false -> m_bA5 = false
        var l = new SkillLoop();
        l.Hold(held: true, hasLoopKeys: true, chargingSkill: false, castable: true);
        Assert.That(l.Charging, Is.True);
        l.Hold(held: false, hasLoopKeys: true, chargingSkill: false, castable: true);
        Assert.That((l.Charging, l.Active), Is.EqualTo((false, true)));
        l.Hold(held: true, hasLoopKeys: false, chargingSkill: false, castable: true);
        Assert.That((l.Charging, l.Active), Is.EqualTo((false, true)));
        l.Hold(held: true, hasLoopKeys: true, chargingSkill: false, castable: false);
        Assert.That((l.Charging, l.Active, l.HoldCheckRuns(Continue())), Is.EqualTo((false, false, false)));
    }

    [Test]
    public void AChargingSkillChargesWhileRepeatsAreLeft()
    {
        // vfunc_8 :677-684: m_b111 -> bLoop && m_nRepeat > 0
        var l = new SkillLoop();
        l.Hold(true, true, chargingSkill: true, castable: false);
        Assert.That((l.Charging, l.Active), Is.EqualTo((false, true)));
        l.StartSequence(2);
        l.Hold(true, true, chargingSkill: true, castable: false);
        Assert.That(l.Charging, Is.True);
    }

    [Test]
    public void ALoopEndWhileChargingStartsARoundWithTheLengthAndTheLateTimeClamped()
    {
        // loopend (:876-905): m_n134 = (int)((end - start) / speed * 1000), m_nChargeTick = ClampedElapsedAfter16ms(now - m_n138,
        // m_n134), at most m_n134 - 5
        var l = new SkillLoop();
        l.OnLoopStart(0.5f, 1000);
        l.Hold(true, true, false, true);
        Assert.That(l.OnLoopEnd(1.5f, 1.5f, 2f, 1540), Is.True);
        Assert.That((l.LoopMs, l.ChargeTick, l.Charging, l.InLoop, l.Speed), Is.EqualTo((500u, 24u, false, true, 2f)));
        // a quick loop: the clamp to the length less 5
        var q = new SkillLoop();
        q.OnLoopStart(0.5f, 1000);
        q.Hold(true, true, false, true);
        q.OnLoopEnd(0.53125f, 0.53125f, 1f, 1100);
        Assert.That((q.LoopMs, q.ChargeTick), Is.EqualTo((31u, 26u)));
    }

    [Test]
    public void ALoopEndWithoutAHoldEndsTheLoopAndARepeatPlaysItWithoutOne()
    {
        // loopend :876-879: m_bCharging || m_nRepeat > 0, a repeat used; EndOfSequence (:1056-1060) waits while either holds
        var l = new SkillLoop();
        l.OnLoopStart(0.5f, 0);
        Assert.That((l.OnLoopEnd(1f, 1f, 1f, 10), l.InLoop, l.HoldsEnd), Is.EqualTo((false, false, false)));
        l.StartSequence(1);
        Assert.That(l.HoldsEnd, Is.True);
        Assert.That((l.OnLoopEnd(1f, 1f, 1f, 10), l.Repeat, l.HoldsEnd), Is.EqualTo((true, 0, false)));
    }

    [Test]
    public void TheSequencesEndTurnsTheLoopOnUnlessItHoldsTheEnd()
    {
        // EndOfSequence (stateskill.cpp:1054-1070): m_bCharging or m_nRepeat > 0 returns first (:1056-1060), else m_bLoop on (:1066)
        var l = new SkillLoop();
        Assert.That(l.Loop, Is.False);
        l.StartSequence(1);
        Assert.That((l.EndOfSequence(), l.Loop), Is.EqualTo((false, false)), "a repeat left");
        l.Reset();
        l.Charging = true;
        Assert.That((l.EndOfSequence(), l.Loop), Is.EqualTo((false, false)), "charging");
        l.Charging = false;
        Assert.That((l.EndOfSequence(), l.Loop), Is.EqualTo((true, true)));
        l.Reset();
        Assert.That(l.Loop, Is.False, "the next enter clears it");
    }

    [Test]
    public void TheLateTimeCountsAfterTheFirst16MsUpTo50()
    {
        // ClampedElapsedAfter16ms @0x1417f1a10 (:1611)
        Assert.That((SkillLoop.ClampedElapsedAfter16ms(100, 110), SkillLoop.ClampedElapsedAfter16ms(116, 100),
                     SkillLoop.ClampedElapsedAfter16ms(130, 100), SkillLoop.ClampedElapsedAfter16ms(500, 100)),
            Is.EqualTo((0, 0, 14, 50)));
    }

    [Test]
    public void ARoundsCooldownIsTheLoopLessTheChargeTickNotBelowZero()
    {
        // FUN_1417f16f0 (:1640-1643)
        Assert.That(SkillLoop.RoundCooldown(0.5f, 1.5f, 2f, 100), Is.EqualTo(0.4f).Within(1e-6f));
        Assert.That(SkillLoop.RoundCooldown(0.5f, 0.52f, 1f, 50), Is.EqualTo(0f));
    }

    [Test]
    public void AReleasedChargingSkillSkipsToItsChargingAttackAndSkipsTheSyncThatFrame()
    {
        // vfunc_8 (stateskill.cpp:698-722): m_b111 && !m_bLoop && !IsKeyDown(m_nA4) -> m_bCharging off, m_nRepeat 0; without
        // disableChargingAttackSkipFrame m_bLoop on, m_b117 off, m_fLoopStart the charging_attack key; return (no SendChargeState)
        var l = new SkillLoop();
        l.StartSequence(3);
        l.Charging = true;
        l.InLoop = true;
        Assert.That(l.Release(true, false, false, 0.75f, out bool seek), Is.True);
        Assert.That((seek, l.Charging, l.Repeat, l.Loop, l.InLoop, l.LoopStart), Is.EqualTo((true, false, 0, true, false, 0.75f)));
        // once m_bLoop is on the branch is passed and the sync runs
        Assert.That((l.Release(true, false, false, 0.75f, out seek), seek), Is.EqualTo((false, false)));
    }

    [Test]
    public void AHeldKeyOrANonChargingSkillIsNotReleased()
    {
        // vfunc_8 :698-701: only m_b111 with the cast key up
        var l = new SkillLoop();
        l.StartSequence(2);
        Assert.That(l.Release(true, true, false, 0.75f, out _), Is.False);
        Assert.That(l.Release(false, false, false, 0.75f, out _), Is.False);
        Assert.That((l.Repeat, l.Loop), Is.EqualTo((2, false)));
    }

    [Test]
    public void WithDisableChargingAttackSkipFrameTheReleaseOnlyStopsTheChargeAndEveryFrameSkipsTheSync()
    {
        // vfunc_8 :705: the skip is under !m_bDisableChargingAttackSkipFrame; the return is not, and m_bLoop stays off
        var l = new SkillLoop();
        l.StartSequence(2);
        l.Charging = true;
        Assert.That((l.Release(true, false, true, 0.75f, out bool seek), seek, l.Charging, l.Repeat, l.Loop),
            Is.EqualTo((true, false, false, 0, false)));
        Assert.That(l.Release(true, false, true, 0.75f, out _), Is.True);
    }

    [Test]
    public void TheChargingTextKeysTurnTheLoopOnOnlyWithNoRepeatLeft()
    {
        // TextKeyEvent :980-987 (point: m_bLoop on), :990-997 (charging_attack: m_bLoop on, m_b117 off), both under
        // m_b111 && !m_bLoop && m_nRepeat == 0
        var l = new SkillLoop();
        l.StartSequence(1);
        l.InLoop = true;
        l.OnAttackPoint(true);
        l.OnChargingAttack(true);
        Assert.That((l.Loop, l.InLoop), Is.EqualTo((false, true)));
        l.StartSequence(0);
        l.OnChargingAttack(false);
        l.OnAttackPoint(false);
        Assert.That(l.Loop, Is.False);
        l.OnAttackPoint(true);
        Assert.That((l.Loop, l.InLoop), Is.EqualTo((true, true)));
        var a = new SkillLoop();
        a.InLoop = true;
        a.OnChargingAttack(true);
        Assert.That((a.Loop, a.InLoop), Is.EqualTo((true, false)));
    }

    [Test]
    public void TheChargingComboKeyWithTheKeyHeldTakesTheLateTimeAndTurnsTheLoopOn()
    {
        // TextKeyEvent :947-957: IsKeyDown(m_nA4) -> m_nChargeTick = ClampedElapsedAfter16ms(now, m_nChargingComboTick),
        // m_bLoop on, m_b117 off
        var l = new SkillLoop();
        var w = default(SkillFollow.Window);
        l.InLoop = true;
        Assert.That(l.OnChargingCombo(true, false, 1100, 1000, ref w), Is.False);
        Assert.That((l.Loop, l.ChargeTick, w.Ended), Is.EqualTo((false, 0u, false)));
        Assert.That(l.OnChargingCombo(true, true, 1040, 1000, ref w), Is.True);
        Assert.That((l.Loop, l.InLoop, l.ChargeTick, w.Ended), Is.EqualTo((true, false, 24u, true)));
    }

    static CastRecord Charging()
    {
        var e = System.Xml.Linq.XElement.Parse("<skill id=\"10200031\"><basic><kinds/><combo inputSkill=\"10200031\" "
            + "outputSkill=\"10200032\" chargingSkill=\"1\"/></basic><level value=\"1\"><motion sequenceName=\"Attack_01_A\"/></level></skill>");
        var s = SkillData.Load(e, (x, name, _) => new System.Collections.Generic.List<System.Xml.Linq.XElement>(x.Elements(name)));
        return new CastRecord { Skill = s, Level = s.GetLevelData(1), Motion = 0 };
    }

    [Test]
    public void TheChargingComboKeyWithTheKeyHeldChainsTheQueuedOutputAndClosesTheComboKey()
    {
        // TextKeyEvent :946-956: m_b112 and m_bLoop on, then FUN_1417ef4a0 (:3092): m_b112 opens the chain (:3094); with
        // m_b111 and m_b112 the same skill is refused (:3138-3140) but the output is not (m_bLoop && !m_b112, :3142).
        // CanChainCombo (:1725) is false from then on, so the later "combo" key does not chain.
        var r = Charging();
        var output = new SkillData { Id = 10200032 };
        var l = new SkillLoop();
        l.StartSequence(0);
        var w = default(SkillFollow.Window);
        Assert.That(SkillFollow.ChainsNow(r, output, 0, w, false, l.Loop), Is.False, "before the key: no chain flag");
        Assert.That(l.OnChargingCombo(true, true, 2000, 2000, ref w), Is.True);
        Assert.That(SkillFollow.ChainsNow(r, output, 0, w, false, l.Loop), Is.True, "the output at charging_combo");
        Assert.That(SkillFollow.ChainsNow(r, r.Skill, 0, w, false, l.Loop), Is.False, "the same skill");
        bool canChainCombo = !(r.Level.Combo.ChargingSkill && (w.Ended || l.Repeat != 0));
        Assert.That(canChainCombo, Is.False, "CanChainCombo after charging_combo");
        // the key let go before charging_combo: nothing changes, the release path skips to charging_attack instead
        var l2 = new SkillLoop();
        var w2 = default(SkillFollow.Window);
        Assert.That(l2.OnChargingCombo(true, false, 2000, 2000, ref w2), Is.False);
        Assert.That(SkillFollow.ChainsNow(r, output, 0, w2, false, l2.Loop), Is.False);
    }

    [Test]
    public void TheChargingComboKeyOpensTheSwingCancelWithTheKeyLetGo()
    {
        // FUN_1417ed7f0 (:1541): m_b112 is one of the exit flags, so a move kept in the input window leaves at once the key is
        // let go after charging_combo
        var l = new SkillLoop();
        var w = new SkillFollow.Window { InputCombo = true };
        var c = default(SkillSwingCancel);
        var i = new SwingInput { CanAct = true, Held = new System.Numerics.Vector2(0, 1), KeyIsDown = true };
        Assert.That(c.Step(w, i), Is.EqualTo(SwingExit.None), "kept in the window, no exit flag yet");
        l.OnChargingCombo(true, true, 2000, 2000, ref w);
        Assert.That(c.Step(w, i), Is.EqualTo(SwingExit.Walk));
    }

    [Test]
    public void TheComboElementLoadsDisableChargingAttackSkipFrame()
    {
        // Unk_SkillBlockA4::Load (skillleveldata.cpp:502)
        var e = System.Xml.Linq.XElement.Parse(
            "<skill id=\"10200001\"><basic><combo chargingSkill=\"1\" disableChargingAttackSkipFrame=\"1\"/></basic></skill>");
        var s = SkillData.Load(e, (_, _, _) => new System.Collections.Generic.List<System.Xml.Linq.XElement>());
        Assert.That((s.Combo.ChargingSkill, s.Combo.DisableChargingAttackSkipFrame), Is.EqualTo((true, true)));
    }

    [Test]
    public void ALongFrameAcrossTheLoopEndReachesTheLoopEndBeforeAPointAfterIt()
    {
        // the text keys reach TextKeyEvent in time order: a frame from 0.9 to 1.6 crossing loopend (1.0) and a point (1.2) gives
        // the loopend first; the loop's seek back then keeps the point from firing (HudScene's TickOwnAttacks)
        Assert.That(SkillLoop.NextTextKey(0.9, 1.6, 0.5, -1, 1.2, -1, 1.0), Is.EqualTo(1.0));
        Assert.That(SkillLoop.NextTextKey(1.0, 1.6, 0.5, -1, 1.2, -1, 1.0), Is.EqualTo(1.2));
        Assert.That(SkillLoop.NextTextKey(1.2, 1.6, 0.5, -1, 1.2, -1, 1.0), Is.EqualTo(-1));
        // keys at one time give that time once; none past the frame's end
        Assert.That(SkillLoop.NextTextKey(0, 0.6, 0.5, 0.5, 0.5, 0.7, -1), Is.EqualTo(0.5));
        Assert.That(SkillLoop.NextTextKey(0.5, 0.6, 0.5, 0.5, 0.5, 0.7, -1), Is.EqualTo(-1));
    }

    [Test]
    public void TheChargeTickOutlivesTheEnterAndOnlyAnExitToAnotherStateClearsIt()
    {
        // a 1 s loop whose loopend came 100 ms late leaves the charge tick at 50 (:912-913, ClampedElapsedAfter16ms)
        var l = new SkillLoop();
        l.OnLoopStart(0.5f, 1000);
        l.Charging = true;
        Assert.That(l.OnLoopEnd(1.5f, 1.5f, 1f, 2100), Is.True);
        Assert.That(l.ChargeTick, Is.EqualTo(50u));
        // the next skill state's enter (vfunc_4 :390-425) does not touch m_nChargeTick: AnimActivated (:771) starts its
        // sequence 50 ms in
        l.Reset();
        Assert.That(l.ChargeTick, Is.EqualTo(50u));
        Assert.That(l.StartOffset, Is.EqualTo(0.05).Within(1e-9));
        // an exit to another state (vfunc_5 :564-565, n != 0x10) clears it: a later cast starts at 0
        l.LeaveSkillState();
        l.Reset();
        Assert.That((l.ChargeTick, l.StartOffset), Is.EqualTo((0u, 0.0)));
    }

    [Test]
    public void TheComboAndSelfcomboKeysSetTheChargeTickFromTheirOwnKeysTick()
    {
        // AnimActivated (:767-768): each key's tick is the state's start tick plus its time at the state's speed in ms
        Assert.That(SkillLoop.KeyTick(1000, 0.3f, 1.1f), Is.EqualTo(1272u));
        Assert.That(SkillLoop.KeyTick(1000, 0.6f, 1f), Is.EqualTo(1600u));
        var keys = new SkillFollow.ComboKeys();
        keys.Add(0.3f, SkillFollow.ComboKey.Combo);
        keys.Add(0.6f, SkillFollow.ComboKey.SelfCombo);
        var w = default(SkillFollow.Window);
        var l = new SkillLoop();
        // "combo" when CanChainCombo (:1003): read 36 ms after its tick, 20 past the first 16
        Assert.That(keys.Advance(ref w, 0, 0.3, true, out var k), Is.True);
        Assert.That(k, Is.EqualTo(SkillFollow.ComboKey.Combo));
        l.OnComboKey(1272 + 36, 1272);
        Assert.That(l.ChargeTick, Is.EqualTo(20u));
        // a refused "combo" calls nothing (CanChainCombo false): no chain, the caller leaves the tick
        var w2 = default(SkillFollow.Window);
        Assert.That(keys.Advance(ref w2, 0, 0.3, false, out _), Is.False);
        // "selfcombo" (:1024): its own tick, at most 50
        Assert.That(keys.Advance(ref w, 0.3, 0.6, true, out k), Is.True);
        Assert.That(k, Is.EqualTo(SkillFollow.ComboKey.SelfCombo));
        l.OnComboKey(1600 + 200, 1600);
        Assert.That(l.ChargeTick, Is.EqualTo(50u));
        // a key read before its tick (the state started late) leaves 0
        l.OnComboKey(1590, 1600);
        Assert.That(l.ChargeTick, Is.EqualTo(0u));
    }

    [Test]
    public void TheLoopAllocatesNothing()
    {
        var l = new SkillLoop();
        var s = Continue();
        var w = default(SkillFollow.Window);
        long Window()   // the least of up to 5 windows is asserted (Alloc.Least)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++)
            {
                l.OnLoopStart(0.5f, (uint)i);
                if (l.HoldCheckRuns(s)) l.Hold(true, true, false, true);
                l.OnLoopEnd(1f, 1f, 1f, (uint)i + 20);
                l.OnChargingCombo(true, true, (uint)i, 0, ref w);
                l.OnAttackPoint(true);
                l.OnChargingAttack(true);
                l.Release(true, false, false, 0.75f, out _);
                l.OnComboKey((uint)i + 40, SkillLoop.KeyTick((uint)i, 0.01f, 1f));
                _ = l.StartOffset;
                l.Reset();
                l.LeaveSkillState();
                l.Loop = false;
                SkillLoop.NextTextKey(0.9, 1.6, 0.5, -1, 1.2, -1, 1.0);
            }
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.That(Alloc.Least(Window), Is.LessThan(512));
    }

    /// <summary>
    /// m_nStartTick across loop rounds (stateskill.cpp:421, 767-769, 941): the second round's combo ticks count from the state's
    /// enter, the third round's from the second round's restart, at the loopend's speed.
    /// </summary>
    [Test]
    public void EachLoopRoundsComboTicksCountFromTheRoundBeforesStartTick()
    {
        var t = new SkillStartTicks();
        t.Enter(1000);
        t.Activate(0.5f, 0.25f, -1f, 1f);
        Assert.That((t.Combo, t.SelfCombo), Is.EqualTo((1500u, 1250u)), "the enter's activation");
        Assert.That(t.ChargingCombo, Is.EqualTo(SkillLoop.KeyTick(1000, -1f, 1f)), "a missing key as the client's -FLT_MAX path");
        t.Restart(3000, 0.5f, 0.25f, -1f, 2f);
        Assert.That((t.Combo, t.SelfCombo, t.StartTick), Is.EqualTo((1250u, 1125u, 3000u)), "round 2: from the enter's tick, at the new speed");
        t.Restart(5000, 0.5f, 0.25f, -1f, 2f);
        Assert.That((t.Combo, t.SelfCombo, t.StartTick), Is.EqualTo((3250u, 3125u, 5000u)), "round 3: from round 2's restart");
    }

    [Test]
    public void TheRunningCastsSyncPlaysTheLoopAgainAfterALoopEndOrSkipsToTheChargingAttack()
    {
        // FUN_1417ec630 (stateskill.cpp:1419-1480): charging before a loopend keeps the round (m_fChargeTime 0, :1426)
        var l = new SkillLoop();
        Assert.That(l.Sync(true, false, 2f), Is.EqualTo(SkillLoop.SyncStep.None));
        Assert.That(l.Charging, Is.True, "m_bCharging the packet's (:1423)");
        l.OnLoopStart(0.5f, 1000);
        l.Charging = false;
        l.OnLoopEnd(1.5f, 1.5f, 1f, 1500);   // no hold: the round ends, m_fChargeTime the loopend's time
        Assert.That(l.Sync(true, false, 2f), Is.EqualTo(SkillLoop.SyncStep.Loop));
        Assert.That((l.ChargeTime, l.Charging, l.InLoop, l.LoopStart), Is.EqualTo((0f, false, true, 0.5f)), ":1443-1446");
        // not charging: the start flag outside m_bLoop skips to charging_attack (:1459-1477), once
        l.Repeat = 2;
        Assert.That(l.Sync(false, false, 2f), Is.EqualTo(SkillLoop.SyncStep.None), "no start flag");
        Assert.That(l.Sync(false, true, 2f), Is.EqualTo(SkillLoop.SyncStep.ChargingAttack));
        Assert.That((l.Loop, l.Charging, l.Repeat, l.LoopStart), Is.EqualTo((true, false, 0, 2f)));
        Assert.That(l.Sync(false, true, 2f), Is.EqualTo(SkillLoop.SyncStep.None), "m_bLoop on");
    }
}
