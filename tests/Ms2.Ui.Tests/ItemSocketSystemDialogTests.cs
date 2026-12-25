using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;
using Maple2.PacketLib.Tools;

namespace Ms2.Ui.Tests;

/// <summary>The socket and gem window (uiitemsocketsystemdialog as UIItemSocketSystemDialog, UI 0x4f0a): the tabs, the gem put
/// on and taken off (asked, sent, then drawn only from the server's answer), the socket unlock stage, the gem upgrade stage
/// and the swap's take-off and put-on relay.</summary>
[DataFixture]
public class ItemSocketSystemDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static void Packs()
    {
        if (packs != null) return;
        packs = TestData.Packs(DataSets.Dir());
        src = TestData.Movies(packs);
    }

    static string Hex(IOutPacket p) { var w = new ByteWriter(); p.Write(w); return Convert.ToHexString(w.Buffer.AsSpan(0, w.Length).ToArray()); }

    const int AccessorySubtype = 0xc;   // a socket subtype (CanUseSocket); its gems need mask 4

    sealed class Rig
    {
        public ItemSocketSystemDialogController C = new();
        public List<IOutPacket> Sent = new();
        public List<MessageBoxData> Boxes = new();
        public List<string> Notices = new();
        public Dictionary<long, Item> Items = new();
        public Dictionary<int, List<Item>> Bags = new();
        public HashSet<long> Inventory = new();
        public int TagCount = 1000;
        public long Mesos = 1_000_000;
        public UiModel Model;
        public UiHost Host;
        public Player Player;
        public int GemId;

        public Rig(int tab, params int[] features)
        {
            Packs();
            Model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
            Model.Features.Add(Feature.ItemSocketSystem);
            foreach (var f in features) Model.Features.Add(f);
            GemId = Model.Tables.GemstoneUpgrades.ItemIds.OrderBy(i => i)
                .FirstOrDefault(i => (Model.Tables.GemstoneUpgrades.Find(i).Mask & 4) != 0);
            Assert.That(GemId, Is.Not.Zero, "no gemstone row for an accessory");
            C.Send = p => { Sent.Add(p); return true; };
            C.InventoryItems = cat => Bags.TryGetValue(cat, out var l) ? l : new List<Item>();
            C.FindItem = uid => Items.GetValueOrDefault(uid);
            C.InInventory = Inventory.Contains;
            C.CountByTag = _ => TagCount;
            C.Meso = () => Mesos;
            // the put-on and take-off boxes call FUN_141a024a0(0) (itemsocketsystemutil.cpp:1186, itemsocketsystempagesbase.cpp:1234); the
            // swap, transfer and unlock boxes come from the box factory without it, so Enter answers them
            C.ShowBox = b =>
            {
                Boxes.Add(b);
                Assert.That(b.EnterAllowed, Is.EqualTo(C.Page is not GemStoneManagePage), "Enter on box " + b.Type + ": " + b.Msg);
            };
            C.NoticeText += Notices.Add;
            C.SelectTab(tab);
            var (rt, p) = src.Open(C.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.TrimStart('$');
            Player = p;
            Host = new UiHost(p, C, Model);
            Bags.TryAdd(0, new List<Item>());
            Bags.TryAdd(GemBag, new List<Item>());
            Assert.That(Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) Player.Tick();
        }

        /// <summary>The gem category: 6 with the socket feature on (it always is here).</summary>
        public int GemBag => 6;

        /// <summary>A held accessory with a socket of <paramref name="max"/> slots, <paramref name="open"/> open, the first
        /// <paramref name="gems"/> of them holding the rig's gem.</summary>
        public Item Equip(long uid, int max = 3, int open = 2, int gems = 0)
        {
            var d = new ItemData { Id = 11200001, Type = 1, Subtype = AccessorySubtype };
            var it = Item.Create(d, 1);
            it.Uid = uid;
            var e = new EquipItem { Id = d.Id, Uid = uid, Socket = new ItemSocket { MaxSlot = max } };
            for (int i = 0; i < open; i++) e.Socket.Gems.Add(i < gems ? new SocketGem { GemId = GemId } : null);
            it.Record = e;
            Items[uid] = it; Inventory.Add(uid); Bags[0].Add(it);
            return it;
        }

        public Item Gem(long uid)
        {
            var it = Item.Create(new ItemData { Id = GemId, Type = 0xd }, 1);
            it.Uid = uid;
            Items[uid] = it; Inventory.Add(uid); Bags[GemBag].Add(it);
            return it;
        }

        /// <summary>The window again over the items the rig holds now (the pages read them on show).</summary>
        public void Show(int tab) => Call(ItemSocketSystemDialogController.ChangeTabCall, tab);

        public bool Call(string name, params object[] args) =>
            C.OnCallback(name, args.Select(a => a is int i ? (object)(double)i : a).ToArray());

        public void Answer(int button) { var b = Boxes[^1]; Boxes.RemoveAt(Boxes.Count - 1); b.Callback(button, b); }
    }

    static string[] Hexes(IEnumerable<IOutPacket> ps) => ps.Select(Hex).ToArray();

    /// <summary>An item given from outside is picked on the page its sockets are on: the gemstones, or the unlocking while none is open.</summary>
    [GameData]
    [Test]
    public void AnItemItIsOpenedForIsPickedOnItsPage()
    {
        var r = new Rig(0);
        var open = r.Equip(1); var shut = r.Equip(2, open: 0);
        void Pick(long uid) { r.C.Pick(uid); for (int i = 0; i < 10; i++) r.Player.Tick(); }
        Pick(1);
        Assert.That((r.C.Page, (r.C.Page as GemStoneManagePage)?.Selected), Is.EqualTo((r.C.Pages[1], open)));
        Pick(2);
        Assert.That(r.C.Page, Is.SameAs(r.C.Pages[2]));
        Assert.That(r.Sent.OfType<ItemSocketStageUnlockRequest>().Select(q => q.ItemUid), Is.EqualTo(new[] { shut.Uid }), "the server answers with the sockets to open");
        Assert.That(r.C.FirstItem, Is.Zero);
    }

    [GameData]
    [Test]
    public void EveryTabTurnsWithItsFeatureAndNothingIsSent()
    {
        var r = new Rig(2, ItemSocketSystemDialogController.TransferFeature, ItemSocketSystemDialogController.SwapFeature);
        Assert.That((r.C.IsClosed, r.C.Page), Is.EqualTo((false, r.C.Pages[2])), "the load shows the tab it opens on");
        for (int tab = 0; tab < 5; tab++)
        {
            r.Show(tab);
            Assert.That(r.C.Page, Is.SameAs(r.C.Pages[tab]), $"tab {tab}");
        }
        Assert.That((r.Sent.Count, r.Boxes.Count), Is.EqualTo((0, 0)));

        var off = new Rig(1);
        Assert.That((off.C.PageOf(3), off.C.PageOf(4)), Is.EqualTo(((ItemSocketSystemPage)null, (ItemSocketSystemPage)null)));
        Assert.That(off.C.Page, Is.SameAs(off.C.Pages[1]));
        off.Show(4);                                                         // a tab without its page keeps the old one
        Assert.That(off.C.Page, Is.SameAs(off.C.Pages[1]));
        off.C.SelectTab(0);                                                  // the movie's changeTab raises onChangeTab
        Assert.That(off.C.Page, Is.SameAs(off.C.Pages[0]));
    }

    [GameData]
    [Test]
    public void PutOnAsksSendsModeEightAndTheSlotTakesOnlyTheServersGem()
    {
        var r = new Rig(1);
        r.Equip(41); r.Gem(51);
        r.Show(1);
        var page = (GemStoneManagePage)r.C.Page;
        r.Call(GemStoneManagePage.SelectEquipmentCall, 0);
        Assert.That((page.Selected?.Uid, page.Sockets.Count, page.Gems.Count), Is.EqualTo(((long?)41, 3, 1)));
        r.Call(GemStoneManagePage.SelectGemCall, 0);
        Assert.That((r.Boxes.Count, r.Sent.Count), Is.EqualTo((1, 0)));
        r.Answer(1);                                                         // no: nothing sent
        Assert.That(r.Sent, Is.Empty);
        r.Call(GemStoneManagePage.SelectGemCall, 0);
        r.Answer(0);
        Assert.That(Hexes(r.Sent), Is.EqualTo(Hexes(new[] { new ItemSocketEquipGemRequest(41, 51, 0) })));
        Assert.That(Hex(r.Sent[0]).Substring(0, 2), Is.EqualTo("08"));
        Assert.That(page.Sockets[0].Gem, Is.Null, "nothing drawn before the answer");
        r.C.OnPacket(new ItemSocketSystemPacket(ItemSocketSystemOp.EquipGemResult) { Uid = 41, Slot = 0, Gem = new SocketGem { GemId = r.GemId } });
        Assert.That(page.Sockets[0].Gem?.ItemId, Is.EqualTo(r.GemId));
        Assert.That(page.Sockets[1].Gem, Is.Null);
        // the gem of a socket is made by its id, so its tooltip has the gem's constant option
        var gem = page.Sockets[0].Gem;
        var shown = r.Model.Tables.ItemOptions.ConstantOptionValues(gem.Data, gem.Rarity);
        Assert.That(shown, Is.Not.Empty, "the gem has no constant option to show");
        Assert.That(ItemOptionReader.Group(gem.Record.Options, ItemOptionReader.Constant), Is.EqualTo(shown));
    }

    [GameData]
    [Test]
    public void TakeOffAsksTheFeeSendsModeTenAndClearsOnlyOnTheAnswer()
    {
        var r = new Rig(1);
        r.Equip(41, gems: 1);
        r.Show(1);
        var page = (GemStoneManagePage)r.C.Page;
        r.Call(GemStoneManagePage.SelectEquipmentCall, 0);
        r.Call(GemStoneManagePage.SocketDelCall, 1);                         // an empty slot: refused, no box
        Assert.That((r.Boxes.Count, r.Notices.Count), Is.EqualTo((0, 1)));
        r.Call(GemStoneManagePage.SocketDelCall, 0);
        r.Answer(0);
        Assert.That(Hexes(r.Sent), Is.EqualTo(Hexes(new[] { new ItemSocketUnequipGemRequest(41, 0, 0) })));
        Assert.That(page.Sockets[0].Gem?.ItemId, Is.EqualTo(r.GemId), "kept until the answer");
        r.C.OnPacket(new ItemSocketSystemPacket(ItemSocketSystemOp.UnequipGemResult) { Uid = 41, Slot = 0, ItemUid = 77 });
        Assert.That(page.Sockets[0].Gem, Is.Null);
    }

    [GameData]
    [Test]
    public void TakeOffWithoutTheFeeOrItsMesoSendsNothing()
    {
        var r = new Rig(1) { TagCount = 0, Mesos = 0 };
        r.Equip(41, gems: 1);
        r.Show(1);
        r.Call(GemStoneManagePage.SelectEquipmentCall, 0);
        r.Call(GemStoneManagePage.SocketDelCall, 0);
        r.Answer(0);
        Assert.That((r.Sent.Count, r.Notices.Count), Is.EqualTo((0, 1)));
    }

    [GameData]
    [Test]
    public void UnlockStagesAnItemWithLockedSlots()
    {
        var r = new Rig(2);
        r.Equip(41, max: 3, open: 1);
        r.Show(2);
        var page = (SocketUnlockPage)r.C.Page;
        Assert.That(page.SourceItems.Select(i => i.Uid), Is.EqualTo(new long[] { 41 }));
        r.Call(SocketUnlockPage.SelectSourceCall, 0);
        Assert.That(Hexes(r.Sent), Is.EqualTo(Hexes(new[] { new ItemSocketStageUnlockRequest(41) })));
    }

    /// <summary>With the two piece cost the slot beside the bag shows an item made by the picked one's id and rarity: with the options of such an
    /// item, not with those the picked one has.</summary>
    [GameData]
    [Test]
    public void TheItemTheUnlockingAsksForHasItsMadeOptions()
    {
        const int Weapon = 15000001;
        var r = new Rig(2, 0xfd);
        var own = r.Equip(41, max: 3, open: 1);
        var it = Item.Create(r.Model.Tables.Items, Weapon, 2);
        it.Uid = own.Uid;
        it.Record = own.Record;
        it.Record.Options = ItemOptionReader.SameShape(new ItemTooltip(r.Model, 0).MadeRecord(it).Options);
        ItemOptionReader.Set(it.Record.Options, ItemOptionReader.Random, 0, 0, 77, false);
        r.Items[41] = it; r.Bags[0].Clear(); r.Bags[0].Add(it);
        r.Show(2);
        r.Call(SocketUnlockPage.SelectSourceCall, 0);
        r.C.OnPacket(new ItemSocketSystemPacket(ItemSocketSystemOp.StageUnlockResult) { ItemUid = 41 });
        // the slot's tooltip is that of any item made by the id and rarity: its attack, and not the picked one's 77
        var want = new ItemTooltip(r.Model, 0x6800);
        want.Fill(Item.Create(r.Model.Tables.Items, Weapon, 2));
        var shown = ((SocketUnlockPage)r.C.Page).GetSlotTooltip(SocketUnlockPage.IngredientEquipName);
        Assert.That(shown["statDescription"], Is.EqualTo(want.Data["statDescription"]));
        Assert.That(shown.TryGetValue("itemStatus", out var status) ? status : null, Is.EqualTo(want.Data.TryGetValue("itemStatus", out var made) ? made : null));
    }

    sealed class CountProbe : ItemSocketSystemPage
    {
        public int Owned(Item item, Item excluded) => GetOwnedItemCount(item, excluded);
    }

    [Test]
    public void TheExcludedItemLeavesTheCountItWouldBeIn()
    {
        // @0x140f6e580: the excluded item is flagged around the count, so a tag count drops it under any id of that tag
        var c = new ItemSocketSystemDialogController { CountByTag = _ => 5, CountOf = (_, _) => 5, InInventory = _ => true };
        var probe = new CountProbe();
        probe.Attach(c);
        Item Make(long uid, int id, string tag, int rarity = 1)
        {
            var it = Item.Create(new ItemData { Id = id, StringTag = tag }, rarity);
            it.Uid = uid;
            return it;
        }
        var fragment = Make(1, 100, "PetEXP");
        Assert.That(probe.Owned(fragment, Make(2, 200, "PetEXP")), Is.EqualTo(4), "another id of the same tag");
        Assert.That(probe.Owned(fragment, Make(3, 200, "Enix")), Is.EqualTo(5), "another tag");
        var plain = Make(4, 300, "", 2);
        Assert.That(probe.Owned(plain, Make(5, 300, "", 2)), Is.EqualTo(4), "the same id and grade");
        Assert.That(probe.Owned(plain, Make(6, 300, "", 3)), Is.EqualTo(5), "the same id at another grade");
    }

    [GameData]
    [Test]
    public void ATabWithoutItsPageLeavesTheOldPageHidden()
    {
        // FUN_140f69a60: the old page's vfunc_1, then a null page returns before any vfunc_4, so nothing is shown again
        var r = new Rig(1);
        var manage = r.Host.Child("m_gemStoneManagePage", r.Host.Entity);
        Assert.That(manage, Is.Not.Null, "the manage page clip");
        Assert.That(Rt.ToBoolean(r.Host.Get(manage, "visible")), Is.True, "the manage page is shown on open");
        r.Show(4);                                                           // the swap feature is off: no page
        Assert.That(r.C.Page, Is.SameAs(r.C.Pages[1]), "the old page stays the page");
        Assert.That(Rt.ToBoolean(r.Host.Get(manage, "visible")), Is.False, "the old page stays hidden");
    }

    [GameData]
    [Test]
    public void AnUpgradeAnswerWithoutAGemLeavesTheSocketAlone()
    {
        // FUN_140f787a0: if (!item->GetSocket()->SetGemInfo(slot, info)) return; a null gem is refused (itemsocket.cpp:532)
        var r = new Rig(0);
        var it = r.Equip(41, open: 2, gems: 1);
        r.Show(0);
        r.C.OnPacket(new ItemSocketSystemPacket(ItemSocketSystemOp.GemUpgradeResult) { Uid = 41, Slot = 0, Success = true, Gem = null });
        Assert.That(it.Record.Socket.Gems[0]?.GemId, Is.EqualTo(r.GemId), "the slot keeps its gem");
        r.C.OnPacket(new ItemSocketSystemPacket(ItemSocketSystemOp.GemUpgradeResult) { Uid = 41, Slot = 0, Success = true, Gem = new SocketGem { GemId = r.GemId + 1 } });
        Assert.That(it.Record.Socket.Gems[0]?.GemId, Is.EqualTo(r.GemId + 1), "a gem is set");
    }

    sealed class SaleProbe : ItemSocketSystemPage
    {
        public (int Enabled, uint Rate) Gem(uint mask) { var p = GemStoneUpgradeSale(mask); return (p.Enabled, p.Rate); }
        public (int Enabled, uint Rate) Unlock(Item item) { var p = SocketUnlockSaleOf(item); return (p.Enabled, p.Rate); }
        public int NeedGem(int count, uint mask) => NeededCount(count, GemStoneUpgradeSale(mask));
        public int NeedUnlock(int count, Item item) => NeededCount(count, SocketUnlockSaleOf(item));
        public string DescGem(uint mask) => SaleDesc(GemStoneUpgradeSale(mask));
        public string DescUnlock(Item item) => SaleDesc(SocketUnlockSaleOf(item));
    }

    [GameData]
    [Test]
    public void TheGemUpgradeSaleIsTheLargerOfTheGameRuleAndTheAbility()
    {
        // FUN_140627a20: code 1 for the SaleGemStoneUpgrade rule's rate, 2 for the SA 0xac rate, none on a mask 8 gem; the
        // counts through FUN_140627b80 (capped at IngredientFeeReduceLimit, at least 1)
        var r = new Rig(0);
        var probe = new SaleProbe();
        probe.Attach(r.C);
        uint rule = 0; float ability = 0f;
        r.C.GemStoneUpgradeSaleRate = () => rule;
        r.C.AbilityRate = t => t == 0xac ? ability : 0f;
        Assert.That(probe.Gem(0), Is.EqualTo((0, 0u)));
        Assert.That(probe.NeedGem(10, 0), Is.EqualTo(10));
        Assert.That(probe.DescGem(0), Is.Empty);
        rule = 3000; ability = 0.2f;
        Assert.That(probe.Gem(0), Is.EqualTo((1, 3000u)), "the rule's rate is larger");
        Assert.That(probe.NeedGem(10, 0), Is.EqualTo(7));
        string ruleText = probe.DescGem(0);
        Assert.That(ruleText, Is.Not.Empty);
        rule = 1000;
        Assert.That(probe.Gem(0), Is.EqualTo((2, 2000u)), "the ability's rate is larger");
        Assert.That(probe.NeedGem(10, 0), Is.EqualTo(8));
        Assert.That(probe.DescGem(0), Is.Not.Empty.And.Not.EqualTo(ruleText), "the SA text");
        Assert.That(probe.Gem(8), Is.EqualTo((0, 0u)), "mask 8 takes no sale");
        Assert.That(probe.NeedGem(10, 8), Is.EqualTo(10));
        rule = 9000;
        float limit = r.Model.Tables.IngredientFeeReduceLimit;
        Assert.That(probe.NeedGem(10, 0), Is.EqualTo(ItemRemakeOptionDialogController.DiscountedIngredientCount(10, 9000, limit)));
        Assert.That(probe.NeedGem(1, 0), Is.EqualTo(1), "at least one");
    }

    [GameData]
    [Test]
    public void TheSocketUnlockSaleIsTheAbilityOnlyAndNoneOnASkin()
    {
        // FUN_140627ac0: no game rule (rate 0), the SA 0xb3 bonus as code 2, none for an item with a skin type
        var r = new Rig(2);
        var probe = new SaleProbe();
        probe.Attach(r.C);
        float ability = 0f;
        r.C.GemStoneUpgradeSaleRate = () => 5000;
        r.C.AbilityRate = t => t == 0xb3 ? ability : 0f;
        var plain = r.Equip(61);
        var skin = Item.Create(new ItemData { Id = 11200002, Type = 1, Subtype = AccessorySubtype, SkinType = 1 }, 1);
        Assert.That(probe.Unlock(plain), Is.EqualTo((0, 0u)), "the gem upgrade rule is not the unlock's");
        Assert.That(probe.NeedUnlock(200, plain), Is.EqualTo(200));
        Assert.That(probe.DescUnlock(plain), Is.Empty);
        ability = 0.1f;
        Assert.That(probe.Unlock(plain), Is.EqualTo((2, 1000u)));
        Assert.That(probe.NeedUnlock(200, plain), Is.EqualTo(180));
        Assert.That(probe.DescUnlock(plain), Is.Not.Empty);
        Assert.That(probe.Unlock(skin), Is.EqualTo((0, 0u)), "a skin takes no sale");
        Assert.That(probe.NeedUnlock(690, skin), Is.EqualTo(690));
    }

    /// <summary>The entries of the movie's own list (its data provider): what the player sees as tiles.</summary>
    static int Tiles(Rig r, params string[] path)
    {
        object at = r.Host.Entity;
        foreach (string child in path) at = r.Host.Child(child, at);
        Assert.That(at, Is.Not.Null, string.Join(".", path));
        var provider = r.Host.Get(at, "dataProvider");
        return Rt.IsNullish(provider) ? 0 : Convert.ToInt32(r.Host.Get(provider, "length"));
    }

    [GameData]
    [TestCase(1, new[] { "m_gemStoneManagePage", "m_slots1", "m_itemBag" })]
    [TestCase(0, new[] { "m_gemStoneUpgradePage", "m_itemBag" })]
    public void AGemThatComesOrGoesWhileThePageIsOpenChangesTheMoviesList(int tab, string[] list)
    {
        var r = new Rig(tab);
        r.Equip(41);
        r.Show(tab);
        IReadOnlyList<Item> Gems() => r.C.Page is GemStoneManagePage m ? m.Gems : ((GemStoneUpgradePage)r.C.Page).Gems;
        void Same(int count, string when)
        {
            r.Player.Tick();
            Assert.That((Gems().Count, Tiles(r, list)), Is.EqualTo((count, count)), when);
        }
        Same(0, "no gem held");
        var first = r.Gem(51);
        r.C.ItemAdded(first);
        Same(1, "a gem taken off into an empty list");
        var second = r.Gem(52);
        r.C.ItemAdded(second);
        Same(2, "a second gem");
        r.C.ItemAdded(second);
        Same(2, "the same gem again");
        r.C.ItemRemoved(first, false);
        Same(1, "a gem put on");
        Assert.That(Gems()[0].Uid, Is.EqualTo(52));
        r.C.ItemRemoved(second, false);
        Same(0, "the last gem put on");
        r.C.ItemAdded(first);
        Same(1, "and off again");
    }

    [GameData]
    [Test]
    public void AnItemThatGoesLeavesTheUnlockPagesList()
    {
        var r = new Rig(2);
        var gone = r.Equip(41, max: 3, open: 1); r.Equip(42, max: 3, open: 1);
        r.Show(2);
        var page = (SocketUnlockPage)r.C.Page;
        string[] list = { "m_socketUnlockPage", "m_slots0", "m_itemBag" };
        r.Player.Tick();
        Assert.That((page.SourceItems.Count, Tiles(r, list)), Is.EqualTo((2, 2)));
        r.C.ItemRemoved(gone, false);
        r.Player.Tick();
        Assert.That((page.SourceItems.Count, Tiles(r, list)), Is.EqualTo((1, 1)));
    }

    [GameData]
    [Test]
    public void UpgradeStagesABagGemWithoutAnEquipment()
    {
        var r = new Rig(0);
        r.Gem(51);
        r.Show(0);
        var page = (GemStoneUpgradePage)r.C.Page;
        Assert.That(page.Gems.Select(g => g.Uid), Is.EqualTo(new long[] { 51 }));
        r.Call(GemStoneUpgradePage.IndexChangeSlotCall, 0);
        if (r.Model.Tables.GemstoneUpgrades.IsLastTier(r.Model.Tables.GemstoneUpgrades.Find(r.GemId)))
            Assert.That(r.Sent, Is.Empty);
        else
            Assert.That(Hexes(r.Sent), Is.EqualTo(Hexes(new[] { new ItemSocketGemUpgradeRequest(true, 0, 0xff, 51) })));
    }

    [GameData]
    [Test]
    public void SwapTakesTheGemsOffAndPutsEachReturnedGemOnTheTarget()
    {
        var r = new Rig(4, ItemSocketSystemDialogController.SwapFeature);
        r.Equip(41, max: 2, open: 1, gems: 1);
        r.Equip(42, max: 2, open: 1);
        r.Show(4);
        var page = (GemStoneSwapPage)r.C.Page;
        if (r.Host.Child("m_gemStoneSwapPage") == null)
        {
            // a movie without the swap page (vfunc_7 finds no root): the page lists nothing and its calls send nothing
            Assert.That((page.HasRoot, page.SourceItems.Count), Is.EqualTo((false, 0)));
            r.Call(GemStoneSwapPage.SelectSourceCall, 0);
            r.Call(GemStoneSwapPage.SwapCall);
            Assert.That((r.Sent.Count, r.Boxes.Count), Is.EqualTo((0, 0)));
            return;
        }
        Assert.That(page.SourceItems.Select(i => i.Uid), Is.EqualTo(new long[] { 41 }));
        r.Call(GemStoneSwapPage.SelectSourceCall, 0);
        Assert.That(page.TargetItems.Select(i => i.Uid), Is.EqualTo(new long[] { 42 }));
        r.Call(GemStoneSwapPage.SelectTargetCall, 0);
        r.Call(GemStoneSwapPage.SwapCall);
        r.Answer(0);
        Assert.That(Hexes(r.Sent), Is.EqualTo(Hexes(new[] { new ItemSocketUnequipGemRequest(41, 0, 0) })));
        r.Inventory.Add(77);                                                 // the gem the server returned to the bag
        r.C.OnPacket(new ItemSocketSystemPacket(ItemSocketSystemOp.UnequipGemResult) { Uid = 41, Slot = 0, ItemUid = 77 });
        Assert.That(Hexes(r.Sent.Skip(1)), Is.EqualTo(Hexes(new[] { new ItemSocketEquipGemRequest(42, 77, 0) })));
    }

    [Test]
    public void TransferCostsTwoHundredPerOpenSlotOfASkinOnly()
    {
        Assert.That(SocketTransferPage.TransferCost(3, 1), Is.EqualTo((0x58, 600)));
        Assert.That(SocketTransferPage.TransferCost(3, 0), Is.EqualTo((0x58, 0)));
    }


    // FUN_1406284f0 (itemsocketsystemutil.cpp:509): rate, skin type, region, count
    [TestCase(5, 0, 0, 18)]
    [TestCase(5, 0, 2, 18)]
    [TestCase(5, 0, 3, 2600)]
    [TestCase(7, 0, 3, 5000)]
    [TestCase(8, 0, 3, 8000)]
    [TestCase(10, 0, 3, 15000)]
    [TestCase(10, 1, 3, 0)]
    public void TheGemFeeDependsOnTheRegion(int rate, int skin, int region, int count) =>
        Assert.That(GemStoneManagePage.FeeCount(rate, skin, region), Is.EqualTo(count));

    // GetSocketUnlockCost (itemsocketsystemutil.cpp:545): the level term counts to 56, not at all with the Chinese client
    [TestCase(4, 70, 0, 0, 320)]
    [TestCase(4, 70, 0, 3, 200)]
    [TestCase(5, 53, 0, 0, 520)]
    [TestCase(5, 53, 0, 3, 400)]
    [TestCase(5, 53, 1, 3, 690)]
    public void TheUnlockCostDependsOnTheRegion(int rarity, int level, int skin, int region, int count) =>
        Assert.That(SocketUnlockPage.UnlockCost(rarity, level, skin, region).Single().Count, Is.EqualTo(count));
}
