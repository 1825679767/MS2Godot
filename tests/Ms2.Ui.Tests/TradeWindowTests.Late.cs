using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>Answers that come late, twice or not at all, and a window that is swapped at a bad moment: what is shown stays what the
/// server holds, and nothing goes out twice.</summary>
public partial class TradeWindowTests
{
    /// <summary>What is laid in is no longer owned: the next window has to count it in, or its lock would take the mesos back.</summary>
    [Test, GameData]
    public void MesosLaidInStayInWhenTheWindowBecomesAnother()
    {
        var t = new Table();
        t.Type("400000");
        t.W.EndMeso();
        t.Answer(100_000, 400_000);
        t.Take();
        foreach (bool movie in new[] { true, false }) t.Swap(movie);
        Assert.That((t.W.MesoText, t.C.MostMesos), Is.EqualTo(("400,000", 500_000L)));
        t.Click(TradeSpot.Lock);
        Assert.That(t.Take(), Is.EqualTo(new IOutPacket[] { TradeRequest.Lock() }));
        Assert.That(t.Boxes, Is.Empty);
    }

    /// <summary>A number half typed while the window goes is neither sent nor lost: the lock sends it.</summary>
    [Test, GameData]
    public void ANumberBeingTypedGoesOnIntoTheOtherWindow()
    {
        var t = new Table();
        t.Type("300");
        t.Swap(movie: false);
        Assert.That((t.Take(), t.Boxes.Count, t.W.MesoText), Is.EqualTo((Nothing, 0, "300")));
        t.Type("50");       // under the least
        foreach (bool movie in new[] { true, false }) t.Swap(movie);
        Assert.That((t.Take(), t.Boxes.Count, t.W.MesoText), Is.EqualTo((Nothing, 0, "50")));
        t.Type("700");
        t.Host.Player.SetFocus(null, null);
        t.Click(TradeSpot.Lock);
        Assert.That(t.Take(), Is.EqualTo(new IOutPacket[] { TradeRequest.SetMeso(700), TradeRequest.Lock() }));
    }

    [Test, GameData]
    public void WhatThePartnerChangedIsStillMarkedInTheOtherWindow()
    {
        var t = new Table();
        t.BothLock();
        t.C.SetLatch(true, false); t.C.SetLatch(false, false);
        t.C.SetTradeSlotItem(false, 3, Offered(12));
        t.C.SetSideMeso(0, 200);
        foreach (bool movie in new[] { true, false }) t.Swap(movie);
        Assert.That((t.W.ChangedSlot(3), t.W.ChangedSlot(2), t.W.ChangedMeso), Is.EqualTo((true, false, true)));
        t.C.SetLatch(true, true);
        t.Swap(movie: false);
        Assert.That(t.W.AnyChanged, Is.False, "locked again: seen");
    }

    /// <summary>The partner takes an item back in the moment between my press on Lock and the server's answer: I locked something else
    /// than I saw, which the window and the question before the confirm have to say.</summary>
    [Test, GameData]
    public void AChangeWhileMyLockIsOnItsWayIsMarked([Values] bool lockedBefore)
    {
        var t = new Table();
        t.C.SetTradeSlotItem(false, 0, Offered(12));
        t.C.SetTradeSlotItem(false, 1, Offered(13));
        if (lockedBefore) { t.BothLock(); t.C.SetLatch(true, false); }
        t.Click(TradeSpot.Lock);
        t.C.ClearTradeSlot(false, 0);
        t.C.SetTradeSlotItem(false, 1, Offered(14));
        t.C.SetTradeSlotItem(false, 1, Offered(13));        // and back again: the same offer
        t.C.SetLatch(true, true);
        t.C.SetLatch(false, true);
        Assert.That((t.W.ChangedSlot(0), t.W.ChangedSlot(1), t.W.ChangedMeso), Is.EqualTo((true, false, false)));
        Assert.That(t.C.SummaryText(), Does.Contain(TradeSummary.ChangedWarning));
    }

    /// <summary>A slot that is only drawn again is no answer: the item is still on its way back.</summary>
    [Test, GameData]
    public void MyItemIsAskedBackOnceHoweverItIsAskedFor()
    {
        var t = new Table();
        t.C.SetTradeSlotItem(true, 2, Offered(11, 5));
        int mine = TradeState.Numbered(true, 2);
        string name = TradeState.BindingOf(mine);
        t.RightClick(mine);
        t.C.RefreshSlot(name);
        t.RightClick(mine);
        t.C.TradeSlotDroppedOnBag(name);
        Assert.That(t.Take(), Is.EqualTo(new IOutPacket[] { TradeRequest.RemoveItem(11, 2) }));
        t.C.RequestFailed(1);
        t.C.TradeSlotDroppedOnBag(name);
        t.C.TradeSlotDroppedOnBag(name);
        t.RightClick(mine);
        Assert.That(t.Take(), Is.EqualTo(new IOutPacket[] { TradeRequest.RemoveItem(11, 2) }), "dropped on the bag");
        t.C.RequestFailed(1);
        t.C.SetLatch(true, true);
        t.C.TradeSlotDroppedOnBag(name);
        Assert.That(t.Take(), Is.EqualTo(Nothing), "locked while it was dragged");
    }

    /// <summary>The server refused the mesos and keeps those before: the same number typed again goes out again, and a lock shows what
    /// really lies in the trade.</summary>
    [Test, GameData]
    public void RefusedMesosAreNotTakenForLaidIn([Values(0xd, 0xe)] int why)
    {
        var t = new Table();
        t.Type("200");
        t.W.EndMeso();
        t.Answer(499_800, 200);
        t.Type("5000");
        t.W.EndMeso();
        t.C.RequestFailed(why);
        Assert.That((t.W.MesoText, t.C.MostMesos), Is.EqualTo(("0", 500_000L)));
        t.Take();
        t.Type("5000");
        t.W.EndMeso();
        Assert.That(t.Take(), Is.EqualTo(new IOutPacket[] { TradeRequest.SetMeso(5000) }));
        t.C.RequestFailed(why);
        t.C.SetLatch(true, true);
        Assert.That(t.W.MesoText, Is.EqualTo("200"));
    }

    /// <summary>The lock is answered after its button had come back and mesos are being typed: the side is locked, so what is typed is
    /// dropped, and what lies in the trade is shown.</summary>
    [Test, GameData]
    public void ALockAnsweredLateEndsTheTypingWithoutSending()
    {
        var t = new Table();
        t.C.SetSideMeso(1, 200);
        t.Click(TradeSpot.Lock);
        t.Take();
        t.Pc.Advance(TradeState.LongestWait + .1);
        t.Type("700");
        t.C.SetLatch(true, true);
        Assert.That((t.Take(), t.W.MesoText, t.W.Meso.Focused), Is.EqualTo((Nothing, "200", false)));
    }

    // ---- the bag beside the trade

    [Test, GameData]
    public void AnItemClickedTwiceInTheBagGoesInOnce()
    {
        var p = new Phone();
        p.Bag.TryAddToTrade(p.Bag.FindItem(1));
        p.Bag.TryAddToTrade(p.Bag.FindItem(1));
        Assert.That(p.Take(), Is.EqualTo(new IOutPacket[] { TradeRequest.AddItem(1, 1, 0) }));
        p.C.RequestFailed(1);
        p.Bag.TryAddToTrade(p.Bag.FindItem(1));
        Assert.That(p.Take(), Has.Length.EqualTo(1), "refused: again");
    }

    /// <summary>The question how many stays up when a trade ends: its answer is not for the next partner.</summary>
    [Test, GameData]
    public void TheCountAskedInOneTradePutsNothingIntoTheNext()
    {
        var p = new Phone();
        p.C.Book.Begin(7, "One", "");
        p.Bag.TradeCountAsked = null;
        p.Bag.TryAddToTrade(p.Bag.FindItem(3));
        Assert.That(p.Boxes.Single().Extra, Is.EqualTo(InventoryController.TradeInBox));
        p.C.Book.Begin(8, "Another", "");
        p.Bag.TradeIn(3, 4);
        Assert.That(p.Take(), Is.EqualTo(Nothing));
        p.Bag.TryAddToTrade(p.Bag.FindItem(3));
        p.Bag.TradeIn(3, 4);
        Assert.That(p.Take(), Is.EqualTo(new IOutPacket[] { TradeRequest.AddItem(3, 4, 0) }));
    }
}
