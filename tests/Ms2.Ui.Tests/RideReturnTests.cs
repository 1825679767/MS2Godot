using System;
using System.IO;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The ride item that comes back after a ladder, a rope, a climb or water (MyPC::vfunc_121, mypc.cpp:3348-3369, and
/// MyPC::FUN_14152dbc0, :4576-4608), and the once-only guard of the ride offs that keep it.</summary>
public class RideReturnTests
{
    static readonly RideOnAction Item = new(1, 50600001, 77, false, 50600001, 9001, 0, 0);
    static readonly RideOnAction Battle = new(2, 50700001, 78, false, 0, 0, 0, 0);
    static readonly RideOffAction Water = new(0, 1), Climb = new(RideOff.AutoClimbActionType, 1), Ladder = new RideOffTakeLR(1, 2, 3);

    [Test]
    public void AForcedRideOffKeepsTheRideItemForOneRequest()
    {
        foreach (var off in new[] { Water, Climb, Ladder })
        {
            var r = new RideReturn();
            r.Keep(off, Item);
            Assert.That((r.Pending, r.ItemUid), Is.EqualTo((true, 9001L)), $"type {off.Type}");
            Assert.That(r.Take(), Is.EqualTo(9001L));
            Assert.That((r.Pending, r.Take()), Is.EqualTo((false, 0L)), "one request for one ride off");
        }
    }

    [Test]
    public void ARideOffThePlayerAskedForKeepsNothing()
    {
        var r = new RideReturn();
        r.Keep(new RideOffAction(0, 0), Item);
        Assert.That(r.Pending, Is.False);
        r.Keep(null, Item);
        Assert.That(r.Pending, Is.False, "a react ride off has no action");
    }

    [Test]
    public void ABattleMountDoesNotComeBackAndDropsAnOlderItem()
    {
        var r = new RideReturn();
        r.Keep(Water, Item);
        r.Keep(Water, Battle);
        Assert.That(r.Pending, Is.False);
    }

    [Test]
    public void ASecondAnswerForOneRideLeavesTheKeptItem()
    {
        var r = new RideReturn();
        r.Keep(Water, Item);
        r.Keep(Water, null);
        Assert.That(r.ItemUid, Is.EqualTo(9001L));
    }

    [TestCase(200)]
    [TestCase(500)]
    [TestCase(2999)]
    public void ALateServerGetsOneRideOff(int answerMs)
    {
        var r = new RideReturn();
        int sent = 0;
        for (long now = 1000; now <= 1000 + answerMs; now += 16)
            if (r.MaySend(now)) { r.Sent(Water, now); sent++; }
        Assert.That(sent, Is.EqualTo(1));
        Assert.That(r.Answered(Water), Is.SameAs(Water));
        Assert.That(r.MaySend(1000 + answerMs + 1), Is.True, "answered: the next ride may send its own");
    }

    [Test]
    public void ARideOffWithoutAnAnswerMayBeSentAgainLater()
    {
        var r = new RideReturn();
        r.Sent(Water, 1000);
        Assert.That(r.MaySend(1000 + RideReturn.AnswerWaitMs - 1), Is.False);
        Assert.That(r.MaySend(1000 + RideReturn.AnswerWaitMs), Is.True);
        r.Sent(Water, 9000);
        r.RodeOn();
        Assert.That(r.MaySend(9001), Is.True, "a new mount waits for nothing");
    }

    [Test]
    public void AnotherMountOrOneThePlayerChoseDropsTheKeptItem()
    {
        var r = new RideReturn();
        r.Keep(Water, Item);
        r.RodeOn();
        Assert.That(r.Pending, Is.False, "a swimming mount ridden ashore, then off by choice: nothing comes");
        r.Keep(new RideOffAction(0, 0), Item);
        Assert.That(r.Pending, Is.False);
        r.Keep(Water, Item); r.Sent(Water, 0);
        r.Chosen();
        Assert.That((r.Pending, r.MaySend(1)), Is.EqualTo((false, false)), "only the item goes");
    }

    static readonly RideItemUse.CanUseFacts Usable = new() { ItemUsable = true, LevelAllowed = true, JobAllowed = true, GenderAllowed = true };

    [Test]
    public void AnItemTheServerWouldRefuseIsNotAskedFor()
    {
        Assert.That(RideReturn.ItemAllows(Usable), Is.True);
        Assert.That(RideReturn.ItemAllows(Usable with { Cooling = true }), Is.True, "the ride goes on, it does not start anew");
        Assert.That(RideReturn.ItemAllows(Usable with { ItemUsable = false }), Is.False);
        Assert.That(RideReturn.ItemAllows(Usable with { Expired = true }), Is.False);
        Assert.That(RideReturn.ItemAllows(Usable with { PcBangRefused = true }), Is.False);
        Assert.That(RideReturn.ItemAllows(Usable with { VipRefused = true }), Is.False);
        Assert.That(RideReturn.ItemAllows(Usable with { WeddingRefused = true }), Is.False);
        Assert.That(RideReturn.ItemAllows(Usable with { LevelAllowed = false }), Is.False);
        Assert.That(RideReturn.ItemAllows(Usable with { JobAllowed = false }), Is.False);
        Assert.That(RideReturn.ItemAllows(Usable with { GenderAllowed = false }), Is.False);
        Assert.That(RideReturn.ItemAllows(Usable with { BindRefused = true }), Is.False);
    }

    [Test]
    public void APlainAnswerToALadderRideOffStillTakesTheLadder()
    {
        var r = new RideReturn();
        r.Sent(Ladder, 0);
        Assert.That(r.Answered(new RideOffAction(0, 1)), Is.SameAs(Ladder), "a server that answers every forced ride off as type 0");
        Assert.That(r.Answered(new RideOffAction(0, 1)).Type, Is.EqualTo(0), "once");
        r.Sent(Ladder, 0);
        var plain = new RideOffAction(0, 0);
        Assert.That(r.Answered(plain), Is.SameAs(plain), "the player's own ride off, sent before");
        r.Sent(Ladder, 0);
        var other = new RideOffAction(3, 1);
        Assert.That(r.Answered(other), Is.SameAs(other));
        r.Sent(Ladder, 0);
        Assert.That(r.Answered(null), Is.Null);
    }

    [Test]
    public void OnlyStandingOrWalkingOnLandAsksForIt()
    {
        Assert.That(RideReturn.StateAllows(1, 0), Is.True);
        Assert.That(RideReturn.StateAllows(2, 0), Is.True);
        Assert.That(RideReturn.StateAllows(1, RideReturn.WaterIdleSub), Is.False, "idle on water");
        for (int s = 3; s < 0x40; s++) Assert.That(RideReturn.StateAllows(s, 0), Is.False, $"state {s:x}");
    }

    static string Net()
    {
        for (var d = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "game", "net"))) return Path.Combine(d.FullName, "game", "net");
        throw new DirectoryNotFoundException("game/net");
    }

    static string Body(string text, string from)
    {
        int at = text.IndexOf(from, StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThanOrEqualTo(0), from);
        return text[at..text.IndexOf("\n    }", at, StringComparison.Ordinal)];
    }

    /// <summary>Where the kept item goes: with the own pc (field change, a repeat of the own FieldAddUser) and the session. A death
    /// or a revival in the same field keeps it, as the client's MyPC does.</summary>
    [Test]
    public void TheKeptItemEndsWithTheOwnPcAndTheSession()
    {
        string live = File.ReadAllText(Path.Combine(Net(), "LiveSession.cs")).Replace("\r\n", "\n");
        string ride = File.ReadAllText(Path.Combine(Net(), "LiveSession.Ride.cs")).Replace("\r\n", "\n");
        string reset = File.ReadAllText(Path.Combine(Net(), "LiveSession.SessionReset.cs"));
        Assert.That(Body(live, "void DropOwnPc(bool keepBody = false)"), Does.Contain("rideReturn.Clear()"), "field change");
        Assert.That(Body(ride, "void ReapplyOwnRideOnAddedAgain()"), Does.Contain("rideReturn.Clear()"), "repeat own FieldAddUser");
        Assert.That(reset, Does.Contain("rideReturn.Clear()"), "session reset");
        Assert.That(Body(live, "void OwnDeathState()"), Does.Not.Contain("rideReturn"), "a death keeps it");
        var r = new RideReturn();
        r.Keep(Water, Item); r.Sent(Water, 0);
        r.Clear();
        Assert.That((r.Pending, r.MaySend(1)), Is.EqualTo((false, true)));
    }
}
