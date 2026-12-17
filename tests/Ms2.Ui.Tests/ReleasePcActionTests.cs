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
}
