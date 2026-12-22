using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>ReleasePCAction (action key 0, actionkeyobject.cpp:528, 2390-2455): the own pc held on to another player's mount
/// leaves it with RequestRide mode 4.</summary>
public class ReleasePcActionTests
{
    sealed class World : IHoldPcWorld
    {
        public bool Usable = true, IsPlayer = true;
        public int State = 0x20, Self = 1, Found = 7;
        public bool HoldPcUsable => Usable;
        public int HoldPcState => State;
        public int HoldPcSelfId => Self;
        public bool HoldPcRiding => false;
        public int FindHoldTarget(float range, out string node) { node = Found != 0 ? "Seat_01" : null; return Found; }
        public bool IsPc(int objectId) => IsPlayer;
        public bool CanBoard(int objectId) => false;
        public bool NoBoarding(int objectId) => false;
    }

    [Test]
    public void TheHeldPlayersMountIsLeftWithModeFour()
    {
        var a = new ReleasePcAction();
        var w = new World();
        Assert.That(a.Poll(w, heldId: 7), Is.True);
        Assert.That(a.Target, Is.EqualTo(7));
        Assert.That(a.Label(0x20), Is.EqualTo("s_action_hold_pc_end"));
        Assert.That(a.Label(1), Is.Null, "the label only in StateHold");
        Assert.That(a.Use(w), Is.EqualTo(ReleasePcAction.Press.RideLeave));
        Assert.That(ReleasePcAction.Key, Is.Zero);
    }

    [Test]
    public void ARefusalAfterThePlayerTestKeepsTheTargetANonPlayerClearsIt()
    {
        var a = new ReleasePcAction();
        Assert.That(a.Poll(new World(), heldId: 7), Is.True);
        Assert.That(a.Poll(new World(), heldId: 9), Is.False, "held on to another actor");
        Assert.That(a.Poll(new World { State = 1 }, heldId: 7), Is.False, "not in StateHold");
        Assert.That(a.Poll(new World { Usable = false }, heldId: 7), Is.False);
        Assert.That(a.Poll(new World { State = 0x2b }, heldId: 7), Is.False);
        Assert.That(a.Poll(new World { Found = 0 }, heldId: 7), Is.False);
        Assert.That(a.Poll(new World { Found = 1 }, heldId: 1), Is.False, "the own pc");
        Assert.That(a.Target, Is.EqualTo(7), "m_n18 stays as it was");
        Assert.That(a.Poll(new World { IsPlayer = false }, heldId: 7), Is.False);
        Assert.That(a.Target, Is.Zero, "a non-player clears m_n18");
        Assert.That(a.Label(0x20), Is.Null);
    }

    [Test]
    public void WithoutAKeptPlayerThePressLetsGoOnlyInStateHold()
    {
        var a = new ReleasePcAction();
        Assert.That(a.Use(new World()), Is.EqualTo(ReleasePcAction.Press.LetGo), "vfunc_59(6): the jump that lets go");
        Assert.That(a.Use(new World { State = 1 }), Is.EqualTo(ReleasePcAction.Press.None));
        Assert.That(a.Use(new World { State = 0x2b }), Is.EqualTo(ReleasePcAction.Press.None));
        Assert.That(a.Use(new World { Usable = false }), Is.EqualTo(ReleasePcAction.Press.None));
    }

    [Test]
    public void ReleaseIsTheNormalMapsFirstKey()
    {
        Assert.That(ActionKeyPoll.Pick(true, true, true, true, true, true, true, true, functionCube: true, fittingDoll: true,
            nurturing: true, releasePc: true), Is.EqualTo(ActionKeyTarget.ReleasePc));
        Assert.That(ActionKeyPoll.RegistUgcReached(ActionKeyTarget.ReleasePc), Is.False, "key 0 ends the walk before 0x10");
    }
    [Test]
    public void ClearDropsTheKeptPlayer()
    {
        var a = new ReleasePcAction();
        Assert.That(a.Poll(new World(), heldId: 7), Is.True);
        a.Clear();
        Assert.That(a.Target, Is.Zero);
        Assert.That(a.Label(0x20), Is.Null, "no label without a kept player");
        Assert.That(a.Use(new World()), Is.EqualTo(ReleasePcAction.Press.LetGo), "the press lets go instead of mode 4");
    }

    static string GameDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Ui")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return Path.Combine(d.FullName, "game");
        Assert.Ignore("source tree not found");
        return null!;
    }

    static string Between(string s, string from, string to, string what)
    {
        int a = s.IndexOf(from, StringComparison.Ordinal);
        Assert.That(a, Is.GreaterThanOrEqualTo(0), what + ": anchor not found");
        int b = s.IndexOf(to, a + from.Length, StringComparison.Ordinal);
        Assert.That(b, Is.GreaterThan(a), what + ": end not found");
        return s.Substring(a, b - a);
    }

    /// <summary>Every path that ends the own pc's hold drops the kept player: the field change (DropOwnPc), the session reset,
    /// a lost game connection, the own server move, death, revival and ride off.</summary>
    [Test]
    public void EveryOwnPcResetPathDropsTheKeptPlayer()
    {
        var net = Path.Combine(GameDir(), "net");
        string live = File.ReadAllText(Path.Combine(net, "LiveSession.cs"));
        string ride = File.ReadAllText(Path.Combine(net, "LiveSession.Ride.cs"));
        string reset = File.ReadAllText(Path.Combine(net, "LiveSession.SessionReset.cs"));
        const string clear = "ReleasePc.Clear()";
        Assert.That(Between(live, "void DropOwnPc()", "\n    }\n", "field change"), Does.Contain(clear), "field change");
        Assert.That(reset, Does.Contain("r.Register(nameof(ReleasePc), () => ReleasePc.Clear())"), "session reset");
        Assert.That(Between(live, "if (game.IsDrained)", "\n", "connection lost"), Does.Contain(clear), "connection lost");
        Assert.That(Between(live, "if (m.ObjectId == selfObject) { ServerMoves++", "\n", "server move"), Does.Contain(clear), "own server move");
        Assert.That(Between(live, "void OwnDeathState()", "\n    }\n", "death"), Does.Contain(clear), "own death");
        Assert.That(Between(live, "game.Is(p, Inbound.Revival)", "Inbound.RevivalConfirm", "revival"), Does.Contain(clear), "own revival");
        Assert.That(Between(ride, "case OwnRide.Step.RideOff:", "\n        }", "ride off"), Does.Contain(clear), "ride off");
        Assert.That(Between(ride, "void ReapplyOwnRideOnAddedAgain()", "\n    }\n", "repeat add"), Does.Contain(clear), "repeat own FieldAddUser");
    }

    /// <summary>The kept ride-on action (m_spB00) is set by the ride on and dropped only by the ride off, the own pc's end
    /// (DropOwnPc / repeat own FieldAddUser) and the session reset: a same-field move, death or revival keeps it while the pc still rides.</summary>
    [Test]
    public void TheKeptRideOnActionChangesOnlyAtRideOnRideOffAndTheOwnPcsEnd()
    {
        var net = Path.Combine(GameDir(), "net");
        string live = File.ReadAllText(Path.Combine(net, "LiveSession.cs"));
        string ride = File.ReadAllText(Path.Combine(net, "LiveSession.Ride.cs"));
        string reset = File.ReadAllText(Path.Combine(net, "LiveSession.SessionReset.cs"));
        var set = new Regex(@"\bOwnRideAction\s*=[^=]");
        Assert.That(set.Matches(live).Count, Is.EqualTo(1), "LiveSession.cs sets it once");
        Assert.That(set.IsMatch(Between(live, "void DropOwnPc()", "\n    }\n", "field change")), Is.True, "only in DropOwnPc");
        Assert.That(set.Matches(Between(ride, "case OwnRide.Step.RideOff:", "\n        }", "ride off")).Count, Is.EqualTo(1), "ride off drops it");
        Assert.That(set.Matches(Between(ride, "void ReapplyOwnRideOnAddedAgain()", "\n    }\n", "repeat add")).Count, Is.EqualTo(1), "repeat own FieldAddUser drops it before remounting");
        Assert.That(set.Matches(Between(ride, "void OwnRideOn(RideOnAction a)", "\n    }\n", "ride on")).Count, Is.EqualTo(2), "ride on keeps it, both paths");
        Assert.That(set.Matches(ride).Count, Is.EqualTo(4), "LiveSession.Ride.cs sets it only at ride on, ride off, and repeat add");
        Assert.That(reset, Does.Contain("r.Register(nameof(OwnRideAction), () => OwnRideAction = null)"), "session reset");
        Assert.That(reset, Does.Contain("r.Register(nameof(pendingOwnRide), () => pendingOwnRide = null)"), "pendingOwnRide session reset");
        Assert.That(reset, Does.Contain("r.Register(nameof(OwnNoBoarding), () => OwnNoBoarding = false)"), "OwnNoBoarding session reset");
        foreach (var f in Directory.GetFiles(net, "LiveSession*.cs").Where(f => !f.EndsWith("LiveSession.cs") && !f.EndsWith("LiveSession.Ride.cs") && !f.EndsWith("LiveSession.SessionReset.cs")))
            Assert.That(set.IsMatch(File.ReadAllText(f)), Is.False, Path.GetFileName(f) + " sets the kept ride-on action");
    }
}
