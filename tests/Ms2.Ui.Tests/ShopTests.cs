using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The npc shop (uishopdialog) run by its own ActionScript with UIShopDialog's C++ side (needs MS2_DATA).</summary>
[DataFixture]
[Parallelizable(ParallelScope.Children)]   // 427 tests of ~2 s each: one after the other they were the whole wall time of their group; each builds its own host and model
public partial class ShopTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static PackSet Packs()
    {
        lock (packsBySet)   // the tests of a fixture run side by side
        {
            if (packs == null)
            {
                var d = DataSets.Dir();
                packs = TestData.Packs(d);
                src = TestData.Movies(packs);
            }
            return packs;
        }
    }

    static UiModel NewModel() => NewModel(new GameTables(Packs(), "en"));
    static UiModel NewModel(GameTables tables) => new(tables) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(Packs(), f), HasLocalPlayer = true };

    /// <summary>A header in the shape of an npc equipment shop: category 5, three products, a restock for 1,000 mesos.</summary>
    static ShopInfo Header() => new()
    {
        NpcId = 11000004, ShopId = 106, ResetTime = 0, ProductCount = 3, TabShopId = 5, ResetEnable = true, ResetPrice = 1000,
        ResetCurrency = 0, HideReset = false, Icon = "", CheckEnableItems = false,
    };

    static ShopProduct[] Products() => new[]
    {
        new ShopProduct { Serial = 1, ItemId = 11300001, Rarity = 1, Price = 1830, OriginalPrice = 1830, Count = 1, Categories = "CP" },
        new ShopProduct { Serial = 16, ItemId = 11400003, Rarity = 1, Price = 2360, OriginalPrice = 2360, Count = 1, Categories = "CL" },
        new ShopProduct { Serial = 91, ItemId = 13000003, Rarity = 1, Price = 1990, OriginalPrice = 2400, Count = 1, Categories = "RH" },
    };

    sealed class MemoryFolder : ICharacterFolder
    {
        public readonly Dictionary<string, string> Files = new();
        public string Read(string file) => Files.TryGetValue(file, out var t) ? t : null;
        public void Write(string file, string text) => Files[file] = text;
    }

    internal static (UiHost, ShopController) Load(UiModel model, ICharacterFolder folder = null, int shopType = 0, Action<UiHost> beforeLoad = null,
        ShopProduct[] products = null, NpcShopEventValues events = null, bool newTab = false)
    {
        var c = new ShopController { Categories = new ShopCategoryTable(Packs()), Npcs = new Ms2.Formats.World.NpcTable(Packs()) };
        if (events != null) c.ShopEvents = events;
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        var h = new UiHost(p, c, model) { Folder = folder };
        var header = Header();
        header.ShopType = shopType;
        header.HasNewTab = newTab;
        if (products != null) header.ProductCount = (ushort)products.Length;
        c.ReadShopInfo(header);
        beforeLoad?.Invoke(h);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        c.ReadProducts(products ?? Products());
        for (int i = 0; i < 5; i++) p.Tick();
        foreach (var e in rt.Errors) TestContext.WriteLine("  error: " + e);
        return (h, c);
    }

    static (UiHost, ShopController) LoadGacha(UiModel model, int shopId, Func<int, long> owned)
    {
        var c = new ShopController { Categories = new ShopCategoryTable(Packs()), Npcs = new Ms2.Formats.World.NpcTable(Packs()), ItemCount = (id, _) => owned(id) };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        var h = new UiHost(p, c, model);
        c.ReadShopInfo(new ShopInfo { NpcId = 0, ShopId = shopId, ShopType = 4, ProductCount = 3, TabShopId = 5, Icon = "" });
        Assert.That(h.Load(), Is.True, $"shop {shopId} load: " + string.Join("; ", rt.Errors));
        c.ReadProducts(Products());
        for (int i = 0; i < 5; i++) p.Tick();
        Assert.That(rt.Errors, Is.Empty, $"shop {shopId}: " + string.Join("; ", rt.Errors));
        return (h, c);
    }

    /// <summary>The text the movie shows in m_coinInfo (the coin count's field), what the player reads.</summary>
    static string CoinText(UiHost h, ShopController c)
    {
        var info = h.Child("m_coinInfo", c.Dialog);
        Assert.That(info, Is.Not.Null, "the movie has m_coinInfo");
        var field = h.Get(info, "textField") as AsTextField;
        Assert.That(field, Is.Not.Null, "m_coinInfo has its textField");
        return field.Text ?? "";
    }

    /// <summary>The movie takes the count as an int (the GMS2 movie) or as the payitem markup (the KMS2_DEV movie).</summary>
    static bool TakesPlainCount(UiHost h, ShopController c) => h.ParamType(c.Dialog, "gachaCoinAmount", 0) is "int" or "uint" or "Number";

    static List<string> ShownTexts(AsDisplayObject o)
    {
        var l = new List<string>();
        void Walk(AsDisplayObject d)
        {
            if (d is AsTextField t && !string.IsNullOrEmpty(t.Text)) l.Add(t.Text);
            if (d is AsContainer k) foreach (var ch in k.Children) Walk(ch);
        }
        Walk(o);
        return l;
    }

    /// <summary>The pssb shop (ShopType 3, UIShopDialogPSSB) binds m_webGuideButton of its shop movie (BindWebGuideButton(m_spShop, ..., 0),
    /// uishopdialog.cpp:884-886) and then runs alignTopButtons (bAlignTop, :908-910) before UpdateMoney. A GuideRows table gives the
    /// "ShopDialog" row to both data sets (the GMS2 table has its own); feature 0x5f off hides the button; the other shop types never bind.</summary>
    [Test]
    [GameData]
    public void ThePssbShopBindsTheWebGuideButtonAndAlignsTheTopButtons()
    {
        Packs();
        var pages = new List<string>();
        UiModel Model(bool feature)
        {
            var m = NewModel(GuideRows.Over(new GameTables(Packs(), "en"), "ShopDialog"));
            m.FeatureEnabledByName = null;   // the model's own feature set decides
            if (feature) m.Features.Add(UiController.WebGuideFeature);
            m.OpenWebPage = pages.Add;
            return m;
        }
        var (off, offC) = Load(Model(false), shopType: 3);
        Assert.That(Rt.ToBoolean(off.Get(off.Child("m_webGuideButton", offC.Dialog), "visible")), Is.False, "feature off: hidden");
        var calls = new List<string>();
        var (h, c) = Load(Model(true), shopType: 3, beforeLoad: x => x.Invoked += (_, m, _) => calls.Add(m));
        Assert.That(calls.Count(m => m == "alignTopButtons"), Is.EqualTo(1), "alignTopButtons runs once, after the bind");
        Assert.That(calls.LastIndexOf("addEventListener"), Is.LessThan(calls.IndexOf("alignTopButtons")), "after BindWebGuideButton's click bind");
        var button = h.Child("m_webGuideButton", c.Dialog);
        Assert.That(button, Is.Not.Null, "the pssb shop movie has the button");
        Assert.That(Rt.ToBoolean(h.Get(button, "visible")), Is.True, "feature on + row: shown");
        h.Invoke(button, "dispatchEvent", h.RT.Construct(h.RT.GetClass("scaleform.clik.events.ButtonEvent"), new object[] { "buttonClick" }));
        Assert.That(pages, Is.EqualTo(new[] { GuideRows.Url("ShopDialog") }), "the click opens the row's page");

        calls.Clear();
        var (plain, plainC) = Load(Model(true), shopType: 0, beforeLoad: x => x.Invoked += (_, m, _) => calls.Add(m));
        Assert.That(calls, Does.Not.Contain("alignTopButtons"), "only the pssb shop aligns");
        if (plain.Child("m_webGuideButton", plainC.Dialog) is { } hidden)
            Assert.That(Rt.ToBoolean(plain.Get(hidden, "visible")), Is.False, "the plain shop does not bind it");

        // the data's own table: the GMS2 one has a ShopDialog row (its page opens), the KMS one none (hidden)
        var real = NewModel(); real.FeatureEnabledByName = null; real.Features.Add(UiController.WebGuideFeature); real.OpenWebPage = pages.Add;
        string url = real.Tables.WebGuides.Find("ShopDialog");
        TestContext.Out.WriteLine($"{DataSets.Name}: ShopDialog row {url ?? "none"}");
        pages.Clear();
        var (rh, rc) = Load(real, shopType: 3);
        var rb = rh.Child("m_webGuideButton", rc.Dialog);
        Assert.That(Rt.ToBoolean(rh.Get(rb, "visible")), Is.EqualTo(url != null), "the data's row decides");
        if (url == null) return;
        rh.Invoke(rb, "dispatchEvent", rh.RT.Construct(rh.RT.GetClass("scaleform.clik.events.ButtonEvent"), new object[] { "buttonClick" }));
        Assert.That(pages, Is.EqualTo(new[] { url }));
    }

    /// <summary>The gacha coin shop (ShopType 4, UIShopDialogGacha) opened with the NotImplementedException of its title; every shop
    /// id of the gacha box table (both data sets, the gate runs the suite on each) opens with no error, its title carries the coin's
    /// name and the movie shows the coin count with the payment icon tag (uishopdialog.cpp:843-869).</summary>
    [Test]
    [GameData]
    public void EveryGachaCoinShopOpensWithItsTitleAndCoinCount()
    {
        Packs();
        // one set of tables for every shop's window (nothing here changes them), a new model per shop
        var tables = new GameTables(Packs(), "en");
        var table = tables.GachaBoxes;
        var ids = table.ShopIds();
        Assert.That(ids, Is.Not.Empty, "the data has gacha coin shops");
        foreach (int shopId in ids)
        {
            var model = NewModel(tables);
            int coin = model.Tables.GachaBoxes.CoinItemIdByShopId(shopId);
            Assert.That(coin, Is.Not.Zero, $"shop {shopId} has a coin item");
            var (h, c) = LoadGacha(model, shopId, id => id == coin ? 70 : 0);
            Assert.That(c.IsClosed, Is.False, $"shop {shopId} stays open");
            string name = model.Tables.ItemName(coin) ?? "";
            Assert.That(c.ShopTitleText(), Does.Contain(name), $"shop {shopId}: the title names the coin");
            Assert.That(c.ShopTitleText().Length, Is.GreaterThan(name.Length), $"shop {shopId}: the title is s_title_gacha_shop with the coin");
            var amount = c.GachaCoinAmount();
            Assert.That(amount, Does.Contain("70"), $"shop {shopId}: the coin count");
            int tag = model.Tables.GachaBoxes.PaymentIconTagByShopId(shopId);
            if (tag != 0) Assert.That(amount, Does.Contain(tag.ToString()), $"shop {shopId}: the payment icon tag");
            // what the movie shows: the plain count for the movie that takes an int (its icon is the gachaUIType clip), else the markup
            string shown = CoinText(h, c);
            if (TakesPlainCount(h, c)) Assert.That(shown.Trim(), Is.EqualTo("70"), $"shop {shopId}: the movie shows the count, not markup");
            else Assert.That(shown, Does.Contain("70").And.Not.Contain("<"), $"shop {shopId}: the movie shows the count");
        }
    }

    /// <summary>A shop packet ends in UpdateGachaCoin (@0x141afbd10, uishopdialog.cpp:2120): the movie's coin count follows the
    /// bag. The closed-inventory placement of a coin shop leaves the dialog where it is (vfunc_66 :626-657).</summary>
    [Test]
    [GameData]
    public void TheGachaShopCoinCountFollowsTheBagAfterAShopPacket()
    {
        Packs();
        var model = NewModel();
        int shopId = model.Tables.GachaBoxes.ShopIds().First();
        int coin = model.Tables.GachaBoxes.CoinItemIdByShopId(shopId);
        long owned = 70;
        var (h, c) = LoadGacha(model, shopId, id => id == coin ? owned : 0);
        string at70 = c.GachaCoinAmount();
        Assert.That(ShownTexts(h.Entity as AsDisplayObject), Has.Some.Contains("70"));
        Assert.That(CoinText(h, c), Does.Contain("70"));
        owned = 3;
        c.OnShopPacket(ShopPacket.Read(new Maple2.PacketLib.Tools.ByteReader(ShopPacket.WriteProductUpdate(1, 1))));
        for (int i = 0; i < 3; i++) h.Player.Tick();
        Assert.That(c.GachaCoinAmount(), Is.Not.EqualTo(at70));
        // the text the movie shows after the packet (gachaCoinAmount's own parameter type decides what it takes: a string sent to the
        // int movie shows NaN as 0)
        string after = CoinText(h, c);
        if (TakesPlainCount(h, c)) Assert.That(after.Trim(), Is.EqualTo("3"));
        else Assert.That(after, Does.Contain("3").And.Not.Contain("70"));
        Assert.That(h.RT.Errors, Is.Empty);
        // owned is read as unsigned (FUN_140a5f180 result): a count of 0 shows 0
        owned = 0;
        Assert.That(c.GachaCoinAmount(), Does.Contain("0"));
        c.OnShopPacket(ShopPacket.Read(new Maple2.PacketLib.Tools.ByteReader(ShopPacket.WriteProductUpdate(1, 1))));
        for (int i = 0; i < 3; i++) h.Player.Tick();
        Assert.That(CoinText(h, c), Does.Contain("0").And.Not.Contain("3"));

        int placed = 0;
        c.InventoryWindowPos += _ => placed++;
        c.PlaceBesideInventory(null, false);
        Assert.That(placed, Is.Zero, "a coin shop with the inventory closed sends no window position");
    }

    /// <summary>A dismantle result (CItemBreakManager::ForwardPacketToDialog, itembreakmanager.cpp:360) runs UpdateGachaCoin on the open
    /// shop: the coin the break paid out shows in the movie without a shop packet. Only the type 1 result does; the donation dialog's
    /// (type 2) does not, and a shop that stopped following is not touched.</summary>
    [Test]
    [GameData]
    public void ADismantleResultRefreshesTheOpenGachaShopsCoinCount()
    {
        Packs();
        var model = NewModel();
        int shopId = model.Tables.GachaBoxes.ShopIds().First();
        int coin = model.Tables.GachaBoxes.CoinItemIdByShopId(shopId);
        long owned = 70;
        var (h, c) = LoadGacha(model, shopId, id => id == coin ? owned : 0);
        var mgr = new Ms2.Ui.Items.ItemBreakManager { Send = _ => { }, DialogOpen = true };
        mgr.SendMode0(1);
        Assert.That(CoinText(h, c), Does.Contain("70"));
        var unfollow = c.FollowItemBreak(mgr);

        // the bag took the break's coins before the packet (the server's inventory update), the packet refreshes the movie
        owned = 75;
        mgr.OnPacket(new ItemDismantlePacket(3) { Type = 1, Rewards = new[] { new DismantleReward(coin, 5) } });
        for (int i = 0; i < 3; i++) h.Player.Tick();
        Assert.That(CoinText(h, c), Does.Contain("75").And.Not.Contain("70"), "the type 1 result refreshes the coin count");
        Assert.That(h.RT.Errors, Is.Empty);

        // a result for the other type (the donation dialog, vfunc_84 reads nothing, no shop call) leaves it alone
        mgr.SendMode0(2);
        owned = 99;
        mgr.OnPacket(new ItemDismantlePacket(3) { Type = 2 });
        for (int i = 0; i < 3; i++) h.Player.Tick();
        Assert.That(CoinText(h, c), Does.Contain("75"), "the donation result does not refresh the shop");

        // a shop that has unloaded no longer follows (the client finds the dialog only while it exists)
        mgr.SendMode0(1);
        unfollow();
        mgr.OnPacket(new ItemDismantlePacket(3) { Type = 1, Rewards = new[] { new DismantleReward(coin, 24) } });
        for (int i = 0; i < 3; i++) h.Player.Tick();
        Assert.That(CoinText(h, c), Does.Contain("75"), "an unloaded shop is not refreshed");
    }

    /// <summary>The refresh goes to whatever shop is open and UpdateGachaCoin returns for a shop that is not a gacha shop: nothing is sent.</summary>
    [Test]
    [GameData]
    public void ADismantleResultLeavesAPlainShopAlone()
    {
        Packs();
        var (h, c) = Load(NewModel());
        var mgr = new Ms2.Ui.Items.ItemBreakManager { Send = _ => { }, DialogOpen = true };
        mgr.SendMode0(1);
        c.FollowItemBreak(mgr);
        mgr.OnPacket(new ItemDismantlePacket(3) { Type = 1, Rewards = Array.Empty<DismantleReward>() });
        for (int i = 0; i < 3; i++) h.Player.Tick();
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheShopOpensWhereItsSettingsFilePlacedIt()
    {
        // UIShopDialog::vfunc_52 returns 1 (its drag bar is inside m_dialog), so vfunc_54 reads the saved transform and
        // vfunc_43 keeps the dialog there instead of re-running the proxy's alignment
        var (plain, _) = Load(NewModel());
        double alignedY = Rt.ToNumber(plain.Get(plain.Entity, "y"));
        var folder = new MemoryFolder();
        folder.Files["ShopDialog.xml"] = "<ShopDialog>\n\t<transform editAlign=\"0\" x=\"224\" y=\"145.45\" rateX=\"0.122093\" rateY=\"0.14094\" />\n</ShopDialog>";
        var (h, _) = Load(NewModel(), folder);
        for (int i = 0; i < 30; i++) h.Player.Tick();
        double x = Rt.ToNumber(h.Get(h.Entity, "x")), y = Rt.ToNumber(h.Get(h.Entity, "y"));
        Assert.That(x, Is.EqualTo(0.122093 * 1280).Within(0.05));
        Assert.That(y, Is.EqualTo(0.14094 * 720).Within(0.05));
        Assert.That(y, Is.Not.EqualTo(alignedY).Within(1));
    }

    /// <summary>
    /// UIShopDialog shares one ShopDialog.xml across all five shop movie variants (GetTypeName "ShopDialog", uishopdialog.cpp:606).
    /// When a normal shop (type 0, height ~641..691) saved y ~ 171..196 at 1280x720 (stage 1837x1034), a gacha shop (type 4,
    /// UIShopDialogGacha, m_panel bottom 988, pose bar m_actionList y 817..869, buttons y 877) must re-align through
    /// ShopDialogProxy.alignment() instead of clipping the pose bar and buttons off the bottom at 1280x720 or 1920x1080.
    /// A saved position where the gacha panel still fits stays kept.
    /// </summary>
    [Test]
    [GameData]
    public void TallerShopVariantsRealignInsteadOfClippingOffTheBottomOfTheStage()
    {
        Packs();
        var model = NewModel();
        int gachaShopId = model.Tables.GachaBoxes.ShopIds().First();
        const string savedNormalShop = "<ShopDialog>\n\t<transform editAlign=\"0\" x=\"223\" y=\"171.5\" rateX=\"0.121548\" rateY=\"0.166182\" />\n</ShopDialog>";

        (UiHost Host, ShopController Ctrl) OpenAt(int shopType, int shopId, double stageW, double stageH, string xml)
        {
            var c = new ShopController { Categories = new ShopCategoryTable(Packs()), Npcs = new Ms2.Formats.World.NpcTable(Packs()) };
            var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
            p.StageW = stageW; p.StageH = stageH;
            p.Translate = k => k.TrimStart('$');
            MemoryFolder folder = null;
            if (xml != null) { folder = new MemoryFolder(); folder.Files["ShopDialog.xml"] = xml; }
            var h = new UiHost(p, c, model) { Folder = folder };
            c.ReadShopInfo(new ShopInfo { NpcId = 0, ShopId = shopId, ShopType = shopType, ProductCount = 0, TabShopId = 5, Icon = "" });
            Assert.That(h.Load(), Is.True, $"type {shopType}: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 60; i++) p.Tick();
            Assert.That(rt.Errors, Is.Empty, $"type {shopType}: " + string.Join("; ", rt.Errors));
            return (h, c);
        }

        // Gacha shop (type 4) at 1280x720 (stage 1837x1034) and 1920x1080 (stage 1922x1082): matches fresh alignment,
        // pose bar (m_actionList), outfit buttons (m_unequipAll) and m_panel bottom all inside the stage.
        foreach (var (sw, sh, label) in new[] { (1837.0, 1034.0, "1280x720"), (1922.0, 1082.0, "1920x1080") })
        {
            var (freshH, freshC) = OpenAt(4, gachaShopId, sw, sh, null);
            var (savedH, savedC) = OpenAt(4, gachaShopId, sw, sh, savedNormalShop);
            Assert.That(savedC.OpenPosition().Y, Is.EqualTo(freshC.OpenPosition().Y).Within(0.5), $"{label}: gacha re-aligns to centered y");
            var act = (Ms2.Avm2.Flash.AsDisplayObject)savedH.Get(savedC.ShopView, "m_actionList");
            var uneq = (Ms2.Avm2.Flash.AsDisplayObject)savedH.Get(savedC.ShopView, "m_unequipAll");
            var panel = (Ms2.Avm2.Flash.AsDisplayObject)savedH.Get(savedC.ShopView, "m_panel");
            var actR = act.GetBounds(null);
            var uneqR = uneq.GetBounds(null);
            var panelR = panel.GetBounds(null);
            Assert.That(actR.Y + actR.H, Is.LessThanOrEqualTo(sh), $"{label}: pose bar bottom inside stage");
            Assert.That(uneqR.Y + uneqR.H, Is.LessThanOrEqualTo(sh), $"{label}: outfit buttons inside stage");
            Assert.That(panelR.Y + panelR.H, Is.LessThanOrEqualTo(sh), $"{label}: gacha panel bottom inside stage");
            _ = freshH;
        }

        // A saved position where UIShopDialogGacha DOES fit (y = 10 -> bottom 998 <= 1034) is kept.
        var (_, keptC) = OpenAt(4, gachaShopId, 1837, 1034,
            "<ShopDialog>\n\t<transform editAlign=\"1\" x=\"100\" y=\"10\" rateX=\"0.054437\" rateY=\"0.009671\" />\n</ShopDialog>");
        Assert.That(keptC.OpenPosition().Y, Is.EqualTo(0.009671 * 1034).Within(0.5), "a fitting saved position is kept");

        // Whole-list sweep across all 5 shop types (0..4) at 1280x720 with the saved normal-shop transform (y ~ 171.8):
        // UIShopDialogWander (m_panel y -116, h 910 -> bottom 794), Star (bottom 772) and PSSB (y -144, h 939 -> bottom 795)
        // all fit at y ~ 171.8 and keep the saved y; only UIShopDialogGacha (m_panel y 0, bottom 988 -> 1159.8 > 1034) overflows
        // and re-aligns. At a lower saved y (260 -> bottom 1054/1055 > 1034), Wander and PSSB also re-align.
        foreach (int shopType in new[] { 0, 1, 2, 3, 4 })
        {
            int sid = shopType == 4 ? gachaShopId : 106;
            var (h, c) = OpenAt(shopType, sid, 1837, 1034, savedNormalShop);
            if (shopType == 4)
            {
                var panel = (Ms2.Avm2.Flash.AsDisplayObject)h.Get(c.ShopView, "m_panel");
                var pr = panel.GetBounds(null);
                Assert.That(pr.Y + pr.H, Is.LessThanOrEqualTo(1034), "type 4 re-aligned inside stage height");
                // taller than the stage: the alignment centres it at a negative y, which is lifted to the stage top (the title bar stays reachable)
                Assert.That(c.OpenPosition().Y, Is.EqualTo(0).Within(0.5), "type 4 top lifted to the stage top");
            }
            else
            {
                Assert.That(c.OpenPosition().Y, Is.EqualTo(0.166182 * 1034).Within(0.5), $"type {shopType} fits and keeps saved y");
            }
        }
        const string lowSavedShop = "<ShopDialog>\n\t<transform editAlign=\"1\" x=\"223\" y=\"260\" rateX=\"0.121548\" rateY=\"0.251938\" />\n</ShopDialog>";
        foreach (int shopType in new[] { 1, 3 })
        {
            var (h, c) = OpenAt(shopType, 106, 1837, 1034, lowSavedShop);
            var panel = (Ms2.Avm2.Flash.AsDisplayObject)h.Get(c.ShopView, "m_panel");
            var pr = panel.GetBounds(null);
            Assert.That(pr.Y + pr.H, Is.LessThanOrEqualTo(1034), $"type {shopType} re-aligned when saved y pushes bottom past stage");
            Assert.That(c.OpenPosition().Y, Is.LessThan(200), $"type {shopType} moved up from saved y 260");
        }
    }

    [Test]
    [GameData]
    public void TheCategoryTableNestsTheEquipmentTabs()
    {
        var t = new ShopCategoryTable(Packs()).GetTabs(5);
        Assert.That(t, Is.Not.Null.And.Not.Empty);
        var all = t[0];
        // the parent tab's category grows by its sub tabs' (LoadTabs)
        Assert.That(all.SubTabs.Count, Is.GreaterThanOrEqualTo(2));
        Assert.That(all.SubTabs.Select(s => s.NameId).Take(2), Is.EqualTo(new[] { 2017, 2018 }));
        foreach (var s in all.SubTabs.Where(s => s.Category.Length > 0))
            Assert.That(all.Category.Split(','), Is.SupersetOf(s.Category.Split(',')));
    }

    [Test]
    public void IsCategoryInListMatchesWholeTokensIgnoringCase()
    {
        Assert.That(ShopController.IsCategoryInList("cp", "OP,CL,CP"), Is.True);
        Assert.That(ShopController.IsCategoryInList("C", "OP,CL,CP"), Is.False);
        Assert.That(ShopController.IsCategoryInList("CP", ""), Is.False);
    }

    [Test]
    [GameData]
    public void ProductsFillTheTabsAndTheFirstCategoryIsListed()
    {
        Packs();
        var (h, c) = Load(NewModel());
        var rows = c.Tabs(0);
        Assert.That(rows.Count, Is.GreaterThanOrEqualTo(3));
        Assert.That((rows[0].Depth, rows[0].Products.Count), Is.EqualTo((0, 3)), "the top tab takes every product");
        var weapons = rows.First(r => r.Tab.NameId == 2017);
        var armor = rows.First(r => r.Tab.NameId == 2018);
        Assert.That((weapons.Depth, weapons.Products.Select(p => p.Record.Serial)), Is.EqualTo((1, new[] { 91 })));
        Assert.That((armor.Depth, armor.Products.Select(p => p.Record.Serial)), Is.EqualTo((1, new[] { 1, 16 })));
        // the category list selects its first row, which calls OnChangeCategory(0) and builds the list
        Assert.That(c.Category, Is.EqualTo(0));
        var list = h.Get(c.ShopView, "m_list");
        var dp = h.Get(list, "dataProvider");
        Assert.That(Rt.ToNumber(h.Get(dp, "length")), Is.EqualTo(3));
        // the discounted product carries its original price and the percent off (100 - 1990 * 100 / 2400 = 18)
        object weapon = null;
        for (int i = 0; i < 3; i++) { var r = h.Get(dp, i.ToString()); if (Rt.ToNumber(h.Get(r, "serialID")) == 91) weapon = r; }
        Assert.That(weapon, Is.Not.Null);
        Assert.That(Rt.ToNumber(h.Get(weapon, "price")), Is.EqualTo(2400));
        Assert.That(Rt.ToString(h.Get(weapon, "priceText")), Is.EqualTo("2,400"));
        Assert.That(Rt.ToString(h.Get(weapon, "bgSaleText")), Does.Contain("18"));
        Assert.That(Rt.ToString(h.Get(weapon, "salePriceText")), Does.Contain("export_common_icon_meso_h21"));
        Assert.That(Rt.ToString(h.Get(weapon, "label")), Does.StartWith("<FONT color='#"));
        Assert.That(Rt.ToString(h.Get(weapon, "bgFrame")), Is.EqualTo("normal"));
    }

    // the root's own attributes (GetFirstChildElement of the document); a child element's are not read
    const string SpringXml = "<ms2 giveItemID=\"30000001\" normalPercent=\"1000\" specialPercent=\"2500\"/>";

    static GameEventMessage ShopEventMessage(byte kind, params object[] contexts) =>
        new(kind, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false) { EventContexts = contexts };

    static GameEventMessage ShopEventEnd(params int[] ids) => new(2, Array.Empty<ShutdownInteractObjectEvent>(), ids, false);

    /// <summary>CNpcShopGivePointContextBase::Create (@0x140402150, gameeventcontext.cpp:1551) builds type 1 only, from its xml's
    /// root; CNSpring::GetGivePoint (@0x1404020b0, :1536) gives points for currencies 4 and 9 only, a priced product only, the
    /// special percent for label 3, rounded up.</summary>
    [Test]
    public void TheGivePointContextFollowsTheClientMaths()
    {
        var c = NpcShopGivePoint.Create(1, SpringXml);
        Assert.That(c, Is.EqualTo(new NpcShopGivePoint(1, 30000001, 1000, 2500)));
        Assert.That(NpcShopGivePoint.Create(2, SpringXml), Is.Null, "only the CN spring type is built");
        Assert.That(NpcShopGivePoint.Create(1, "<ms2"), Is.Null, "an xml that does not load");
        Assert.That(NpcShopGivePoint.Create(1, ""), Is.Null);
        Assert.That(NpcShopGivePoint.Create(1, "<ms2><x giveItemID=\"1\"/></ms2>"), Is.EqualTo(new NpcShopGivePoint(1, 0, 0, 0)),
            "missing root attributes stay 0");
        Assert.That(NpcShopGivePoint.Points(c, 1830, 4, 3), Is.EqualTo(458), "ceil(1830 * 2500 / 10000)");
        Assert.That(NpcShopGivePoint.Points(c, 1830, 9, 0), Is.EqualTo(183));
        Assert.That(NpcShopGivePoint.Points(c, 1831, 4, 0), Is.EqualTo(184), "rounded up");
        Assert.That(NpcShopGivePoint.Points(c, 0, 4, 3), Is.Zero, "a free product earns nothing");
        Assert.That(NpcShopGivePoint.Points(c, 1830, 0, 3), Is.Zero, "a meso product earns nothing");
        Assert.That(NpcShopGivePoint.Points(c, 1830, 1, 3), Is.Zero);
        Assert.That(NpcShopGivePoint.Points(null, 1830, 4, 3), Is.Zero, "no event, no points");
        Assert.That(NpcShopGivePoint.Points(c with { Type = 2 }, 1830, 4, 3), Is.Zero);
    }

    /// <summary>The event values keep one slot per shop: OnStart sets it (a later event replaces it), the end removes the shop's
    /// slot (gameevent.cpp:5340-5435); an event whose context is not built sets nothing.</summary>
    [Test]
    public void NpcShopEventValuesFollowTheEventsOfEachShop()
    {
        var v = new NpcShopEventValues();
        v.Apply(ShopEventMessage(0, new NpcShopGivePointEvent(31, 106, 1, SpringXml), new NpcShopGivePointEvent(33, 107, 2, SpringXml),
            new NpcShopResetPriceSaleEvent(32, 106, 2500)));
        Assert.That(v.GivePoint(106)?.GiveItemId, Is.EqualTo(30000001));
        Assert.That(v.GivePoint(107), Is.Null, "type 2 builds no context");
        Assert.That(v.ResetPriceSale(106), Is.EqualTo(2500u));
        Assert.That(v.ResetPriceSale(107), Is.Zero);
        v.Apply(ShopEventEnd(31, 32));
        Assert.That(v.GivePoint(106), Is.Null);
        Assert.That(v.ResetPriceSale(106), Is.Zero);
        v.Apply(ShopEventMessage(1, new NpcShopResetPriceSaleEvent(34, 106, 1000)));
        v.Clear();
        Assert.That(v.ResetPriceSale(106), Is.Zero, "a session reset ends every event");
    }

    /// <summary>CGameEventValueNpcShopTalk (gameeventvalue.cpp:1204-1265): OnStart sets the shop's text id (gameevent.cpp:5304),
    /// a later one replaces it, the end removes it, and a session reset clears them all.</summary>
    [Test]
    public void NpcShopTalkValuesFollowTheEventsOfEachShop()
    {
        var v = new NpcShopEventValues();
        v.Apply(ShopEventMessage(0, new NpcShopTalkEvent(41, 106, 72), new NpcShopTalkEvent(42, 107, 73)));
        Assert.That(v.Talk(106), Is.EqualTo(72u));
        Assert.That(v.Talk(107), Is.EqualTo(73u));
        Assert.That(v.Talk(108), Is.Zero);
        v.Apply(ShopEventMessage(1, new NpcShopTalkEvent(43, 106, 76)));
        Assert.That(v.Talk(106), Is.EqualTo(76u), "a later event replaces the text");
        v.Apply(ShopEventEnd(43));
        Assert.That(v.Talk(106), Is.Zero);
        Assert.That(v.Talk(107), Is.EqualTo(73u), "another shop keeps its text");
        v.Clear();
        Assert.That(v.Talk(107), Is.Zero, "a session reset ends every event");
    }

    /// <summary>A type 1 shop binds its npc picture's text field (uishopdialog.cpp:874-881) and shows GetTalk (:3240): the
    /// welcome without an event, the event's StringBoardText while one runs; GameEventChanged (:3340) sets it again on an
    /// NpcShopTalk added or removed. Other shop types bind no talk and ignore the event.</summary>
    [Test]
    [GameData]
    public void ATypeOneShopShowsItsTalkAndFollowsTheTalkEvent()
    {
        Packs();
        var model = NewModel();
        string welcome = model.Tables.Common("s_shop_npc_talk_welcome");
        // the board table's rows are locale and feature gated (each data set shows a few): the first one this data shows
        int boardId = Enumerable.Range(1, 400).FirstOrDefault(i => model.Tables.StringBoardText(i).Length > 0);
        string board = model.Tables.StringBoardText(boardId);
        Assert.That(welcome, Is.Not.Null.And.Not.Empty, "the welcome is in the string table");
        Assert.That(boardId, Is.Not.Zero, "the board string table has a row this data shows");
        var events = new NpcShopEventValues();
        var (_, c) = Load(model, shopType: 1, events: events);
        Assert.That(c.Talk, Is.InstanceOf<AsTextField>(), "the npc picture's text field is bound");
        Assert.That(((AsTextField)c.Talk).Text, Does.Contain(StripTags(welcome)));

        events.Apply(ShopEventMessage(0, new NpcShopTalkEvent(41, 106, boardId)));
        c.GameEventChanged(41, "npcshoptalk", 0);
        Assert.That(((AsTextField)c.Talk).Text, Does.Contain(StripTags(board)), "the event's text");

        events.Apply(ShopEventEnd(41));
        c.GameEventChanged(41, "NpcShopTalk", 2);
        Assert.That(((AsTextField)c.Talk).Text, Does.Contain(StripTags(board)), "an update sets nothing");
        c.GameEventChanged(41, "NpcShopTalk", 1);
        Assert.That(((AsTextField)c.Talk).Text, Does.Contain(StripTags(welcome)), "the event ended: the welcome again");

        var (_, other) = Load(NewModel(), events: events);
        Assert.That(other.Talk, Is.Null, "a type 0 shop binds no talk");
        other.GameEventChanged(41, "NpcShopTalk", 0);
        Assert.That(other.Talk, Is.Null);
    }

    static string StripTags(string s) => System.Text.RegularExpressions.Regex.Replace(s ?? "", "<[^>]*>", "").Trim();

    static object Row(UiHost h, ShopController c, int serial)
    {
        var dp = h.Get(h.Get(c.ShopView, "m_list"), "dataProvider");
        int n = (int)Rt.ToNumber(h.Get(dp, "length"));
        for (int i = 0; i < n; i++) { var r = h.Get(dp, i.ToString()); if (Rt.ToNumber(h.Get(r, "serialID")) == serial) return r; }
        return null;
    }

    /// <summary>UIShopDialog::SetProductPoints (@0x141b02260, uishopdialog.cpp:3069) and SetProductBackground (@0x141b02450, :3088):
    /// while the shop's give-point event runs, a product paid in currency 4 or 9 shows givePointText (s_shop_text_give_point with
    /// the points and the point item's icon) and a label 3 product the cn_spring frame; a meso product shows no text, and once
    /// the event ends every row is back to its plain frame.</summary>
    [Test]
    [GameData]
    public void TheGivePointEventAddsThePointTextAndTheSpringFrame()
    {
        Packs();
        var model = NewModel();
        string format = model.Tables.Common("s_shop_text_give_point");
        Assert.That(format, Is.Not.Null.And.Not.Empty, "the give point text is in the string table");
        var events = new NpcShopEventValues();
        events.Apply(ShopEventMessage(1, new NpcShopGivePointEvent(31, 106, 1, SpringXml)));
        var products = Products();
        products[0] = products[0] with { Currency = 4, Label = 3 };
        products[1] = products[1] with { Currency = 9 };
        var (h, c) = Load(model, products: products, events: events);
        var special = Row(h, c, 1);
        var normal = Row(h, c, 16);
        var meso = Row(h, c, 91);
        Assert.That(special, Is.Not.Null);
        Assert.That(Rt.ToString(h.Get(special, "givePointText")),
            Is.EqualTo(Ms2.Quest.ClientFormat.Format(format, 458L, "export_common_icon_item_30000001")));
        Assert.That(Rt.ToString(h.Get(special, "givePointText")), Does.Contain("458"));
        Assert.That(Rt.ToString(h.Get(special, "bgFrame")), Is.EqualTo("cn_spring"));
        Assert.That(Rt.ToString(h.Get(normal, "givePointText")), Is.EqualTo(Ms2.Quest.ClientFormat.Format(format, 236L, "export_common_icon_item_30000001")));
        Assert.That(Rt.ToString(h.Get(normal, "bgFrame")), Is.EqualTo("normal"));
        Assert.That(h.Get(meso, "givePointText"), Is.Null.Or.EqualTo(Undefined.Value), "a meso product earns no points");

        events.Apply(ShopEventEnd(31));
        c.RefreshItems("");
        special = Row(h, c, 1);
        Assert.That(h.Get(special, "givePointText"), Is.Null.Or.EqualTo(Undefined.Value));
        Assert.That(Rt.ToString(h.Get(special, "bgFrame")), Is.EqualTo("normal"));
    }

    /// <summary>UIShopDialog::UpdateMoney (@0x141b03800, uishopdialog.cpp:3309) takes the shop's reset-price sale off the reset
    /// price; GameEventChanged (@0x141b039a0, :3340) marks it dirty on an NpcShopResetPriceSale added or removed (not updated),
    /// and vfunc_72 (:726) refreshes it after the reset check, which returns first while the server time is 0.</summary>
    [Test]
    [GameData]
    public void TheResetPriceSaleRefreshesTheResetPriceOnTheNextFrame()
    {
        Packs();
        var events = new NpcShopEventValues();
        var (_, c) = Load(NewModel(), events: events);
        var sent = new List<IOutPacket>();
        c.Send = sent.Add;
        long now = 0;
        c.ServerTime = () => now;
        c.ReadShopInfo(Header() with { ResetTime = 5_000 });

        events.Apply(ShopEventMessage(1, new NpcShopResetPriceSaleEvent(32, 106, 2500)));
        c.GameEventChanged(32, "NpcShopResetPriceSale", 2);
        now = 1_000;
        c.Process();
        c.ResetList();
        Assert.That(sent, Is.EqualTo(new[] { new ShopResetListRequest(1000) }), "an update marks nothing");

        sent.Clear();
        now = 0;
        c.GameEventChanged(32, "npcshopresetpricesale", 0);
        c.Process();
        c.ResetList();
        Assert.That(sent, Is.EqualTo(new[] { new ShopResetListRequest(1000) }), "no server time: the frame returns before the refresh");

        sent.Clear();
        now = 1_000;
        c.Process();
        c.ResetList();
        Assert.That(sent, Is.EqualTo(new[] { new ShopResetListRequest(750) }), "1000 with 25% off");

        sent.Clear();
        events.Apply(ShopEventEnd(32));
        c.GameEventChanged(32, "NpcShopResetPriceSale", 1);
        c.Process();
        c.ResetList();
        Assert.That(sent, Is.EqualTo(new[] { new ShopResetListRequest(1000) }), "the sale ended");
    }

    [Test]
    [GameData]
    public void StarShopItemsListBeforeTheShopsOwnAndAreFoundBySerial()
    {
        Packs();
        var model = NewModel();
        var (h, c) = Load(model);
        var bundle = new PremiumProduct
        {
            Id = 7001, Type = 1, ItemId = 11300001, Grade = 2, Currency = 1, Price = 1000, SalePrice = 800, SaleTag = 3, ItemCount = 5,
            BuyLimit = 1, BuyLimitMax = 2, BuyCount = 2,
        };
        var plain = new PremiumProduct { Id = 7002, Type = 2, ItemId = 11400003, Grade = 1, Currency = 0, Price = 500, SalePrice = 500, SaleTag = 0 };
        var items = new[] { new ShopMeratItem { Product = bundle, DisplayOrder = 4 }, new ShopMeratItem { Product = plain, DisplayOrder = 9 } };

        // the start clears the list (ReadMeratStart), the items append, RefreshPremium lists group 0 again
        c.ReadMeratStart(2);
        c.ReadMeratItems(items);
        Assert.That(c.FindMeratItem(7001)?.DisplayOrder, Is.EqualTo(4));
        Assert.That(c.FindMeratItem(7003), Is.Null);
        c.RefreshPremium();
        var dp = h.Get(h.Get(c.ShopView, "m_list"), "dataProvider");
        Assert.That(Rt.ToNumber(h.Get(dp, "length")), Is.EqualTo(5), "two star items, then the three products");
        var first = h.Get(dp, "0");
        Assert.That(Rt.ToNumber(h.Get(first, "serialID")), Is.EqualTo(7001));
        Assert.That(h.Get(first, "meratItem"), Is.EqualTo(true));
        Assert.That(Rt.ToNumber(h.Get(first, "productType")), Is.EqualTo(1));
        Assert.That(Rt.ToNumber(h.Get(first, "displayOrder")), Is.EqualTo(4));
        Assert.That(Rt.ToNumber(h.Get(first, "salePrice")), Is.EqualTo(800));
        Assert.That(Rt.ToNumber(h.Get(first, "price")), Is.EqualTo(1000));
        Assert.That(Rt.ToString(h.Get(first, "bgSaleText")), Does.Contain("20"));
        Assert.That(Rt.ToString(h.Get(first, "salePriceText")), Does.Contain("export_common_icon_merat"));
        Assert.That(h.Get(first, "soldOut"), Is.EqualTo(true), "the buy limit is reached");
        Assert.That(Rt.ToNumber(h.Get(first, "saleTag")), Is.EqualTo(3));
        var second = h.Get(dp, "1");
        Assert.That(Rt.ToNumber(h.Get(second, "serialID")), Is.EqualTo(7002));
        Assert.That(Rt.ToString(h.Get(second, "salePriceText")), Does.Contain("export_common_icon_meso_h21"));
        Assert.That(h.Get(second, "soldOut"), Is.EqualTo(false));
        Assert.That(Rt.ToNumber(h.Get(second, "price")), Is.NaN, "no price when the sale price is the price");
        Assert.That(Rt.ToNumber(h.Get(second, "starPoint")), Is.NaN, "no star point event, no member");

        // a new start clears them
        c.ReadMeratStart(0);
        Assert.That(c.FindMeratItem(7001), Is.Null);
    }

    [Test]
    [GameData]
    public void BuyingAStarItemOpensTheBillAndQueuesOnePacketPerRow()
    {
        Packs();
        var model = NewModel();
        model.Player.JobGroup = 20;
        var (h, c) = Load(model);
        var ok = new PremiumProduct { Id = 7101, Type = 1, ItemId = 11400003, Grade = 1, Currency = 1, Price = 500, SalePrice = 400 };
        var full = new PremiumProduct { Id = 7102, Type = 1, ItemId = 11300001, Currency = 1, Price = 100, SalePrice = 100, BuyLimit = 1, BuyLimitMax = 1, BuyCount = 1 };
        c.ReadMeratStart(2);
        c.ReadMeratItems(new[] { new ShopMeratItem { Product = ok, DisplayOrder = 1 }, new ShopMeratItem { Product = full, DisplayOrder = 2 } });
        c.RefreshPremium();
        var notices = new List<string>();
        var sent = new List<MeretMarketBuy>();
        var boxes = new List<(string, string)>();
        c.SystemNotice = notices.Add;
        c.Purchases.Send = b => { sent.Add(b); return true; };
        c.Purchases.ShowResult = (cap, msg, _) => boxes.Add((cap, msg));
        c.Purchases.Text = id => "{0}|{1}|{2}";
        MarketBillParam bill = null;
        c.OpenMarketBill += b => bill = b;

        Assert.That(c.BuyMeratItem(9999), Is.False, "no such star item");
        Assert.That(c.BuyMeratItem(7102), Is.False, "the buy limit is reached: a notice only");
        Assert.That(notices.Count, Is.EqualTo(1));
        Assert.That(bill, Is.Null);

        model.Player.Merats = 0;
        notices.Clear();
        Assert.That(c.BuyMeratItem(7101), Is.False, "too few merat");
        Assert.That(notices.Count, Is.EqualTo(1));

        model.Player.Merats = 1000;
        Assert.That(c.BuyMeratItem(7101), Is.True);
        Assert.That(bill, Is.Not.Null);
        Assert.That((bill.Type, bill.DialogId, bill.SourceKind, bill.ShopId, bill.Rows.Count), Is.EqualTo((3, 0x4e3b, 4, c.Info.ShopId, 1)));
        Assert.That((bill.Rows[0].SerialId, bill.Rows[0].Price, bill.Rows[0].PayType), Is.EqualTo((7101, 400L, 3)));
        // BillTooltip (uishopdialog.cpp:1483): the star item by the row object's serialID
        Assert.That(bill.Tooltip(new object[] { h.Obj(("serialID", 7101)), 0 }, bill)?["itemName"],
            Is.EqualTo(c.GetTooltip(new object[] { "", h.Obj(("serialID", 7101), ("productType", 1)) })["itemName"]));
        Assert.That(bill.Tooltip(new object[] { h.Obj(("serialID", 7199)), 0 }, bill), Is.Null);

        bill.Buy(bill, new Dictionary<int, long>());
        Assert.That(sent.Count, Is.EqualTo(1));
        Assert.That((sent[0].Kind, sent[0].PremiumId, sent[0].Quantity, sent[0].Price, sent[0].PayType, sent[0].Index, sent[0].Total, sent[0].Gift),
            Is.EqualTo((4, 7101, 1, 400L, 3, 0, 1, 0)));
        Assert.That(c.Purchases.Running, Is.True);

        // the answer echoes the packet: the buy count follows it and the box lists the bought product
        c.OnMeretMarket(MeretMarketPacket.Read(new Maple2.PacketLib.Tools.ByteReader(MeretMarketPacket.WriteSucceeded(sent[0], 1, 0, 0, 0))));
        Assert.That(c.FindMeratItem(7101).Product.BuyCount, Is.EqualTo(1));
        Assert.That(c.Purchases.Running, Is.False);
        Assert.That(boxes.Count, Is.EqualTo(1));
    }

    /// <summary>OnBuyFailed (@0x140d5f190, meratmarketman.cpp:2675): the queue takes the answer first (OnPendingPurchaseResult),
    /// then the failure goes on with the echoed buy and the error (RefreshAfterBuyFailure); a bought answer does not.</summary>
    [Test]
    [GameData]
    public void AFailedMeratBuyGoesOnAfterTheQueueTookIt()
    {
        var (c, _, _, bill, sent, _, boxes) = MeratBill();
        var failed = new List<(MeretMarketBuy Buy, int Error, bool Running)>();
        c.BuyFailed = (b, e) => failed.Add((b, e, c.Purchases.Running));
        bill.Buy(bill, new Dictionary<int, long>());
        c.OnMeretMarket(MeretMarketPacket.Read(new Maple2.PacketLib.Tools.ByteReader(MeretMarketPacket.WriteSucceeded(sent[0], 1, 0, 0, 0))));
        Assert.That(failed, Is.Empty, "a bought answer is not a failure");

        Assert.That(c.BuyMeratItem(7201), Is.True);
        bill.Buy(bill, new Dictionary<int, long>());
        c.OnMeretMarket(MeretMarketPacket.Read(new Maple2.PacketLib.Tools.ByteReader(MeretMarketPacket.WriteFailed(sent[1], 0x9d))));
        Assert.That(failed.Count, Is.EqualTo(1));
        Assert.That((failed[0].Buy.PremiumId, failed[0].Buy.ShopId, failed[0].Error, failed[0].Running), Is.EqualTo((7201, c.Info.ShopId, 0x9d, false)),
            "the shop's one row has finished the queue first");
        Assert.That(boxes.Count, Is.EqualTo(2));
    }

    /// <summary>OnBuySucceeded (meratmarketman.cpp:2643-2647): the answer's sold count goes to the home count of a type 6
    /// product and to the sold count of any other, so the next buy of a product the answer sold out is refused by
    /// CanBuyPremiumProduct's sold-out check (:1756) with a notice and no bill or packet.</summary>
    [Test]
    [GameData]
    public void ABoughtAnswersSoldCountMakesTheNextBuySoldOut()
    {
        foreach (int type in new[] { 3, 6 })
        {
            var prem = new PremiumProduct { Id = 7301, Type = type, ItemId = 11400003, Grade = 1, Currency = 1, Price = 500, SalePrice = 400, LimitCount = 2 };
            var (c, _, _, bill, sent, notices, _) = MeratBill(prem);
            bill.Buy(bill, new Dictionary<int, long>());
            Assert.That(sent.Count, Is.EqualTo(1));
            c.OnMeretMarket(MeretMarketPacket.Read(new Maple2.PacketLib.Tools.ByteReader(MeretMarketPacket.WriteSucceeded(sent[0], 1, 2, 0, 0))));
            Assert.That((prem.BuyCount, prem.SoldCount, prem.HomeSoldCount), Is.EqualTo(type == 6 ? (1, 0, 2) : (1, 2, 0)), $"type {type}");
            MarketBillParam again = null;
            c.OpenMarketBill += b => again = b;
            notices.Clear();
            Assert.That(c.BuyMeratItem(7301), Is.False, $"type {type}: sold out after the answer");
            Assert.That((notices.Count, again, sent.Count), Is.EqualTo((1, (MarketBillParam)null, 1)));
        }
    }

    /// <summary>Shop with one star product (Id 7201, price 500, sale 400) and the bill opened for it; the queue's sends are collected.</summary>
    (ShopController c, UiHost h, UiModel model, MarketBillParam bill, List<MeretMarketBuy> sent, List<string> notices, List<(string, string)> boxes)
        MeratBill(PremiumProduct prem = null, Action<ShopController> setup = null, bool opens = true)
    {
        Packs();
        var model = NewModel();
        model.Player.JobGroup = 20;
        var (h, c) = Load(model);
        prem ??= new PremiumProduct { Id = 7201, Type = 2, ItemId = 11400003, Grade = 1, Currency = 1, Price = 500, SalePrice = 400 };
        c.ReadMeratStart(1);
        c.ReadMeratItems(new[] { new ShopMeratItem { Product = prem, DisplayOrder = 1 } });
        c.RefreshPremium();
        var notices = new List<string>();
        var sent = new List<MeretMarketBuy>();
        var boxes = new List<(string, string)>();
        c.SystemNotice = notices.Add;
        c.Purchases.Send = b => { sent.Add(b); return true; };
        c.Purchases.ShowResult = (cap, msg, _) => boxes.Add((cap, msg));
        c.Purchases.Text = id => "{0}|{1}|{2}";
        setup?.Invoke(c);
        model.Player.Merats = 100000;
        MarketBillParam bill = null;
        c.OpenMarketBill += b => bill = b;
        Assert.That(c.BuyMeratItem(prem.Id), Is.EqualTo(opens));
        if (!opens) Assert.That(bill, Is.Null, "a refused click opens no bill");
        return (c, h, model, bill, sent, notices, boxes);
    }

    /// <summary>The star item's bill (uishopdialog.cpp:2510-2527): the gift is offered for a product IsGiftable (@0x1406a1c70) passes, and
    /// the gift callback (FUN_140ebef60, uimeratmarketcommon.cpp:685) queues the giftable rows without the buyer's own checks.</summary>
    [Test]
    [GameData]
    public void AStarItemsBillOffersTheGiftOfAGiftableProductOnly()
    {
        PremiumProduct Star(int giftable, int type = 1, int limit = 0) => new()
        {
            Id = 7401, Type = type, ItemId = 11400003, Grade = 1, Currency = 1, Price = 500, SalePrice = 400, Giftable = giftable, BuyLimit = limit, BuyLimitMax = limit,
        };
        foreach (var (prem, on, gift) in new[] { (Star(1), true, true), (Star(0), true, false), (Star(1, type: 2), true, false), (Star(1, limit: 1), true, false), (Star(1), false, false) })
        {
            var (c, _, _, bill, sent, _, _) = MeratBill(prem, s => s.Model.FeatureEnabledByName = _ => on);
            Assert.That((bill.Gift, bill.Rows[0].EnableGift), Is.EqualTo((gift, gift)), $"giftable {prem.Giftable} type {prem.Type} limit {prem.BuyLimit} features {on}");
            prem.MinLevel = 999;       // the buyer's own level is not the receiver's
            bill.GiftBuy(bill, new Dictionary<int, long>(), "Friend", "hi");
            Assert.That(sent.Count, Is.EqualTo(gift ? 1 : 0));
            if (gift) Assert.That((sent[0].PremiumId, sent[0].Gift), Is.EqualTo((7401, 1)));
            sent.Clear();
            bill.Buy(bill, new Dictionary<int, long>());
            Assert.That(sent, Is.Empty, "a buy still asks for the level");
        }
    }

    /// <summary>FUN_1406a5840 (meratmarketbasketinfo.cpp:2539): the server's shutdown of content 0x34 takes the gift of a premium product away.</summary>
    [Test]
    [GameData]
    public void AShutDownGiftIsNotOffered()
    {
        foreach (var (content, gift) in new[] { (0x34, false), (0x35, true) })
        {
            var prem = new PremiumProduct { Id = 7402, Type = 1, ItemId = 11400003, Grade = 1, Currency = 1, Price = 500, SalePrice = 400, Giftable = 1 };
            var (_, _, _, bill, _, _, _) = MeratBill(prem, s => { s.Model.FeatureEnabledByName = _ => true; s.Model.ContentShutdown = c => c == content; });
            Assert.That((bill.Gift, bill.Rows[0].EnableGift), Is.EqualTo((gift, gift)), $"content {content:x}");
        }
    }

    /// <summary>The star shop's bill goes through the merat market's row (ASMeratMarketBuyBillData::FUN_1409ac6f0): the pieces on the line, and
    /// a price that changed while the bill was open is refused.</summary>
    [Test]
    [GameData]
    public void TheStarShopsBillNamesThePiecesAndRefusesAChangedPrice()
    {
        Packs();
        var items = NewModel().Tables.Items;
        int stack = Enumerable.Range(20000001, 400).First(id => items.Get(id) is { SlotMax: > 1 });
        var prem = new PremiumProduct { Id = 7201, Type = 2, ItemId = stack, ItemCount = 5, Grade = 1, Currency = 1, Price = 500, SalePrice = 400 };
        var refusals = new List<string>();
        var (_, _, model, bill, sent, _, _) = MeratBill(prem, s => s.ShowBox = b => refusals.Add(b.Msg));
        Assert.That(bill.Rows[0].SelectedOption, Is.EqualTo(Ms2.Quest.ClientFormat.Format(model.Tables.Common("s_common_count"), 5)));
        prem.SalePrice = 450;
        bill.Buy(bill, new Dictionary<int, long>());
        Assert.That((sent.Count, refusals.Single()), Is.EqualTo((0, model.Tables.Common("s_meratmarket_error_result_buy_change_price"))));
        prem.SalePrice = 400;
        bill.Buy(bill, new Dictionary<int, long>());
        Assert.That(sent.Count, Is.EqualTo(1));
    }

    /// <summary>The shop's list came again while the bill was open and says the buy limit is reached: nothing is sent.</summary>
    [Test]
    [GameData]
    public void AStarItemThatSoldOutUnderTheOpenBillIsNotBought()
    {
        PremiumProduct Star(int bought) => new()
        {
            Id = 7201, Type = 3, ItemId = 11400003, Grade = 1, Currency = 1, Price = 500, SalePrice = 400, BuyLimit = 1, BuyLimitMax = 1, BuyCount = bought,
        };
        var (c, _, _, bill, sent, notices, _) = MeratBill(Star(0));
        c.ReadMeratStart(1);
        c.ReadMeratItems(new[] { new ShopMeratItem { Product = Star(1), DisplayOrder = 1 } });
        bill.Buy(bill, new Dictionary<int, long>());
        Assert.That((sent.Count, notices.Count), Is.EqualTo((0, 1)));
    }

    [Test]
    [GameData]
    public void MeratBillPriceFollowsTheSaleEvent()
    {
        // GetSalePrice (:685): a type 2 merat product takes the best running event covering id 0: 400 less 10% = ceil(400 * 9000 / 10000)
        var events = new ShopSaleEvents();
        events.Add(new PremiumMarketSaleEvent(1, 1000, new[] { 0 }, 100000));
        var (c, _, _, bill, sent, _, _) = MeratBill(setup: s => s.SaleEvents = events);
        Assert.That(bill.Rows[0].Price, Is.EqualTo(360L));
        bill.Buy(bill, new Dictionary<int, long>());
        Assert.That(sent[0].Price, Is.EqualTo(360L));
    }

    [Test]
    public void MeratType8ProductIsCutByItsPercent()
    {
        var prem = new PremiumProduct { Id = 7202, Type = 8, ItemId = 11400003, Grade = 1, Currency = 1, Price = 500, SalePrice = 400, RandomSaleRate = 25 };
        Assert.That(new ShopSaleEvents().SalePrice(prem), Is.EqualTo(300L));
        Assert.That(new ShopSaleEvents().SalePrice(new PremiumProduct { Type = 8, SalePrice = 400 }), Is.EqualTo(0L), "a rate of 0 gives 0");
        Assert.That(new ShopSaleEvents().SalePrice(new PremiumProduct { Type = 3, SalePrice = 400, RandomSaleRate = 50 }), Is.EqualTo(400L));
    }

    /// <summary>The bag room check (FUN_140ebcc20) covers every category tab: the instrument (16) and score (17) tabs of an extended bag
    /// too, not the survival tab (15) or an item without one.</summary>
    [TestCase(0, true)]
    [TestCase(14, true)]
    [TestCase(15, false)]
    [TestCase(16, true)]
    [TestCase(17, true)]
    [TestCase(18, false)]
    [TestCase(-1, false)]
    [GameData]
    public void MeratBuyNeedsRoomInTheItemsOwnTab(int tab, bool needsRoom)
    {
        foreach (int room in new[] { 0, 1 })
        {
            var asked = new List<int>();
            var (c, _, _, bill, sent, _, _) = MeratBill(setup: s => { s.ItemTab = _ => tab; s.EmptySlotCount = t => { asked.Add(t); return room; }; });
            var shown = new List<object>();
            c.ShowBox = shown.Add;
            bill.Buy(bill, new Dictionary<int, long>());
            bool refused = needsRoom && room == 0;
            Assert.That((sent.Count, shown.Count), Is.EqualTo(refused ? (0, 1) : (1, 0)), $"tab {tab}, {room} free");
            Assert.That(asked.Distinct(), Is.EqualTo(needsRoom ? new[] { tab } : Array.Empty<int>()));
        }
    }

    [Test]
    [GameData]
    public void MeratConfirmRefusesWhatTheClientRefuses()
    {
        // payable (FUN_140ebc590): the bill is opened with enough merat, then the purse is emptied before the confirm
        var (c, _, model, bill, sent, notices, boxes) = MeratBill();
        model.Player.Merats = 0;
        bill.Buy(bill, new Dictionary<int, long>());
        Assert.That(sent, Is.Empty);
        Assert.That(notices.Count, Is.EqualTo(1));
        Assert.That(c.Purchases.Running, Is.False);

        // bag room (FUN_140ebcc20): a tab short of slots shows 0xa01 and sends nothing
        (c, _, model, bill, sent, notices, boxes) = MeratBill(setup: s => { s.ItemTab = _ => 2; s.EmptySlotCount = _ => 0; });
        var shown = new List<object>();
        c.ShowBox = shown.Add;
        bill.Buy(bill, new Dictionary<int, long>());
        Assert.That(sent, Is.Empty);
        Assert.That(shown.Count, Is.EqualTo(1));

        // CanBuyPremiumProduct: a level limit, an achievement not reached, a product at its buy limit
        foreach (var limited in new[]
        {
            new PremiumProduct { Id = 7301, Type = 2, ItemId = 11400003, Currency = 1, Price = 500, SalePrice = 400, MinLevel = 90 },
            new PremiumProduct { Id = 7302, Type = 2, ItemId = 11400003, Currency = 1, Price = 500, SalePrice = 400, AchieveId = 12345, AchieveGrade = 1 },
            new PremiumProduct { Id = 7303, Type = 2, ItemId = 11400003, Currency = 1, Price = 500, SalePrice = 400, JobMask = 3 },
        })
        {
            // the click checks it first (BuyMeratItem's CanBuyPremiumProduct, uishopdialog.cpp:2495): no bill, nothing sent
            (c, _, model, bill, sent, notices, boxes) = MeratBill(limited, s => s.HasAchieve = (_, _) => false, opens: false);
            Assert.That(sent, Is.Empty, $"product {limited.Id}");
            Assert.That(c.Purchases.Running, Is.False);
        }
    }

    [Test]
    [GameData]
    public void MeratQueueEndsWhenTheSendFailsTheLinkDropsOrTheDialogCloses()
    {
        // a failed send (no game link) finishes the run
        var (c, _, _, bill, sent, notices, boxes) = MeratBill();
        c.Purchases.Send = _ => false;
        c.Purchases.Notice = notices.Add;
        bill.Buy(bill, new Dictionary<int, long>());
        Assert.That(c.Purchases.Running, Is.False);
        Assert.That(notices.Count + boxes.Count, Is.GreaterThan(0));

        // the link drops mid run
        (c, _, _, bill, sent, notices, boxes) = MeratBill();
        bill.Buy(bill, new Dictionary<int, long>());
        Assert.That(c.Purchases.Running, Is.True);
        c.Purchases.Cancel();
        Assert.That(c.Purchases.Running, Is.False);

        // the shop closes mid run (OnDialogClosed: Finish(1))
        (c, _, _, bill, sent, notices, boxes) = MeratBill();
        bill.Buy(bill, new Dictionary<int, long>());
        Assert.That(c.Purchases.Running, Is.True);
        c.Close();
        Assert.That(c.Purchases.Running, Is.False);
    }

    [Test]
    public void MeratMarketCloseFinishesTheQueueWithoutARun()
    {
        // OnDialogClosed(0x4ec1) (meratmarketman.cpp:1602): FinishPendingPurchases(1) closes the bill (0x4f17) and clears the
        // queue even when no run is going; the link-lost Cancel keeps its run test
        var q = new MeratPurchaseQueue();
        int billClosed = 0;
        q.CloseBill = () => billClosed++;
        q.Queue(new MeratPurchaseQueue.Pending { Buy = new MeretMarketBuy { Kind = 4, PremiumId = 1, Quantity = 1 } }, 4);
        q.Cancel();
        Assert.That((q.Count, billClosed), Is.EqualTo((1, 0)), "Cancel only ends a run");
        q.MarketClosed();
        Assert.That(q.Running, Is.False);
        Assert.That((q.Count, billClosed), Is.EqualTo((0, 1)));
    }

    [Test]
    [GameData]
    public void MeratAnswerOfAnotherRowIsIgnoredAndAnOutOfRangeIndexFinishes()
    {
        var (c, _, _, bill, sent, _, boxes) = MeratBill();
        bill.Buy(bill, new Dictionary<int, long>());
        var good = MeretMarketPacket.Read(new Maple2.PacketLib.Tools.ByteReader(MeretMarketPacket.WriteSucceeded(sent[0], 1, 0, 0, 0)));
        var other = new MeretMarketBuy { Kind = 4, PremiumId = 9999, Quantity = 1, Index = 0, Total = 1 };
        c.OnMeretMarket(MeretMarketPacket.Read(new Maple2.PacketLib.Tools.ByteReader(MeretMarketPacket.WriteSucceeded(other, 1, 0, 0, 0))));
        Assert.That(c.Purchases.Running, Is.True, "an answer for another product is ignored");
        var far = new MeretMarketBuy { Kind = 4, PremiumId = sent[0].PremiumId, Quantity = 1, Index = 5, Total = 6 };
        c.OnMeretMarket(MeretMarketPacket.Read(new Maple2.PacketLib.Tools.ByteReader(MeretMarketPacket.WriteSucceeded(far, 1, 0, 0, 0))));
        Assert.That(c.Purchases.Running, Is.False, "an index past the queue ends the run");
    }

    /// <summary>The product row's slot member for the serial (the list's data provider rows).</summary>
    static object RowMember(UiHost h, ShopController c, int serial, string name)
    {
        var dp = h.Get(h.Get(c.ShopView, "m_list"), "dataProvider");
        for (int i = 0; i < (int)Rt.ToNumber(h.Get(dp, "length")); i++)
        {
            var r = h.Get(dp, i.ToString());
            if (Rt.ToNumber(h.Get(r, "serialID")) == serial) return h.Get(r, name);
        }
        Assert.Fail($"no row for serial {serial}");
        return null;
    }

    [Test]
    [GameData]
    public void ProductsTheLocalPlayerCannotUseAreMarked()
    {
        Packs();
        // GetItemUsableState: 11300001 has levelLimit 7, so a level 5 player sees it locked (error 1 -> itemLock)
        var low = NewModel();
        low.Player.Level = 5; low.Player.JobGroup = 10;
        (low.ItemSlotSources ??= new()).UsableState = new ItemUse { Player = low.Player }.UsableState;
        var (h, c) = Load(low);
        Assert.That(Rt.ToNumber(RowMember(h, c, 1, "itemLock")), Is.EqualTo(1));
        Assert.That(Rt.ToNumber(RowMember(h, c, 1, "disable")), Is.NaN);
        // job 0 is never allowed (ItemLimit::IsJobAllowed): error 3 -> disable, the red X
        var nojob = NewModel();
        nojob.Player.Level = 21; nojob.Player.JobGroup = 0;
        (nojob.ItemSlotSources ??= new()).UsableState = new ItemUse { Player = nojob.Player }.UsableState;
        (h, c) = Load(nojob);
        Assert.That(Rt.ToNumber(RowMember(h, c, 1, "disable")), Is.EqualTo(1));
        Assert.That(Rt.ToNumber(RowMember(h, c, 1, "itemLock")), Is.NaN);
        // a level 21 Knight can use it: neither member
        var ok = NewModel();
        ok.Player.Level = 21; ok.Player.JobGroup = 10;
        (ok.ItemSlotSources ??= new()).UsableState = new ItemUse { Player = ok.Player }.UsableState;
        (h, c) = Load(ok);
        Assert.That(Rt.ToNumber(RowMember(h, c, 1, "disable")), Is.NaN);
        Assert.That(Rt.ToNumber(RowMember(h, c, 1, "itemLock")), Is.NaN);
    }

    [Test]
    [GameData]
    public void ChangingTheCategoryListsItsProducts()
    {
        Packs();
        var (h, c) = Load(NewModel());
        int weapons = c.Tabs(0).ToList().FindIndex(r => r.Tab.NameId == 2017);
        Assert.That(c.OnCallback("OnChangeCategory", new object[] { weapons }), Is.True);
        var dp = h.Get(h.Get(c.ShopView, "m_list"), "dataProvider");
        Assert.That(Rt.ToNumber(h.Get(dp, "length")), Is.EqualTo(1));
        Assert.That(Rt.ToNumber(h.Get(h.Get(dp, "0"), "serialID")), Is.EqualTo(91));
    }

    [Test]
    [GameData]
    public void TheBuyBackTabNeedsNoProducts()
    {
        Packs();
        var (h, c) = Load(NewModel());
        Assert.That(c.OnCallback("OnChangeTab", new object[] { 1 }), Is.True);
        Assert.That(c.Group, Is.EqualTo(1));
        Assert.That(c.Tabs(1), Is.Empty);
    }

    [Test]
    [GameData]
    public void TheDialogIsCentredByTheShopPanelSize()
    {
        // initShop runs before UIDialog's OnLoadComplete aligns the dialog, so ShopDialogProxy.alignment centres it by the
        // shop's panel on its first frame (getWindowWidth / getWindowHeight, as ints), not by the 1 x 1 fallback
        var (h, c) = Load(NewModel());
        for (int i = 0; i < 60; i++) h.Player.Tick();          // the open tween (startOpenAni) back to the aligned y
        var (x, y) = c.OpenPosition();
        var view = (AsMovieClip)c.ShopView;
        view.gotoAndStop(1);
        var panel = h.Get(view, "m_panel");
        int w = (int)Rt.ToNumber(h.Get(panel, "width")), ht = (int)Rt.ToNumber(h.Get(panel, "height"));
        Assert.That(ht, Is.GreaterThan(100));
        double dx = Rt.ToNumber(h.Get(h.Entity, "_alignX")), dy = Rt.ToNumber(h.Get(h.Entity, "_alignY"));
        Assert.That(x, Is.EqualTo((1280 - w) / 2.0 + dx).Within(0.5));
        Assert.That(y, Is.EqualTo((720 - ht) / 2.0 + dy).Within(0.5));
    }

    [Test]
    public void PriceTextUsesTheCurrencyIcon()
    {
        Assert.That(ShopController.CurrencyOf(0), Is.EqualTo(1));
        Assert.That(ShopController.CurrencyIcon(1, 0), Is.EqualTo(("export_common_icon_meso_h21", -6)));
        Assert.That(ShopController.CurrencyIcon(0, 0), Is.EqualTo(("export_common_icon_cash_r", -4)));
    }

    [TestCase(9, "export_common_icon_rbmerat", "export_common_icon_merat")]    // kind 9 is ui currency 10
    [TestCase(10, "export_common_icon_redmerat", "export_common_icon_merat")]  // kind 10 is ui currency 9
    [TestCase(4, "export_common_icon_merat", "export_common_icon_merat")]      // kind 4 is the plain merat
    [GameData]
    public void MeratPriceTextHasTheFeatureIconAndNeverThrows(int kind, string withFeature, string without)
    {
        foreach (bool on in new[] { true, false })
        foreach (string tag in new[] { "", "tag" })
        {
            var model = NewModel();
            model.FeatureEnabledByName = _ => on;
            var (_, c) = Load(model);
            string text = null;
            Assert.DoesNotThrow(() => text = c.PriceText(kind, 0, 5, tag));
            Assert.That(text, Does.Contain(on ? withFeature : without));
            if (!on && kind != 4) Assert.That(text, Does.Not.Contain("redmerat").And.Not.Contain("rbmerat"));
        }
    }

    static ShopProduct StackableProduct() => new()
    {
        Serial = 200, ItemId = 20000028, Rarity = 1, Price = 100, OriginalPrice = 100, Count = 1, Bundle = 1, Categories = "CP",
    };

    /// <summary>CanPayFee (@0x14134a1d0, unit_141347b10.cpp:597-614): the wallet of the fee's kind against the price as an unsigned amount.</summary>
    [Test]
    [GameData]
    public void CanPayFeeComparesTheWalletOfTheKindWithTheUnsignedPrice()
    {
        Packs();
        var model = NewModel();
        model.Player.Mesos = 1000;
        var (_, c) = Load(model);
        Assert.That(c.CanPayFee(0, 0, 1000), Is.True);
        Assert.That(c.CanPayFee(0, 0, 1001), Is.False);
        Assert.That(c.CanPayFee(0, 0, -1), Is.False, "the price is unsigned: -1 is 4294967295");
    }

    /// <summary>Every currency kind a shop product can carry (the server's ShopCurrencyType, 0 to 14, the client's FUN_1403baee0 domain):
    /// the ui currency it maps to, its icon, and that the wallet of that currency (and only it) pays.</summary>
    [TestCase(0, 1, "export_common_icon_meso_h21")]
    [TestCase(1, 2, "export_common_icon_item_")]
    [TestCase(2, 4, "export_common_icon_honor")]
    [TestCase(3, 5, "export_common_icon_treva")]
    [TestCase(4, 3, "export_common_icon_merat")]
    [TestCase(5, 6, "export_common_icon_lu")]
    [TestCase(6, 7, "export_common_icon_habi")]
    [TestCase(7, 11, "export_icon_guild_fund")]
    [TestCase(8, 12, "export_common_icon_reverse_coin")]
    [TestCase(9, 10, "export_common_icon_rbmerat")]
    [TestCase(10, 9, "export_common_icon_redmerat")]
    [TestCase(11, 13, "export_common_icon_mentor_token")]
    [TestCase(12, 14, "export_common_icon_mentee_token")]
    [TestCase(13, 15, "export_common_icon_star_point")]
    [TestCase(14, 16, "export_common_icon_meso_market_token")]
    [GameData]
    public void EveryShopCurrencyKindMapsToItsIconAndItsWalletPays(int kind, int currency, string icon)
    {
        Packs();
        Assert.That(ShopController.CurrencyOf(kind), Is.EqualTo(currency));
        Assert.That(ShopController.CurrencyIcon(currency, 77, redMerat: true).Icon, Does.StartWith(icon));
        var model = NewModel();
        var (_, c) = Load(model);
        long have = 0;
        c.ItemCount = (_, _) => have;
        c.GuildFund = () => have;
        void Fund(long n)
        {
            have = n;
            model.Player.Mesos = currency == 1 ? n : 0;
            model.Player.Merats = currency == 3 || currency == 10 ? n : 0;
            model.Player.RedMerat = currency == 9 ? n : 0;
            foreach (int t in new[] { 4, 5, 6, 7, 0xc, 0xd, 0xe, 0xf, 0x10 }) model.Player.Tokens[t] = currency == t ? n : 0;
        }
        Fund(500);
        Assert.That(c.CanPayFee(kind, 77, 500), Is.True, "exactly the price pays");
        Assert.That(c.CanPayFee(kind, 77, 501), Is.False, "one short does not");
        Fund(0);
        Assert.That(c.CanPayFee(kind, 77, 1), Is.False, "an empty wallet does not");
        var notices = new List<string>();
        int asks = 0;
        c.SystemNotice = notices.Add;
        c.ShowLackMeratAsk = () => asks++;
        c.ShowLackCurrency(kind, 77, 1);
        // ShowLackCurrencyMessage (uicommon.cpp:1068) with nOpt 1: a merat shortfall (currency 3, 10) asks in a box
        // (CUIService::ShowLackMeratAsk), every other kind tells it as a notice
        bool merat = currency is 3 or 10;
        Assert.That(asks, Is.EqualTo(merat ? 1 : 0), "the merat ask box");
        Assert.That(notices, Has.Count.EqualTo(merat ? 0 : 1), "the lack of every other kind is told");
        // stringCommon rows the client skips (CommonString::LoadCommon, commonstringtable.cpp:5054-5055) give no text: the
        // meso market token notice's rows are locale NA + feature MesoMarketNA, so a KR client shows an empty notice
        if (!merat) Assert.That(notices[0], currency == 0x10 && model.Tables.Common(0x41) is not { Length: > 0 } ? Is.Empty : Is.Not.Empty);
    }

    /// <summary>The whole tab list (table/shopcategory.xml and meratmarketcategory.xml): every category id loads a tab tree, and every
    /// named tab of it (a tab the client shows) has a name in the category name table, a sub tab list within the XML's own, and a
    /// category list that holds each sub tab's categories (LoadTabs: a parent's grows by its sub tabs').</summary>
    [Test]
    [GameData]
    public void EveryShopCategoryLoadsTabsWithNamesAndTheirSubTabsCategories()
    {
        var packs = Packs();
        var model = NewModel();
        var table = new ShopCategoryTable(packs);
        int categories = 0, tabs = 0;
        var nameless = new List<string>();
        foreach (var path in new[] { "table/shopcategory.xml", "table/meratmarketcategory.xml" })
        {
            if (!packs.Exists("Xml", path)) continue;
            var root = Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", path)).Root;
            foreach (var cat in root.Elements("category"))
            {
                uint.TryParse((string)cat.Attribute("id"), out uint id);
                if (id == 0) continue;
                var list = table.GetTabs((int)id);
                Assert.That(list, Is.Not.Null, "category " + id);
                categories++;
                void Walk(IReadOnlyList<ShopTab> level, string where)
                {
                    foreach (var t in level)
                    {
                        tabs++;
                        if (t.NameId > 0 && string.IsNullOrEmpty(model.Tables.CategoryName(t.NameId))) nameless.Add($"{where}:{t.NameId}");
                        foreach (var sub in t.SubTabs)
                            foreach (var token in sub.Category.Split(',', StringSplitOptions.RemoveEmptyEntries))
                                Assert.That(ShopController.IsCategoryInList(token, t.Category), Is.True, $"{where}: {token} of a sub tab is in its parent");
                        Walk(t.SubTabs, where);
                    }
                }
                Walk(list, "category " + id);
            }
        }
        Assert.That(categories, Is.GreaterThan(5));
        Assert.That(tabs, Is.GreaterThan(categories));
        // a tab name the table lacks is lacking in the data's string file itself, or is a row of a locale or feature the client skips (FUN_141813c80), never lost by the lookup
        var raw = Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", $"string/{Ms2.Formats.World.GameStrings.Folder(packs, "en")}/categoryname.xml")).Root.Elements("key")
            .Where(k => !string.IsNullOrEmpty((string)k.Attribute("name")) && FeatureElements.IsAvailable(packs, k)).Select(k => (string)k.Attribute("id")).ToHashSet();
        Assert.That(nameless.Where(n => raw.Contains(n.Substring(n.IndexOf(':') + 1))), Is.Empty, "tab names the string file has but the lookup lost");
    }

    [Test]
    [GameData]
    public void BuySingleItemBelowConfirmPriceSendsImmediatelyWithoutLocalMutation()
    {
        Packs();
        var model = NewModel();
        model.Player.Mesos = 10_000;
        model.Tables.ShopBuyConfirmPrice = 5_000;
        var (h, c) = Load(model);
        var sent = new List<IOutPacket>();
        var boxes = new List<MessageBoxData>();
        var sounds = new List<string>();
        c.Send = sent.Add;
        c.ShowBox = boxes.Add;
        c.Sound = sounds.Add;

        var row = h.Obj(("serialID", 1), ("productType", 0));
        Assert.That(c.OnCallback("OnBuyItem", new object[] { row, 0 }), Is.True);
        Assert.That(sounds, Is.EqualTo(new[] { "shop_itembuy" }), "SendPurchase, uishopdialog.cpp:2852");
        Assert.That(boxes, Is.Empty, "below ShopBuyConfirmPrice sends directly");
        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That(sent[0], Is.EqualTo(new ShopBuyRequest(1, 1, 106)));
        Assert.That(c.ShopEnabled, Is.False, "shop disabled until server answers");
        Assert.That(model.Player.Mesos, Is.EqualTo(10_000), "mesos never mutated before server answer");
        Assert.That(c.Products(0)[1].Record.Bought, Is.EqualTo(0), "bought count never mutated before server answer");

        // Server answers with cmd 2 (product update) and cmd 4 (purchase result)
        c.OnShopPacket(ShopPacket.Read(new Maple2.PacketLib.Tools.ByteReader(ShopPacket.WriteProductUpdate(1, 1))));
        Assert.That(c.ShopEnabled, Is.True);
        Assert.That(c.Products(0)[1].Record.Bought, Is.EqualTo(1));

        var notices = new List<(string Text, int Type)>();
        c.NoticeWithType = (t, ty) => notices.Add((t, ty));
        c.OnShopPacket(ShopPacket.Read(new Maple2.PacketLib.Tools.ByteReader(
            ShopPacket.WritePurchaseResult(new ShopPurchaseResult(11300001, 1, 1830, 1, true)))));
        Assert.That(notices, Has.Count.EqualTo(1));
        Assert.That(notices[0].Type, Is.EqualTo(0x14));
    }

    [Test]
    [GameData]
    public void BuyAtOrAboveConfirmPriceAndNonMesoRequireConfirmation()
    {
        Packs();
        var model = NewModel();
        model.Player.Mesos = 10_000;
        model.Tables.ShopBuyConfirmPrice = 1_500;
        var (h, c) = Load(model);
        var sent = new List<IOutPacket>();
        var boxes = new List<MessageBoxData>();
        bool closed = false;
        c.Send = sent.Add;
        c.ShowBox = boxes.Add;
        c.CloseBox = () => closed = true;

        var row = h.Obj(("serialID", 1), ("productType", 0));
        c.SurvivalRefused = _ => true;
        c.OnCallback("OnBuyItem", new object[] { row, 0 });
        Assert.That((sent.Count, boxes.Count), Is.EqualTo((0, 0)), "a closed survival tab: no bill");
        c.SurvivalRefused = _ => false;
        c.OnCallback("OnBuyItem", new object[] { row, 0 });
        Assert.That(sent, Is.Empty, "confirmation required before sending");
        Assert.That(boxes, Has.Count.EqualTo(1));
        Assert.That(boxes[0].Type, Is.EqualTo(0x11));
        Assert.That(boxes[0].Extra, Is.EqualTo("buyItem,1,1"));
        Assert.That(boxes[0].Listener, Is.SameAs(c));

        // Cancel sends nothing and mutates nothing
        c.OnMessageBox(null, 1, "buyItem,1,1");
        Assert.That(sent, Is.Empty);
        Assert.That(closed, Is.True);

        // Confirm sends ShopBuyRequest(1, 1, 106)
        closed = false;
        Assert.That(c.OnMessageBox(null, 0, "buyItem,1,1"), Is.True);
        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That(sent[0], Is.EqualTo(new ShopBuyRequest(1, 1, 106)));
        Assert.That(c.ShopEnabled, Is.False);
        Assert.That(closed, Is.True);
    }

    [Test]
    [GameData]
    public void BuyStackableItemOpensQuantityBoxAndUpdatesPrice()
    {
        Packs();
        var model = NewModel();
        model.Player.Mesos = 550; // affords 5 at 100 each
        var c = new ShopController { Categories = new ShopCategoryTable(Packs()), Npcs = new Ms2.Formats.World.NpcTable(Packs()) };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        var h = new UiHost(p, c, model);
        var header = Header() with { ProductCount = 1 };
        c.ReadShopInfo(header);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        c.ReadProducts(new[] { StackableProduct() });
        for (int i = 0; i < 5; i++) p.Tick();

        var sent = new List<IOutPacket>();
        var boxes = new List<MessageBoxData>();
        c.Send = sent.Add;
        c.ShowBox = boxes.Add;
        c.CloseBox = () => { };

        var row = h.Obj(("serialID", 200), ("productType", 0));
        c.OnCallback("OnBuyItem", new object[] { row, 0 });
        Assert.That(sent, Is.Empty);
        Assert.That(boxes, Has.Count.EqualTo(1));
        Assert.That(boxes[0].Type, Is.EqualTo(0x12));
        Assert.That(boxes[0].Extra, Is.EqualTo("buyItem,200"));
        Assert.That(boxes[0].ItemEntry.Max, Is.EqualTo(5));
        Assert.That(boxes[0].Values["shopSerialID"], Is.EqualTo(200));
        Assert.That(boxes[0].Values["shopTradeChangePriceFuntion"], Is.InstanceOf<Func<object[], object>>());

        // OnPriceChanged updates htmlText on the supplied text field
        var field = h.Obj(("htmlText", ""));
        ((Func<object[], object>)boxes[0].Values["shopTradeChangePriceFuntion"])(new object[] { 200, field, 300 });
        Assert.That(Rt.ToString(h.Get(field, "htmlText")), Does.Contain("300"));

        // Confirming quantity 3 sends mode 4 (200, 3, 106)
        Assert.That(c.OnMessageBox(null, 0, "buyItem,200,3"), Is.True);
        Assert.That(sent, Is.EqualTo(new[] { new ShopBuyRequest(200, 3, 106) }));
    }

    [Test]
    [GameData]
    public void BuyRejectedCasesSendNothingAndMutateNothing()
    {
        Packs();
        var model = NewModel();
        model.Player.Mesos = 100; // too poor for 1830
        model.Tables.ShopBuyConfirmPrice = 10_000;
        var (h, c) = Load(model);
        var sent = new List<IOutPacket>();
        var notices = new List<string>();
        var boxes = new List<MessageBoxData>();
        c.Send = sent.Add;
        c.SystemNotice = notices.Add;
        c.ShowBox = boxes.Add;
        c.ServerTime = () => 1_000;

        // 1. Not enough mesos
        c.BuyProduct(1, 0);
        Assert.That(sent, Is.Empty);
        Assert.That(notices, Has.Count.EqualTo(1));
        Assert.That(model.Player.Mesos, Is.EqualTo(100));
        Assert.That(c.ShopEnabled, Is.True);

        // 2. Sold out
        model.Player.Mesos = 100_000;
        c.Products(0)[1].Record.Limit = 1;
        c.Products(0)[1].Record.Bought = 1;
        c.BuyProduct(1, 0);
        Assert.That(sent, Is.Empty);
        Assert.That(boxes, Has.Count.EqualTo(1));
        c.Products(0)[1].Record.Limit = 0;
        c.Products(0)[1].Record.Bought = 0;

        // 3. Outside buy period
        c.Products(0)[1].Record.Period = new ShopBuyPeriod { HasTime = true, Start = 2_000, End = 3_000 };
        c.BuyProduct(1, 0);
        Assert.That(sent, Is.Empty);
        Assert.That(boxes, Has.Count.EqualTo(2));
        c.Products(0)[1].Record.Period = null;

        // 4. Expired item life (type 2)
        c.Products(0)[1].Record.Life = new ShopItemLife(2, 0, 500);
        c.BuyProduct(1, 0);
        Assert.That(sent, Is.Empty);
        Assert.That(boxes, Has.Count.EqualTo(3));
        c.Products(0)[1].Record.Life = null;

        // 5. Star point currency without event
        c.Products(0)[1].Record.Currency = 0xd;
        model.Player.StarPointEvent = false;
        c.BuyProduct(1, 0);
        Assert.That(sent, Is.Empty);
        Assert.That(boxes, Has.Count.EqualTo(4));
        c.Products(0)[1].Record.Currency = 0;

        // 6. Zero / negative quantity
        Assert.That(c.SendPurchase(1, 0), Is.False);
        Assert.That(c.SendPurchase(1, -2), Is.False);
        Assert.That(sent, Is.Empty);
    }

    /// <summary>RequestSellItem (@0x141425fc0, itemugcmesh.cpp:1104) plays shop_itemsell after its mode 5 send; a refused sale (a
    /// summoned pet, no count) plays nothing.</summary>
    [Test]
    [GameData]
    public void SellPlaysShopItemSellAfterItsSend()
    {
        Packs();
        var model = NewModel();
        var (_, c) = Load(model);
        var sent = new List<IOutPacket>();
        var sounds = new List<string>();
        c.Send = p => { sent.Add(p); sounds.Add("send"); };
        c.Sound = sounds.Add;
        c.SoldLine = (i, n) => sounds.Add($"line {i.Uid} x{n}");       // FUN_1412750f0 (:1106)
        c.SystemNotice = _ => { };
        var item = Item.Create(model.Tables.Items, 11300001, 1);
        item.Uid = 5001; item.Count = 3;

        c.IsSummonedPet = uid => uid == 5001;
        Assert.That(c.RequestSellItem(item, 3), Is.False);
        c.IsSummonedPet = _ => false;
        Assert.That(c.RequestSellItem(item, 0), Is.False);
        Assert.That(sounds, Is.Empty);

        Assert.That(c.RequestSellItem(item, 3), Is.True);
        Assert.That(sent, Is.EqualTo(new[] { new ShopSellRequest(5001, 3) }));
        Assert.That(sounds, Is.EqualTo(new[] { "send", ShopController.SellSound, "line 5001 x3" }));
        Assert.That(ShopController.SellSound, Is.EqualTo("shop_itemsell"));
    }

    [Test]
    [GameData]
    public void SellRejectedAndAcceptedFlowsMatchClientRules()
    {
        Packs();
        var model = NewModel();
        model.Tables.ShopSellConfirmPrice = 10_000;
        var (_, c) = Load(model);
        var sent = new List<IOutPacket>();
        var notices = new List<string>();
        var boxes = new List<MessageBoxData>();
        c.Send = sent.Add;
        c.SystemNotice = notices.Add;
        c.ShowBox = boxes.Add;
        c.ServerTime = () => 1_000;

        var sellable = Item.Create(model.Tables.Items, 11300001, 1);
        sellable.Uid = 5001; sellable.Count = 1; sellable.Data.ShopSell = true; sellable.Data.SellPrices = new List<long> { 500 };

        // Rejected: shop shutdown
        c.ShopShutdown = true;
        Assert.That(c.CanSellItem(sellable), Is.False);
        Assert.That(sent, Is.Empty);
        c.ShopShutdown = false;

        // Rejected: sell-only shop
        c.Info.SellOnly = true;
        Assert.That(c.CanSellItem(sellable), Is.False);
        Assert.That(sent, Is.Empty);
        c.Info.SellOnly = false;

        // Rejected: locked item (shows box 0x22)
        sellable.LockState = 1;
        Assert.That(c.CanSellItem(sellable), Is.False);
        Assert.That(boxes.Last().Type, Is.EqualTo(0x22));
        Assert.That(sent, Is.Empty);
        sellable.LockState = 0;

        // Rejected: unsellable item (ShopSell == false)
        sellable.Data.ShopSell = false;
        Assert.That(c.CanSellItem(sellable), Is.False);
        Assert.That(sent, Is.Empty);
        sellable.Data.ShopSell = true;

        // Rejected: socketed gemstone
        sellable.Record = new EquipItem { Id = sellable.ItemId, Rarity = 1, Amount = 1, Socket = new ItemSocket { MaxSlot = 1 } };
        sellable.Record.Socket.Gems.Add(new SocketGem { GemId = 11300001 });
        Assert.That(c.CanSellItem(sellable), Is.False);
        Assert.That(sent, Is.Empty);
        sellable.Record.Socket.Gems.Clear();

        // Rejected: restricted sale item
        c.IsSaleRestricted = id => id == sellable.ItemId;
        Assert.That(c.CanSellItem(sellable), Is.False);
        Assert.That(sent, Is.Empty);
        c.IsSaleRestricted = _ => false;

        // Rejected: summoned pet
        c.IsSummonedPet = uid => uid == 5001;
        Assert.That(c.RequestSellItem(sellable, 1), Is.False);
        Assert.That(sent, Is.Empty);
        c.IsSummonedPet = _ => false;

        // InventoryController sell flow: single cheap item sends immediately; rare item asks sellconfirm; stack asks sell qty
        var book = new ItemBook { TabOf = _ => 0, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(0, new List<EquipItem> {
            new() { Uid = 5001, Id = 11300001, Rarity = 1, Amount = 1, InventorySlot = 0 },
            new() { Uid = 5002, Id = 11300001, Rarity = 4, Amount = 1, InventorySlot = 1 },
            new() { Uid = 5003, Id = 20000028, Rarity = 1, Amount = 5, InventorySlot = 2 },
            new() { Uid = 5004, Id = 11300001, Rarity = 3, Amount = 1, InventorySlot = 3 },
        }));
        var inv = new InventoryController
        {
            View = new InventoryView(book) { ServerTime = () => 1_000 },
            Shop = () => c,
            DialogHead = () => ShopController.UiId,
            ShowBox = boxes.Add,
        };
        var (_, invPlayer) = src.Open(inv.Movie, r => r.Budget = 20_000_000);
        invPlayer.StageW = 1280; invPlayer.StageH = 720;
        var invHost = new UiHost(invPlayer, inv, model);
        Assert.That(invHost.Load(), Is.True);

        // 1. Cheap rarity-1 item -> sends mode 5 immediately
        var cheap = inv.FindItem(5001);
        cheap.Data.ShopSell = true; cheap.Data.SellPrices = new List<long> { 500 };
        Assert.That(inv.TrySellItem(cheap), Is.EqualTo(1));
        Assert.That(sent, Is.EqualTo(new[] { new ShopSellRequest(5001, 1) }));
        sent.Clear();

        // 2. Rarity-4 item -> opens sellconfirm box, sends nothing until SellConfirmStep
        boxes.Clear();
        var rare = inv.FindItem(5002);
        rare.Data.ShopSell = true; rare.Data.SellPrices = new List<long> { 500 };
        Assert.That(inv.TrySellItem(rare), Is.EqualTo(1));
        Assert.That(sent, Is.Empty);
        Assert.That(boxes, Has.Count.EqualTo(1));
        Assert.That((boxes[0].Type, boxes[0].Extra, boxes[0].ItemUid), Is.EqualTo((0x11, "sellconfirm,1", 5002L)));
        inv.SellConfirmStep(5002, 1);
        Assert.That(sent, Is.EqualTo(new[] { new ShopSellRequest(5002, 1) }));
        sent.Clear();

        // Rarity 3 sells at once; a GMS2 session's shop asks for it too (@0x140dc8800: below 3)
        boxes.Clear();
        var elite = inv.FindItem(5004);
        elite.Data.ShopSell = true; elite.Data.SellPrices = new List<long> { 500 };
        Assert.That(inv.TrySellItem(elite), Is.EqualTo(1));
        Assert.That((sent.Count, boxes.Count), Is.EqualTo((1, 0)));
        sent.Clear();
        c.IsGms2 = true;
        Assert.That(inv.TrySellItem(elite), Is.EqualTo(1));
        Assert.That((sent.Count, boxes.Count, boxes.Count == 0 ? null : boxes[0].Extra), Is.EqualTo((0, 1, "sellconfirm,1")));
        c.IsGms2 = false;

        // 3. Stack of 5 -> opens box 0x12 "sell", sends nothing until confirmed
        boxes.Clear();
        var stack = inv.FindItem(5003);
        stack.Data.ShopSell = true; stack.Data.SellPrices = new List<long> { 10 };
        Assert.That(inv.TrySellItem(stack), Is.EqualTo(1));
        Assert.That(sent, Is.Empty);
        Assert.That(boxes, Has.Count.EqualTo(1));
        Assert.That((boxes[0].Type, boxes[0].Extra, boxes[0].ItemUid), Is.EqualTo((0x12, "sell", 5003L)));
        Assert.That(inv.IsItemCountValid(5003, 0), Is.False);
        Assert.That(inv.IsItemCountValid(5003, 6), Is.False);
        Assert.That(inv.IsItemCountValid(5003, 3), Is.True);
        inv.SellCountStep(5003, 3);
        Assert.That(sent, Is.EqualTo(new[] { new ShopSellRequest(5003, 3) }));
    }

    /// <summary>
    /// The sell cursor: InvenSlot::vfunc_0 (the slot's tooltip, invenslot.cpp:1516-1522) sets GetMouseCursor(6)->ChangeType(8)
    /// when FUN_14140d3e0(item, 1) is 2, the shop dialog at the head and an item it buys; vfunc_14 case 2 (the right click,
    /// :919-925) sets the hand (0) back once FUN_14140be60 has sold it. An item the shop does not buy, or no shop at the head,
    /// leaves the cursor.
    /// </summary>
    [Test]
    [GameData]
    public void ASellableItemsTooltipShowsTheSellCursorAndItsSaleTheHand()
    {
        Packs();
        var model = NewModel();
        model.Tables.ShopSellConfirmPrice = 10_000;
        var (_, c) = Load(model);
        var sent = new List<IOutPacket>();
        c.Send = sent.Add;
        c.ServerTime = () => 1_000;
        var book = new ItemBook { TabOf = _ => 0, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(0, new List<EquipItem> {
            new() { Uid = 5001, Id = 11300001, Rarity = 1, Amount = 1, InventorySlot = 0 },
            new() { Uid = 5003, Id = 20000028, Rarity = 1, Amount = 5, InventorySlot = 1 },
        }));
        int head = ShopController.UiId;
        var inv = new InventoryController { View = new InventoryView(book) { ServerTime = () => 1_000 }, Shop = () => c, DialogHead = () => head };
        var cursors = new List<int>();
        inv.SetCursor = cursors.Add;
        var (_, invPlayer) = src.Open(inv.Movie, r => r.Budget = 20_000_000);
        invPlayer.StageW = 1280; invPlayer.StageH = 720;
        var invHost = new UiHost(invPlayer, inv, model);
        Assert.That(invHost.Load(), Is.True);
        Assert.That(inv.ShowTab(0), Is.True);
        for (int i = 0; i < 3; i++) { invPlayer.Tick(); inv.Process(); }
        var sellable = inv.FindItem(5001);
        sellable.Data.ShopSell = true; sellable.Data.SellPrices = new List<long> { 500 };
        inv.FindItem(5003).Data.ShopSell = false;

        Assert.That(inv.GetSlotTooltip("InventoryDialog.1"), Is.Not.Null);
        Assert.That(cursors, Is.Empty, "an item the shop does not buy: use mode 0, the cursor stays");
        Assert.That(inv.GetSlotTooltip("InventoryDialog.0"), Is.Not.Null);
        Assert.That(cursors, Is.EqualTo(new[] { InventoryController.SellCursor }), "use mode 2: ChangeType(8)");
        head = 0;
        inv.GetSlotTooltip("InventoryDialog.0");
        Assert.That(cursors, Has.Count.EqualTo(1), "no shop at the head: the cursor stays");

        head = ShopController.UiId;
        cursors.Clear();
        inv.OnCallback("notifySlotUse", new object[] { "InventoryDialog.0", 1 });
        Assert.That(sent, Is.EqualTo(new[] { new ShopSellRequest(5001, 1) }), "the right click sells it");
        Assert.That(cursors, Is.EqualTo(new[] { InventoryController.HandCursor }), "case 2 after the sale: ChangeType(0)");
        c.ShopShutdown = true;
        cursors.Clear();
        inv.OnCallback("notifySlotUse", new object[] { "InventoryDialog.0", 1 });
        Assert.That(cursors, Is.Empty, "a refused sale leaves the cursor");
    }

    /// <summary>
    /// FUN_14140cb90 (invenslot.cpp:1882-1917): an item a quest uses (CQuestManager::IsItemUsedByQuest,
    /// questmanager_2.cpp:1217) asks before it is sold: one, type 0x11 with s_msg_quest_item_sell; a stack, type 0x12 with
    /// s_msg_quest_item_sell_stack; both with the quest names, tag "sell", title 0x460. The box's yes sells one
    /// (UIMessageBox::HandleSellButton, uimessagebox.cpp:2024-2039).
    /// </summary>
    [Test]
    [GameData]
    public void AQuestItemAsksBeforeItIsSold()
    {
        Packs();
        var model = NewModel();
        model.Tables.ShopSellConfirmPrice = 10_000;
        model.Quests = Ms2.Quest.QuestTable.Load(Packs(), new[] { "en" }, "KR", model.FeatureEnabledByName);
        var quest = model.Quests.Quests.First(q => model.Quests.QuestName(q.Id).Length != 0);
        var links = new List<QuestItemLink> { new(quest.Id, 1, 0) };
        model.QuestItemLinks = it => it.Uid is 5004 or 5005 ? links : new List<QuestItemLink>();
        var (_, c) = Load(model);
        var sent = new List<IOutPacket>();
        var boxes = new List<MessageBoxData>();
        c.Send = sent.Add;
        c.ShowBox = boxes.Add;
        c.ServerTime = () => 1_000;

        var book = new ItemBook { TabOf = _ => 0, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(0, new List<EquipItem> {
            new() { Uid = 5001, Id = 20000028, Rarity = 1, Amount = 1, InventorySlot = 0 },
            new() { Uid = 5004, Id = 20000028, Rarity = 1, Amount = 1, InventorySlot = 1 },
            new() { Uid = 5005, Id = 20000028, Rarity = 1, Amount = 5, InventorySlot = 2 },
        }));
        var inv = new InventoryController
        {
            View = new InventoryView(book) { ServerTime = () => 1_000 },
            Shop = () => c,
            DialogHead = () => ShopController.UiId,
            ShowBox = boxes.Add,
        };
        var (_, invPlayer) = src.Open(inv.Movie, r => r.Budget = 20_000_000);
        invPlayer.StageW = 1280; invPlayer.StageH = 720;
        var invHost = new UiHost(invPlayer, inv, model);
        Assert.That(invHost.Load(), Is.True);
        string names = new ItemTooltip(model, 0).QuestNameWithLevel(quest.Id, "s_msg_tooltip_quest_name");
        Assert.That(names, Does.Contain(model.Quests.QuestName(quest.Id)));

        var plain = inv.FindItem(5001);
        plain.Data.ShopSell = true; plain.Data.SellPrices = new List<long> { 10 };
        Assert.That(inv.TrySellItem(plain), Is.EqualTo(1));
        Assert.That(sent, Is.EqualTo(new[] { new ShopSellRequest(5001, 1) }), "no quest uses it: sold at once");
        Assert.That(boxes, Is.Empty);
        sent.Clear();

        Assert.That(inv.TrySellItem(inv.FindItem(5004)), Is.EqualTo(1));
        Assert.That(sent, Is.Empty, "a quest item asks first");
        var one = boxes.Single();
        Assert.That((one.Type, one.Extra, one.ItemUid, one.Title), Is.EqualTo((0x11, InventoryController.SellBox, 5004L, model.Tables.Common(0x460))));
        Assert.That(one.Msg, Is.EqualTo(Ms2.Quest.ClientFormat.Format(model.Tables.Common("s_msg_quest_item_sell"), names)));
        var mb = new MessageBoxController { SellItem = inv.SellCountStep, ItemCountValid = inv.IsItemCountValid, data = one };
        mb.HandlePlainTag(1, InventoryController.SellBox);
        Assert.That(sent, Is.Empty, "no: nothing sold");
        mb.HandlePlainTag(0, InventoryController.SellBox);
        Assert.That(sent, Is.EqualTo(new[] { new ShopSellRequest(5004, 1) }), "yes: the one item sold");
        sent.Clear();

        boxes.Clear();
        Assert.That(inv.TrySellItem(inv.FindItem(5005)), Is.EqualTo(1));
        var stack = boxes.Single();
        Assert.That((stack.Type, stack.Extra, stack.ItemUid), Is.EqualTo((0x12, InventoryController.SellBox, 5005L)));
        Assert.That(stack.Msg, Is.EqualTo(Ms2.Quest.ClientFormat.Format(model.Tables.Common("s_msg_quest_item_sell_stack"), names)));
        Assert.That(sent, Is.Empty);
    }

    /// <summary>The global client (0x140e576b0) has no error 7: its 14 is the full bag, 17 the lacking item; an unknown code is
    /// shown as it was sent.</summary>
    [Test]
    [GameData]
    public void TheGlobalErrorsFromSevenAreOneLower()
    {
        Packs();
        var model = NewModel();
        var (_, c) = Load(model);
        var sounds = new List<string>();
        var notices = new List<string>();
        c.Sound = sounds.Add;
        c.SystemNotice = notices.Add;
        string[] Show(bool gms2, int error)
        {
            c.IsGms2 = gms2;
            notices.Clear(); sounds.Clear();
            c.OnShopPacket(ShopPacket.Read(new Maple2.PacketLib.Tools.ByteReader(ShopPacket.WriteError(new ShopError(error, 9, 0)))));
            return notices.Concat(sounds).ToArray();
        }
        string bag = "system_notice_error_warningBag";
        Assert.That(Show(true, 14), Is.EqualTo(Show(false, 15)));
        Assert.That(Show(true, 14), Does.Contain(bag));
        Assert.That(Show(true, 15), Does.Not.Contain(bag));
        string[] Unknown(int code) => new[] { Ms2.Quest.ClientFormat.Format(model.Tables.Common(0xcd), code) };
        int known = 0;
        for (int global = 1; global < 33; global++)
        {
            int ours = global < 7 ? global : global + 1;
            var expected = Show(false, ours);
            if (expected.SequenceEqual(Unknown(ours))) expected = Unknown(global);
            else known++;
            Assert.That(Show(true, global), Is.EqualTo(expected), $"error {global}");
        }
        Assert.That(known, Is.GreaterThan(20));
        Assert.That(Show(true, 99), Is.EqualTo(Unknown(99)));
    }

    [Test]
    [GameData]
    public void ResetErrorTimerRolloverAndCloseSendExpectedPackets()
    {
        Packs();
        var model = NewModel();
        var (_, c) = Load(model);
        var sent = new List<IOutPacket>();
        var sounds = new List<string>();
        var notices = new List<string>();
        var boxes = new List<MessageBoxData>();
        bool talkEnded = false;
        (int Kind, int State)? sysClose = null;
        c.Send = sent.Add;
        c.Sound = sounds.Add;
        c.SystemNotice = notices.Add;
        c.ShowBox = boxes.Add;
        c.SendNpcTalkEnd = () => talkEnded = true;
        c.SendSystemShop = (k, s) => sysClose = (k, s);

        // OnResetList sends mode 9 with resetPrice and disables shop
        c.OnCallback("OnResetList", Array.Empty<object>());
        Assert.That(sent, Is.EqualTo(new[] { new ShopResetListRequest(1000) }));
        Assert.That(c.ShopEnabled, Is.False);

        // Cmd 15 (ShopError 15) re-enables shop, posts notice and plays warning sound
        c.OnShopPacket(ShopPacket.Read(new Maple2.PacketLib.Tools.ByteReader(ShopPacket.WriteError(new ShopError(15, 9, 0)))));
        Assert.That(c.ShopEnabled, Is.True);
        Assert.That(notices, Has.Count.EqualTo(1));
        Assert.That(sounds, Does.Contain("system_notice_error_warningBag"));

        // Cmd 9 (ShopResetResult) clears group 0 products and plays shop_reset
        c.OnShopPacket(ShopPacket.Read(new Maple2.PacketLib.Tools.ByteReader(
            ShopPacket.WriteResetResult(new ShopResetResult(true, 30000001, 2)))));
        Assert.That(c.Products(0), Is.Empty);
        Assert.That(sounds, Does.Contain("shop_reset"));

        // Process() past ResetTime sends mode 10; steady-state Process() allocates 0 bytes
        long now = 500;
        c.ServerTime = () => now;
        c.ReadShopInfo(Header() with { ResetTime = 1_000, ResetEnable = true, ResetLimited = true });
        for (int i = 0; i < 50; i++) c.Process(); // warm up past tiered JIT & timezone cache
        Assert.That(Alloc.Least(() => { for (int i = 0; i < 100; i++) c.Process(); }), Is.Zero, "Process() must allocate 0 bytes per frame");

        sent.Clear();
        now = 1_500;
        c.Process();
        Assert.That(sent, Is.EqualTo(new[] { new ShopRequestListRequest() }));

        // Close() sends NpcTalk mode 0 and SystemShop close when SortKind > 0
        c.SortKind = 8;
        c.Close();
        Assert.That(talkEnded, Is.True);
        Assert.That(sysClose, Is.EqualTo((8, 0)));
    }

    /// <summary>UIShopDialog::vfunc_72 (@0x141af3460, uishopdialog.cpp:733): a shop with SortKind 0 closes itself (CloseShop, which sends
    /// the talk end) on the first frame the player is no longer talking (MyPC::FUN_141527e60); a system shop (SortKind above 0) stays,
    /// and so does a shop that is not tied to a talk.</summary>
    [Test]
    [GameData]
    public void TheShopClosesOnceThePlayerStopsTalking()
    {
        Packs();
        var (_, c) = Load(NewModel());
        int talkEnds = 0;
        bool talking = true;
        c.SendNpcTalkEnd = () => talkEnds++;
        Assert.That(c.ShopView, Is.Not.Null);

        c.Process();                                    // not tied to a talk: stays open
        Assert.That(c.IsClosed, Is.False);

        c.PlayerTalking = () => talking;
        c.Process();                                    // talking: stays open
        Assert.That(c.IsClosed, Is.False);

        talking = false;
        c.SortKind = 8;                                 // a system shop is not closed by the talk
        c.Process();
        Assert.That(c.IsClosed, Is.False);
        c.SortKind = 0;

        c.Process();                                    // the talk is over: closes
        Assert.That(c.ShopView, Is.Null, "the shop's movie is released by the close");
        // SendNpcTalkMode0 (uitalkcinematic.cpp:1441) sends nothing once the talk is over: the close sends no second talk end
        Assert.That(talkEnds, Is.Zero, "the talk had already ended");
    }

    /// <summary>The close while the player still talks (the close button, Esc) sends the one talk end, as SendNpcTalkMode0 does.</summary>
    [Test]
    [GameData]
    public void ClosingTheShopWhileTalkingSendsTheTalkEndOnce()
    {
        Packs();
        var (_, c) = Load(NewModel());
        int talkEnds = 0;
        c.SendNpcTalkEnd = () => talkEnds++;
        c.PlayerTalking = () => true;
        c.CloseShop();
        Assert.That(c.ShopView, Is.Null, "the shop's movie is released by the close");
        Assert.That(talkEnds, Is.EqualTo(1));
    }

    /// <summary>The header only fills the shop; the dialog opens from the talk window's answer (CNpc::OpenTalkUi) or the system shop
    /// answer. The server sends the header and the items before its answer and the packets are drained once per frame, so with the
    /// answer a frame later the shop must not have opened (and closed again by the per-frame talk check, with a stray talk end),
    /// and the header must still be there when the answer opens it.</summary>
    [Test]
    [GameData]
    public void TheShopOpensFromTheAnswerEvenWhenItLandsAFrameAfterTheHeader()
    {
        Packs();
        var c = new ShopController { Categories = new ShopCategoryTable(Packs()), Npcs = new Ms2.Formats.World.NpcTable(Packs()) };
        var gate = new ShopOpenGate();
        int talkEnds = 0, opens = 0;
        var sent = new List<IOutPacket>();
        c.SendNpcTalkEnd = () => talkEnds++;
        c.Send = sent.Add;
        c.PlayerTalking = () => false;                  // the answer has not been handled: no talk is open yet

        // frame 1: the header and the items
        c.OnShopPacket(ShopPacket.Read(new Maple2.PacketLib.Tools.ByteReader(ShopPacket.WriteInfo(Header()))));
        if (gate.OnHeader(open: false)) opens++;
        c.Process();
        Assert.That(opens, Is.Zero, "the header does not open the dialog");
        Assert.That(c.Info.ShopId, Is.EqualTo(106));

        // frames in between: nothing opens, nothing closes, nothing is sent
        for (int i = 0; i < 3; i++) c.Process();
        Assert.That(talkEnds, Is.Zero);
        Assert.That(sent, Is.Empty);
        Assert.That(c.Info.ShopId, Is.EqualTo(106), "the header is kept for the open");

        // frame 2: the answer opens it (the HUD builds the dialog on the true), and the player now talks
        Assert.That(gate.OnAnswer(headerRead: c.Info.ShopId != 0, open: false), Is.True);
        c.PlayerTalking = () => true;
        var model = NewModel();
        c.BoundModel = model;
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True, string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();
        Assert.That(gate.OnAnswer(headerRead: true, open: true), Is.False, "an open dialog is not opened twice");

        // the real open dialog stays open through the frames that follow: not closed, no talk end, nothing sent
        Assert.That(c.ShopView, Is.Not.Null);
        for (int i = 0; i < 30; i++) { c.Process(); p.Tick(); }
        Assert.That(c.ShopView, Is.Not.Null, "the open shop is not closed by the talk check while the player talks");
        Assert.That(c.IsClosed, Is.False);
        Assert.That(talkEnds, Is.Zero);
        Assert.That(sent, Is.Empty);
    }

    /// <summary>The items arrive with the header, ahead of the answer that opens the dialog, so the controller reads them with no host
    /// yet (the first live run of the answer gate lost them: the read threw on the missing model and the shop opened empty). They are
    /// kept, and the dialog built afterwards lists them.</summary>
    [Test]
    [GameData]
    public void TheItemsReadBeforeTheDialogExistsFillItWhenItOpens()
    {
        Packs();
        var model = NewModel();
        var c = new ShopController { Categories = new ShopCategoryTable(Packs()), Npcs = new Ms2.Formats.World.NpcTable(Packs()), BoundModel = model };
        c.OnShopPacket(ShopPacket.Read(new Maple2.PacketLib.Tools.ByteReader(ShopPacket.WriteInfo(Header()))));
        c.OnShopPacket(ShopPacket.Read(new Maple2.PacketLib.Tools.ByteReader(ShopPacket.WriteProducts(Products()))));
        Assert.That(c.Products(0).Count, Is.EqualTo(3), "the items are kept with no dialog");

        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True, string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();
        var rows = c.Tabs(0);
        Assert.That(rows.Count, Is.GreaterThanOrEqualTo(3));
        Assert.That(rows[0].Products.Count, Is.EqualTo(3), "the opened dialog lists them");
    }

    /// <summary>The answer before the header (the other drain order): the open waits for the header, and a talk that ended first
    /// drops the wait.</summary>
    [Test]
    public void TheShopOpensFromTheHeaderWhenTheAnswerCameFirstAndNotAfterTheTalkEnded()
    {
        var gate = new ShopOpenGate();
        Assert.That(gate.OnAnswer(headerRead: false, open: false), Is.False, "no header yet");
        Assert.That(gate.OnHeader(open: false), Is.True, "the header completes the open");
        Assert.That(gate.OnHeader(open: false), Is.False, "once");

        gate.OnAnswer(headerRead: false, open: false);
        gate.Cancel();                                  // the talk ended before the header
        Assert.That(gate.OnHeader(open: false), Is.False);
        Assert.That(gate.OnHeader(open: true), Is.False, "a header for an open dialog only refreshes it");
    }

    [Test]
    [GameData]
    public void BuybackTabReceivesAddsRepurchasesAndRemovesProducts()
    {
        Packs();
        var model = NewModel();
        model.Player.Mesos = 500;
        var (h, c) = Load(model);
        var sent = new List<IOutPacket>();
        var notices = new List<string>();
        var sounds = new List<string>();
        c.Send = sent.Add;
        c.SystemNotice = notices.Add;
        c.Sound = sounds.Add;

        // Cmd 6 (RepurchaseStart, 1 item) + Cmd 7 (RepurchaseAdd, price 1200)
        c.OnShopPacket(ShopPacket.Read(new Maple2.PacketLib.Tools.ByteReader(ShopPacket.WriteRepurchaseStart(1))));
        var sold = new ShopProduct { Serial = 77, ItemId = 11300001, Rarity = 2, Price = 1200, Count = 1 };
        c.OnShopPacket(ShopPacket.Read(new Maple2.PacketLib.Tools.ByteReader(ShopPacket.WriteRepurchaseAdd(new[] { sold }))));
        Assert.That(c.Products(1).ContainsKey(77), Is.True);
        Assert.That(c.Products(1)[77].Record.Price, Is.EqualTo(1200));

        // Switch to buyback tab (group 1)
        Assert.That(c.OnCallback("OnChangeTab", new object[] { 1 }), Is.True);
        var dp = h.Get(h.Get(c.ShopView, "m_list"), "dataProvider");
        Assert.That(Rt.ToNumber(h.Get(dp, "length")), Is.EqualTo(1));

        // Repurchase rejected when player lacks mesos -> notice 0x34, sends NOTHING, mutates NOTHING
        var row = h.Obj(("serialID", 77), ("productType", 0));
        Assert.That(c.OnCallback("OnBuyItem", new object[] { row, 0 }), Is.True);
        Assert.That(sent, Is.Empty);
        Assert.That(notices, Has.Count.EqualTo(1));
        Assert.That(c.ShopEnabled, Is.True);
        Assert.That(model.Player.Mesos, Is.EqualTo(500));

        // With enough mesos -> sends ShopRepurchaseRequest(77) (mode 3) and disables shop
        model.Player.Mesos = 2_000;
        Assert.That(c.OnCallback("OnBuyItem", new object[] { row, 0 }), Is.True);
        Assert.That(sent, Is.EqualTo(new[] { new ShopRepurchaseRequest(77) }));
        Assert.That(sounds, Is.EqualTo(new[] { "shop_itembuy" }), "RequestRepurchase, uishopdialog.cpp:2830; the refused one plays nothing");
        Assert.That(c.ShopEnabled, Is.False);
        Assert.That(model.Player.Mesos, Is.EqualTo(2_000), "mesos unchanged until server answers");

        // Cmd 8 (RepurchaseRemoval) removes serial 77 and re-enables shop
        c.OnShopPacket(ShopPacket.Read(new Maple2.PacketLib.Tools.ByteReader(ShopPacket.WriteRepurchaseRemoval(77))));
        Assert.That(c.ShopEnabled, Is.True);
        Assert.That(c.Products(1), Is.Empty);
    }

    [Test]
    [GameData]
    public void NewItemsTabRequestsListReceivesNewProductsAndPopulatesRows()
    {
        Packs();
        var model = NewModel();
        var c = new ShopController { Categories = new ShopCategoryTable(Packs()), Npcs = new Ms2.Formats.World.NpcTable(Packs()) };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        var h = new UiHost(p, c, model);
        c.ReadShopInfo(Header() with { HasNewTab = true });
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        c.ReadProducts(Products());
        for (int i = 0; i < 5; i++) p.Tick();

        var sent = new List<IOutPacket>();
        c.Send = sent.Add;

        // Switching to group 2 before new products arrive sends mode 13 and disables shop. It goes out twice, as in the
        // client: buildCategoryList with no tab sets the list's selectedIndex, whose change event calls OnChangeCategory
        // (vfunc_28 @0x141af5730: RefreshItems, then FillNewProducts @0x141afc9d0 sends while the list is incomplete), and
        // UpdateProductList (@0x141b03700) with no tab calls RefreshItems once more.
        Assert.That(c.OnCallback("OnChangeTab", new object[] { 2 }), Is.True);
        Assert.That(sent, Is.EqualTo(new[] { new ShopRequestNewItemsRequest(), new ShopRequestNewItemsRequest() }));
        Assert.That(rt.Errors, Is.Empty);
        Assert.That(c.ShopEnabled, Is.False);

        // Cmd 13 with mismatched shopId is ignored
        c.OnShopPacket(ShopPacket.Read(new Maple2.PacketLib.Tools.ByteReader(
            ShopPacket.WriteNewStart(new ShopNewStart(11000004, 999, 0, 1)))));
        Assert.That(c.ShopEnabled, Is.False);

        // Matching Cmd 13 + Cmd 14 populates group 2 with productType == 2
        c.OnShopPacket(ShopPacket.Read(new Maple2.PacketLib.Tools.ByteReader(
            ShopPacket.WriteNewStart(new ShopNewStart(11000004, 106, 0, 1)))));
        c.OnShopPacket(ShopPacket.Read(new Maple2.PacketLib.Tools.ByteReader(
            ShopPacket.WriteNewProducts(new[] { new ShopNewProduct { ItemId = 11300001, Rarity = 2, Categories = "CP", ProductType = 4, ProductKind = 1 } }))));
        Assert.That(c.ShopEnabled, Is.False, "ReadNewProducts does not call EnableShop");
        Assert.That(c.Products(2), Has.Count.EqualTo(1));
        Assert.That(c.Products(2)[0].ProductKind, Is.EqualTo(2));
        var dp = h.Get(h.Get(c.ShopView, "m_list"), "dataProvider");
        Assert.That(Rt.ToNumber(h.Get(dp, "length")), Is.EqualTo(1));
        Assert.That(Rt.ToNumber(h.Get(h.Get(dp, "0"), "productType")), Is.EqualTo(2));
    }

    [Test]
    [GameData]
    public void TheInventorysShopCloseLeavesThePurchaseBoxWhichCloseShopCloses()
    {
        // RequestCloseDialog(0x4e3b) runs vfunc_68 -> vfunc_67 only (uidialog.cpp:620, uishopdialog.cpp:661): the buyItem box stays;
        // UIShopDialog::CloseShop (:2641, the Escape key) closes it first.
        var (_, c) = Load(NewModel());
        int boxesClosed = 0, talkEnds = 0;
        c.CloseBox = () => boxesClosed++;
        c.SendNpcTalkEnd = () => talkEnds++;
        c.CurrentBox = () => MessageBoxQueue.Create(0x11, "", c, "buyItem,1,1");
        c.RequestClose();
        Assert.That((boxesClosed, talkEnds), Is.EqualTo((0, 1)), "the shop closes (vfunc_67), its purchase box stays");
        var (_, c2) = Load(NewModel());
        int talkEnds2 = 0;
        c2.CloseBox = () => boxesClosed++;
        c2.SendNpcTalkEnd = () => talkEnds2++;
        c2.CurrentBox = () => MessageBoxQueue.Create(0x11, "", c2, "buyItem,1,1");
        c2.CloseShop();
        Assert.That((boxesClosed, talkEnds2), Is.EqualTo((1, 1)), "CloseShop closes the box too");
    }

    [Test]
    public void TheHudScenesBagCloseIsTheShopsRequestCloseNotCloseShop()
    {
        // The bag's shop-item close is wired in HudScene (RequestCloseDialog(0x4e3b): vfunc_67 only, see the test above). The wiring lives in
        // the game project, so it is read from its source: the line that sets InventoryController.CloseShop must call RequestClose.
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MS2Godot.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null);
        var wired = File.ReadAllLines(Path.Combine(dir.FullName, "game", "ui", "HudScene.cs"))
            .Where(l => l.Contains("c.CloseShop =")).ToList();
        Assert.That(wired, Has.Count.EqualTo(1), "one place wires the bag's shop close");
        Assert.That(wired[0], Does.Contain("shop.RequestClose()"));
        Assert.That(wired[0], Does.Not.Contain("shop.CloseShop()"), "CloseShop (the Escape key's close) also closes the purchase box and market bill");
    }

    [Test]
    [GameData]
    public void RemainingCallbacksAnswerLinkPreviewRecipeEquipUgcConfirmAndCloseShop()
    {
        Packs();
        var model = NewModel();
        model.Player.Mesos = 100_000;
        var (h, c) = Load(model);
        var sent = new List<IOutPacket>();
        var boxes = new List<MessageBoxData>();
        var openedDialogs = new List<int>();
        var linkedShop = new List<(int ItemId, int Rarity, int ShopId, int Serial)>();
        var previewed = new List<Item>();
        bool unequipAll = false, showMyEquip = false, boxClosed = false;
        (int Slot, ulong Uid)? unequipped = null;
        c.Send = sent.Add;
        c.ShowBox = boxes.Add;
        c.CloseBox = () => boxClosed = true;
        c.OpenDialog += openedDialogs.Add;
        c.LinkShopItem = (id, r, sid, ser) => linkedShop.Add((id, r, sid, ser));
        c.PreviewItem = previewed.Add;
        c.PreviewUnequipAll = () => unequipAll = true;
        c.PreviewShowMyEquip = () => showMyEquip = true;
        c.PreviewUnequipSlot = (slot, uid) => unequipped = (slot, uid);

        var row = h.Obj(("serialID", 1), ("productType", 0), ("itemID", 11300001));

        // OnUseLink links shop item (kind 0); Item.Create takes the item's property@rank over the product's rarity 1 (KR: 2; GMS2 omits rank, keeping 1)
        int dataRank = UiDataRows.Int(UiDataRows.ItemPart(Packs(), 11300001, "property"), "rank");
        if (UiDataRows.IsKr(Packs())) Assert.That(dataRank, Is.EqualTo(2));
        Assert.That(c.OnCallback("OnUseLink", new object[] { row }), Is.True);
        Assert.That(linkedShop, Is.EqualTo(new[] { (11300001, dataRank != 0 ? dataRank : 1, 106, 1) }));

        // OnRightClick does nothing when preview HUD is off, previews when on
        Assert.That(c.OnCallback("OnRightClick", new object[] { row }), Is.True);
        Assert.That(previewed, Is.Empty);
        c.IsPreviewHudOn = () => true;
        Assert.That(c.OnCallback("OnRightClick", new object[] { row }), Is.True);
        Assert.That(previewed, Has.Count.EqualTo(1));
        c.IsPreviewHudOn = () => false;

        // OnUsePreview forces preview even when preview HUD is off
        Assert.That(c.OnCallback("OnUsePreview", new object[] { row }), Is.True);
        Assert.That(previewed, Has.Count.EqualTo(2));

        // onClickUnequipAll / onClickShowMyEquip / onClickShowMainItems / OnUnEquip
        Assert.That(c.OnCallback("onClickUnequipAll", Array.Empty<object>()), Is.True);
        Assert.That(c.OnCallback("onClickShowMyEquip", Array.Empty<object>()), Is.True);
        Assert.That(c.OnCallback("onClickShowMainItems", Array.Empty<object>()), Is.True);
        Assert.That(c.OnCallback("OnUnEquip", new object[] { "5", h.Obj(("itemGUID", "987654321")) }), Is.True);
        Assert.That((unequipAll, showMyEquip, unequipped), Is.EqualTo((true, true, (5, 987654321UL))));

        // onClickRecipe & onClickPreview
        int maidArg = 0;
        int interiorArg = 0;
        c.OpenMaidRecipe = (m, _, _) => maidArg = m;
        c.OpenInteriorPreview = (id, _, _) => interiorArg = id;
        var itemData = model.Tables.Items.Get(11300001);
        itemData.Type = 6; itemData.Subtype = 7; itemData.Param2 = 42;
        Assert.That(c.OnCallback("onClickRecipe", new object[] { row, 10.0, 20.0 }), Is.True);
        Assert.That(maidArg, Is.EqualTo(42));
        Assert.That(openedDialogs, Does.Contain(0x4ecb));
        itemData.FunctionName = "UGCMapPackage";
        Assert.That(c.OnCallback("onClickPreview", new object[] { row }), Is.True);
        Assert.That(interiorArg, Is.EqualTo(11300001));
        Assert.That(openedDialogs, Does.Not.Contain(0x4ee3), "the preview opens itself (FUN_140f4ce70)");

        // UGCMapPackage double confirm (0x1f box) in OnMessageBox -> ConfirmUgcPurchase sends mode 4
        c.CanBuyUgcPackage = _ => true;
        Assert.That(c.OnMessageBox(null, 0, "buyItem,1,1"), Is.True);
        Assert.That(sent, Is.Empty, "UGCMapPackage asks 0x1f confirmation before sending");
        Assert.That(boxes, Has.Count.EqualTo(1));
        Assert.That(boxes[0].Type, Is.EqualTo(0x1f));
        boxes[0].InvokeCallback(0, null);
        Assert.That(sent, Is.EqualTo(new[] { new ShopBuyRequest(1, 1, 106) }));

        // FUN_1418ffba0 rule (uicommon.cpp:1183-1209), with the live default (state unwired) asking for the agreement
        c.CanBuyUgcPackage = null;
        Assert.That(c.NeedsUgcAgreement(itemData), Is.True, "unwired home state never buys silently");
        c.PackageIndoorSize = _ => "large";
        c.UgcHome = () => new ShopController.UgcHomeState(true, 5, "large", false);
        Assert.That(c.NeedsUgcAgreement(itemData), Is.False, "same size, has plot");
        c.UgcHome = () => new ShopController.UgcHomeState(true, 5, "small", false);
        Assert.That(c.NeedsUgcAgreement(itemData), Is.True, "package size differs from the plot");
        c.UgcHome = () => new ShopController.UgcHomeState(true, 0, null, false);
        Assert.That(c.NeedsUgcAgreement(itemData), Is.True, "has a home but no plot");
        c.UgcHome = () => new ShopController.UgcHomeState(true, 0, null, true);
        Assert.That(c.NeedsUgcAgreement(itemData), Is.False, "no home at all");
        c.UgcHome = () => new ShopController.UgcHomeState(false, 0, null, false);
        Assert.That(c.NeedsUgcAgreement(itemData), Is.False, "GetUGCMapInfo null");
        c.CanBuyUgcPackage = _ => true;

        // CanPreviewItem (uishopdialog.cpp:3434 -> FUN_141b48950): not expired, doNotPreview == 0, no item type test
        var pv = Item.Create(model.Tables.Items, 11300001, 1);
        itemData.Type = 2; itemData.DoNotPreview = 0; pv.ExpiryTime = 0;
        Assert.That(c.CanPreviewItem(pv), Is.True, "a non-equip item is previewable");
        pv.ExpiryTime = 5; c.ServerTime = () => 10;
        Assert.That(c.CanPreviewItem(pv), Is.False, "expired");
        pv.ExpiryTime = 0; itemData.DoNotPreview = 1;
        Assert.That(c.CanPreviewItem(pv), Is.False, "doNotPreview");
        itemData.DoNotPreview = 0;

        // CloseShop closes active buyItem message box
        boxClosed = false;
        c.CurrentBox = () => MessageBoxQueue.Create(0x11, "", c, "buyItem,1,1");
        c.CloseShop();
        Assert.That(boxClosed, Is.True);

        // OnEnterKey (vfunc_13) returns false when closed or unfocused, runs search when m_inputSearch is focused
        var (h2, c2) = Load(NewModel());
        Assert.That(c2.OnEnterKey(), Is.False);
        var input = h2.Child("m_inputSearch", c2.ShopView);
        Assert.That(input, Is.Not.Null);
        h2.Set(input, "focused", true);
        h2.Set(input, "text", "___no_match___");
        Assert.That(c2.OnEnterKey(), Is.True);
        var listDp = h2.Get(h2.Get(c2.ShopView, "m_list"), "dataProvider");
        Assert.That(Rt.ToNumber(h2.Get(listDp, "length")), Is.EqualTo(0));
    }

    [Test]
    [GameData]
    public void ShopTooltipsIncludeCompareRowsAchieveRequirementAndGachaCoin()
    {
        Packs();
        var model = NewModel();
        var (h, c) = Load(model);
        c.Info.ComparesItems = true;
        c.Products(0)[1].Record.Achieve = 1001;
        c.Products(0)[1].Record.AchieveGrade = 2;
        c.HasAchieve = (_, _) => false;
        c.RequireAchieveTooltipText = (_, _) => "Test Trophy";
        c.Wearer = () => new PcInfo { Equips = new List<EquipItem> { new() { Id = 11300001, Uid = 999, Rarity = 1 } } };

        var row = h.Obj(("serialID", 1), ("productType", 0));
        var tip = c.GetTooltip(new object[] { "", row });
        Assert.That(tip, Is.Not.Null);
        Assert.That(tip.ContainsKey("itemGuideDescription"), Is.True);
        Assert.That(tip["itemGuideDescription"]?.ToString(), Does.Contain("Test Trophy"));
        Assert.That(tip["enablePuton"], Is.EqualTo(model.Tables.Common(0x758)), "the right click buys");
        Assert.That(c.GetTooltip(new object[] { "m_coinInfo" }), Is.Null, "non-gacha shop has no coin tooltip");
    }

    [Test]
    [GameData]
    public void AShopEquipStandsBesideTheWornOneInEveryShop()
    {
        Packs();
        var model = NewModel();
        var (h, c) = Load(model);
        var prem = new PremiumProduct { Id = 7101, Type = 1, ItemId = 11400003, Grade = 2, Currency = 0, Price = 500, SalePrice = 500 };
        c.ReadMeratStart(1);
        c.ReadMeratItems(new[] { new ShopMeratItem { Product = prem, DisplayOrder = 1 } });
        var row = c.Products(0).Values.First(p => p.Item?.Data.IsEquipItem == true);
        int serial = c.Products(0).First(p => p.Value == row).Key;
        PcInfo Wearing(int id) => new()
        {
            Equips = new List<EquipItem> { new() { Id = id, Uid = 999, Rarity = 1, Slot = (EquipSlot)model.Tables.ItemModels.Get(model.Tables.Items.Get(id).ItemPreset).FirstSlotType } },
        };
        c.Wearer = () => Wearing(row.Item.ItemId);
        foreach (bool compares in new[] { false, true })
        {
            c.Info.ComparesItems = compares;
            Assert.That(c.GetTooltip(new object[] { "", h.Obj(("serialID", serial), ("productType", 0)) })["tooltip"],
                Is.EqualTo("export_common_tooltip_tooltipCompare"), "compares " + compares);
        }
        c.Wearer = () => Wearing(11400003);
        var star = c.GetTooltip(new object[] { "", h.Obj(("serialID", 7101), ("productType", 1)) });
        Assert.That(star["tooltip"], Is.EqualTo("export_common_tooltip_tooltipCompare"));
        Assert.That(((IDictionary<string, object>)star["rhsTooltip"])["enablePuton"], Is.EqualTo(model.Tables.Common(0x758)));
    }

    [Test]
    [GameData]
    public void AStarItemRowShowsItsItemsTooltipWithTheAchieveLineUntilReached()
    {
        Packs();
        var model = NewModel();
        var (h, c) = Load(model);
        var prem = new PremiumProduct { Id = 7101, Type = 1, ItemId = 11400003, Grade = 2, Currency = 0, Price = 500, SalePrice = 500, AchieveId = 1001, AchieveGrade = 2 };
        c.ReadMeratStart(1);
        c.ReadMeratItems(new[] { new ShopMeratItem { Product = prem, DisplayOrder = 1 } });
        bool reached = false;
        c.HasAchieve = (_, _) => reached;
        c.RequireAchieveTooltipText = (_, _) => "Test Trophy";

        // vfunc_49 productType 1 (uishopdialog.cpp:1311-1327): the preview item's tooltip (nothing worn to compare), the achieve line
        var tip = c.GetTooltip(new object[] { "", h.Obj(("serialID", 7101), ("productType", 1)) });
        Assert.That(tip, Is.Not.Null);
        Assert.That(tip.ContainsKey("lhsTooltip"), Is.False, "nothing worn");
        Assert.That(tip["itemGuideDescription"]?.ToString(), Does.Contain("Test Trophy"));
        Assert.That(c.FindMeratItem(7101).Preview, Is.Not.Null.And.Property("ItemId").EqualTo(11400003), "the row's preview item, built once");

        reached = true;
        tip = c.GetTooltip(new object[] { "", h.Obj(("serialID", 7101), ("productType", 1)) });
        Assert.That(tip?.TryGetValue("itemGuideDescription", out var g) == true && g?.ToString()?.Contains("Test Trophy") == true, Is.False, "reached: no line");
        Assert.That(c.GetTooltip(new object[] { "", h.Obj(("serialID", 7199), ("productType", 1)) }), Is.Null, "an unknown star item: none");
    }

    [Test]
    [GameData]
    public void CompareTooltipCarriesShopGuideTextOnItemSide()
    {
        Packs();
        var model = NewModel();
        var worn = Item.Create(model.Tables.Items, 20000028, 1);
        var item = Item.Create(model.Tables.Items, 20000028, 1);
        var tip = new ItemTooltip(model, 4) { ShopGuideText = "Need Trophy" };
        Assert.That(tip.FillCompare(worn, item), Is.True);
        var rhs = (IDictionary<string, object>)tip.Data["rhsTooltip"];
        var lhs = (IDictionary<string, object>)tip.Data["lhsTooltip"];
        Assert.That(rhs["itemGuideDescription"]?.ToString(), Does.Contain("Need Trophy"));
        Assert.That(lhs.ContainsKey("itemGuideDescription") && lhs["itemGuideDescription"]?.ToString()?.Contains("Need Trophy") == true, Is.False);
    }

    [Test]
    [GameData]
    public void BuyProductRequirementGatesRefuseAndAllowMatchingClient()
    {
        Packs();
        var model = NewModel();
        model.Tables.ShopBuyConfirmPrice = 10_000;
        model.Player.Mesos = 100_000;
        var (h, c) = Load(model);
        long now = 1_700_000_000;
        c.ServerTime = () => now;
        var sent = new List<IOutPacket>();
        var notices = new List<string>();
        var boxes = new List<MessageBoxData>();
        c.Send = sent.Add;
        c.SystemNotice = notices.Add;
        c.ShowBox = boxes.Add;

        var rec = c.Products(0)[1].Record;
        rec.Price = 0; // free product: only the requirement gates can refuse

        // 1. Guild trophy gate: outside guild -> silent refuse, sends nothing, opens no bill
        rec.GuildTrophy = 1;
        c.BuyProduct(1, 0);
        Assert.That((sent.Count, boxes.Count, notices.Count), Is.EqualTo((0, 0, 0)));

        // In guild, joined < 7 days ago -> s_err_lack_guild_require_date notice, refuses
        c.IsInGuild = () => true;
        c.GuildMemberJoinTime = () => now - 100;
        c.GuildTotalTrophy = () => 10;
        c.BuyProduct(1, 0);
        Assert.That((sent.Count, boxes.Count, notices.Count), Is.EqualTo((0, 0, 1)));

        // In guild >= 7 days, trophies insufficient -> 0x5b notice, refuses
        notices.Clear();
        c.GuildMemberJoinTime = () => now - 604800;
        c.GuildTotalTrophy = () => 0;
        c.BuyProduct(1, 0);
        Assert.That((sent.Count, boxes.Count, notices.Count), Is.EqualTo((0, 0, 1)));
        c.GuildTotalTrophy = () => 5;

        // 2. Guild master gate (currency 7): non-master refuses with notice
        notices.Clear();
        rec.Currency = 7;
        c.GuildFund = () => 10_000;
        c.IsGuildMaster = () => false;
        c.BuyProduct(1, 0);
        Assert.That((sent.Count, boxes.Count, notices.Count), Is.EqualTo((0, 0, 1)));
        c.IsGuildMaster = () => true;
        rec.Currency = 0;

        // 3. Achievement gate: default HasAchieve refuses when absent
        notices.Clear();
        rec.Achieve = 21100001;
        rec.AchieveGrade = 1;
        c.BuyProduct(1, 0);
        Assert.That((sent.Count, boxes.Count, notices.Count), Is.EqualTo((0, 0, 1)));
        c.HasAchieve = (id, g) => id == 21100001 && g <= 1;

        // 4. Fame grade gate: default FameGradeOf(0) refuses when absent
        notices.Clear();
        rec.Alliance = 1;
        rec.FameGrade = 2;
        c.BuyProduct(1, 0);
        Assert.That((sent.Count, boxes.Count, notices.Count), Is.EqualTo((0, 0, 1)));
        // the alliance is named by its s_quest_alliance_<name> string (questmasktable.cpp:556-558), not its number
        string allianceName = model.Tables.Common("s_quest_alliance_darkwind");
        Assert.That(allianceName, Is.Not.Empty);
        Assert.That(notices[0], Does.Contain(allianceName));
        string gradeName = model.Tables.Common("s_fame_grade_2");
        Assert.That(gradeName, Is.Not.Empty);
        // the client strips the grade's tags (uishopdialog.cpp:3628)
        Assert.That(notices[0], Does.Contain(System.Text.RegularExpressions.Regex.Replace(gradeName, "<[^>]*>", "")));
        c.FameGradeOf = _ => 2;

        // 5. Championship gate: rank and member score
        notices.Clear();
        rec.ChampionshipRank = 3;
        rec.ChampionshipScore = 500;
        c.BuyProduct(1, 0);
        Assert.That((sent.Count, boxes.Count, notices.Count), Is.EqualTo((0, 0, 1)), "default rank 0 refuses");
        notices.Clear();
        c.GuildChampionshipRank = () => 3;
        c.GuildMemberChampionshipScore = () => 100;
        c.BuyProduct(1, 0);
        Assert.That((sent.Count, boxes.Count, notices.Count), Is.EqualTo((0, 0, 1)), "insufficient member score refuses");
        c.GuildMemberChampionshipScore = () => 500;

        // 6. Guild NPC level gate: default level 0 refuses when absent
        notices.Clear();
        rec.GuildNpc = 2;
        rec.GuildNpcLevel = 3;
        c.BuyProduct(1, 0);
        Assert.That((sent.Count, boxes.Count, notices.Count), Is.EqualTo((0, 0, 1)));
        c.GuildNpcLevel = npc => npc == 2 ? 3 : 0;

        // All gates satisfied -> sends mode 4
        notices.Clear();
        c.BuyProduct(1, 0);
        Assert.That(sent, Is.EqualTo(new[] { new ShopBuyRequest(1, 1, 106) }));
    }

    /// <summary>FUN_140a5f180(id, 0) (uishopdialog.cpp:866, :2126): the shop's item count skips an expired item and one bound to
    /// another character, as PC::CanUseItem does.</summary>
    [Test]
    [GameData]
    public void BindLiveStateItemCountSkipsItemsTheCharacterCannotUse()
    {
        Packs();
        var model = NewModel();
        var (_, c) = Load(model);
        const long now = 1_000_000, me = 5, other = 9;
        var items = new List<EquipItem>
        {
            new() { Id = 20000028, Uid = 1, Amount = 2, Rarity = 1, ExpiryTime = now - 10 },
            new() { Id = 20000028, Uid = 2, Amount = 4, Rarity = 1, Transfer = new ItemTransfer { HasBinding = true, BindingId = other } },
            new() { Id = 20000028, Uid = 3, Amount = 7, Rarity = 1 },
        };
        c.BindLiveState(() => null, () => null, () => null, () => null, () => items, () => 0, model.Tables.Items, null, () => me, () => now);
        Assert.That(c.ItemCount(20000028, 0), Is.EqualTo(7));
    }

    [Test]
    [GameData]
    public void ItemCurrencyIsCountedAtTheCurrencyItemsRankNotTheProductsRank()
    {
        // CNpcShopProductCli::GetMaxAffordableCount (npcshopproductbase.cpp:465): count(currency id, GetItemRank(currency id)).
        Packs();
        var model = NewModel();
        var (h, c) = Load(model);
        model.Tables.Items.Get(20000028).Rank = 3;      // the currency item's rank
        var productItem = model.Tables.Items.Get(20000029);
        productItem.Rank = 1;                           // a different rank on the product
        var inv = new List<EquipItem>
        {
            new() { Id = 20000028, Uid = 11L, Amount = 12, Rarity = 3 },
            new() { Id = 20000028, Uid = 12L, Amount = 5, Rarity = 1 },
        };
        c.BindLiveState(() => null, () => null, () => null, () => null, () => inv, () => 0L, model.Tables.Items);
        var prod = new ShopController.Product
        {
            Record = new ShopProduct { Serial = 51, ItemId = 20000029, Currency = 1, CurrencyItemId = 20000028, Price = 2, Bundle = 1 },
            Item = Item.Create(model.Tables.Items, 20000029, 1),
        };
        Assert.That(c.MaxAffordableCount(prod), Is.EqualTo(6), "12 owned at the currency's rank / price 2; the 5 of another rank do not count");
    }

    [Test]
    [GameData]
    public void ACurrencyItemWithoutARankIsCountedAtRankZero()
    {
        // GetItemRank (itemdata.cpp:2084-2090) is the item's own rank: 0 for an unranked item, not the tooltip's default 1.
        // Blue Star Shop shape: the currency item is unranked and the bag holds it at rarity 1 (4 owned) and rarity 3 (6 owned),
        // price 2: rank 0 counts every rarity, so 10 / 2; the tooltip's default rank 1 would count only the 4.
        Packs();
        var model = NewModel();
        var (h, c) = Load(model);
        model.Tables.Items.Get(20000028).Rank = 0;
        var inv = new List<EquipItem>
        {
            new() { Id = 20000028, Uid = 11L, Amount = 6, Rarity = 3 },
            new() { Id = 20000028, Uid = 12L, Amount = 4, Rarity = 1 },
        };
        c.BindLiveState(() => null, () => null, () => null, () => null, () => inv, () => 0L, model.Tables.Items);
        var prod = new ShopController.Product
        {
            Record = new ShopProduct { Serial = 52, ItemId = 20000029, Currency = 1, CurrencyItemId = 20000028, Price = 2, Bundle = 1 },
            Item = Item.Create(model.Tables.Items, 20000029, 1),
        };
        Assert.That(c.MaxAffordableCount(prod), Is.EqualTo(5), "every rarity counts at rank 0: (4 + 6) / 2");
    }

    [Test]
    [GameData]
    public void BindLiveStateWiresGuildFundTagCountSummonedPetPlayingScoreAndGates()
    {
        Packs();
        var model = NewModel();
        var (h, c) = Load(model);
        var sent = new List<IOutPacket>();
        var boxes = new List<MessageBoxData>();
        var notices = new List<string>();
        c.Send = sent.Add;
        c.ShowBox = boxes.Add;
        c.SystemNotice = notices.Add;

        // Build live GuildBook with Fund = 5000 and local player "Hero" as master
        var guildInfo = new GuildInfo { Id = 42, Name = "TestGuild", MasterCharId = 100, Fund = 5_000 };
        guildInfo.Members.Add(new GuildMember { CharId = 100, Name = "Hero", Fc8 = 1000, Triple = (10, 5, 5), Fe0 = 250 });
        var guilds = new GuildBook();
        guilds.Apply(new GuildMessage(0) { GuildId = 42, Info = guildInfo });

        var me = new MyCharacter();
        me.Apply(new FieldAddUser
        {
            ObjectId = 1,
            User = new UserBlock { CharacterId = 100, Name = "Hero" },
            HasPet = true,
            Pet = new EquipItem { Id = 60000001, Uid = 555_000L, Amount = 1 },
        });

        // Pick a real item id with a non-empty ItemTags entry for tag-paid currency testing
        var taggedData = model.Tables.Items.Get(20000028);
        taggedData.StringTag = "DungeonRewardTicketA";
        int ticketTag = ItemTags.ByName("DungeonRewardTicketA");
        Assert.That(ticketTag, Is.GreaterThan(0));
        var invItems = new List<EquipItem> { new() { Id = 20000028, Uid = 11L, Amount = 12, Rarity = 1 } };
        long playingScore = 777_000L;

        c.BindLiveState(() => guilds, () => null, () => null, () => me, () => invItems, () => playingScore, model.Tables.Items);

        // 1. GuildFund & IsGuildMaster wired -> currency 7 product passes
        var guildProd = c.Products(0)[1];
        guildProd.Record.Currency = 7;
        guildProd.Record.Price = 2_000;
        Assert.That(c.CanPayProduct(guildProd, 1), Is.True);
        Assert.That(c.CheckGuildMaster(guildProd, true), Is.True);
        Assert.That(c.GuildTotalTrophy(), Is.EqualTo(20));
        Assert.That(c.GuildMemberJoinTime(), Is.EqualTo(1000L));
        Assert.That(c.GuildMemberChampionshipScore(), Is.EqualTo(250));

        // 2. ItemTagCount wired -> tag-paid stack gets MaxAffordableCount = 6 (12 tickets / price 2)
        var stackData = model.Tables.Items.Get(20000028);
        stackData.SlotMax = 99;
        var tagProd = new ShopController.Product
        {
            Record = new ShopProduct { Serial = 50, ItemId = 20000028, Currency = 1, CurrencyItemTag = ticketTag, Price = 2, Bundle = 1 },
            Item = Item.Create(model.Tables.Items, 20000028, 1),
        };
        Assert.That(c.ItemTagCount(ticketTag), Is.EqualTo(12));
        Assert.That(c.MaxAffordableCount(tagProd), Is.EqualTo(6));

        // 3. IsSummonedPet wired -> selling summoned pet uid refuses and sends nothing
        var summonedPet = Item.Create(model.Tables.Items, 20000028, 1);
        summonedPet.Uid = 555_000L;
        Assert.That(c.RequestSellItem(summonedPet, 1), Is.False);
        Assert.That(sent, Is.Empty);
        Assert.That(notices, Has.Count.EqualTo(1));

        // 4. PlayingScoreUid wired -> CanSellItem refuses currently playing score with box
        var scoreItem = Item.Create(model.Tables.Items, 20000028, 1);
        scoreItem.Uid = 777_000L;
        scoreItem.Data.Type = 0xc; // IsScoreItem
        Assert.That(c.CanSellItem(scoreItem), Is.False);
        Assert.That(boxes, Has.Count.EqualTo(1));
    }

    [Test]
    [GameData]
    public void CanPayProductTruncatesTotalToUnsigned32LikeClient()
    {
        Packs();
        var model = NewModel();
        model.Tables.ShopBuyConfirmPrice = uint.MaxValue;
        model.Player.Mesos = 0;
        var (h, c) = Load(model);
        var sent = new List<IOutPacket>();
        var notices = new List<string>();
        c.Send = sent.Add;
        c.SystemNotice = notices.Add;

        var prod = c.Products(0)[1];
        // Within positive signed 32-bit int: 2,000,000,000 with 0 mesos refuses
        prod.Record.Price = 2_000_000_000L;
        Assert.That(c.CanPayProduct(prod, 1), Is.False);
        Assert.That(notices, Has.Count.EqualTo(1));

        // FUN_140db8580 truncates the total to 32 bits and CanPayCurrency takes it unsigned: 3,000,000,000 is refused
        notices.Clear();
        prod.Record.Price = 3_000_000_000L;
        Assert.That(c.CanPayProduct(prod, 1), Is.False);
        Assert.That(notices, Has.Count.EqualTo(1));
        c.BuyProduct(1, 0);
        Assert.That(sent, Is.Empty);
        // 2^32 wraps to 0 in the client's 32-bit total
        prod.Record.Price = 4_294_967_296L;
        Assert.That(c.CanPayProduct(prod, 1), Is.True);
    }

    [Test]
    public void HudSceneDispatchesShopProcessOnlyOncePerFrame()
    {
        // Walk up to repo root and check HudScene._Process calls ShopController.Process / ShopTick only once
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MS2Godot.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null);
        string srcText = File.ReadAllText(Path.Combine(dir.FullName, "game", "ui", "HudScene.cs"));
        int start = srcText.IndexOf("public override void _Process(", StringComparison.Ordinal);
        Assert.That(start, Is.GreaterThanOrEqualTo(0));
        // the method's body: from its opening brace to the matching closing one
        int open = srcText.IndexOf('{', start), depth = 0, end = open;
        for (; end < srcText.Length; end++)
        {
            if (srcText[end] == '{') depth++;
            else if (srcText[end] == '}' && --depth == 0) break;
        }
        string body = srcText[start..(end + 1)];
        int calls = System.Text.RegularExpressions.Regex.Matches(body, @"\b(shop\?\.Process|shop\.Process|ShopTick)\s*\(").Count;
        Assert.That(calls, Is.EqualTo(1), "UIShopDialog::vfunc_72 must run once per frame in HudScene._Process");
    }

    [Test]
    [GameData]
    public void BindLiveNetworkWiresSendSystemShopOnCloseWithSortKind()
    {
        Packs();
        var (_, c) = Load(NewModel());
        var sent = new List<IOutPacket>();
        int talkEnd = 0;
        c.BindLiveNetwork(sent.Add, () => talkEnd++);

        c.SortKind = 4;
        c.Close();
        Assert.That(talkEnd, Is.EqualTo(1));
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new SystemShopRequest(4, 0) }));
        Assert.That(c.SortKind, Is.EqualTo(0));

        // Closing again with SortKind == 0 sends no SystemShopRequest
        sent.Clear();
        c.Close();
        Assert.That(talkEnd, Is.EqualTo(2));
        Assert.That(sent, Is.Empty);
    }

    [Test]
    [GameData]
    public void SystemShopPacketOpensShopAndSetsSortKindLikeClient()
    {
        Packs();
        var model = NewModel();
        var (h, c) = Load(model);
        int opened = 0;
        var boxes = new List<MessageBoxData>();
        string Key(string k) => model.Tables.Common(k);
        // type 0 is ignored
        Assert.That(SystemShopFlow.OnSystemShop(new SystemShopPacket(0, true), c, Key, () => opened++, boxes.Add), Is.False);
        // not ok: a box only for type 8 (s_shop_no_star_point_event), no dialog
        Assert.That(SystemShopFlow.OnSystemShop(new SystemShopPacket(3, false), c, Key, () => opened++, boxes.Add), Is.False);
        Assert.That((opened, boxes.Count), Is.EqualTo((0, 0)));
        Assert.That(SystemShopFlow.OnSystemShop(new SystemShopPacket(8, false), c, Key, () => opened++, boxes.Add), Is.False);
        Assert.That((opened, boxes.Count), Is.EqualTo((0, 1)));
        // the key is a row of the string data (a missing key would give "" or the key, and equal itself)
        Assert.That(Key("s_shop_no_star_point_event"), Is.Not.Empty.And.Not.EqualTo("s_shop_no_star_point_event"));
        Assert.That(boxes[0].Msg, Is.EqualTo(Key("s_shop_no_star_point_event")));
        // ok: the shop opens and SortKind is the type
        Assert.That(SystemShopFlow.OnSystemShop(new SystemShopPacket(5, true), c, Key, () => opened++, boxes.Add), Is.True);
        Assert.That((opened, c.SortKind), Is.EqualTo((1, 5)));
    }

    [Test]
    [GameData]
    public void ToggleShopTabSendsOpenOrClosesLikeClient()
    {
        Packs();
        var (h, c) = Load(NewModel());
        var sent = new List<IOutPacket>();
        int closedShop = 0, closedInv = 0;
        var sounds = new List<string>();
        // shop closed: SystemShop(tab, 1) and the open sound
        Assert.That(SystemShopFlow.ToggleShopTab(4, c, false, () => closedShop++, () => closedInv++, sent.Add, sounds.Add), Is.EqualTo(1));
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new SystemShopRequest(4, 1) }));
        Assert.That(sounds, Is.EqualTo(new[] { SystemShopFlow.OpenSound }));
        // open on the same tab: closes, nothing sent
        c.SortKind = 4; sent.Clear();
        Assert.That(SystemShopFlow.ToggleShopTab(4, c, true, () => closedShop++, () => closedInv++, sent.Add), Is.EqualTo(0));
        Assert.That((sent.Count, closedShop, closedInv), Is.EqualTo((0, 1, 1)));
        // open on another tab: closes both, then opens the new tab
        Assert.That(SystemShopFlow.ToggleShopTab(5, c, true, () => closedShop++, () => closedInv++, sent.Add), Is.EqualTo(1));
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new SystemShopRequest(5, 1) }));
        Assert.That((closedShop, closedInv), Is.EqualTo((2, 2)));
        // the first guard (FUN_141adc7f0 / vfunc_73) refuses: 0, nothing sent, nothing closed
        sent.Clear(); sounds.Clear();
        Assert.That(SystemShopFlow.ToggleShopTab(6, c, true, () => closedShop++, () => closedInv++, sent.Add, sounds.Add, () => false), Is.EqualTo(0));
        Assert.That((sent.Count, sounds.Count, closedShop, closedInv), Is.EqualTo((0, 0, 2, 2)));
    }

    [Test]
    [GameData]
    public void BindLiveStateWiresFameGuildChampionshipAndGuildNpcGates()
    {
        Packs();
        var model = NewModel();
        var (h, c) = Load(model);
        var notices = new List<string>();
        c.SystemNotice = notices.Add;

        // GuildBook with an active season, championship score reaching rank 2, member score 50, and NPC kind 6 at level 3
        var guilds = new GuildBook
        {
            ServerTime = () => 1_700_000_000L,
            Seasons = new Ms2.Formats.World.SeasonDataTable(
                System.Xml.Linq.XDocument.Parse(
                    "<ms2><Season seasonID=\"1\" seasonName=\"s\" eventStart=\"2020-01-01-00-00-00\" eventEnd=\"2030-01-01-00-00-00\" " +
                    "grade1=\"100\" grade2=\"200\" grade3=\"500\" grade4=\"1000\" grade5=\"2000\" grade6=\"3000\" grade7=\"4000\"/></ms2>"),
                "GuildPvP"),
        };
        var info = new GuildInfo { Id = 42, Name = "TestGuild", Counters = new[] { 250, 0, 0 } };
        info.Members.Add(new GuildMember { Name = "Hero", Fe0 = 50 });
        info.Npcs.Add((6, 3));
        guilds.Apply(new GuildMessage(0) { GuildId = 42, Info = info });

        var me = new MyCharacter();
        me.Apply(new FieldAddUser { ObjectId = 1, User = new UserBlock { CharacterId = 100, Name = "Hero", Level = 50, JobCode = 10 } });

        // FameBook: alliance 1 points reaching at least grade 2 (from real FameTable thresholds)
        var fame = new FameBook();
        int a1 = model.Tables.Fame.AllianceIds.First();
        var grades = model.Tables.Fame.Grades(a1).ToList();
        Assert.That(grades.Count, Is.GreaterThanOrEqualTo(2));
        int needPts = grades[1].RequirePoint;
        fame.Apply(new UserEnvMessage.FameByAlliance(true, new Dictionary<ushort, int> { [(ushort)a1] = needPts }));

        c.BindLiveState(
            () => guilds, () => null, () => null, () => me,
            () => Array.Empty<EquipItem>(), () => 0L, model.Tables.Items,
            fame: () => fame, fameTable: model.Tables.Fame, stringTableText: model.Tables.StringTableText);

        // Fame gate: alliance != 0 and general (alliance == 0, max over 1..9)
        int haveGrade = grades[1].Number;
        var fameOk = new ShopController.Product { Record = new ShopProduct { Alliance = a1, FameGrade = haveGrade } };
        var fameGenOk = new ShopController.Product { Record = new ShopProduct { Alliance = 0, FameGrade = haveGrade } };
        var fameHigh = new ShopController.Product { Record = new ShopProduct { Alliance = a1, FameGrade = haveGrade + 5 } };
        Assert.That(c.CheckFameGrade(fameOk, true), Is.True, "alliance fame grade met");
        Assert.That(c.CheckFameGrade(fameGenOk, true), Is.True, "general fame grade (max 1..9) met");
        Assert.That(c.CheckFameGrade(fameHigh, true), Is.False, "higher fame grade refused");
        Assert.That(notices.Count, Is.EqualTo(1));

        // Guild championship rank + rank name (string table 0x2d)
        notices.Clear();
        var champOk = new ShopController.Product { Record = new ShopProduct { ChampionshipRank = 2, ChampionshipScore = 50 } };
        var champTooHigh = new ShopController.Product { Record = new ShopProduct { ChampionshipRank = 3, ChampionshipScore = 50 } };
        Assert.That(c.CheckChampionship(champOk, true), Is.True, "rank 2 and score 50 pass");
        Assert.That(c.CheckChampionship(champTooHigh, true), Is.False, "rank 3 refused");
        Assert.That(notices.Count, Is.EqualTo(1));
        string expectedRankName = model.Tables.StringTableText(0x2d, 3);
        if (expectedRankName.Length > 0) Assert.That(notices[0], Does.Contain(expectedRankName));

        // Guild NPC level gate
        notices.Clear();
        var npcOk = new ShopController.Product { Record = new ShopProduct { GuildNpc = 6, GuildNpcLevel = 3 } };
        var npcHigh = new ShopController.Product { Record = new ShopProduct { GuildNpc = 6, GuildNpcLevel = 4 } };
        Assert.That(c.CheckGuildNpc(npcOk, true), Is.True, "guild NPC kind 6 level 3 passes");
        Assert.That(c.CheckGuildNpc(npcHigh, true), Is.False, "guild NPC kind 6 level 4 refused");
        Assert.That(notices.Count, Is.EqualTo(1));
    }

    [Test]
    [GameData]
    public void CanBuyMeratChecksJobMaskPcBangGradeAndSaleDatesLikeClient()
    {
        // BuyMeratItem runs CanBuyPremiumProduct before the bill (uishopdialog.cpp:2495): a refused product opens no bill
        // Matching job bit (Knight = 10 -> bit 2), PC bang grade 2, and inside sale window all pass
        var okPrem = new PremiumProduct
        {
            Id = 7401, Type = 2, ItemId = 11400003, Grade = 1, Currency = 1, Price = 500, SalePrice = 400,
            JobMask = 2, PcBangLevel = 2, StartDate = 1000, EndDate = 2000, EventStart = 500, EventEnd = 999,
        };
        var (c, _, model, bill, sent, notices, _) = MeratBill(okPrem, s => { s.ServerTime = () => 1500; s.PcBangGrade = () => 2; s.Model.Player.JobGroup = 10; });
        bill.Buy(bill, new Dictionary<int, long>());
        Assert.That(sent.Count, Is.EqualTo(1), "matching job, PC bang grade and sale date send one buy packet");
        Assert.That(notices, Is.Empty);

        // Wrong job bit: refused with s_meratmarket_error_buy_limit_job_detail and nothing sent
        (c, _, model, bill, sent, notices, _) = MeratBill(
            new PremiumProduct { Id = 7402, Type = 2, ItemId = 11400003, Currency = 1, Price = 500, SalePrice = 400, JobMask = 2 }, opens: false);
        Assert.That(sent, Is.Empty);
        Assert.That(notices.Count, Is.EqualTo(1));

        // PC bang grade 0 -> s_meratmarket_error_buy_not_pcbang; grade 1 < 2 -> s_meratmarket_error_buy_low_pcbang_level
        foreach (var (grade, key) in new[] { (0, "s_meratmarket_error_buy_not_pcbang"), (1, "s_meratmarket_error_buy_low_pcbang_level") })
        {
            (c, _, model, bill, sent, notices, _) = MeratBill(
                new PremiumProduct { Id = 7403, Type = 2, ItemId = 11400003, Currency = 1, Price = 500, SalePrice = 400, PcBangLevel = 2 },
                s => s.PcBangGrade = () => grade, opens: false);
            Assert.That(sent, Is.Empty, $"pcBang grade {grade} sends nothing");
            Assert.That(notices, Is.EqualTo(new[] { model.Tables.Common(key) }));
        }

        // Outside selling window (before StartDate or after EndDate) and during EventPeriod -> notice 0xa17 and nothing sent
        foreach (long now in new[] { 999L, 2001L })
        {
            (c, _, model, bill, sent, notices, _) = MeratBill(
                new PremiumProduct { Id = 7404, Type = 2, ItemId = 11400003, Currency = 1, Price = 500, SalePrice = 400, StartDate = 1000, EndDate = 2000 },
                s => s.ServerTime = () => now, opens: false);
            Assert.That(sent, Is.Empty, $"server time {now} outside [1000..2000] sends nothing");
            Assert.That(notices, Is.EqualTo(new[] { model.Tables.Common(0xa17) }));
        }
        (c, _, model, bill, sent, notices, _) = MeratBill(
            new PremiumProduct { Id = 7405, Type = 2, ItemId = 11400003, Currency = 1, Price = 500, SalePrice = 400, StartDate = 2000, EndDate = 3000, EventStart = 1000, EventEnd = 1999 },
            s => s.ServerTime = () => 1500, opens: false);
        Assert.That(sent, Is.Empty, "event period before sale start sends nothing");
        Assert.That(notices, Is.EqualTo(new[] { model.Tables.Common(0xa17) }));
    }

    /// <summary>The "openWindowPos" loop (uishopdialog.cpp:636-643): a shop that opens with the inventory closed asks the
    /// inventory to open beside it once. When the inventory does not open (the guide refuses it, no bag yet), the answer
    /// (UIInventoryDialog::OnMessage, uiinventorydialog.cpp:813-824) leaves the shop where it is and never asks again.</summary>
    [Test]
    [GameData]
    public void TheInventoryAnswerThatDidNotOpenTheInventoryDoesNotAskAgain()
    {
        Packs();
        var model = NewModel();
        var c = new ShopController { Categories = new ShopCategoryTable(Packs()), Npcs = new Ms2.Formats.World.NpcTable(Packs()) };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        var h = new UiHost(p, c, model);
        c.ReadShopInfo(Header());
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        Assert.That(model.Tables.GachaBoxes.CoinItemIdByShopId(Header().ShopId), Is.Zero, "a shop without a gacha coin asks");
        var inventory = new InventoryController();
        Assert.That(inventory.IsClosed, Is.True);
        int asks = 0;
        c.InventoryWindowPos += id => { asks++; Assert.That(id, Is.EqualTo(ShopController.UiId)); if (asks < 3) c.PlaceBesideOpenedInventory(inventory); };
        c.PlaceBesideInventory(inventory, false);
        Assert.That(asks, Is.EqualTo(1), "one openWindowPos, the refused inventory's answer does not ask again");
    }

    [Test]
    [GameData]
    public void OpenPositionSavesAlignedYBeforeStartOpenTweenShiftsIt()
    {
        // UIDialog::OnLoadComplete (uidialog.cpp:701-704) calls vfunc_66 (saving m_d8) BEFORE startOpen shifts y by
        // startOffsetY (+25 stage units = ~18 px at 1280x720). Reading OpenPosition() at frame 0 (before the tween ends)
        // must return the aligned y, not the tween-shifted y, and PlaceBesideInventory must place both dialogs at that y.
        Packs();
        var model = NewModel();
        var c = new ShopController { Categories = new ShopCategoryTable(Packs()), Npcs = new Ms2.Formats.World.NpcTable(Packs()) };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        var h = new UiHost(p, c, model);
        c.ReadShopInfo(Header());
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        var (x0, y0) = c.OpenPosition();
        double tweenY = Rt.ToNumber(h.Get(h.Entity, "y"));
        Assert.That(tweenY, Is.GreaterThan(y0 + 10.0), "startOpen shifts entity y downward for the open tween");
        for (int i = 0; i < 60; i++) p.Tick();
        double settledY = Rt.ToNumber(h.Get(h.Entity, "y"));
        Assert.That(y0, Is.EqualTo(settledY).Within(0.5), "OpenPosition (m_d8) matches settled aligned y, not startOpen offset");
    }

    [Test]
    [GameData]
    public void LackItemNoticeExpandsReservedWords()
    {
        // ShowLackCurrencyMessage (@0x1418ff710, uicommon.cpp:1076-1081) and UIShopDialog::OnShopError case 18
        // (uishopdialog.cpp:1905-1908) both format common 0x38 with the item id ("$item:{0}$") and run
        // CReservedWordTable::ReplaceObjectAndValueWords before ShowSystemNotice.
        Packs();
        var model = NewModel();
        var c = new ShopController { Categories = new ShopCategoryTable(Packs()), Npcs = new Ms2.Formats.World.NpcTable(Packs()) };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.Translate = k => k.TrimStart('$');
        var notices = new List<string>();
        c.SystemNotice = notices.Add;
        var h = new UiHost(p, c, model);
        c.ReadShopInfo(Header());
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));

        const int itemId = 30001049;
        string expectedItemName = model.Tables.ItemName(itemId);
        Assert.That(expectedItemName, Is.Not.Empty, "currency item 30001049 exists in both data sets");

        // ShowLackCurrency(shopKind=1 -> currency=2 item currency)
        c.ShowLackCurrency(1, itemId, 500);
        Assert.That(notices.Count, Is.EqualTo(1));
        Assert.That(notices[0], Does.Not.Contain("$item:"), "raw $item: token must be expanded");
        Assert.That(notices[0], Does.Contain(expectedItemName), "expanded notice must include the item name");

        // ReadShopError case 18 (uishopdialog.cpp:1905-1908)
        notices.Clear();
        c.ReadShopError(new ShopError(18, 0, itemId));
        Assert.That(notices.Count, Is.EqualTo(1));
        Assert.That(notices[0], Does.Not.Contain("$item:"), "ReadShopError case 18 must expand $item: token");
        Assert.That(notices[0], Does.Contain(expectedItemName), "ReadShopError case 18 notice must include the item name");
    }

    [Test]
    [GameData]
    public void SmartPushAutoInteractionAndBuffConfirmExpandReservedWords()
    {
        // smartpush.cpp:1129, :1389, :1431 run ReplaceObjectAndValueWords on buffDesc and buff-use confirm text.
        Packs();
        var tables = new GameTables(Packs(), "en");
        const int itemId = 30001049;
        string expectedItemName = tables.ItemName(itemId);
        Assert.That(expectedItemName, Is.Not.Empty);

        var table = new SmartPushTable(
            System.Xml.Linq.XDocument.Parse(
                $"<ms2><push id='5' content='AutoMining' actionType='autoInteraction' actionValue='2' requireMerat='0' requireItem='{itemId}:,1,1' imgPath='mine.png'/>" +
                "<push id='7' content='AutoMiningBuff' actionType='autoInteraction' actionValue='2' requireMerat='0' imgPath='minebuff.png'/></ms2>"),
            _ => true,
            System.Xml.Linq.XDocument.Parse("<ms2/>"));
        string Common(string key) => key switch
        {
            "s_mastery_automining_msgbox_msg" => "Mine {0}",
            "s_mastery_automining_msgbox_buff" => "Uses $item:{0}$ for $MyPCName$",
            "s_mastery_autointeraction_buff_use" => "Use {0} ($item:30001049$) as $MyPCName$?",
            _ => key,
        };
        var shown = new List<MessageBoxData>();
        var notices = new SmartPushNotices(table, Common, null) { ShowBox = shown.Add };
        var field = new SmartPushField
        {
            FindNearbyGatheringRecipe = _ => 1,
            FindNearbyFunctionCubeRecipe = _ => 1,
            RecipeName = _ => "Recipe",
            RecipeMaxGatherCount = _ => 10,
            CountInventoryItem = (_, _) => 5,
            ItemName = id => tables.ItemName((int)id),
            FindBestBuffItemId = _ => itemId,
            ReplaceObjectAndValueWords = s => tables.ReplaceObjectAndValueWords(s, "Hero"),
        };
        var mgr = new SmartPushManager(table, notices, Common, field);
        mgr.Update(200);
        mgr.OnPushClicked(5);
        Assert.That(shown.Count, Is.EqualTo(1));
        Assert.That(shown[0].Values["buffDesc"], Does.Not.Contain("$item:"));
        Assert.That(shown[0].Values["buffDesc"], Does.Contain(expectedItemName));
        Assert.That(shown[0].Values["buffDesc"], Does.Contain("Hero"));

        shown.Clear();
        mgr.OnPushClicked(7);
        Assert.That(shown.Count, Is.EqualTo(1));
        Assert.That(shown[0].Msg, Does.Not.Contain("$item:"));
        Assert.That(shown[0].Msg, Does.Contain(expectedItemName));
        Assert.That(shown[0].Msg, Does.Contain("Hero"));
    }

    [Test]
    [GameData]
    public void PreviewProductInitialisesPaletteColorsBeforeOpenPreview()
    {
        // UIShopDialog::PreviewNormalItem (@0x141afeb80, uishopdialog.cpp:2592) and PreviewMeratItem (@0x141afece0, :2610)
        // call CItemExtraData::InitColorsFromPalette before ItemPreviewMgr::OpenPreview(item, 1).
        var packs = Packs();
        var model = NewModel();
        var models = model.Tables.ItemModels;
        var palettes = model.Tables.ColorPalettes;

        ItemData fixedItem = null, randomItem = null, plainItem = null;
        foreach (int id in ItemFunctionSweepTests.ItemIds(packs))
        {
            var d = model.Tables.Items.Get(id);
            if (d == null || !d.IsEquip) continue;
            var m = models.ForItem(d);
            if (m != null && m.Palette != 0 && palettes.Rows(m.Palette).Count >= 3)
            {
                if (fixedItem == null && m.DefaultColor(0) is >= 0 and int idx && idx < palettes.Rows(m.Palette).Count)
                    fixedItem = d;
                else if (randomItem == null && m.DefaultColor(0) == -1)
                    randomItem = d;
            }
            else if (plainItem == null && (m == null || m.Palette == 0))
            {
                plainItem = d;
            }
            if (fixedItem != null && randomItem != null && plainItem != null) break;
        }
        Assert.That(fixedItem, Is.Not.Null, "fixed-palette equip exists in game data");
        Assert.That(randomItem, Is.Not.Null, "random-palette equip exists in game data");
        Assert.That(plainItem, Is.Not.Null, "uncoloured equip exists in game data");

        var previewed = new List<Item>();
        bool hudOn = false;
        var c = new ShopController
        {
            Categories = new ShopCategoryTable(packs),
            Npcs = new Ms2.Formats.World.NpcTable(packs),
            PreviewItem = previewed.Add,
            IsPreviewHudOn = () => hudOn,
        };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.Translate = k => k.TrimStart('$');
        var h = new UiHost(p, c, model);
        var hdr = Header();
        hdr.ProductCount = 3;
        c.ReadShopInfo(hdr);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        c.ReadProducts(new[]
        {
            new ShopProduct { Serial = 10, ItemId = fixedItem.Id, Rarity = 1, Price = 100, OriginalPrice = 100, Count = 1, Categories = "CL" },
            new ShopProduct { Serial = 11, ItemId = randomItem.Id, Rarity = 1, Price = 100, OriginalPrice = 100, Count = 1, Categories = "CL" },
            new ShopProduct { Serial = 12, ItemId = plainItem.Id, Rarity = 1, Price = 100, OriginalPrice = 100, Count = 1, Categories = "CL" },
        });

        static Rgba Argb(uint v) => new((byte)v, (byte)(v >> 8), (byte)(v >> 16), (byte)(v >> 24));
        static EquipColor ToEquip(ColorPaletteTable.Color c) => new(Argb(c.Ch0), Argb(c.Ch1), Argb(c.Ch2), c.ColorSN, c.PaletteId);

        // 1) Fixed-palette normal item: InitColorsFromPalette sets exact default row before OpenPreview.
        Assert.That(c.OnCallback("onUsePreview", new object[] { h.Obj(("serialID", 10), ("productType", 0)) }), Is.True);
        Assert.That(previewed, Has.Count.EqualTo(1));
        var fm = models.ForItem(fixedItem);
        var fc = palettes.Rows(fm.Palette)[fm.DefaultColor(0)];
        Assert.That(previewed[0].Record, Is.Not.Null, "fixed-palette preview item gets a record with its colour");
        Assert.That(previewed[0].Record.Color, Is.EqualTo(ToEquip(fc)));

        // 2) Random-palette normal item (defaultColorIndex == -1): picks a palette row via GetPaletteColorOrRandom.
        var rm = models.ForItem(randomItem);
        var validRandom = palettes.Rows(rm.Palette).Select(ToEquip).ToHashSet();
        var seen = new HashSet<EquipColor>();
        for (int i = 0; i < 24; i++)
        {
            Assert.That(c.OnCallback("onUsePreview", new object[] { h.Obj(("serialID", 11), ("productType", 0)) }), Is.True);
            var got = previewed[^1];
            Assert.That(got.Record, Is.Not.Null, "random-palette preview item gets a record with its picked colour");
            Assert.That(validRandom, Does.Contain(got.Record.Color), "picked colour comes from the item's palette");
            seen.Add(got.Record.Color);
        }
        Assert.That(seen.Count, Is.GreaterThan(1), "re-previewing a defaultColorIndex -1 item re-rolls from the palette");

        // 3) No-palette normal item: Record stays null.
        int beforePlain = previewed.Count;
        Assert.That(c.OnCallback("onUsePreview", new object[] { h.Obj(("serialID", 12), ("productType", 0)) }), Is.True);
        Assert.That(previewed, Has.Count.EqualTo(beforePlain + 1));
        Assert.That(previewed[^1].Record, Is.Null, "item without a palette stays uncoloured");

        // 4) Star/merat product (PreviewMeratItem, uishopdialog.cpp:2610): previews only when IsPreviewHudOn and initialises palette colours.
        c.ReadMeratStart(1);
        c.ReadMeratItems(new[]
        {
            new ShopMeratItem
            {
                DisplayOrder = 0,
                Product = new PremiumProduct { Id = 8801, Type = 1, ItemId = randomItem.Id, Grade = 2, Currency = 1, Price = 500, SalePrice = 500 },
            },
        });
        hudOn = false;
        previewed.Clear();
        Assert.That(c.OnCallback("onUsePreview", new object[] { h.Obj(("serialID", 8801), ("productType", 1)) }), Is.True);
        Assert.That(previewed, Is.Empty, "PreviewMeratItem requires IsPreviewHudOn()");

        hudOn = true;
        Assert.That(c.OnCallback("onUsePreview", new object[] { h.Obj(("serialID", 8801), ("productType", 1)) }), Is.True);
        Assert.That(previewed, Has.Count.EqualTo(1));
        Assert.That(previewed[0].Record, Is.Not.Null);
        Assert.That(validRandom, Does.Contain(previewed[0].Record.Color));
    }

    [Test]
    [GameData]
    public void WindowResizeArrangesInventoryBesideShop()
    {
        // UIShopDialog::vfunc_18 (@0x141af7cc0, uishopdialog.cpp:1356-1361) calls UIDialog::vfunc_18 then ArrangeInventory
        // (@0x141b03620, :3262-3269) so an open inventory stays docked beside the shop across a window resize (1280x720 -> 1920x1080).
        var packs = Packs();
        var model = NewModel();

        // Load inventory at 1280x720 stage (1837x1034).
        var inv = new InventoryController();
        var (invRt, invP) = src.Open(inv.Movie, r => r.Budget = 20_000_000);
        invP.StageW = 1837; invP.StageH = 1034;
        invP.Translate = k => k.TrimStart('$');
        var invH = new UiHost(invP, inv, model);
        Assert.That(invH.Load(), Is.True, "inv load: " + string.Join("; ", invRt.Errors));
        for (int i = 0; i < 60; i++) invP.Tick();

        // Load shop at 1280x720 stage with OpenInventoryState wired.
        var shop = new ShopController
        {
            Categories = new ShopCategoryTable(packs),
            Npcs = new Ms2.Formats.World.NpcTable(packs),
            OpenInventoryState = () => (inv, !inv.IsClosed),
        };
        var (shopRt, shopP) = src.Open(shop.Movie, r => r.Budget = 20_000_000);
        shopP.StageW = 1837; shopP.StageH = 1034;
        shopP.Translate = k => k.TrimStart('$');
        var shopH = new UiHost(shopP, shop, model);
        shop.ReadShopInfo(Header());
        Assert.That(shopH.Load(), Is.True, "shop load: " + string.Join("; ", shopRt.Errors));
        for (int i = 0; i < 60; i++) shopP.Tick();

        double ShopWidth() => Math.Ceiling(Rt.ToNumber(shopH.Invoke(shopH.Entity, "getWindowWidth")));
        double ShopX() => Rt.ToNumber(shopH.Get(shopH.Entity, "x"));
        double ShopY() => Rt.ToNumber(shopH.Get(shopH.Entity, "y"));
        double InvX() => Rt.ToNumber(invH.Get(invH.Entity, "x"));
        double InvY() => Rt.ToNumber(invH.Get(invH.Entity, "y"));

        double shopW = ShopWidth();
        Assert.That(InvX(), Is.EqualTo(ShopX() + shopW).Within(1.0), "initially side-by-side at 1280x720");
        Assert.That(InvY(), Is.EqualTo(ShopY()).Within(1.0));

        // Resize to 1920x1080 stage (1922x1082): inventory re-aligns to center on its own, then shop.Resize runs ArrangeInventory.
        invP.StageW = 1922; invP.StageH = 1082;
        shopP.StageW = 1922; shopP.StageH = 1082;
        inv.Resize(1837, 1034, 1922, 1082);
        shop.Resize(1837, 1034, 1922, 1082);

        Assert.That(InvX(), Is.EqualTo(ShopX() + shopW).Within(1.0), "inventory stays docked beside shop after resize to 1920x1080");
        Assert.That(InvY(), Is.EqualTo(ShopY()).Within(1.0), "inventory y matches shop y after resize to 1920x1080");

        // Closing inventory mid-tween (CloseAsked && !IsClosed) is left alone on resize.
        inv.Close();
        double closingInvX = InvX();
        invP.StageW = 1837; invP.StageH = 1034;
        shopP.StageW = 1837; shopP.StageH = 1034;
        shop.Resize(1922, 1082, 1837, 1034);
        Assert.That(InvX(), Is.EqualTo(closingInvX).Within(1.0), "closing inventory mid-tween is not moved by ArrangeInventory");

        // Closed inventory (IsClosed == true) is also left alone on resize.
        inv.CloseAtOnce();
        Assert.That(inv.IsClosed, Is.True);
        double closedInvX = InvX();
        invP.StageW = 1922; invP.StageH = 1082;
        shopP.StageW = 1922; shopP.StageH = 1082;
        shop.Resize(1837, 1034, 1922, 1082);
        Assert.That(InvX(), Is.EqualTo(closedInvX).Within(1.0), "closed inventory is not moved by ArrangeInventory");

        // Closing shop mid-tween (shop.CloseAsked && !shop.IsClosed) does not move an open inventory on resize.
        var inv2 = new InventoryController();
        var (inv2Rt, inv2P) = src.Open(inv2.Movie, r => r.Budget = 20_000_000);
        inv2P.StageW = 1922; inv2P.StageH = 1082;
        inv2P.Translate = k => k.TrimStart('$');
        var inv2H = new UiHost(inv2P, inv2, model);
        Assert.That(inv2H.Load(), Is.True, "inv2 load: " + string.Join("; ", inv2Rt.Errors));
        for (int i = 0; i < 60; i++) inv2P.Tick();
        shop.OpenInventoryState = () => (inv2, !inv2.IsClosed);
        double Inv2X() => Rt.ToNumber(inv2H.Get(inv2H.Entity, "x"));

        shop.Close();
        double openInv2XBefore = Inv2X();
        inv2P.StageW = 1837; inv2P.StageH = 1034;
        shopP.StageW = 1837; shopP.StageH = 1034;
        shop.Resize(1922, 1082, 1837, 1034);
        shop.ArrangeInventory();
        Assert.That(Inv2X(), Is.EqualTo(openInv2XBefore).Within(1.0), "closing shop mid-tween does not move open inventory on resize");

        // LayoutAndClear with Host.Entity unloaded does not dereference null.
        shopH.Unload();
        Assert.DoesNotThrow(() => shop.LayoutAndClear(1837, 1034));
    }

    [Test]
    [GameData]
    public void SearchRefusesBannedWordWithBox0x8b7AndClearsInput()
    {
        // UIShopDialog::Search (@0x141afb590, uishopdialog.cpp:2034) and vfunc_80 (@0x141af6920, :1196-1208):
        // a banned search word shows box 0x8b7, clears m_inputSearch to "", and does not refresh the list.
        var packs = Packs();
        var model = NewModel();
        var checker = Ms2.Formats.Text.BanTextChecker.FromPacks(packs, "en");
        var banXml = Ms2.Formats.Text.PackXml.Text(packs.Read("Xml", $"string/{Ms2.Formats.World.GameStrings.Folder(packs, "en")}/banword.xml"));
        string banned = System.Xml.Linq.XDocument.Parse(banXml).Root.Elements("key")
            .Select(k => ((string)k.Attribute("name") ?? "").Trim())
            .First(w => w.Length >= 3 && w.All(char.IsAsciiLetter) && checker.CheckMarketSearchText(w, out _) != 0);

        var boxes = new List<MessageBoxData>();
        var c = new ShopController
        {
            Categories = new ShopCategoryTable(packs),
            Npcs = new Ms2.Formats.World.NpcTable(packs),
            ShowBox = boxes.Add,
        };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.Translate = k => k.TrimStart('$');
        var h = new UiHost(p, c, model);
        var hdr = Header();
        hdr.ProductCount = 2;
        c.ReadShopInfo(hdr);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        c.ReadProducts(new[]
        {
            new ShopProduct { Serial = 1, ItemId = 11300001, Rarity = 1, Price = 100, OriginalPrice = 100, Count = 1, Categories = "CP" },
            new ShopProduct { Serial = 16, ItemId = 11400003, Rarity = 1, Price = 200, OriginalPrice = 200, Count = 1, Categories = "CL" },
        });
        int ListCount() => (int)Rt.ToNumber(h.Get(h.Get(h.Get(c.ShopView, "m_list"), "dataProvider"), "length"));
        Assert.That(ListCount(), Is.EqualTo(2));

        // Default BanText matches CClientPlatformBase::vfunc_37 (@0x140c75bb0, ms2clientplatformbase.cpp:311) == 1:
        // no rejection occurs unless a platform filter is hooked.
        var input = h.Child("m_inputSearch", c.ShopView);
        Assert.That(input, Is.Not.Null);
        Assert.That(c.OnCallback("onSearch", new object[] { banned }), Is.True);
        Assert.That(boxes, Is.Empty, "default platform filter allows search (vfunc_37 == 1)");
        Assert.That(c.OnCallback("onSearch", new object[] { "" }), Is.True);
        Assert.That(ListCount(), Is.EqualTo(2));

        // With a filter hooked: exact, mixed-case, and partial-substring matches trigger vfunc_80 (0x8b7 + clear input).
        c.BanText = text => checker.CheckMarketSearchText(text, out var msg) == 0 ? null : (msg ?? "");
        foreach (string probe in new[] { banned, banned.ToUpperInvariant(), "xx" + banned + "yy" })
        {
            boxes.Clear();
            h.Set(input, "text", probe);
            Assert.That(c.OnCallback("onSearch", new object[] { probe }), Is.True);
            Assert.That(boxes, Has.Count.EqualTo(1), $"banned search '{probe}' shows box 0x8b7");
            Assert.That(boxes[0].Msg, Is.EqualTo(model.Tables.Common(0x8b7)));
            Assert.That(Rt.ToString(h.Get(input, "text")), Is.EqualTo(""), $"m_inputSearch cleared for '{probe}'");
            Assert.That(ListCount(), Is.EqualTo(2), $"list untouched for '{probe}'");
        }

        // Non-ASCII / Korean ban-word table entry when present in the pack.
        if (packs.Exists("Xml", "string/kr/banword.xml") && packs.Read("Xml", "string/kr/banword.xml") is { Length: > 0 } krBytes)
        {
            var krChecker = Ms2.Formats.Text.BanTextChecker.FromPacks(packs, "kr");
            string krBanned = System.Xml.Linq.XDocument.Parse(Ms2.Formats.Text.PackXml.Text(krBytes)).Root.Elements("key")
                .Select(k => ((string)k.Attribute("name") ?? "").Trim())
                .FirstOrDefault(w => w.Length >= 2 && w.Any(ch => ch > 0x7f) && krChecker.CheckMarketSearchText(w, out _) != 0);
            if (!string.IsNullOrEmpty(krBanned))
            {
                c.BanText = text => krChecker.CheckMarketSearchText(text, out var msg) == 0 ? null : (msg ?? "");
                boxes.Clear();
                h.Set(input, "text", krBanned);
                Assert.That(c.OnCallback("onSearch", new object[] { krBanned }), Is.True);
                Assert.That(boxes, Has.Count.EqualTo(1), "non-ASCII banned search shows box 0x8b7");
                Assert.That(Rt.ToString(h.Get(input, "text")), Is.EqualTo(""), "m_inputSearch cleared for non-ASCII ban");
                Assert.That(ListCount(), Is.EqualTo(2));
                c.BanText = text => checker.CheckMarketSearchText(text, out var msg) == 0 ? null : (msg ?? "");
            }
        }

        // Clean search filters normally with no box.
        boxes.Clear();
        string itemName = model.Tables.ItemName(11300001);
        Assert.That(itemName, Is.Not.Empty);
        h.Set(input, "text", itemName);
        Assert.That(c.OnCallback("onSearch", new object[] { itemName }), Is.True);
        Assert.That(boxes, Is.Empty);
        Assert.That(ListCount(), Is.EqualTo(1), "clean search filters the list");

        // Clearing search to "" restores all products without calling BanText.
        Assert.That(c.OnCallback("onSearch", new object[] { "" }), Is.True);
        Assert.That(boxes, Is.Empty);
        Assert.That(ListCount(), Is.EqualTo(2));
    }
}
