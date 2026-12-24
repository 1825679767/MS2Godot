using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>MyPC::SendRequestRideMode1 (mypc.cpp:3566) and the riding table's basic type (FUN_140785190).</summary>
public class RideOffTests
{
    static (RideOff.Outcome, List<IOutPacket>) Run(bool riding, bool data, int type, bool ui, int action, bool allowsBattle)
    {
        var sent = new List<IOutPacket>();
        var o = RideOff.Request(riding, data, type, ui, action, allowsBattle, new RideOffReactRequest(40, "box"), sent.Add);
        return (o, sent);
    }

    [Test]
    public void ADefaultMountSendsTheReactRideOff()
    {
        var (o, sent) = Run(true, true, RideOff.TypeDefault, false, RideOffReactRequest.ActionType, false);
        Assert.That(o, Is.EqualTo(RideOff.Outcome.Sent));
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new RideOffReactRequest(40, "box") }));
    }

    [Test]
    public void NotRidingOrNoRideeDataSendsNothing()
    {
        foreach (var (riding, data) in new[] { (false, true), (true, false) })
        {
            var (o, sent) = Run(riding, data, 0, true, RideOffReactRequest.ActionType, false);
            Assert.That(o, Is.EqualTo(RideOff.Outcome.NotRiding));
            Assert.That(sent, Is.Empty);
        }
    }

    [Test]
    public void BattleAndObjectMountsRefuseTheReactWithTheCantRideNotice()
    {
        foreach (int t in new[] { RideOff.TypeBattle, RideOff.TypeObject })
        {
            var (o, sent) = Run(true, true, t, true, RideOffReactRequest.ActionType, false);
            Assert.That(o, Is.EqualTo(RideOff.Outcome.CantRide));
            Assert.That(sent, Is.Empty);
            Assert.That(Run(true, true, t, true, RideOffReactRequest.ActionType, true).Item1, Is.EqualTo(RideOff.Outcome.Sent), "an action with m_n20 1");
        }
        Assert.That(RideOff.CantRideNoticeId, Is.EqualTo(1621));
    }

    [Test]
    public void TheUiActionNeedsEnableRideOffUi()
    {
        Assert.That(Run(true, true, 0, false, RideOff.ActionTypeUi, false).Item1, Is.EqualTo(RideOff.Outcome.Refused));
        Assert.That(Run(true, true, 0, true, RideOff.ActionTypeUi, false).Item1, Is.EqualTo(RideOff.Outcome.Sent));
    }

    /// <summary>UIMainPlayerInfo::OnRideOff (uimainplayerinfo.cpp:1446-1452): RideOffActionRidingUI(0) has m_n20 1, so the bar's
    /// button gets a battle or object mount off, which every other ride off refuses; the row's enableRideOffUI decides.</summary>
    [TestCase(RideOff.TypeBattle)]
    [TestCase(RideOff.TypeObject)]
    [TestCase(RideOff.TypeDefault)]
    public void TheBarsDismountButtonGetsOffAnyMountWithEnableRideOffUi(int type)
    {
        var sent = new List<IOutPacket>();
        Assert.That(RideOff.RequestFromUi(true, true, type, true, sent.Add), Is.EqualTo(RideOff.Outcome.Sent));
        Assert.That(sent, Has.Count.EqualTo(1));
        var w = new Maple2.PacketLib.Tools.ByteWriter();
        sent[0].Write(w);
        Assert.That(sent[0].Op, Is.EqualTo(new RideOffReactRequest(40, "box").Op));
        Assert.That(w.ToArray(), Is.EqualTo(new byte[] { 1, 15, 0 }));

        sent.Clear();
        Assert.That(RideOff.RequestFromUi(true, true, type, false, sent.Add), Is.EqualTo(RideOff.Outcome.Refused), "no enableRideOffUI");
        Assert.That(RideOff.RequestFromUi(false, true, type, true, sent.Add), Is.EqualTo(RideOff.Outcome.NotRiding));
        Assert.That(sent, Is.Empty);
    }

    /// <summary>Clicks on the dismount button while the request is on its way ask once; the next mount, or no answer in time, asks again.</summary>
    [Test]
    public void ASecondClickOnTheDismountButtonWaitsForTheAnswer()
    {
        var gate = new RideOff.UiButtonGate();
        object mount = new(), next = new();
        var asked = new List<long>();
        void Click(object m, long now)
        {
            if (!gate.MayAsk(m, now)) return;
            asked.Add(now);
            gate.Asked(m, now);
        }
        Click(mount, 5);
        Click(mount, 105);
        Click(mount, 5 + RideOff.UiButtonGate.WaitMs - 1);
        Assert.That(asked, Is.EqualTo(new long[] { 5 }));
        Click(mount, 5 + RideOff.UiButtonGate.WaitMs);
        Assert.That(asked, Has.Count.EqualTo(2), "no answer came");
        Click(next, 6 + RideOff.UiButtonGate.WaitMs);
        Assert.That(asked, Has.Count.EqualTo(3), "another mount");
        Assert.That(gate.MayAsk(null, 0), Is.True, "on foot: the request's own check answers");
    }

    [Test]
    public void BasicTypeNames()
    {
        Assert.That(RideOff.TypeOf("default"), Is.EqualTo(0));
        Assert.That(RideOff.TypeOf("Battle"), Is.EqualTo(1));
        Assert.That(RideOff.TypeOf("OBJECT"), Is.EqualTo(2));
        Assert.That(RideOff.TypeOf("other"), Is.EqualTo(0));
        Assert.That(RideOff.TypeOf(null), Is.EqualTo(0));
    }
}
