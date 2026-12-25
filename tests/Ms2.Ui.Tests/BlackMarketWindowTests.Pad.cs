using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Pad;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The black market used with the pad alone.</summary>
public partial class BlackMarketWindowTests
{
    static void PressOn(PadFocus f, MarketSpot spot, int index = 0)
    {
        Assert.That(f.StandOn((int)spot, index), Is.True, $"{spot} {index} is a place");
        PadWalk.Rest(f);
        f.Act(PadAct.Confirm);
    }

    [Test, GameData]
    public void ThePadReachesEveryPlaceOfTheMarket()
    {
        var r = new Rig();
        r.Search(r.Product(1), r.Product(2), r.Product(3));
        var f = PadWalk.On(r.Drawn);
        Assert.That((MarketSpot)f.At.Kind, Is.EqualTo(MarketSpot.Row), "the goods come first");
        void Check(string what)
        {
            PadWalk.Rest(f);
            foreach (var p in PadWalk.Places(r.Drawn))
            {
                var hit = r.W.HitTest(p.MiddleX, p.MiddleY);
                if ((MarketSpot)p.Kind == MarketSpot.Field) { var (x, y, w, h) = ((IPadWindow)r.Drawn).MarkOf(p); hit = r.W.HitTest(x + w / 2, y + h / 2); }
                if ((MarketSpot)p.Kind == MarketSpot.Row) Assert.That((hit.Part is MarketSpot.Row or MarketSpot.Button or MarketSpot.Slot, hit.Index), Is.EqualTo((true, p.Index)), what);
                else Assert.That((hit.Part, hit.Index), Is.EqualTo(((MarketSpot)p.Kind, p.Index)), what);
            }
            PadWalk.ReachesAll(f);
            PadWalk.CostsNothing(f);
        }
        Check("search");
        r.W.PickDetails();
        Check("the details");
        r.Own(r.Product(4, seller: 77));
        f.Act(PadAct.TabAfter);
        Assert.That((r.W.Selling, (MarketSpot)f.At.Kind), Is.EqualTo((true, MarketSpot.Row)));
        Check("own goods");
        r.LayOut(30);
        Check("an item to sell");
        f.Act(PadAct.CategoryAfter);
        Assert.That(r.W.Mesos, Is.True);
        Check("mesos to sell");
        f.Act(PadAct.TabAfter);
        Check("mesos");
        Assert.That(r.Boxes, Is.Empty);
    }

    /// <summary>A list opens with its choice under the focus, holds the focus in it, and gives it back to its box.</summary>
    [Test, GameData]
    public void AListOfChoicesTakesTheFocusAndGivesItBack()
    {
        var r = new Rig();
        var f = PadWalk.On(r.Drawn);
        for (var list = MarketList.Kind; list <= MarketList.MesoSale; list++)
        {
            if (!PadWalk.Places(r.Drawn).Any(p => p.Kind == (int)MarketSpot.Box && p.Index == (int)list && ((IPadWindow)r.Drawn).WordFor(p) != null)) continue;
            PressOn(f, MarketSpot.Box, (int)list);
            Assert.That(r.W.OpenList, Is.EqualTo(list));
            f.Tick(0, 0, 0, 0.016);
            Assert.That((MarketSpot)f.At.Kind, Is.EqualTo(MarketSpot.Choice), list.ToString());
            PadWalk.Rest(f);
            PadWalk.CostsNothing(f);
            for (int i = 0; i < 3; i++) f.Move(0, 1);
            f.Act(PadAct.Cancel);
            f.Tick(0, 0, 0, 0.016);
            Assert.That((r.W.OpenList, (MarketSpot)f.At.Kind, f.At.Index), Is.EqualTo((MarketList.None, MarketSpot.Box, (int)list)), "cancel closes the list only");
        }
        // the whole list of kinds is gone through with the direction, and its choice counts
        PressOn(f, MarketSpot.Box, (int)MarketList.Kind);
        f.Tick(0, 0, 0, 0.016);
        PadWalk.Rest(f);
        int before = -1, steps = 0;
        while (f.At.Index != before && steps++ < 400) { before = f.At.Index; f.Move(0, 1); if ((MarketSpot)f.At.Kind != MarketSpot.Choice || f.At.Index < before) break; }
        Assert.That(before, Is.EqualTo(r.W.Scroll.Last + r.W.ChoicesShown - 1), "its end is reached");
    }

    [Test, GameData]
    public void ThePadBuysAfterTheQuestionAndOnce()
    {
        var r = new Rig();
        r.Search(r.Product(1), r.Product(2));
        var f = PadWalk.On(r.Drawn);
        PressOn(f, MarketSpot.Row, 1);
        Assert.That((r.Boxes.Count, r.Sent.Count), Is.EqualTo((1, 0)));
        r.Say(0);
        Assert.That(r.Take(), Is.EqualTo(new[] { new BlackMarketBuyRequest(2, 1) }));
        PressOn(f, MarketSpot.Row, 0);
        Assert.That((r.Boxes.Count, r.Sent.Count), Is.EqualTo((0, 0)), "until the answer");
    }

    /// <summary>The list changes under the focus: it goes along with its listing, and a press of that moment is for no other one.</summary>
    [Test, GameData]
    public void APressIsNotForTheListingThatMovedUp()
    {
        var r = new Rig();
        r.Own(r.Product(1, seller: 77), r.Product(2, seller: 77), r.Product(3, seller: 77));
        r.W.PickTab(true);
        var f = PadWalk.On(r.Drawn);
        f.StandOn((int)MarketSpot.Row, 1);
        PadWalk.Rest(f);
        long there = r.W.IdAt(1);
        r.Own(new[] { r.Product(1, seller: 77), r.Product(2, seller: 77), r.Product(3, seller: 77) }.Where(p => p.Id != there).ToArray());
        f.Act(PadAct.Confirm);
        Assert.That((r.Boxes.Count, r.Sent.Count), Is.EqualTo((0, 0)), "it was taken off");
        PadWalk.Rest(f);
        long next = r.W.IdAt(f.At.Index);
        long first = r.W.IdAt(0);
        r.Own(r.Product(next, seller: 77));
        f.Tick(0, 0, 0, 0.016);
        Assert.That((f.At.Index, r.W.IdAt(f.At.Index)), Is.EqualTo((0, next)), "the focus went along with its listing");
        f.Act(PadAct.Confirm);
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        r.Say(0);
        Assert.That(r.Take(), Is.EqualTo(new[] { new BlackMarketCancelRequest(next) }));
    }

    [Test, GameData]
    public void ThePadListsAnItemWithPriceAndCount()
    {
        var r = new Rig();
        long uid = r.LayOut(30);
        var f = PadWalk.On(r.Drawn);
        Assert.That(((MarketSpot)f.At.Kind, (MarketField)f.At.Index), Is.EqualTo((MarketSpot.Field, MarketField.Price)));
        PadWalk.Rest(f);
        for (int i = 0; i < 12; i++) f.Move(1, 0);
        Assert.That(r.W.PriceEach, Is.GreaterThan(r.W.Setup.MinPrice));
        f.StandOn((int)MarketSpot.Field, (int)MarketField.Amount);
        int all = r.W.Pieces;
        f.Move(1, 0);
        int one = r.W.Pieces;
        f.Move(-1, 0);
        Assert.That((one, r.W.Pieces), Is.EqualTo((all == 30 ? 1 : all + 1, all)), "the count goes round");
        f.Move(-1, 0);
        long price = r.W.PriceEach;
        int count = r.W.Pieces;
        PressOn(f, MarketSpot.Register);
        Assert.That((r.Boxes.Count, r.Sent.Count), Is.EqualTo((1, 0)));
        r.Say(0);
        Assert.That(r.Take(), Is.EqualTo(new[] { new BlackMarketRegisterRequest(uid, price, count) }));
    }

    [Test, GameData]
    public void AnotherItemOnTheCounterIsNotListedByTheSamePress()
    {
        var r = new Rig();
        r.LayOut(30);
        r.Type(MarketField.Price, "5000");
        var f = PadWalk.On(r.Drawn);
        f.StandOn((int)MarketSpot.Register, 0);
        PadWalk.Rest(f);
        r.LayOut(3);
        r.Type(MarketField.Price, "5000");
        f.Act(PadAct.Confirm);
        Assert.That((r.Boxes.Count, r.Sent.Count), Is.EqualTo((0, 0)));
        PressOn(f, MarketSpot.SaleSlot);
        Assert.That((r.W.Sale, r.Sent.Count), Is.EqualTo(((object)null, 0)), "it goes back to the bag");
    }

    /// <summary>What is typed is kept by confirm and cancel; the numbers step within what they may hold.</summary>
    [Test, GameData]
    public void TheFieldsAreTypedInAndStepped()
    {
        var r = new Rig();
        var f = PadWalk.On(r.Drawn);
        PressOn(f, MarketSpot.Field, (int)MarketField.Name);
        Assert.That(r.W.Focused, Is.EqualTo(MarketField.Name));
        f.Act(PadAct.Cancel);
        Assert.That(r.W.Focused, Is.EqualTo(MarketField.None));
        f.StandOn((int)MarketSpot.Field, (int)MarketField.MinLevel);
        for (int i = 0; i < 200; i++) { f.Move(1, 0); }
        Assert.That(r.W.Text(MarketField.MinLevel), Is.EqualTo(r.W.Setup.LevelCap.ToString()));
        f.StandOn((int)MarketSpot.Field, (int)MarketField.MaxLevel);
        var seen = new HashSet<string>();
        for (int i = 0; i < 200; i++) { f.Move(-1, 0); seen.Add(r.W.Text(MarketField.MaxLevel)); }
        Assert.That(seen, Has.Count.EqualTo(r.W.Setup.LevelCap + 1), "every level, and any");
        Assert.That((r.Sent.Count, r.Boxes.Count), Is.EqualTo((0, 0)));
    }
}
