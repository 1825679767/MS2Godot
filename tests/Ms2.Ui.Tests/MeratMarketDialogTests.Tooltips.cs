using Ms2.Net.Packets;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The market's product tooltips: SetProductTooltip (uimeratmarketcommon.cpp:193-250) and the bill's GetBillTooltip
/// (:636): the worn item beside the product, the seller's lines, the buy limit, the missing trophy and the buy caption.</summary>
public partial class MeratMarketDialogTests
{
    const string CompareForm = "export_common_tooltip_tooltipCompare";

    /// <summary>A player who wears <paramref name="itemId"/>.</summary>
    static void Wear(UiModel model, int itemId)
    {
        var slot = (EquipSlot)model.Tables.ItemModels.Get(model.Tables.Items.Get(itemId).ItemPreset).FirstSlotType;
        model.LocalPlayer = () => new PcInfo { CharacterId = 20, Name = "Me", Equips = new List<EquipItem> { new() { Id = itemId, Uid = 999, Rarity = 1, Slot = slot } } };
    }

    static Dictionary<string, object> Product(IDictionary<string, object> tip)
        => (Dictionary<string, object>)(tip.TryGetValue("rhsTooltip", out var side) ? side : tip);

    static MeratProduct PremiumOf(int itemId, Action<MeratPremiumProduct> with = null)
    {
        var p = new MeratProduct { Kind = 0, Key = new MeratKey(501, 0), Premium = new MeratPremiumProduct { Id = 501, Type = 1, ItemId = itemId, Grade = 1, Price = 100, SalePrice = 100 } };
        with?.Invoke(p.Premium);
        return p;
    }

    [Test, GameData]
    public void AMarketEquipStandsBesideTheWornOneWithTheBuyCaption()
    {
        var (t, model) = Tables();
        int equip = Equip(t, 2);
        Wear(model, equip);
        var tip = MeratProductTooltip.Of(model, PremiumOf(equip), null);
        Assert.That(tip["tooltip"], Is.EqualTo(CompareForm));
        Assert.That(Product(tip)["enablePuton"], Is.EqualTo(t.Common(0x758)));
        Assert.That(((IDictionary<string, object>)tip["lhsTooltip"])["enablePuton"], Is.EqualTo(""), "the worn item is not for sale");

        var held = MeratProductTooltip.Of(model, PremiumOf(equip), null, plain: true);
        Assert.That(held["tooltip"], Is.Not.EqualTo(CompareForm), "the held products' tab shows the item alone");
        model.LocalPlayer = () => new PcInfo();
        Assert.That(MeratProductTooltip.Of(model, PremiumOf(equip), null)["tooltip"], Is.Not.EqualTo(CompareForm), "nothing worn there");
    }

    [Test, GameData]
    public void APlayersProductShowsItsSellersLines()
    {
        var (t, model) = Tables();
        var p = Listing(7, OtherItem(t));
        p.Ugc.Description = "a <b> text";
        p.Ugc.SalesCount = 12;
        p.Ugc.Price = 1234567;
        var lines = (IDictionary<string, object>)Product(MeratProductTooltip.Of(model, p, null))["marketDesc"];
        Assert.That(lines["seller"], Is.EqualTo("maker"));
        Assert.That(lines["desc"], Is.EqualTo("a <b> text"));
        Assert.That(lines["tag"], Is.EqualTo(MeratMarketRegisterDialogController.TagsHead("plan7")));
        Assert.That(lines["sellcount"], Is.EqualTo(Ms2.Quest.ClientFormat.Format(t.Common(0x9dc), 12)));
        Assert.That(lines["selldate"], Is.EqualTo("-"), "no end of sale");
        Assert.That(lines["sellprice"], Does.StartWith("1,234,567<img"));
        p.Ugc.SaleEnd = 1_800_000_000;
        lines = (IDictionary<string, object>)Product(MeratProductTooltip.Of(model, p, null))["marketDesc"];
        Assert.That(lines["selldate"], Does.Contain("2027"));
        model.StreamerMode = () => true;
        lines = (IDictionary<string, object>)Product(MeratProductTooltip.Of(model, p, null))["marketDesc"];
        Assert.That(lines["seller"], Is.EqualTo(model.ShownName("maker")).And.Not.EqualTo("maker"), "streamer mode");
        Assert.That(Product(MeratProductTooltip.Of(model, PremiumOf(OtherItem(t)), null)).ContainsKey("marketDesc"), Is.False, "the shop's own product");
    }

    [Test, GameData]
    public void ADesignProductIsShownAtItsDesignsGrade()
    {
        var (t, model) = Tables();
        int design = ItemFunctionSweepTests.ItemIds(packs).FirstOrDefault(i => t.UgcDesigns.Get(i) is { ItemGrade: > 1 } && t.Items.Get(i) is { IsScoreItem: false });
        Assume.That(design, Is.Not.Zero, "a design item above grade 1 in this data");
        int grade = t.UgcDesigns.Get(design).ItemGrade, own = t.Items.Get(design).Rank;
        Assert.That(MeratProductTooltip.ItemGrade(t, design), Is.EqualTo(grade));
        Assert.That(MeratProductTooltip.CreateItem(model, Listing(7, design)).Rarity, Is.EqualTo(own != 0 ? own : grade), "an item's own rank goes first");
        Assert.That(MeratProductTooltip.ItemGrade(t, OtherItem(t)), Is.EqualTo(1));
    }

    [Test, GameData]
    public void ALimitedProductSaysHowOftenItCanBeBought()
    {
        var (t, model) = Tables();
        int item = OtherItem(t);
        foreach (var (scope, scopeKey) in new[] { ((byte)1, "account"), ((byte)2, "character") })
            foreach (var (reset, resetKey) in new[] { ((byte)0, "noreset"), ((byte)1, "day"), ((byte)2, "week"), ((byte)3, "month") })
            {
                if (t.Common($"s_tooltip_buylimit_{resetKey}_{scopeKey}") is not { Length: > 0 } text) continue;
                var p = PremiumOf(item, m => { m.BuyLimit = scope; m.BuyLimitMax = 3; m.BuyLimitReset = reset; });
                Assert.That(Product(MeratProductTooltip.Of(model, p, null))["textBgArr"], Is.EqualTo(new object[] { Ms2.Quest.ClientFormat.Format(text, 3) }), resetKey + " " + scopeKey);
            }
        Assert.That(Product(MeratProductTooltip.Of(model, PremiumOf(item), null)).ContainsKey("textBgArr"), Is.False, "no limit");
    }

    [Test, GameData]
    public void AProductWithAMissingTrophyNamesIt()
    {
        var (t, model) = Tables();
        (long Time, long Now) reached = default;
        model.AchieveTime = (_, _) => reached;
        model.RequireAchieveText = (id, grade) => $"trophy {id} {grade}";
        var p = PremiumOf(OtherItem(t), m => { m.AchievementId = 77; m.AchievementRank = 2; m.Value100 = 100; });
        bool Named(MeratProduct of, bool plain = false) => Product(MeratProductTooltip.Of(model, of, null, plain)).TryGetValue("itemGuideDescription", out var g) && g.ToString().Contains("trophy 77 2");
        Assert.That(Named(p), Is.True);
        Assert.That(Named(p, plain: true), Is.False, "the held products' tab");
        reached = (1000, 1050);
        Assert.That(Named(p), Is.False, "reached");
        reached = (1000, 1101);
        Assert.That(Named(p), Is.True, "reached too long ago");
        p.Premium.Value100 = 0;
        Assert.That(Named(p), Is.False, "no time limit");
    }

    [Test, GameData]
    public void ABillRowShowsItsProductWithoutTheBuyCaption()
    {
        var (t, model) = Tables();
        int equip = Equip(t, 2);
        Wear(model, equip);
        var c = new MeratMarketDialogController { Send = _ => { }, BlueBalance = () => 10000, AccountId = () => 100, CharacterId = () => 200,
            Buyer = new MeratBuyer { HasPlayer = () => true, JobGroup = () => 10, Level = () => 30, LevelCap = () => 99, ServerTime = () => 1500 } };
        MarketBillParam bill = null;
        c.OpenMarketBill = b => bill = b;
        var (h, _, _) = Load(c, model);
        var p = PremiumOf(equip, m => { m.JobFlags = 0xfff; m.Currency = 1; });
        Assert.That(c.OpenBuyBill(new[] { (p, 0L, 1) }, 1, 1), Is.True);
        var tip = bill.Tooltip(new object[] { h.Obj(("serialID", "501")), 0 }, bill);
        Assert.That(tip["tooltip"], Is.EqualTo(CompareForm));
        Assert.That(Product(tip).ContainsKey("enablePuton"), Is.False);
        Assert.That(bill.Tooltip(new object[] { h.Obj(("serialID", "501")), 1 }, bill), Is.Null, "no such row");
        Assert.That(bill.Tooltip(System.Array.Empty<object>(), bill), Is.Null);
    }

    [Test, GameData]
    public void ABlueprintsBillRowIsAtTheItemsGradeAndHasItsTooltip()
    {
        var (t, model) = Tables();
        model.LocalPlayer = () => new PcInfo { CharacterId = 20, Name = "Me" };
        MarketBillParam bill = null;
        var bp = new BlueprintMarketDialogController { Send = _ => { }, BlueBalance = () => 10000, OpenMarketBill = b => bill = b };
        Load(bp, model);
        int plan = t.Items.Ids().Select(t.Items.Get).First(d => d is { Rank: 0 } && MeratProductTooltip.ItemGrade(t, d.Id) == 1).Id;   // an item without a rank of its own
        var p = new MeratProduct { Kind = 1, Key = new MeratKey(0, 60), Ugc = new MeratUgcProduct { ItemId = plan, Price = 10, Blueprint = new MeratBlueprint(7, 1, 1, 1, 0, 0, 30, 40, "Villa") } };
        Assert.That(bp.BuyBlueprint(p), Is.True);
        Assert.That(bill.Rows[0].Icon.Single(f => f.Item1 == "itemGrade").Item2, Is.EqualTo(1));
        Assert.That(Product(bill.Tooltip(new object[] { bill, 0 }, bill)).ContainsKey("marketDesc"), Is.True);
    }

    // ASMeratMarketBuyBillData::SetProductInfo (asbilldata.cpp:391) and FUN_140eab940 (uimeratmarketcommon.cpp:1201): a design is offered
    // as a gift with features 0x45 and 0x46 on and content 0x35 not shut down (meratmarketbasketinfo.cpp:2530)
    [Test, GameData]
    public void ABlueprintsBillOffersTheGiftOnlyWhenDesignsCanBeGifted()
    {
        var (t, model) = Tables();
        model.LocalPlayer = () => new PcInfo { CharacterId = 20, Name = "Me" };
        MarketBillParam bill = null;
        var sent = new List<MeretMarketBuy>();
        var bp = new BlueprintMarketDialogController { Send = _ => { }, BlueBalance = () => 10000, OpenMarketBill = b => bill = b };
        bp.Purchases.Send = b => { sent.Add(b); return true; };
        Load(bp, model);
        int plan = t.Items.Ids().First();
        var p = new MeratProduct { Kind = 1, Key = new MeratKey(0, 60), Ugc = new MeratUgcProduct { ItemId = plan, Price = 10, Blueprint = new MeratBlueprint(7, 1, 1, 1, 0, 0, 30, 40, "Villa") } };
        string gift = FeatureTable.Names[0x45 - 1], ugc = FeatureTable.Names[0x46 - 1];
        foreach (var (on, off, offered) in new[] { (new[] { gift, ugc }, 0, true), (new[] { gift }, 0, false), (new[] { ugc }, 0, false), (new[] { gift, ugc }, 0x35, false), (new[] { gift, ugc }, 0x34, true) })
        {
            model.FeatureEnabledByName = f => on.Contains(f);
            model.ContentShutdown = c => c == off;
            Assert.That(bp.BuyBlueprint(p), Is.True);
            Assert.That((bill.Gift, bill.Rows[0].EnableGift), Is.EqualTo((offered, offered)), $"{string.Join("+", on)}, content {off} shut down");
            sent.Clear();
            bp.Purchases.Cancel();                          // the gift before this one is not answered
            bill.GiftBuy(bill, new Dictionary<int, long>(), "Friend", "hi");
            Assert.That(sent.Count, Is.EqualTo(offered ? 1 : 0));
        }
    }

    [Test, GameData]
    public void ABundlesBillRowsShowTheListOrOneOfItsItems()
    {
        var (t, model) = Tables();
        int item = OtherItem(t), equip = Equip(t, 2);
        var bundle = PremiumOf(0, m =>
        {
            m.Type = 3;
            m.LimitProducts.Add(new() { Id = 1, ItemId = item, Grade = 1 });
            m.LimitProducts.Add(new() { Id = 2, ItemId = equip, Grade = 1 });
        });
        var bill = new MarketBillParam();
        bill.Rows.Add(new MarketBillRow { MarketProduct = bundle });
        bill.Rows.Add(new MarketBillRow { MarketProduct = bundle, Option = 2 });
        bill.Rows.Add(new MarketBillRow { MarketProduct = bundle, Option = 9 });
        IDictionary<string, object> At(int i) => MeratProductTooltip.OfBillRow(model, new object[] { "row", i }, bill, null);
        Assert.That(At(0)?.ContainsKey("itemPackageList"), Is.True);
        Assert.That(At(1)["itemName"], Is.EqualTo(new ItemTooltip(model, 4).Name(Item.Create(t.Items, equip, 1))));
        Assert.That(At(2), Is.Null, "not in the package");
    }

    [Test, GameData]
    public void AnExchangeScrollStandsBesideItsResult()
    {
        var (t, model) = Tables();
        int scroll = ItemFunctionSweepTests.ItemIds(packs).FirstOrDefault(i => t.Items.Get(i) is { FunctionName: "ItemExchangeScroll" }
            && t.ExchangeScroll(i) is { } x && t.Items.Get(x.Exchange.Id) != null);
        Assume.That(scroll, Is.Not.Zero, "an exchange scroll in this data");
        var tip = MeratProductTooltip.Of(model, PremiumOf(scroll), null);
        Assert.That(tip["tooltip"], Is.EqualTo(CompareForm));
        Assert.That(((IDictionary<string, object>)tip["lhsTooltip"])["itemEquip"], Is.EqualTo(t.Common("s_word_compose_result")));
    }
}
