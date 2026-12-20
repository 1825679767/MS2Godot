using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The lapenshard window's item bag panel and equip by drop or right-click (needs MS2_DATA). The item ids come from the
/// data's itemLapenshardUpgrade rows, so no id or text is assumed.</summary>
[DataFixture]
public class LapenshardItemBagTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static List<(int Id, int Mask, int Group)> rows { get => rowsBySet.Value; set => rowsBySet.Value = value; }
    static readonly PerDataSet<List<(int Id, int Mask, int Group)>> rowsBySet = new();
    static List<string> seen => seenBySet.Value ??= new();
    static readonly PerDataSet<List<string>> seenBySet = new();

    static PackSet Packs()
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
        }
        return packs;
    }

    /// <summary>The table's usable single-kind lapenshards (a row, item data, any-job and level 1 items).</summary>
    static List<(int Id, int Mask, int Group)> Rows(GameTables t)
    {
        if (rows != null) return rows;
        rows = new();
        seen.Clear();
        var lp = TablePath.Resolve(Packs(), "itemlapenshardupgrade.xml");
        var root = GameStrings.Parse(Packs().Read("Xml", lp)).Root;
        foreach (var e in root.Elements("key"))
        {
            if (!FeatureElements.IsAvailable(Packs(), e)) continue;
            int id = ItemData.Atoi((string)e.Attribute("ItemId") ?? "0");
            int g = ItemData.Atoi((string)e.Attribute("LapenGroupID") ?? "0");
            var m = t.Lapenshards.Mask(id) ?? 0;
            var d = t.Items.Get(id);
            seen.Add($"{id}:g{g}:m{m}:{(d == null ? "nodata" : $"t{d.Type}:job{d.IsJobAllowed(10)}:lv{d.LevelLimit}")}");
            if (id == 0 || g == 0 || d == null || !d.IsLapenshard || m == 0) continue;
            if (!d.IsJobAllowed(10) || !d.IsLevelAllowed(99)) continue;
            rows.Add((id, (int)m, g));
        }
        return rows;
    }

    sealed class Rig
    {
        public UiHost Host; public LapenshardSystemController C; public LapenshardEquipTabPage Page;
        public List<IOutPacket> Sent = new(); public List<string> Boxes = new(); public List<string> Notices = new(); public List<int> Codes = new();
        public List<Item> Bag = new(); public UiModel Model; public Action Tick;
    }

    static Rig Load(Func<GameTables, (int, int)[]> worn, Func<GameTables, IEnumerable<Item>> inventory, bool battle = false, Func<Item, bool> canUse = null, Func<GameTables, Func<Item, bool>> canUseFor = null, bool withUpgrade = false)
    {
        var tables = GameTables.Shared(Packs(), "en");
        var model = new UiModel(tables) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(Packs(), f), HasLocalPlayer = true };
        model.Player.Level = 99; model.Player.JobGroup = 10;
        model.Player.Lapenshards.Apply(new LapenshardMessage.Worn(worn(tables)));
        var r = new Rig { Model = model, Bag = inventory(tables).ToList() };
        var c = new LapenshardSystemController
        {
            Text = k => k,
            Send = p => { r.Sent.Add(p); return true; },
            InBattle = () => battle,
            CanUseItem = canUseFor?.Invoke(tables) ?? canUse ?? (_ => true),
            ShowBox = b => r.Boxes.Add(b.Msg),
            InventoryItems = cat => cat == 0xd ? r.Bag : Array.Empty<Item>(),
        };
        c.NoticeText += r.Notices.Add;
        c.NoticeCode += r.Codes.Add;
        r.C = c;
        r.Page = new LapenshardEquipTabPage();
        c.AddTab(r.Page);
        if (withUpgrade) c.AddTab(new LapenshardUpgradeTabPage { CountItems = (_, _) => 0, CountByTag = _ => 0 });
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        r.Host = new UiHost(p, c, model); r.Tick = () => { for (int i = 0; i < 30; i++) p.Tick(); };
        Assert.That(r.Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        return r;
    }

    static Item Make(GameTables t, int id, long uid)
    {
        var it = Item.Create(t.Items, id, 0);
        it.Uid = uid;
        return it;
    }

    static (int Id, int Mask, int Group) Pick(GameTables t, int mask, int notGroup = -1, int notId = -1)
    {
        var rs = Rows(t);
        foreach (var r in rs) if (r.Mask == mask && r.Group != notGroup && r.Id != notId) return r;
        Assert.Fail($"no row mask {mask}; usable {rs.Count}; rows seen {seen.Count}: {string.Join(" ", seen.Take(12))}");
        return default;
    }

    [Test]
    [GameData]
    public void TheBagListsTheUsableLapenshardsOfTheInventoryByName()
    {
        var r = Load(_ => Array.Empty<(int, int)>(), t =>
        {
            var a = Pick(t, 1); var b = Pick(t, 2);
            return new[] { Make(t, a.Id, 11), Make(t, b.Id, 12), Make(t, a.Id, 13) };
        }, canUse: it => it.Uid != 13);
        Assert.That(r.Page.BagItems.Select(i => i.Uid), Is.EqualTo(new long[] { 11, 12 }));
        Assert.That(r.Page.GetBagSlotBindings(LapenshardEquipTabPage.ItemBag),
            Is.EqualTo(new[] { "LapenshardItemSlotBag.0", "LapenshardItemSlotBag.1" }));
        Assert.That(r.Page.GetBinding("LapenshardItemSlotBag.0"), Is.Not.Null);
        Assert.That(r.Page.GetBinding("LapenshardItemSlotBag.2"), Is.Null);
    }

    [Test]
    [GameData]
    public void TheSlotsCarryTheClientsLapenshardSlotFlags()
    {
        // LapenshardSlot::vfunc_8 (lapenshardslot.cpp:348): a bag item is 0x49|0x24 (+count/disable/seal/equip marks, no enchant or
        // grade background clears); a worn slot is 0x49, +0x400 when its mask is not 1, +0x2000, and its grade is 0
        var r = Load(t => new[] { (1, Pick(t, 1).Id), (3, Pick(t, 2).Id) }, t => new[] { Make(t, Pick(t, 1).Id, 11) });
        var h = r.Host;
        var bag = r.Page.GetBinding("LapenshardItemSlotBag.0");
        Assert.That(bag, Is.Not.Null);
        Assert.That(h.Get(bag, "itemCount"), Is.Not.Null);
        Assert.That(h.Get(bag, "dropShadowDisable"), Is.Not.EqualTo(1), "the bag slot has no drop shadow flag");
        Assert.That(h.Get(bag, "disableDrag"), Is.Not.EqualTo(1), "kind 1 leaves 0x400 off");
        var red = r.Page.GetBinding(LapenshardEquipTabPage.SlotName(0));
        var blue = r.Page.GetBinding(LapenshardEquipTabPage.SlotName(2));
        Assert.That(red, Is.Not.Null);
        Assert.That(blue, Is.Not.Null);
        Assert.That(h.Get(red, "dropShadowDisable"), Is.EqualTo(1), "0x2000");
        Assert.That(h.Get(blue, "dropShadowDisable"), Is.EqualTo(1));
        Assert.That(h.Get(red, "disableDrag"), Is.Not.EqualTo(1), "a red slot's mask is 1");
        Assert.That(h.Get(blue, "disableDrag"), Is.EqualTo(1), "0x400 when the mask is not 1");
        Assert.That(h.Get(red, "itemGrade"), Is.EqualTo(0), "SetItemGrade(0)");
        Assert.That(h.Get(blue, "itemGrade"), Is.EqualTo(0));
    }

    [Test]
    [GameData]
    public void ADropOnASlotOfTheKindSendsTheEquip()
    {
        var r = Load(_ => Array.Empty<(int, int)>(), t => new[] { Make(t, Pick(t, 2).Id, 21) });
        r.C.SlotDroppedOn("LapenshardEquipSlotBag.2", "LapenshardItemSlotBag.0", r.C);        // slot 3 is blue
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { new LapenshardEquip(3, 21) }));
    }

    [Test]
    [GameData]
    public void ADropOnAnotherKindShowsTheNoticeAndSendsNothing()
    {
        var r = Load(_ => Array.Empty<(int, int)>(), t => new[] { Make(t, Pick(t, 2).Id, 21) });
        r.C.SlotDroppedOn("LapenshardEquipSlotBag.0", "LapenshardItemSlotBag.0", r.C);        // slot 1 is red
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.Codes, Is.EqualTo(new[] { 0xd3 }));
    }

    [Test]
    [GameData]
    public void ADropOnABagSlotOrFromAnEquipSlotSendsNothing()
    {
        var r = Load(t => new[] { (1, Pick(t, 1).Id) }, t => new[] { Make(t, Pick(t, 1).Id, 21) });
        r.C.SlotDroppedOn("LapenshardItemSlotBag.0", "LapenshardItemSlotBag.0", r.C);
        r.C.SlotDroppedOn("LapenshardEquipSlotBag.1", "LapenshardEquipSlotBag.0", r.C);
        Assert.That(r.Sent, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheSameItemOrAnotherGroupWornRefusesWithTheNotice()
    {
        // slot 1 holds the very item: a worn lapenshard of the group, itemId == current
        var same = Load(t => new[] { (1, Pick(t, 1).Id) }, t => new[] { Make(t, Pick(t, 1).Id, 21) });
        same.C.SlotDroppedOn("LapenshardEquipSlotBag.0", "LapenshardItemSlotBag.0", same.C);
        Assert.That(same.Sent, Is.Empty);
        Assert.That(same.Notices, Is.EqualTo(new[] { "s_msg_shortcutkey_invalid_already_same_lapenshard" }));
        // slot 2 holds the group, the target slot 1 holds another group
        var other = Load(t => { var a = Pick(t, 1); return new[] { (1, Pick(t, 1, a.Group).Id), (2, a.Id) }; },
            t => new[] { Make(t, Pick(t, 1).Id, 22) });
        other.C.SlotDroppedOn("LapenshardEquipSlotBag.0", "LapenshardItemSlotBag.0", other.C);
        Assert.That(other.Sent, Is.Empty);
        Assert.That(other.Notices, Has.Count.EqualTo(1));
    }

    [Test]
    [GameData]
    public void TheDropTargetKindIsTheWornItemsKindNotTheSlots()
    {
        // slot 1 is a red slot but wears a blue (a packet can put any table id there): the drop kind is the worn item's mask
        var r = Load(t => new[] { (1, Pick(t, 2).Id) }, t =>
        {
            var worn = Pick(t, 2);
            return new[] { Make(t, Pick(t, 2, worn.Group, worn.Id).Id, 41), Make(t, Pick(t, 1).Id, 42) };
        });
        r.C.SlotDroppedOn("LapenshardEquipSlotBag.0", "LapenshardItemSlotBag.0", r.C);        // another blue
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { new LapenshardEquip(1, 41) }));
        Assert.That(r.Codes, Is.Empty);
        r.C.SlotDroppedOn("LapenshardEquipSlotBag.0", "LapenshardItemSlotBag.1", r.C);        // a red
        Assert.That(r.Sent, Has.Count.EqualTo(1), "the red sends nothing");
        Assert.That(r.Codes, Is.EqualTo(new[] { 0xd3 }));
    }

    [Test]
    [GameData]
    public void ASameGroupItemOfAnotherLevelReplacesTheWornOne()
    {
        var pair = new Func<GameTables, ((int Id, int Mask, int Group) A, (int Id, int Mask, int Group) B)>(t =>
        {
            var rs = Rows(t);
            foreach (var a in rs) foreach (var b in rs) if (a.Mask == 1 && b.Mask == 1 && a.Group == b.Group && a.Id != b.Id) return (a, b);
            Assert.Ignore("the data has no two red lapenshards of one group");
            return default;
        });
        var r = Load(t => new[] { (1, pair(t).A.Id) }, t => new[] { Make(t, pair(t).B.Id, 31) });
        r.C.SlotDroppedOn("LapenshardEquipSlotBag.0", "LapenshardItemSlotBag.0", r.C);
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { new LapenshardEquip(1, 31) }));
    }

    [Test]
    [GameData]
    public void ARightClickTakesTheEmptySlotOfTheKindElseTheFirst()
    {
        var r = Load(t => new[] { (1, Pick(t, 1).Id) }, t => new[] { Make(t, Pick(t, 1, Pick(t, 1).Group).Id, 41) });
        Assert.That(r.C.OnCallback("notifySlotUse", new object[] { "LapenshardItemSlotBag.0", 1 }), Is.True);
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { new LapenshardEquip(2, 41) }));          // slot 1 is taken, 2 is empty
        var full = Load(t => new[] { (1, Pick(t, 1).Id), (2, Pick(t, 1).Id) }, t => new[] { Make(t, Pick(t, 1).Id, 42) });
        full.C.OnCallback("notifySlotUse", new object[] { "LapenshardItemSlotBag.0", 1 });
        Assert.That(full.Sent, Is.Empty, "both red slots hold the same item: the same-group notice");
        Assert.That(full.Notices, Has.Count.EqualTo(1));
    }

    [Test]
    [GameData]
    public void ALeftClickOrAnEmptyEquipSlotRightClickSendsNothing()
    {
        var r = Load(_ => Array.Empty<(int, int)>(), t => new[] { Make(t, Pick(t, 1).Id, 41) });
        var put = new List<int>();
        r.C.RegisterShortcut = put.Add;
        r.C.OnCallback("notifySlotUse", new object[] { "LapenshardItemSlotBag.0", 0 });
        Assert.That(r.C.OnCallback("notifySlotUse", new object[] { "LapenshardEquipSlotBag.0", 1 }), Is.False);
        Assert.That(r.Sent, Is.Empty);
        Assert.That(put, Is.Empty);
        Assert.That(r.Notices, Is.Empty);
    }

    // SkillSlot::vfunc_18's lapenshard branch (skillslot.cpp:612-640): a worn red slot's lapenshard in the equipped table gives its
    // skill to a quick slot it is dropped on; a worn blue or green one, an empty slot and a bag slot give nothing, without a notice.
    [Test]
    [GameData]
    public void AWornRedSlotGivesItsSkillToAQuickSlotAndNothingElseDoes()
    {
        var r = Load(t => new[] { (3, Pick(t, 2).Id), (5, Pick(t, 4).Id) }, t => new[] { Make(t, Pick(t, 1).Id, 41) });
        var tables = r.Model.Tables;
        var red = Rows(tables).First(x => x.Mask == 1);
        Assert.That(r.C.QuickSlotSkillOf("LapenshardEquipSlotBag.0"), Is.Zero, "an empty slot");
        r.Model.Player.Lapenshards.Apply(new LapenshardMessage.Equipped(1, red.Id));
        Assert.That(r.C.QuickSlotSkillOf("LapenshardEquipSlotBag.0"), Is.EqualTo(tables.Items.Get(red.Id).SkillId));
        Assert.That(r.C.QuickSlotSkillOf("LapenshardEquipSlotBag.2"), Is.Zero, "a blue slot");
        Assert.That(r.C.QuickSlotSkillOf("LapenshardEquipSlotBag.4"), Is.Zero, "a green slot");
        Assert.That(r.C.QuickSlotSkillOf("LapenshardItemSlotBag.0"), Is.Zero, "a bag slot");
        Assert.That(r.Notices, Is.Empty);
    }

    // LapenshardSlot::vfunc_14's equip slot branch (lapenshardslot.cpp:195-206): every red lapenshard worn in a red slot puts its
    // item's skill alone on the quick slots (FUN_14092fac0); a worn lapenshard of another mask gives
    // s_msg_shortcutkey_invalid_lapenshard and puts nothing on; nothing is sent to the lapenshard handler either way.
    [Test]
    [GameData]
    public void AnEquipSlotRightClickPutsTheWornRedLapenshardsSkillOn()
    {
        var r = Load(t => new[] { (3, Pick(t, 2).Id), (5, Pick(t, 4).Id) }, _ => Array.Empty<Item>());
        var put = new List<int>();
        r.C.RegisterShortcut = put.Add;
        var tables = r.Model.Tables;
        var reds = Rows(tables).Where(x => x.Mask == 1).ToList();
        Assert.That(reds, Is.Not.Empty);
        foreach (var red in reds)
        {
            r.Model.Player.Lapenshards.Apply(new LapenshardMessage.Equipped(1, red.Id));
            Assert.That(r.C.OnCallback("notifySlotUse", new object[] { "LapenshardEquipSlotBag.0", 1 }), Is.True, $"item {red.Id}");
        }
        Assert.That(put, Is.EqualTo(reds.Select(x => tables.Items.Get(x.Id).SkillId).ToList()));
        put.Clear();
        Assert.That(r.C.OnCallback("notifySlotUse", new object[] { "LapenshardEquipSlotBag.2", 1 }), Is.False);   // blue
        Assert.That(r.C.OnCallback("notifySlotUse", new object[] { "LapenshardEquipSlotBag.4", 1 }), Is.False);   // green
        Assert.That(r.Notices, Is.EqualTo(new[] { "s_msg_shortcutkey_invalid_lapenshard", "s_msg_shortcutkey_invalid_lapenshard" }));
        Assert.That(put, Is.Empty);
        Assert.That(r.Sent, Is.Empty);
    }

    // MyPC::FUN_14152f860 (mypc.cpp:4254): an id counted by EquipLapenshard, gone once its last slot is unequipped.
    [Test]
    [GameData]
    public void TheEquippedCheckFollowsTheCountTable()
    {
        var r = Load(t => new[] { (1, Pick(t, 1).Id) }, _ => Array.Empty<Item>());
        int id = Pick(r.Model.Tables, 1).Id;
        Assert.That(r.C.LapenshardEquipped(id), Is.True);
        r.Model.Player.Lapenshards.Apply(new LapenshardMessage.Equipped(2, id));
        r.Model.Player.Lapenshards.Apply(new LapenshardMessage.Unequipped(1));
        Assert.That(r.C.LapenshardEquipped(id), Is.True, "still counted once");
        r.Model.Player.Lapenshards.Apply(new LapenshardMessage.Unequipped(2));
        Assert.That(r.C.LapenshardEquipped(id), Is.False);
    }

    [Test]
    [GameData]
    public void InBattleTheEquipShowsTheBoxAndSendsNothing()
    {
        var r = Load(_ => Array.Empty<(int, int)>(), t => new[] { Make(t, Pick(t, 1).Id, 41) }, battle: true);
        r.C.OnCallback("notifySlotUse", new object[] { "LapenshardItemSlotBag.0", 1 });
        r.C.SlotDroppedOn("LapenshardEquipSlotBag.0", "LapenshardItemSlotBag.0", r.C);
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.Boxes, Has.Count.EqualTo(2));
    }

    [Test]
    [GameData]
    public void DraggingABagSlotLightsItsKindAndTheReleaseClearsIt()
    {
        var r = Load(_ => Array.Empty<(int, int)>(), t => new[] { Make(t, Pick(t, 4).Id, 51) });
        r.C.SlotDragStarted("LapenshardItemSlotBag.0");
        Assert.That(r.C.SelectedKind, Is.EqualTo(4));
        r.C.SlotDragDone("LapenshardItemSlotBag.0");
        Assert.That(r.C.SelectedKind, Is.EqualTo(0));
    }

    static Func<GameTables, Func<Item, bool>> HudFeed(long now) => t =>
        LapenshardSystemController.CanUseFrom(t.Items, () => new PcItemUse.Pc { ServerTime = () => now });

    static Item MakeRecord(GameTables t, int id, long uid, long expiry)
    {
        var it = Make(t, id, uid);
        it.Record = new EquipItem { Id = id, Uid = uid, ExpiryTime = expiry };
        return it;
    }

    [Test]
    [GameData]
    public void AnExpiredLapenshardIsNotListedAndADropOrRightClickSendsNothing()
    {
        // HudFeed is the factory the HUD hands to the controller (the window's CanUseItem)
        var r = Load(_ => Array.Empty<(int, int)>(), t => new[] { MakeRecord(t, Pick(t, 1).Id, 61, expiry: 500), MakeRecord(t, Pick(t, 2).Id, 62, expiry: 0) },
            canUseFor: HudFeed(1000));
        Assert.That(r.Page.BagItems.Select(i => i.Uid), Is.EqualTo(new long[] { 62 }));
        r.C.SlotDroppedOn("LapenshardEquipSlotBag.0", "LapenshardItemSlotBag.1", r.C);
        r.C.OnCallback("notifySlotUse", new object[] { "LapenshardItemSlotBag.1", 1 });
        Assert.That(r.Sent, Is.Empty);
        var live = Load(_ => Array.Empty<(int, int)>(), t => new[] { MakeRecord(t, Pick(t, 1).Id, 63, expiry: 5000) }, canUseFor: HudFeed(1000));
        Assert.That(live.Page.BagItems.Select(i => i.Uid), Is.EqualTo(new long[] { 63 }), "an unexpired item lists");
    }

    [Test]
    [GameData]
    public void AReplacedIdIsNeverCountedDownSoItsGroupStaysWorn()
    {
        // EquipLapenshard counts an id up and never counts a replaced id down (mypc.cpp:4195)
        var pair = new Func<GameTables, ((int Id, int Mask, int Group) A, (int Id, int Mask, int Group) A2, (int Id, int Mask, int Group) B)>(t =>
        {
            var rs = Rows(t);
            foreach (var a in rs) foreach (var a2 in rs) if (a.Mask == 1 && a2.Mask == 1 && a.Group == a2.Group && a.Id != a2.Id)
                foreach (var b in rs) if (b.Mask == 1 && b.Group != a.Group) return (a, a2, b);
            Assert.Ignore("the data has no two red lapenshards of one group and a third of another");
            return default;
        });
        var r = Load(t => new[] { (1, pair(t).A.Id) }, t => new[] { Make(t, pair(t).A2.Id, 71) });
        r.Model.Player.Lapenshards.Apply(new LapenshardMessage.Equipped(1, pair(r.Model.Tables).B.Id));
        r.C.SlotDroppedOn("LapenshardEquipSlotBag.1", "LapenshardItemSlotBag.0", r.C);
        Assert.That(r.Sent, Is.Empty, "the replaced id stays in the count map: its group still counts as worn");
        Assert.That(r.Notices, Has.Count.EqualTo(1));
    }

    [Test]
    [GameData]
    public void AWornIdWithoutATableRowIsDropped()
    {
        var r = Load(t => new[] { (1, 1), (2, Pick(t, 1).Id) }, t => Array.Empty<Item>());
        Assert.That(r.C.WornItemId(1), Is.EqualTo(0));
        Assert.That(r.C.WornItemId(2), Is.Not.EqualTo(0));
    }

    [Test]
    [GameData]
    public void AMultiBitMaskItemDropsOnAWornSlotOfTheSameMask()
    {
        var pair = new Func<GameTables, ((int Id, int Mask, int Group) A, (int Id, int Mask, int Group) B)>(t =>
        {
            var rs = Rows(t);
            foreach (var a in rs) foreach (var b in rs) if (a.Mask == 7 && b.Mask == 7 && a.Group != b.Group) return (a, b);
            Assert.Ignore("the data has no two mask-7 lapenshards of different groups");
            return default;
        });
        var r = Load(t => new[] { (1, pair(t).A.Id) }, t => new[] { Make(t, pair(t).B.Id, 81) });
        r.C.SlotDroppedOn("LapenshardEquipSlotBag.0", "LapenshardItemSlotBag.0", r.C);
        Assert.That(r.Codes, Is.Empty);
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { new LapenshardEquip(1, 81) }));
    }

    [Test]
    [GameData]
    public void AnItemAboveThePlayersLevelIsRefusedWithoutANotice()
    {
        var r = Load(_ => Array.Empty<(int, int)>(), t =>
        {
            var hi = Rows(t).FirstOrDefault(x => x.Mask == 1 && t.Items.Get(x.Id).LevelLimit > 1);
            if (hi.Id == 0) Assert.Ignore("the data has no red lapenshard above level 1");
            return new[] { Make(t, hi.Id, 91) };
        });
        r.Model.Player.Level = 1;
        r.C.SlotDroppedOn("LapenshardEquipSlotBag.0", "LapenshardItemSlotBag.0", r.C);
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.Notices, Is.Empty);
        Assert.That(r.Codes, Is.Empty);
    }

    /// <summary>The window's item events listener (vfunc_3 @0x140c61f60): a lapenshard that left the inventory makes the page
    /// rebuild (event 2), so the bag drops it; an item that is not a lapenshard, or an id without data, rebuilds nothing.</summary>
    [Test]
    [GameData]
    public void ALapenshardThatLeftTheInventoryRebuildsTheBag()
    {
        var r = Load(_ => Array.Empty<(int, int)>(), t =>
        {
            var a = Pick(t, 1); var b = Pick(t, 2);
            return new[] { Make(t, a.Id, 11), Make(t, b.Id, 12) };
        });
        Assert.That(r.Page.BagItems.Select(i => i.Uid), Is.EqualTo(new long[] { 11, 12 }));
        var gone = r.Bag[0];
        r.Bag.RemoveAt(0);
        var t = r.Model.Tables;
        int material = t.Lapenshards.ItemIds().OrderBy(i => i)
            .SelectMany(i => t.Lapenshards.Get(i)?.Ingredients ?? Array.Empty<MasteryRecipeTable.Ingredient>())
            .Select(g => g.ItemId).FirstOrDefault(id => id != 0 && t.Items.Get(id) is { IsLapenshard: false });
        Assert.That(material, Is.Not.Zero, "an upgrade ingredient with item data that is not a lapenshard");
        r.C.OnItemEvent(material, false);
        r.C.OnItemEvent(0, false);
        Assert.That(r.Page.BagItems.Select(i => i.Uid), Is.EqualTo(new long[] { 11, 12 }), "other items rebuild nothing");
        r.C.OnItemEvent(gone.ItemId, false);
        Assert.That(r.Page.BagItems.Select(i => i.Uid), Is.EqualTo(new long[] { 12 }));
        Assert.That(r.Page.GetBagSlotBindings(LapenshardEquipTabPage.ItemBag), Is.EqualTo(new[] { "LapenshardItemSlotBag.0" }));
        Assert.That(r.Sent, Is.Empty);
    }

    /// <summary>LapenshardItemSlotBagPanel::vfunc_3 (@0x140c5d2f0, uilapenshardsystemdialog.cpp:367) finds m_itemBag in the page's
    /// current movie on every build: after the other tab and back, the page's movie is a new one, and an unequip (event 1) fills
    /// that one's bag, not the bag of the page shown first.</summary>
    [Test]
    [GameData]
    public void AfterTheOtherTabAndBackTheUnequipFillsTheShownBag()
    {
        var r = Load(_ => Array.Empty<(int, int)>(), _ => Array.Empty<Item>(), withUpgrade: true);
        var h = r.Host;
        object ShownBag() => h.Child("m_itemBag", h.Child("m_equipPage", h.Child("m_body")));
        var first = ShownBag();
        Assert.That(first, Is.Not.Null, "m_body.m_equipPage.m_itemBag");
        h.Set(h.Child("m_buttonBar"), "selectedIndex", 1); r.Tick();
        h.Set(h.Child("m_buttonBar"), "selectedIndex", 0); r.Tick();
        Assert.That(r.C.Page, Is.SameAs(r.Page));
        var shown = ShownBag();
        Assert.That(shown, Is.Not.Null.And.Not.SameAs(first), "the equip page's movie is made again");
        r.Bag.Add(Make(r.Model.Tables, Pick(r.Model.Tables, 1).Id, 11));
        r.C.OnPacket(new LapenshardMessage.Unequipped(1));
        r.Tick();
        Assert.That(Rt.ToInt32(h.Get(h.Get(shown, "dataProvider"), "length")), Is.EqualTo(1), "the shown bag lists the shard");
        Assert.That(h.Get(shown, "bagId"), Is.EqualTo(LapenshardEquipTabPage.ItemBag));
    }

    // LapenshardSlot::vfunc_0 / vfunc_22 (lapenshardslot.cpp:250, 316): the filled tooltip's right-click hint, by slot.
    [Test]
    [GameData]
    public void TheSlotTooltipsCarryTheRightClickHintOfTheirSlot()
    {
        var r = Load(t => new[] { (1, Pick(t, 1).Id), (3, Pick(t, 2).Id) }, t => new[] { Make(t, Pick(t, 4).Id, 61) });
        var t = r.Model.Tables;
        string equip = t.Common("s_msg_rclick_puton_equip"), qslot = t.Common("s_msg_rclick_puton_qslot");
        Assert.That(equip, Is.Not.Empty);
        Assert.That(qslot, Is.Not.Empty.And.Not.EqualTo(equip));
        Assert.That(r.C.GetSlotTooltip("LapenshardItemSlotBag.0")["enablePuton"], Is.EqualTo(equip), "bag slot");
        Assert.That(r.C.GetSlotTooltip("LapenshardEquipSlotBag.0")["enablePuton"], Is.EqualTo(qslot), "red equip slot");
        Assert.That(r.C.GetSlotTooltip("LapenshardEquipSlotBag.2")["enablePuton"], Is.EqualTo(""), "blue equip slot");
        Assert.That(r.C.GetSlotTooltip("LapenshardEquipSlotBag.1").ContainsKey("enablePuton"), Is.False, "an empty slot fills nothing");
    }

    // vfunc_20/21 play the slot item's material sound (bag or worn); vfunc_18 and vfunc_14 end with PlayItemSoundByUid, which
    // finds the bag item and not the equip slot's made item (uid 0).
    [Test]
    [GameData]
    public void TheDragAndTheSendsPlayTheItemsMaterialSound()
    {
        var r = Load(t => new[] { (1, Pick(t, 1).Id) }, t => new[] { Make(t, Pick(t, 2).Id, 71) });
        var heard = new List<int>();
        r.C.ItemSound += it => heard.Add(it.ItemId);
        int worn = Pick(r.Model.Tables, 1).Id, bag = r.Bag[0].ItemId;
        r.C.RegisterShortcut = _ => { };
        r.Model.Player.Lapenshards.Apply(new LapenshardMessage.Equipped(1, worn));
        r.C.SlotDragStarted("LapenshardItemSlotBag.0");
        r.C.SlotDroppedOn("LapenshardEquipSlotBag.0", "LapenshardItemSlotBag.0", r.C);   // red slot: refused, no sound
        r.C.SlotDroppedOn("LapenshardEquipSlotBag.2", "LapenshardItemSlotBag.0", r.C);   // blue slot: sent
        r.C.SlotDragDone("LapenshardItemSlotBag.0");
        Assert.That(heard, Is.EqualTo(new[] { bag, bag, bag }));
        heard.Clear();
        Assert.That(r.C.OnCallback("notifySlotUse", new object[] { "LapenshardItemSlotBag.0", 1 }), Is.True);
        Assert.That(heard, Is.EqualTo(new[] { bag }), "bag right click");
        heard.Clear();
        Assert.That(r.C.OnCallback("notifySlotUse", new object[] { "LapenshardEquipSlotBag.0", 1 }), Is.True);
        Assert.That(heard, Is.Empty, "the equip slot's right click finds no item by uid");
        r.C.SlotDragStarted("LapenshardEquipSlotBag.0");
        r.C.SlotDragDone("LapenshardEquipSlotBag.0");
        r.C.SlotDragStarted("LapenshardEquipSlotBag.3");                                // empty slot
        Assert.That(heard, Is.EqualTo(new[] { worn, worn }));
        Assert.That(r.Sent, Has.Count.EqualTo(2));
        Assert.That(r.Codes, Is.EqualTo(new[] { 0xd3 }));
    }
}
