using System.Collections.Generic;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>StateTaxiCall's own-player call (GitHub issue #62): the casting bar, the animation and the voice of vfunc_4
/// (@0x1417fd1d0, statetaxicalldata.cpp:228-236), vfunc_3's end of 0x65 and vfunc_5 (@0x1417fd600). No data.</summary>
public class TaxiCallCastTests
{
    [Test]
    public void TheLocalCallOpensTheBarWithTheCommonTextAndTheCallDuration()
    {
        var log = new List<string>();
        var s = new TaxiCallState { CastText = "calling", StartCasting = (t, ms) => log.Add($"bar {t} {ms}"), CancelCasting = () => log.Add("cancel") };
        s.Begin(true, 5, 3000, true);
        Assert.That(log, Is.EqualTo(new[] { "bar calling 3000" }));
    }

    [Test]
    public void TheLocalCallLetsGoOfTheHeldItemBeforeTheCallAnimation()
    {
        // StateTaxiCall::vfunc_4 with its data (statetaxicalldata.cpp:179-184, :227): the own pc's PC::SendRequestCube, then the
        // animation; another pc's call and a call with no data keep it
        var log = new List<string>();
        TaxiCallState New() => new() { ReleaseHeldItem = () => log.Add("let go"), PlayAnimation = a => log.Add("anim"), EnterIdle = () => log.Add("idle") };
        New().Begin(true, 5, 3000, true);
        Assert.That(log, Is.EqualTo(new[] { "let go", "anim" }));
        log.Clear();
        New().Begin(true, 5, 3000, false);
        New().Begin(false, 5, 3000, true);
        Assert.That(log, Is.EqualTo(new[] { "anim", "idle" }));
    }

    [Test]
    public void TheTaxiIdTextIsMadeOnceAtTheCall()
    {
        // StateTaxiCallData::vfunc_1 (statetaxicalldata.cpp:136-140) writes m_nTaxiId as the own record's text; the own idle
        // record reads it every frame, so the text is made at the call, not per read
        var s = new TaxiCallState();
        s.Begin(true, 2000001, 3000, true);
        var text = s.TaxiIdText;
        Assert.That(text, Is.EqualTo("2000001"));
        s.Begin(true, 2000001, 3000, true);
        Assert.That(s.TaxiIdText, Is.SameAs(text));
        s.Begin(true, 2000023, 3000, true);
        Assert.That(s.TaxiIdText, Is.EqualTo("2000023"));
    }

    [Test]
    public void AnotherPlayersCallHasNoBar()
    {
        var log = new List<string>();
        var s = new TaxiCallState { StartCasting = (t, ms) => log.Add("bar"), CancelCasting = () => log.Add("cancel") };
        s.Begin(true, 5, 3000, false);
        s.LeaveState();
        Assert.That(log, Is.Empty);
    }

    [Test]
    public void LeavingTheStateClosesTheBarOnce()
    {
        var log = new List<string>();
        var s = new TaxiCallState { StartCasting = (t, ms) => log.Add("bar"), CancelCasting = () => log.Add("cancel") };
        s.Begin(true, 5, 3000, true);
        s.LeaveState();
        s.LeaveState();
        Assert.That(log, Is.EqualTo(new[] { "bar", "cancel" }));
    }

    [Test]
    public void TheCallAnimationPlaysBeforeTheBar()
    {
        var log = new List<string>();
        var s = new TaxiCallState { PlayAnimation = n => log.Add("anim " + n), StartCasting = (t, ms) => log.Add("bar") };
        s.Begin(true, 5, 3000, true);
        Assert.That(log, Is.EqualTo(new[] { "anim Object_React_B", "bar" }));
    }

    [Test]
    public void TheEndOfTheCallPhaseIsIdleThenTheSurprisedFace()
    {
        var log = new List<string>();
        var s = new TaxiCallState { Surprise = true, PlayIdle = () => log.Add("idle"), PlayFace = n => log.Add("face " + n), SpawnEffect = e => log.Add("fx"), CallEffect = "a.xml" };
        s.Begin(true, 5, 1000, true);
        s.Tick(0.5);
        Assert.That(log, Is.Empty);
        s.Tick(0.6);
        Assert.That(log, Is.EqualTo(new[] { "fx", "idle", "face suprise_A" }));
    }

    [Test]
    public void WithoutTheSurpriseRollThereIsNoFace()
    {
        var log = new List<string>();
        var s = new TaxiCallState { PlayIdle = () => log.Add("idle"), PlayFace = n => log.Add("face " + n) };
        s.Begin(true, 5, 1000, true);
        s.Tick(1.1);
        Assert.That(log, Is.EqualTo(new[] { "idle" }));
    }

    [Test]
    public void TheLocalCallPlaysTheTaxiVoiceAfterTheBar()
    {
        var log = new List<string>();
        var s = new TaxiCallState { StartCasting = (t, ms) => log.Add("bar"), PlaySound = k => log.Add("sound " + k) };
        s.Begin(true, 5, 3000, true);
        Assert.That(log, Is.EqualTo(new[] { "bar", "sound PC_Taxi_Call" }));
    }

    [Test]
    public void AnotherPlayersCallHasNoVoice()
    {
        var log = new List<string>();
        var s = new TaxiCallState { PlaySound = k => log.Add(k) };
        s.Begin(true, 5, 3000, false);
        Assert.That(log, Is.Empty);
    }

    // vfunc_5 (@0x1417fd600) runs on every ChangeState away from 0x25: the end of 0x6a (vfunc_3's default, vfunc_59(1)), a move
    // input in 0x65 (vfunc_8, vfunc_59(2)), a skill's cast and a hit's reaction (vfunc_6) outside 0x69. Each closes the bar once.

    static (TaxiCallState s, List<string> log) LocalCall()
    {
        var log = new List<string>();
        var s = new TaxiCallState { StartCasting = (t, ms) => log.Add("bar"), CancelCasting = () => log.Add("cancel") };
        s.Begin(true, 5, 1000, true);
        return (s, log);
    }

    [Test]
    public void TheRideEndClosesTheBarOnce()
    {
        var (s, log) = LocalCall();
        for (int i = 0; i < 200 && !s.Finished; i++) s.Tick(0.05);
        Assert.That(s.Finished, Is.True);
        s.LeaveState();
        Assert.That(log, Is.EqualTo(new[] { "bar", "cancel" }));
    }

    [Test]
    public void AMoveInTheCallPhaseClosesTheBar()
    {
        var (s, log) = LocalCall();
        Assert.That(s.HoldsMove(true), Is.False);
        Assert.That(log, Is.EqualTo(new[] { "bar", "cancel" }));
    }

    [Test]
    public void ASkillStateCastClosesTheBarAndOneWithoutTheStateDoesNot()
    {
        var (s, log) = LocalCall();
        s.SkillCast(false);
        Assert.That(log, Is.EqualTo(new[] { "bar" }));
        s.SkillCast(true);
        Assert.That(log, Is.EqualTo(new[] { "bar", "cancel" }));
    }

    [Test]
    public void AHitClosesTheBarExceptInTheLeavePhase()
    {
        var (s, log) = LocalCall();
        s.Cancel();
        Assert.That(log, Is.EqualTo(new[] { "bar", "cancel" }));

        var (r, rlog) = LocalCall();
        while (r.Phase != TaxiCallState.Leave) r.Tick(0.05);
        r.Cancel();                                              // vfunc_6: nothing in 0x69
        Assert.That(r.Finished, Is.False);
        Assert.That(rlog, Is.EqualTo(new[] { "bar" }));
    }

    [Test]
    public void AnotherPlayersCallEndsWithoutClosingTheBar()
    {
        var log = new List<string>();
        var s = new TaxiCallState { CancelCasting = () => log.Add("cancel") };
        s.Begin(true, 5, 1000, false);
        for (int i = 0; i < 200 && !s.Finished; i++) s.Tick(0.05);
        Assert.That(s.Finished, Is.True);
        Assert.That(log, Is.Empty);
    }

    /// <summary>vfunc_59(1) enters StateIdle, whose vfunc_4 ends with the rest face (stateidle.cpp:190): the end of 0x6a, a hit
    /// outside 0x69 and a call with no data, each after the call's own end; a move (StateWalk, vfunc_59(2)) and a skill's cast
    /// (StateSkill) do not enter it.</summary>
    [Test]
    public void TheCallEndsIntoIdleWithTheRestFaceOnlyWhereTheClientGoesToStateIdle()
    {
        static (TaxiCallState s, List<string> log) Call()
        {
            var log = new List<string>();
            var s = new TaxiCallState { CancelCasting = () => log.Add("cancel"), EnterIdle = () => log.Add("rest") };
            s.Begin(true, 5, 1000, true);
            return (s, log);
        }

        var (end, endLog) = Call();
        for (int i = 0; i < 200 && !end.Finished; i++) end.Tick(0.05);
        Assert.That(endLog, Is.EqualTo(new[] { "cancel", "rest" }), "the end of 0x6a: vfunc_5, then StateIdle::vfunc_4");

        var (hit, hitLog) = Call();
        hit.Cancel();
        Assert.That(hitLog, Is.EqualTo(new[] { "cancel", "rest" }), "vfunc_6 outside 0x69");

        var (late, lateLog) = Call();
        while (late.Phase != TaxiCallState.Leave) late.Tick(0.05);
        late.Cancel();
        Assert.That(lateLog, Is.Empty, "vfunc_6 in 0x69 does nothing");

        var (move, moveLog) = Call();
        move.HoldsMove(true);
        Assert.That(moveLog, Is.EqualTo(new[] { "cancel" }), "a move goes to StateWalk");

        var (cast, castLog) = Call();
        cast.SkillCast(true);
        Assert.That(castLog, Is.EqualTo(new[] { "cancel" }), "a cast goes to StateSkill");

        var noData = new List<string>();
        new TaxiCallState { EnterIdle = () => noData.Add("rest") }.Begin(false, 5, 1000, true);
        Assert.That(noData, Is.EqualTo(new[] { "rest" }), "vfunc_4 without data: vfunc_59(1)");
    }
}
