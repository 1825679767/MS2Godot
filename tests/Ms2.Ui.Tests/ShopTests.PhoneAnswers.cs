using System.Xml.Linq;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>What the phone's shop does when something changed between a tap and its answer: nothing goes out that was not shown, and it
/// is said why.</summary>
public partial class ShopTests
{
    static string Said(Stall s) => s.W.Note.Hidden ? "" : string.Join(" ", s.Texts(s.W.Note));

    static void Sale(Stall s, int slot, string answer = null)
    {
        s.Tap(s.W.Goods, "slot " + slot);
        s.Tap(s.W.Details, "main");
        if (answer != null) s.Tap(s.W.Popup, answer);
    }

    [Test, GameData]
    public void AnItemThatWasSoldWaitsForItsOwnAnswer()
    {
        var s = new Stall();
        s.Tap(s.W.Goods, "tab sell");
        Sale(s, 0);
        Sale(s, 5, "yes");
        Assert.That(s.Sent(), Is.EqualTo("sell 1x1 sell 2x1"));
        Sale(s, 0);
        Assert.That((s.Main.Why != null, s.Sent()), Is.EqualTo((true, "")), "the first item, chosen again before the bag said anything");
        s.W.Bag.SlotChanged(0);
        s.W.Bag.SlotChanged(5);
        Sale(s, 0);
        Assert.That(s.Sent(), Is.Empty, "a slot is drawn again for its cooldown too");
        s = new Stall();
        s.Tap(s.W.Goods, "tab sell");
        Sale(s, 0);
        Assert.That(s.Sent(), Is.EqualTo("sell 1x1"));
        s.Tap(s.W.Kinds, "category " + Enumerable.Range(0, s.W.Bag.Tabs.Count).First(i => s.W.Bag.Tabs[i].Tab == 3));
        s.Tap(s.W.Kinds, "category 0");
        Sale(s, 0);
        Assert.That(s.Sent(), Is.Empty, "after a look at another part of the bag");
        // refused: it can be tried again at once
        s.C.ReadShopError(new ShopError(12, 0, 0));
        s.Run();
        Assert.That(s.Main.Why, Is.Null);
        s.Tap(s.W.Details, "main");
        Assert.That(s.Sent(), Is.EqualTo("sell 1x1"));
    }

    [Test, GameData]
    public void AStackIsSoldOnAsSoonAsTheBagCountedIt()
    {
        var s = new Stall();
        s.Tap(s.W.Goods, "tab sell");
        s.Tap(s.W.Kinds, "category " + Enumerable.Range(0, s.W.Bag.Tabs.Count).First(i => s.W.Bag.Tabs[i].Tab == 3));
        s.Tap(s.W.Goods, "slot 0");
        s.Tap(s.W.Details, "fewer", 5);
        s.Tap(s.W.Details, "main");
        Assert.That(s.Sent(), Is.EqualTo("sell 3x2"));
        s.Book.Apply(new ItemMessage.Amount(3, 5));
        s.Run();
        Assert.That((s.Main.Why, s.W.Count), Is.EqualTo(((string)null, 2)));
        s.Tap(s.W.Details, "main");
        Assert.That(s.Sent(), Is.EqualTo("sell 3x2"));
    }

    [Test, GameData]
    public void AShopWhoseGoodsAreStillComingIsNotCalledEmpty()
    {
        var goods = Cheap();
        var s = new Stall([], head: h => h.ProductCount = (ushort)goods.Length);
        Assert.That((s.C.GoodsOnTheWay, s.W.Goods.Find("empty")), Is.EqualTo((true, (PhonePart)null)));
        s.C.ReadProducts(goods);
        s.Run();
        Assert.That((s.C.GoodsOnTheWay, s.W.Goods.Find("empty"), s.W.Goods.List.Parts.Count > 0), Is.EqualTo((false, (PhonePart)null, true)));
        s = new Stall([]);
        Assert.That(s.W.Goods.Find("empty"), Is.Not.Null, "a shop without goods");
    }

    [Test, GameData]
    public void ASaleGoesOnlyThroughAsItWasAsked()
    {
        var s = new Stall();
        s.Tap(s.W.Goods, "tab sell");
        Sale(s, 5);
        Assert.That(s.Question, Is.Not.Null);
        ((IShopWindow)s.W.Shop).SetEnabled(false);
        s.Tap(s.W.Popup, "yes");
        Assert.That((s.Sent(), Said(s) != ""), Is.EqualTo(("", true)), "the shop waits for an answer");
        ((IShopWindow)s.W.Shop).SetEnabled(true);
        s.Tap(s.W.Details, "main");
        s.Book.Apply(new ItemMessage.Update(2, new EquipItem { Id = 13000003, Uid = 2, InventorySlot = 5, Amount = 1, Rarity = 1 }));
        s.Tap(s.W.Popup, "yes");
        Assert.That((s.Sent(), Said(s)), Is.EqualTo(("", "The price has changed. Please look again.")), "another price than the one that was asked");
    }

    [Test, GameData]
    public void ARestockGoesOnlyThroughAsItWasAsked()
    {
        var s = new Stall();
        s.Tap(s.W.Goods, "restock");
        ((IShopWindow)s.W.Shop).SetEnabled(false);
        s.Tap(s.W.Popup, "yes");
        Assert.That((s.Sent(), Said(s) != ""), Is.EqualTo(("", true)), "the shop waits for an answer");
        ((IShopWindow)s.W.Shop).SetEnabled(true);
        // as many merets as it was mesos
        s.Model.Player.Merats = 5000; s.Model.Player.MeratWallet[0] = 5000;
        s.Tap(s.W.Goods, "restock");
        s.C.Info.ResetCurrency = 3;
        s.Tap(s.W.Popup, "yes");
        Assert.That((s.Sent(), Said(s)), Is.EqualTo(("", "The price has changed. Please look again.")));
    }

    [Test, GameData]
    public void ARestockThatIsFreeNamesNoPriceAndItsTextKeepsItsLines()
    {
        var s = new Stall(head: h => h.ResetPrice = 0);
        s.Tap(s.W.Goods, "restock");
        Assert.That(s.Question, Does.Not.Match(": 0\\b"));
        s = new Stall();
        s.Tap(s.W.Goods, "restock");
        string tip = s.C.GetTooltip(new object[] { "m_resetListButton" })["text"] as string;
        var lines = PhoneMarkup.Lines(tip).Split('\n');
        Assert.That(lines, Has.Length.GreaterThan(1), "the client's text has a heading of its own: " + tip);
        string all = s.Question.Replace("\n", " ");
        foreach (string l in lines) Assert.That(all, Does.Contain(l));
        Assert.That(s.Question.Split('\n')[0], Is.EqualTo(lines[0]), "two sentences run into one");
        Assert.That(PhoneMarkup.Lines("<b>One</b><br>Two\nThree"), Is.EqualTo("One\nTwo\nThree"));
    }

    [Test, GameData]
    public void AProductThatIsAnotherOneByNowIsNotBought([Values("bundle", "item")] string what)
    {
        var s = new Stall();
        s.Choose(12);
        s.Tap(s.W.Details, "main");
        var r = s.C.Products(0)[12].Record;
        if (what == "bundle") r.Bundle = 2; else r.CurrencyItemId = 30000001;
        s.Tap(s.W.Popup, "yes");
        Assert.That((s.Sent(), Said(s)), Is.EqualTo(("", "The price has changed. Please look again.")));
    }

    [Test, GameData]
    public void AnAmountThatTheShopCannotSellIsRefusedWithAReason()
    {
        var goods = Cheap();
        (goods[2].Limit, goods[2].Bought) = (50, 0);
        var s = new Stall(goods);
        s.Choose(13);
        s.Tap(s.W.Details, "most");
        Assert.That(s.W.Count, Is.EqualTo(50));
        s.Tap(s.W.Details, "main");
        Assert.That(s.Question, Is.Not.Null);
        s.C.Products(0)[13].Record.Bought = 30;
        s.Tap(s.W.Popup, "yes");
        Assert.That((s.Sent(), Said(s) != ""), Is.EqualTo(("", true)), "fewer are left than were asked for");
        s.Run();
        Assert.That((s.W.Count, s.Main.Why), Is.EqualTo((20, (string)null)));
        // 100 times this price is 4 above 2^32, and the client's own check looks at 32 bits
        s.C.Products(0)[13].Record.Bought = 0;
        s.C.Products(0)[13].Record.Price = 107_374_183;
        var offer = s.C.OfferOf(0, 13, 40);
        Assert.That((offer.Lacks, offer.Open, offer.Why), Is.EqualTo((true, false, s.C.OfferOf(0, 13, 1).Why)), "the money is short, and the button says so");
        Assert.That(s.C.BuyCount(13, 40, 0), Is.False);
        Assert.That(s.Notices, Is.Not.Empty);
    }

    [Test, GameData]
    public void ARefusalOfOneItemDoesNotStandBesideAnother()
    {
        var s = new Stall();
        s.Choose(14);
        s.Tap(s.W.Details, "main");
        Assert.That(Said(s), Is.Not.Empty);
        s.Choose(14);
        Assert.That(Said(s), Is.Not.Empty, "the same item again");
        s.Choose(11);
        Assert.That(Said(s), Is.Empty);
    }

    [Test, GameData]
    public void AReasonIsReadableWholeAndACategoryIsCalledByItsName()
    {
        var s = new Stall();
        s.Choose(14);
        string shown = s.Main.Why, whole = "Diese Ware ist f\u00fcr heute ausverkauft und wird erst mit der n\u00e4chsten Lieferung f\u00fcr Versorgungsg\u00fcter wieder angeboten, "
            + "also morgen fr\u00fch oder nach der sofortigen Auff\u00fcllung durch den H\u00e4ndler der Gilde. Bis dahin gibt es sie nur im Schwarzmarkt.";
        foreach (double text in new[] { 1, 1.5 })
        {
            // the reason is one of the game's texts by number: the server's text update says it at length
            var model = NewModel();
            var keys = Enumerable.Range(1, 0x2000).Where(i => model.Tables.Common(i) == shown).Select(Ms2.Formats.Text.CommonStringIds.Key);
            model.Tables.TakeStringUpdate(new XElement("ms2", new XElement("stringCommon",
                keys.Select(k => new XElement("key", new XAttribute("id", k), new XAttribute("value", whole))))).ToString());
            s = new Stall(text: text, model: model);
            s.Choose(14);
            Assert.That(s.Main.Why, Is.EqualTo(whole));
            var lines = s.W.Details.Parts.Where(p => p.Name.StartsWith("reason ", StringComparison.Ordinal)).SelectMany(p => p.Texts).Select(t => t.Text.Trim());
            Assert.That(string.Join(" ", lines), Is.EqualTo(whole), "text x " + text);
        }
        s = new Stall();
        Assert.That(s.W.Shop.Lines.Any(l => l.Depth > 0), Is.True, "no category lies in another one");
        foreach (var p in s.W.Kinds.List.Parts) Assert.That(p.Label, Does.Not.StartWith("\u00b7"));
    }
}
