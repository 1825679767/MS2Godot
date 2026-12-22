using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The merat preview's "buy all" (OnClickBuyEquipAll @0x141300470, uimeratmarketdialog.cpp:3898-3985): the products worn on
/// the shown avatar only, its refusals, and a bill that is what the purchase packets name.</summary>
public partial class MeratMarketDialogTests
{
    sealed class BuyAllRun
    {
        public ModelHouseRun R;
        public readonly List<MarketBillParam> Bills = new();
        public readonly List<MeretMarketBuy> Buys = new();
        public long Blue = 100_000;

        public MeratProduct Preview(int itemId, int premiumId, long price = 100, Action<MeratProduct> edit = null)
        {
            var p = PremiumProduct(itemId);
            p.Key = new MeratKey(premiumId, 0);
            p.Premium.Id = premiumId;
            p.Premium.Type = 1;
            p.Premium.Price = p.Premium.SalePrice = price;
            edit?.Invoke(p);
            R.C.PreviewProduct(p);
            return p;
        }

        public void BuyAll() => R.C.OnCallback("OnClickBuyEquipAll", Array.Empty<object>());

        /// <summary>The bill of one "buy all", bought: the premium ids and prices of the sent packets, which the bill's rows equal.</summary>
        public List<(int Id, long Price)> BuyAllAndPay()
        {
            Bills.Clear();
            Buys.Clear();
            BuyAll();
            Assert.That(Bills, Has.Count.EqualTo(1), "one bill");
            Assert.That(Buys, Is.Empty, "nothing is sent before the bill is bought");
            var bill = Bills[0];
            bill.Buy(bill, new Dictionary<int, long>());
            for (int i = 0; i < Buys.Count; i++)   // each answer sends the next row
                R.C.Purchases.OnAnswer(new MeretMarketPacket { Mode = 0x1e, Buy = Buys[i] });
            Assert.That(R.C.Purchases.Running, Is.False, "every row is answered");
            var sent = Buys.Select(b => (b.PremiumId, b.Price)).ToList();
            Assert.That(sent, Has.Count.EqualTo(bill.Rows.Count), "a packet for each row of the bill");
            Assert.That(sent.Sum(s => s.Price), Is.EqualTo(bill.Rows.Sum(row => row.Price)), "the bill's total is what is sent");
            Assert.That(R.Host.RT.Errors, Is.Empty);
            return sent;
        }

        public void Refused(string why)
        {
            Bills.Clear();
            Buys.Clear();
            int sent = R.Sent.Count;
            BuyAll();
            Assert.That(Bills, Is.Empty, why + ": no bill");
            Assert.That(Buys, Is.Empty, why + ": nothing bought");
            Assert.That(R.Sent, Has.Count.EqualTo(sent), why + ": nothing sent");
            Assert.That(R.Host.RT.Errors, Is.Empty);
        }
    }

    static BuyAllRun LoadBuyAll()
    {
        var run = new BuyAllRun { R = LoadAvatars() };
        run.R.C.OpenMarketBill = run.Bills.Add;
        run.R.C.BlueBalance = () => run.Blue;
        run.R.C.Purchases.Send = b => { run.Buys.Add(b); return true; };
        return run;
    }

    /// <summary>The equips the player's avatar previews: no job of their own, no box.</summary>
    static List<ItemData> PlayerEquips(BuyAllRun run) => EmotionCastTests.ItemIds(packs)
        .Select(i => run.R.Model.Tables.Items.Get(i))
        .Where(d => d is { IsEquipItem: true, DoNotPreview: 0, GenderLimit: 0 or 2 } && d.RecommendJobs.Count == 0).ToList();

    /// <summary>A product shown on the other gender's body is not billed from the player's avatar, and the other way round.</summary>
    [Test, GameData]
    public void BuyAllBillsTheShownAvatarsProductsOnly()
    {
        var run = LoadBuyAll();
        var t = run.R.Model.Tables;
        run.Preview(Equip(t, 1), 101, 700);
        Assert.That(run.R.C.ModelIndex, Is.EqualTo(1), "on the other gender's body");
        run.Preview(Equip(t, 0), 102, 300);
        Assert.That(run.R.C.ModelIndex, Is.EqualTo(0));
        Assert.That(run.BuyAllAndPay(), Is.EqualTo(new[] { (102, 300L) }), "the player's avatar wears one product");

        run.R.C.OnCallback("OnChangeModel", new object[] { 1 });
        Assert.That(run.BuyAllAndPay(), Is.EqualTo(new[] { (101, 700L) }), "the other body its own");
    }

    /// <summary>A cube product is not billed with the player's equips.</summary>
    [Test, GameData]
    public void BuyAllLeavesTheCubesProductOut()
    {
        var run = LoadBuyAll();
        run.Preview(FirstItem(run.R, d => d.IsInstallItem && d.DoNotPreview == 0, "a previewable install item"), 101, 700);
        run.Preview(Equip(run.R.Model.Tables, 0), 102, 300);
        Assert.That(run.BuyAllAndPay(), Is.EqualTo(new[] { (102, 300L) }));
    }

    /// <summary>EquipItem (@0x140e2a090): one icon per slot, so an item that took another one's slot is billed alone.</summary>
    [Test, GameData]
    public void AnItemReplacedInItsSlotIsNotBilled()
    {
        var run = LoadBuyAll();
        var pc = run.R.C.AvatarPreview;
        var pairs = PlayerEquips(run).GroupBy(d => pc.SlotOf(d))
            .Select(g => (A: g.First(), B: g.FirstOrDefault(d => d.EquipSubtype != g.First().EquipSubtype) ?? g.FirstOrDefault(d => d.Id != g.First().Id)))
            .Where(x => x.B != null).ToList();
        Assert.That(pairs, Is.Not.Empty);
        foreach (var (a, b) in pairs)
        {
            run.R.C.OnCallback("OnClickUnequipAll", Array.Empty<object>());
            run.Preview(a.Id, 101, 700);
            run.Preview(b.Id, 102, 300);
            if (Wears(pc, a.Id)) continue;   // a pair of hands
            Assert.That(run.BuyAllAndPay(), Is.EqualTo(new[] { (102, 300L) }), $"slot {pc.SlotOf(a)}: {b.Id} replaced {a.Id}");
        }
    }

    /// <summary>Every product billed is worn: a suit takes the icon of the pants, and the pants the suit's.</summary>
    [Test, GameData]
    public void AnItemAnotherSlotsItemCoversIsNotBilled()
    {
        var run = LoadBuyAll();
        var pc = run.R.C.AvatarPreview;
        var all = PlayerEquips(run);
        var pants = all.FirstOrDefault(d => pc.SlotOf(d) == 9);
        Assert.That(pants, Is.Not.Null, "pants");
        ItemData suit = null;
        foreach (var d in all.Where(d => pc.SlotOf(d) == 8))
        {
            run.R.C.OnCallback("OnClickUnequipAll", Array.Empty<object>());
            run.Preview(pants.Id, 101);
            run.Preview(d.Id, 102);
            if (Wears(pc, pants.Id)) continue;
            suit = d;
            break;
        }
        Assert.That(suit, Is.Not.Null, "a suit that covers the pants");
        Assert.That(run.BuyAllAndPay(), Is.EqualTo(new[] { (102, 100L) }), "the suit alone");
        run.Preview(pants.Id, 101, 700);
        Assert.That(Wears(pc, suit.Id), Is.False);
        Assert.That(run.BuyAllAndPay(), Is.EqualTo(new[] { (101, 700L) }), "the pants alone");
    }

    /// <summary>GetHandSlot (uiequipiconcontainer.cpp:133): two dual-wield items go to the two hands, both worn and both billed.</summary>
    [Test, GameData]
    public void TwoDualWieldItemsAreWornOnBothHandsAndBilled()
    {
        var run = LoadBuyAll();
        var daggers = EmotionCastTests.ItemIds(packs).Select(i => run.R.Model.Tables.Items.Get(i))
            .Where(d => d is { IsEquipItem: true, DoNotPreview: 0, GenderLimit: 0 or 2, EquipSubtype: 0x1f or 0x22 })
            // a model of one either-hand part (0x13); one that names both hands (5 and 4) covers them alone
            .Where(d => run.R.Model.Tables.ItemModels.ForItem(d) is { } m && m.SlotTypes.Any() && m.SlotTypes.All(t => (int)t == 0x13)).ToList();
        Assert.That(daggers, Has.Count.GreaterThan(2), "dual-wield items");
        var same = daggers.GroupBy(d => (d.EquipSubtype, d.RecommendJobs.FirstOrDefault())).First(g => g.Count() > 2).Take(3).ToList();
        run.R.Model.Player.JobGroup = same[0].RecommendJobs.FirstOrDefault();
        for (int i = 0; i < 2; i++) run.Preview(same[i].Id, 101 + i, 100 * (i + 1));
        Assume.That(run.R.C.ModelIndex, Is.EqualTo(0), "the player's avatar takes the weapon");
        Assert.That(run.R.C.AvatarPreview.Items.Select(i => (i.ItemId, i.Slot)),
            Is.EquivalentTo(new[] { (same[0].Id, 5), (same[1].Id, 4) }), "both free: 5, then the free 4");
        Assert.That(run.BuyAllAndPay(), Is.EquivalentTo(new[] { (101, 100L), (102, 200L) }));
        run.Preview(same[2].Id, 103, 300);
        Assert.That(Wears(run.R.C.AvatarPreview, same[0].Id), Is.False, "both taken: the hand not used last");
        Assert.That(run.BuyAllAndPay(), Is.EquivalentTo(new[] { (102, 200L), (103, 300L) }));
    }

    /// <summary>A set is one icon that the next product takes off (ShowEquipIcons @0x1412f7800).</summary>
    [Test, GameData]
    public void ASetGoesWithTheNextProduct()
    {
        var run = LoadBuyAll();
        int id = Equip(run.R.Model.Tables, 0);
        int other = PlayerEquips(run).First(d => run.R.C.AvatarPreview.SlotOf(d) != run.R.C.AvatarPreview.SlotOf(run.R.Model.Tables.Items.Get(id))).Id;
        run.R.C.PreviewBundle(Bundle(id));
        Assert.That(Wears(run.R.C.AvatarPreview, id), Is.True);
        run.Preview(other, 102, 300);
        Assert.That(Wears(run.R.C.AvatarPreview, id), Is.False, "the set's pieces go with its icon");
        Assert.That(run.BuyAllAndPay(), Is.EqualTo(new[] { (102, 300L) }));
    }

    /// <summary>The unequipped icon's product leaves the bill; with none left there is no bill.</summary>
    [Test, GameData]
    public void AnUnequippedProductIsNotBilled()
    {
        var run = LoadBuyAll();
        var pc = run.R.C.AvatarPreview;
        var two = PlayerEquips(run).GroupBy(d => pc.SlotOf(d)).Where(g => g.Key is not (4 or 5 or 8 or 9)).Take(2).Select(g => g.First()).ToList();
        Assert.That(two, Has.Count.EqualTo(2));
        run.Preview(two[0].Id, 101, 700);
        run.Preview(two[1].Id, 102, 300);
        Assert.That(run.BuyAllAndPay(), Is.EquivalentTo(new[] { (101, 700L), (102, 300L) }));
        run.R.C.OnCallback("OnUnEquip", new object[] { pc.SlotOf(two[0]) });
        Assert.That(Wears(pc, two[0].Id), Is.False);
        Assert.That(run.BuyAllAndPay(), Is.EqualTo(new[] { (102, 300L) }));
        run.R.C.OnCallback("OnUnEquip", new object[] { pc.SlotOf(two[1]) });
        run.Refused("no icon");
        run.Preview(two[0].Id, 101, 700);
        run.R.C.OnCallback("OnClickUnequipAll", Array.Empty<object>());
        run.Refused("unequip all");
        run.Preview(two[0].Id, 101, 700);
        run.R.C.OnCallback("OnClickShowMyEquip", Array.Empty<object>());
        run.Refused("my own equips");
    }

    /// <summary>A limited set (type 3) that sells for either merat is refused with a box; for one merat it has its own bill
    /// (:3914-3927).</summary>
    [Test, GameData]
    public void ALimitedSetSoldForEitherMeratIsRefused()
    {
        var run = LoadBuyAll();
        int id = Equip(run.R.Model.Tables, 0);
        var set = Bundle(id);
        (set.Premium.Currency, set.Premium.Price, set.Premium.SalePrice) = (3, 500, 500);
        run.R.C.PreviewBundle(set);
        run.R.Boxes.Clear();
        run.Refused("limited, either merat");
        Assert.That(run.R.Boxes.Select(b => b.Msg), Is.EqualTo(new[] { run.R.Model.Tables.Common("s_meratmarket_error_buy_equipall_limited") }));

        set.Premium.Currency = 1;
        Assert.That(run.BuyAllAndPay(), Is.EqualTo(new[] { (900, 500L) }));
    }

    /// <summary>A home product with coupon flag 1 sold for either merat is refused with a box (:3929-3939).</summary>
    [Test, GameData]
    public void AHomeProductSoldForEitherMeratIsRefused()
    {
        var run = LoadBuyAll();
        var p = run.Preview(Equip(run.R.Model.Tables, 0), 101, 100, p => { p.Premium.Currency = 3; p.Premium.CouponFlags = 1; });
        run.R.Boxes.Clear();
        run.Refused("home, either merat");
        Assert.That(run.R.Boxes.Select(b => b.Msg), Is.EqualTo(new[] { run.R.Model.Tables.Common("s_meratmarket_error_buy_equipall_home") }));

        p.Premium.Currency = 1;
        Assert.That(run.BuyAllAndPay(), Is.EqualTo(new[] { (101, 100L) }), "one merat: billed");
        (p.Premium.Currency, p.Premium.CouponFlags) = (3, 0);
        run.BuyAll();
        Assert.That(run.Bills, Has.Count.EqualTo(2), "without the flag: billed");
    }

    /// <summary>A score the player cannot pay opens no bill; the CN region bills it unchecked (:3941-3961).</summary>
    [Test, GameData]
    public void AScoreThePlayerCannotPayIsRefusedOutsideCn()
    {
        var run = LoadBuyAll();
        var score = MusicProduct(ScoreItem(run.R));
        score.Ugc.Price = 250;
        score.Ugc.State = 2;
        run.R.C.PreviewProduct(score);
        Assert.That(run.R.C.PreviewKind, Is.EqualTo(5));
        run.Blue = 249;
        run.R.Notices.Clear();
        run.Refused("a score for more than the balance");
        Assert.That(run.R.Notices, Has.Count.EqualTo(1), "the lack of merets is told");

        run.Blue = 250;
        run.BuyAll();
        Assert.That(run.Bills, Has.Count.EqualTo(1));
        run.Bills[0].Buy(run.Bills[0], new Dictionary<int, long>());
        Assert.That(run.Buys.Select(b => (b.Kind, b.UgcId, b.Price)), Is.EqualTo(new[] { (3, score.Ugc.Uid, 250L) }));

        run.Blue = 0;
        run.Bills.Clear();
        run.Buys.Clear();
        run.R.C.Region = () => 3;
        run.BuyAll();
        Assert.That(run.Bills, Has.Count.EqualTo(1), "CN: the bill opens");
        run.Bills[0].Buy(run.Bills[0], new Dictionary<int, long>());
        Assert.That(run.Buys, Is.Empty, "the buy checks the balance");
    }

    /// <summary>The bill opens over a product the player cannot buy; buying it checks and sends nothing.</summary>
    [Test, GameData]
    public void TheBuyOfABillAboveTheBalanceSendsNothing()
    {
        var run = LoadBuyAll();
        run.Preview(Equip(run.R.Model.Tables, 0), 101, 700);
        run.Blue = 699;
        run.BuyAll();
        foreach (var bill in run.Bills) bill.Buy(bill, new Dictionary<int, long>());
        Assert.That(run.Buys, Is.Empty);
        Assert.That(run.R.Host.RT.Errors, Is.Empty);
    }
}
