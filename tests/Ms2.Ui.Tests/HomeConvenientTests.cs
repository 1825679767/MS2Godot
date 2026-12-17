using NUnit.Framework;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;

namespace Ms2.Ui.Tests;

// The home bank and doctor calls (MyPC::FUN_1415283c0 / FUN_1415286a0, mypc.cpp:2203-2272) and StateHomeConvenient (0x36,
// statehomeconvenient.cpp). A refusal shows its common box and sends nothing; the bank request goes out only at the cast's end.
public class HomeConvenientTests
{
    sealed class Host : IHomeConvenientHost
    {
        public readonly List<IOutPacket> Sent = new();
        public readonly List<string> Log = new();
        public int DoctorTalks;
        public void Send(IOutPacket packet) => Sent.Add(packet);
        public string Common(int id) => $"common {id:x}";
        public void StartCasting(string text, int durationMs) => Log.Add($"cast {text} {durationMs}");
        public void CancelCasting() => Log.Add("cancel");
        public void PlayAnimation(string name) => Log.Add($"anim {name}");
        public void PlayIdle() => Log.Add("idle");
        public void BeginDoctorTalk() => DoctorTalks++;
        public int Releases, ReleasedAfter = -1;
        public void ReleaseHeldItem() { Releases++; ReleasedAfter = Log.Count; }
    }

    [Test]
    public void TheCallLetsGoOfTheHeldItemAfterTheAnimationAndBeforeTheBar()
    {
        // StateHomeConvenient::vfunc_4 (statehomeconvenient.cpp:252-263): PlayAnimation, then the own pc's PC::SendRequestCube
        var h = new Host();
        new HomeConvenientState(h).Begin(3, 1000, "EmergencyHelicopter_A");
        Assert.That((h.Releases, h.ReleasedAfter), Is.EqualTo((1, 1)));
        Assert.That(h.Log[0], Is.EqualTo("anim EmergencyHelicopter_A"));
        Assert.That(h.Log[1], Does.StartWith("cast "));
    }

    static HomeConvenientFacts Ok => new() { OwnsHome = true, StateId = 1 };

    [Test]
    public void TheBankCallsGates()
    {
        Assert.That(HomeConvenient.Bank(Ok, out int box), Is.EqualTo(HomeConvenient.Outcome.Call));
        Assert.That(box, Is.Zero);
        // mypc.cpp:2205-2212: the store open first, then dead
        var f = Ok; f.StoreOpen = true; f.Dead = true;
        Assert.That(HomeConvenient.Bank(f, out box), Is.EqualTo(HomeConvenient.Outcome.Refused));
        Assert.That(box, Is.EqualTo(0x662));
        f = Ok; f.Dead = true; f.Riding = true;
        Assert.That(HomeConvenient.Bank(f, out box), Is.EqualTo(HomeConvenient.Outcome.Refused));
        Assert.That(box, Is.EqualTo(0x660));
        // a rider rides off before the state test
        f = Ok; f.Riding = true; f.StateId = 2;
        Assert.That(HomeConvenient.Bank(f, out box), Is.EqualTo(HomeConvenient.Outcome.RideOff));
        Assert.That(box, Is.Zero);
        f = Ok; f.StateId = 2;
        Assert.That(HomeConvenient.Bank(f, out box), Is.EqualTo(HomeConvenient.Outcome.Refused));
        Assert.That(box, Is.EqualTo(0x661));
        // the bank call does not ask for the own home
        f = Ok; f.OwnsHome = false;
        Assert.That(HomeConvenient.Bank(f, out _), Is.EqualTo(HomeConvenient.Outcome.Call));
    }

    [Test]
    public void TheCallsEnterOnlyFromTheStatesMyPcLetsIntoTheHomeCall()
    {
        // MyPC::FUN_141527160(0x36), mypc.cpp:1873-1882: idle, emotion, emotion idle, ride (rides off first) and couple emotion
        foreach (int state in new[] { 1, 0xb, 0xf, 0x3a })
        {
            var f = Ok; f.StateId = state;
            Assert.That(HomeConvenient.Bank(f, out _), Is.EqualTo(HomeConvenient.Outcome.Call), $"bank from {state:x}");
            Assert.That(HomeConvenient.Doctor(f, out _), Is.EqualTo(HomeConvenient.Outcome.Call), $"doctor from {state:x}");
        }
        // walk 2, fall 5, jump 6, skill 0x10, taxi call 0x25, cash call 0x2a, the home call 0x36 itself, outside the field -1
        foreach (int state in new[] { 2, 5, 6, 0x10, 0x25, 0x2a, 0x36, -1 })
        {
            var f = Ok; f.StateId = state;
            Assert.That(HomeConvenient.Bank(f, out int box), Is.EqualTo(HomeConvenient.Outcome.Refused), $"bank from {state:x}");
            Assert.That(box, Is.EqualTo(0x661));
            Assert.That(HomeConvenient.Doctor(f, out box), Is.EqualTo(HomeConvenient.Outcome.Refused), $"doctor from {state:x}");
            Assert.That(box, Is.EqualTo(0x665));
        }
        // the sub state 7 only bars the taxi call 0x25, not 0x36
        var s7 = Ok; s7.SubState = 7;
        Assert.That(HomeConvenient.Bank(s7, out _), Is.EqualTo(HomeConvenient.Outcome.Call));
    }

    [Test]
    public void TheDoctorCallsGates()
    {
        Assert.That(HomeConvenient.Doctor(Ok, out int box), Is.EqualTo(HomeConvenient.Outcome.Call));
        var f = Ok; f.OwnsHome = false; f.Dead = true;
        Assert.That(HomeConvenient.Doctor(f, out box), Is.EqualTo(HomeConvenient.Outcome.Refused));
        Assert.That(box, Is.EqualTo(0xb90), "mypc.cpp:2242: not the own home first");
        f = Ok; f.Dead = true;
        Assert.That(HomeConvenient.Doctor(f, out box), Is.EqualTo(HomeConvenient.Outcome.Refused));
        Assert.That(box, Is.EqualTo(0x664));
        f = Ok; f.Riding = true;
        Assert.That(HomeConvenient.Doctor(f, out _), Is.EqualTo(HomeConvenient.Outcome.RideOff));
        f = Ok; f.StateId = 2;
        Assert.That(HomeConvenient.Doctor(f, out box), Is.EqualTo(HomeConvenient.Outcome.Refused));
        Assert.That(box, Is.EqualTo(0x665));
        f = Ok; f.StoreOpen = true;
        Assert.That(HomeConvenient.Doctor(f, out _), Is.EqualTo(HomeConvenient.Outcome.Call), "the store is not tested");
    }

    [Test]
    public void TheConstantsDefaults()
    {
        static int I(string _, int d) => d;
        static string S(string _, string d) => d;
        Assert.That(HomeConvenientState.Duration(1, I), Is.EqualTo(1000));
        Assert.That(HomeConvenientState.Duration(3, I), Is.EqualTo(1000));
        Assert.That(HomeConvenientState.Duration(3, (k, d) => k == "HomeDoctorCallDuration" ? 2500 : d), Is.EqualTo(2500));
        Assert.That(HomeConvenientState.Duration(2, (k, d) => k == "HomeBankCallDuration" ? 700 : d), Is.EqualTo(700));
        Assert.That(HomeConvenientState.Animation(1, S), Is.EqualTo("Object_React_A"));
        Assert.That(HomeConvenientState.Animation(3, S), Is.EqualTo("EmergencyHelicopter_A"));
        Assert.That(HomeConvenientState.Animation(2, (_, _) => "other"), Is.EqualTo("Object_React_A"), "kind 2 reads no constant");
        Assert.That(HomeConvenientState.LabelId(1), Is.EqualTo(0x65f));
        Assert.That(HomeConvenientState.LabelId(2), Is.EqualTo(0x65f));
        Assert.That(HomeConvenientState.LabelId(3), Is.EqualTo(0x663));
        Assert.That(HomeConvenientState.LabelId(4), Is.Zero);
    }

    /// <summary>statehomeconvenient.cpp:242-322: the cast runs duration + 100 ms, then Finish sends RequestHomeBank(kind) once and
    /// the next tick returns to idle.</summary>
    [TestCase(1)]
    [TestCase(2)]
    public void TheBankCastSendsAtItsEndOnce(int kind)
    {
        var h = new Host();
        var s = new HomeConvenientState(h);
        s.Begin(kind, 1000, "Object_React_A");
        Assert.That(h.Log, Is.EqualTo(new[] { "anim Object_React_A", "cast common 65f 1000" }));
        Assert.That(s.Running, Is.True);
        s.Tick(1.0);
        Assert.That(h.Sent, Is.Empty, "1000 ms: not yet (the end is 1100)");
        s.Tick(0.1);
        Assert.That(h.Sent.Count, Is.EqualTo(1));
        Assert.That(h.Sent[0], Is.EqualTo(new HomeBankRequest((byte)kind)));
        Assert.That(s.Sent, Is.True);
        Assert.That(s.Phase, Is.EqualTo(HomeConvenientState.Done));
        s.Tick(0.016);
        Assert.That(s.Finished, Is.True);
        s.Tick(5);
        Assert.That(h.Sent.Count, Is.EqualTo(1), "once");
        Assert.That(h.DoctorTalks, Is.Zero);
    }

    [Test]
    public void TheDoctorCastOpensItsTalk()
    {
        var h = new Host();
        var s = new HomeConvenientState(h);
        s.Begin(3, 1000, "EmergencyHelicopter_A");
        Assert.That(h.Log[1], Is.EqualTo("cast common 663 1000"));
        s.Tick(1.1);
        Assert.That(h.DoctorTalks, Is.EqualTo(1));
        Assert.That(h.Sent, Is.Empty, "the doctor's request goes from its talk page, not the state");
    }

    /// <summary>vfunc_8 (:325-339): a move during the cast leaves the state: the bar stops and nothing is sent.</summary>
    [Test]
    public void AMoveDuringTheCastSendsNothing()
    {
        var h = new Host();
        var s = new HomeConvenientState(h);
        s.Begin(1, 1000, "Object_React_A");
        Assert.That(s.HoldsMove(false), Is.True, "no input: the state holds the body");
        s.Tick(0.5);
        Assert.That(s.HoldsMove(true), Is.False);
        Assert.That(s.Finished, Is.True);
        Assert.That(h.Log[^1], Is.EqualTo("cancel"));
        s.Tick(2);
        Assert.That(h.Sent, Is.Empty);
    }

    [Test]
    public void AHitOrALeaveSendsNothing()
    {
        var h = new Host();
        var s = new HomeConvenientState(h);
        s.Begin(1, 1000, "Object_React_A");
        s.Hit();
        Assert.That(s.Finished, Is.True);
        s.Tick(2);
        var h2 = new Host();
        var s2 = new HomeConvenientState(h2);
        s2.Begin(3, 1000, "EmergencyHelicopter_A");
        s2.LeaveState();
        s2.Tick(2);
        Assert.That(h.Sent, Is.Empty);
        Assert.That(h2.Sent, Is.Empty);
        Assert.That(h2.DoctorTalks, Is.Zero);
    }

    /// <summary>The own pc's hit (LiveSession.ReactToHits): a damage hit that keeps the state runs vfunc_6 (@0x140ddd6b0,
    /// statehomeconvenient.cpp:342), the idle in either phase; a hit that changes the state runs vfunc_5 only (pc.cpp:943-951).</summary>
    [Test]
    public void AHitOnTheOwnPcEndsTheHomeCallThroughTheCallPath()
    {
        CashCallState cash = null;
        TaxiCallState taxi = null;
        foreach (double before in new[] { 0.5, 1.1 })
        {
            var h = new Host();
            var home = new HomeConvenientState(h);
            home.Begin(3, 1000, "EmergencyHelicopter_A");
            home.Tick(before);
            Assert.That(home.Phase, Is.EqualTo(before < 1 ? HomeConvenientState.Cast : HomeConvenientState.Done));
            int logged = h.Log.Count;
            OwnCallHits.Kept(ref cash, ref taxi, ref home);
            Assert.That(home, Is.Null, $"phase after {before} s: the call is gone");
            Assert.That(h.Log.Skip(logged), Is.EqualTo(new[] { "idle", "cancel" }));
        }

        var h2 = new Host();
        var home2 = new HomeConvenientState(h2);
        home2.Begin(1, 1000, "Object_React_A");
        OwnCallHits.LeaveByHit(ref cash, ref taxi, ref home2);
        Assert.That(home2, Is.Null);
        Assert.That(h2.Log[^1], Is.EqualTo("cancel"));
        Assert.That(h2.Log, Does.Not.Contain("idle"), "the new state plays its own animation");
        Assert.That(h2.Sent, Is.Empty);
    }
}
