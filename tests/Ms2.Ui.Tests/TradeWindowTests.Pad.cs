using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Pad;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The trade window used with the pad alone.</summary>
public partial class TradeWindowTests
{
    static void PressOn(PadFocus f, TradeSpot spot, int index = 0)
    {
        Assert.That(f.StandOn((int)spot, index), Is.True, spot + " is a place");
        PadWalk.Rest(f);
        f.Act(PadAct.Confirm);
    }

    [Test, GameData]
    public void ThePadReachesEveryPlaceOfTheTrade()
    {
        var t = new Table();
        t.C.SetTradeSlotItem(true, 0, Offered(11, 5));
        t.C.SetTradeSlotItem(false, 4, Offered(12));
        var f = PadWalk.On(t.Stage);
        Assert.That(((TradeSpot)f.At.Kind, f.At.Index), Is.EqualTo((TradeSpot.Slot, TradeState.MySlots)));
        foreach (bool locked in new[] { false, true })
        {
            if (locked) t.BothLock();
            foreach (var p in PadWalk.Places(t.Stage))
            {
                if (locked && (TradeSpot)p.Kind == TradeSpot.Lock) continue;        // it stays a place, and does nothing
                var hit = t.Pc.HitTest(p.MiddleX, p.MiddleY);
                Assert.That((hit.Part, hit.Index), Is.EqualTo(((TradeSpot)p.Kind, p.Index)));
            }
            PadWalk.ReachesAll(f);
            PadWalk.CostsNothing(f);
        }
        Assert.That(t.Take(), Is.EqualTo(Nothing), "looking at the offers sends nothing");
    }

    [Test, GameData]
    public void ThePadTakesOwnItemsBackOnceAndNeverThePartners()
    {
        var t = new Table();
        t.C.SetTradeSlotItem(true, 2, Offered(11, 5));
        t.C.SetTradeSlotItem(false, 2, Offered(12));
        var f = PadWalk.On(t.Stage);
        PressOn(f, TradeSpot.Slot, TradeState.Numbered(false, 2));
        PressOn(f, TradeSpot.Slot, TradeState.Numbered(true, 3));
        Assert.That(t.Take(), Is.EqualTo(Nothing));
        PressOn(f, TradeSpot.Slot, TradeState.Numbered(true, 2));
        f.Act(PadAct.Confirm);
        Assert.That(t.Take(), Has.Length.EqualTo(1));
        // another one lies there now: the press was for the first
        t.C.ClearTradeSlot(true, 2);
        t.C.SetTradeSlotItem(true, 2, Offered(13));
        f.Act(PadAct.Confirm);
        Assert.That(t.Take(), Is.EqualTo(Nothing));
        t.C.SetLatch(true, true);
        PressOn(f, TradeSpot.Slot, TradeState.Numbered(true, 2));
        Assert.That(t.Take(), Is.EqualTo(Nothing), "locked");
    }

    /// <summary>Lock and yes are for the offer the player sees. What the partner changes in that moment is seen first.</summary>
    [Test, GameData]
    public void ALockOrAYesIsNotForAnOfferThatHasJustChanged()
    {
        var t = new Table();
        t.C.SetTradeSlotItem(false, 0, Offered(12, 9));
        var f = PadWalk.On(t.Stage);
        f.StandOn((int)TradeSpot.Lock, 0);
        PadWalk.Rest(f);
        t.C.ClearTradeSlot(false, 0);
        f.Act(PadAct.Confirm);
        Assert.That(t.Take(), Is.EqualTo(Nothing), "an item went");
        PadWalk.Rest(f);
        t.C.SetSideMeso(0, 100);
        f.Act(PadAct.Confirm);
        Assert.That(t.Take(), Is.EqualTo(Nothing), "other mesos");
        PadWalk.Rest(f);
        f.Act(PadAct.Confirm); f.Act(PadAct.Confirm);
        Assert.That(t.Take(), Is.EqualTo(new IOutPacket[] { TradeRequest.Lock() }));
        t.C.SetLatch(true, true);
        Assert.That((TradeSpot)f.At.Kind, Is.EqualTo(TradeSpot.Lock), "the focus does not fall on Cancel");
        f.Act(PadAct.Confirm);
        Assert.That((t.Take().Length, t.C.IsClosed), Is.EqualTo((0, false)));
    }

    /// <summary>The last yes is asked also when the player switched the original's question off, beginning on no; with that one on there is only it.</summary>
    [Test, GameData]
    public void TheLastYesIsAskedOnceAndSentOnce([Values] bool summary)
    {
        var t = new Table { Summary = summary };
        t.BothLock();
        var f = PadWalk.On(t.Stage);
        PressOn(f, TradeSpot.Confirm);
        Assert.That((f.Menu.Open, t.Answers.Count, t.Sent.Count), Is.EqualTo((!summary, summary ? 1 : 0, 0)));
        if (summary) { t.Answers[0](true); Assert.That(t.Take(), Is.EqualTo(new IOutPacket[] { TradeRequest.Confirm() })); return; }
        f.Act(PadAct.Confirm);
        Assert.That((f.Menu.Open, t.Sent.Count, t.W.CanConfirm), Is.EqualTo((false, 0, true)), "it begins on no");
        PressOn(f, TradeSpot.Confirm);
        f.Move(0, 1);
        f.Act(PadAct.Confirm); f.Act(PadAct.Confirm); f.Act(PadAct.Confirm);
        Assert.That(t.Take(), Is.EqualTo(new IOutPacket[] { TradeRequest.Confirm() }));
    }

    [Test, GameData]
    public void AnOpenLastYesIsGoneWhenThePartnerChangesTheOffer()
    {
        var t = new Table();
        t.C.SetTradeSlotItem(false, 0, Offered(12, 9));
        t.BothLock();
        var f = PadWalk.On(t.Stage);
        PressOn(f, TradeSpot.Confirm);
        f.Move(0, 1);
        t.C.SetLatch(true, false); t.C.SetLatch(false, false);
        t.C.ClearTradeSlot(false, 0);
        t.BothLock();
        f.Act(PadAct.Confirm);
        Assert.That(t.Take(), Is.EqualTo(Nothing), "yes to the offer that was");
        f.Tick(0, 0, 0, 0.016);
        Assert.That(f.Menu.Open, Is.False);
    }

    /// <summary>Left and right step the mesos; they go out once, when the focus leaves them, and never more than is owned.</summary>
    [Test, GameData]
    public void TheMesosAreSteppedAndSentWhenTheFocusLeaves()
    {
        var t = new Table();
        var f = PadWalk.On(t.Stage);
        f.StandOn((int)TradeSpot.Meso, 0);
        Assert.That(((IPadWindow)t.Stage).Adjusts(f.At), Is.True);
        for (int i = 0; i < 3; i++) f.Move(1, 0);
        string shown = t.W.MesoText;
        Assert.That(shown, Is.Not.EqualTo("0"));
        Assert.That(t.Take(), Is.EqualTo(Nothing), "not with every step");
        f.StandOn((int)TradeSpot.Cancel, 0);
        var sent = t.Take();
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { TradeRequest.SetMeso(int.Parse(shown.Replace(",", ""))) }));
        for (int i = 0; i < 200; i++) { f.StandOn((int)TradeSpot.Meso, 0); f.Move(1, 0); }
        Assert.That(long.Parse(t.W.MesoText.Replace(",", "")), Is.LessThanOrEqualTo(t.Owned));
        t.C.SetLatch(true, true);
        t.Take();
        f.Move(1, 0);
        Assert.That(t.Take(), Is.EqualTo(Nothing), "locked: the direction moves the focus");
        Assert.That((TradeSpot)f.At.Kind, Is.Not.EqualTo(TradeSpot.Meso));
    }

    /// <summary>The answer to an earlier number, come late, does not undo the one the player is stepping to; a lock shows what is locked.</summary>
    [Test, GameData]
    public void ALateAnswerLeavesTheSteppedMesos()
    {
        var t = new Table();
        var f = PadWalk.On(t.Stage);
        f.StandOn((int)TradeSpot.Meso, 0);
        f.Move(1, 0);
        long first = long.Parse(t.W.MesoText.Replace(",", ""));
        f.StandOn((int)TradeSpot.Cancel, 0);
        f.StandOn((int)TradeSpot.Meso, 0);
        f.Move(1, 0);
        string shown = t.W.MesoText;
        t.Take();
        t.C.SetSideMeso(1, first);
        Assert.That(t.W.MesoText, Is.EqualTo(shown));
        f.StandOn((int)TradeSpot.Cancel, 0);
        Assert.That(t.Take(), Is.EqualTo(new IOutPacket[] { TradeRequest.SetMeso(int.Parse(shown.Replace(",", ""))) }));
        f.StandOn((int)TradeSpot.Meso, 0);
        f.Move(1, 0);
        t.C.SetLatch(true, true);
        Assert.That(long.Parse(t.W.MesoText.Replace(",", "")), Is.EqualTo(first), "what the server has");
        f.StandOn((int)TradeSpot.Cancel, 0);
        Assert.That(t.Take(), Is.EqualTo(Nothing));
    }

    [Test, GameData]
    public void MesosTypedWithThePadGoOutOnce([Values(PadAct.Confirm, PadAct.Cancel)] PadAct by)
    {
        var t = new Table();
        var f = PadWalk.On(t.Stage);
        PressOn(f, TradeSpot.Meso);
        Assert.That(t.W.Meso.Focused, Is.True);
        t.Host.Player.TypeInto(t.W.Meso.Field, "12345");
        f.Act(by);
        Assert.That((t.W.Meso.Focused, t.C.IsClosed), Is.EqualTo((false, false)));
        f.StandOn((int)TradeSpot.Cancel, 0);
        Assert.That(t.Take(), Is.EqualTo(new IOutPacket[] { TradeRequest.SetMeso(12345) }));
    }

    /// <summary>An item waiting for its question comes in from the bag as with the mouse; the words under the window follow what can be done.</summary>
    [Test, GameData]
    public void OnlyWhatCanBeDoneHasAWord()
    {
        var t = new Table();
        IPadWindow w = t.Stage;
        t.Host.Player.Translate = k => k == "$s_trade_lock" ? "<img src='a_lock' vspace='-4'/> Lock" : k;
        string Word(TradeSpot s, int i = 0) => w.WordFor(PadWalk.Places(w).Single(p => p.Kind == (int)s && p.Index == i));
        Assert.That((Word(TradeSpot.Lock), Word(TradeSpot.Confirm), Word(TradeSpot.Slot, TradeState.MySlots)), Is.EqualTo(("Lock", (string)null, (string)null)));
        t.BothLock();
        Assert.That((Word(TradeSpot.Lock), Word(TradeSpot.Meso), Word(TradeSpot.Confirm) != null), Is.EqualTo(((string)null, (string)null, true)));
    }
}
