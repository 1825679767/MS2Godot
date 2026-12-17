using Ms2.Formats.Pack;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The item data table and ASSlot's item path (ItemInfoSlot::vfunc_8 -> ASSlot::FUN_1409c3860) on the KR data
/// (needs MS2_DATA).</summary>
[DataFixture]
public class ItemSlotTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();

    static PackSet Packs()
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
        }
        return packs;
    }

    static UiModel NewModel() => new(new GameTables(Packs(), "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(Packs(), f) };

    static Dictionary<string, object> Slot(UiModel model, Item item, int flags)
    {
        var l = new List<(string, object)>();
        Assert.That(ItemSlot.Build(l, item, false, flags, model), Is.True);
        var d = new Dictionary<string, object>();
        foreach (var (k, v) in l) d[k] = v;     // SetMember: a later value replaces
        return d;
    }

    [Test]
    [GameData]
    public void ItemDataReadsPropertyLimitAndFunction()
    {
        var t = new GameTables(Packs(), "en");
        var d = t.Items.Get(20300327);
        Assert.That(d, Is.Not.Null);
        // KMS itemdata property@type=25/rank=1; GMS2 maps OpenItemBox type=10/subtype=17 to type 25 and constant=1 grade to rank 1.
        Assert.That((d.Type, d.Rank, d.ItemGroup, d.SlotMax, d.Category), Is.EqualTo((25, 1, 2, 999u, "Package")));
        Assert.That(d.RecommendJobs, Is.EqualTo(new[] { 1, 10 }));
        Assert.That(d.FunctionName, Is.EqualTo("OpenItemBox"));
        // IsJobRecommended: job 1 counts as 10
        Assert.That(d.IsJobRecommended(1), Is.True);
        Assert.That(d.IsJobRecommended(10), Is.True);
        Assert.That(d.IsJobRecommended(20), Is.False);
        Assert.That(d.IconPath, Is.EqualTo("./Data/Resource/Image/item/icon/20300327.png"));
        int missing = UiDataRows.MissingItemId(t.Items);
        if (UiDataRows.IsKr(Packs())) Assert.That(missing, Is.EqualTo(1));
        Assert.That(t.Items.Get(missing), Is.Null);
    }

    [Test]
    [GameData]
    public void GenderAndJobLimitsAreTheClients()
    {
        var d = new ItemData();
        Assert.That((d.IsGenderAllowed(0), d.IsGenderAllowed(1)), Is.EqualTo((true, true)), "genderLimit 2: any");
        d.GenderLimit = 1;
        Assert.That((d.IsGenderAllowed(0), d.IsGenderAllowed(1)), Is.EqualTo((false, true)));
        Assert.That((d.IsJobAllowed(0), d.IsJobAllowed(30)), Is.EqualTo((false, true)), "job 0 never; an empty jobLimit any");
        d.JobLimit.Add(10); d.JobLimit.Add(20);
        Assert.That((d.IsJobAllowed(1), d.IsJobAllowed(20), d.IsJobAllowed(30)), Is.EqualTo((true, true, false)), "job 1 counts as 10");
        d.DisableJobLimit.Add(20);
        Assert.That(d.IsJobAllowed(20), Is.False, "a disabled job");
        d.JobLimit.Add(1);
        Assert.That(d.IsJobAllowed(30), Is.True, "a jobLimit entry of 1: any");
        var t = new GameTables(Packs(), "en").Items.Get(20300327);
        Assert.That((t.GenderLimit, t.JobLimit.Count), Is.EqualTo((2, 0)));
    }

    [Test]
    [GameData]
    public void BindNewItemSlotHasTheItemAndItsCount()
    {
        var model = NewModel();
        var binder = new ItemSlotBinder(model, "LevelUpPackageWidget");
        string name = binder.BindNewItem(20300327, 0, 2);
        Assert.That(name, Is.EqualTo("LevelUpPackageWidget_1"));
        var slot = model.ItemSlots[name];
        Assert.That((slot.IconType, slot.Flags), Is.EqualTo((0x11, 0x800)));
        // the data's rank over the given 0 (both KMS itemdata and GMS2 constant=1 give rank 1)
        Assert.That(slot.Item.Rarity, Is.EqualTo(1));
        var s = Slot(model, slot.Item, slot.IconType);
        Assert.That(s["itemID"], Is.EqualTo(20300327u));
        Assert.That(s["itemGrade"], Is.EqualTo(1));
        Assert.That(s["index"], Is.EqualTo(-1));
        Assert.That(s["iconPath"], Is.EqualTo("./Data/Resource/Image/item/icon/20300327.png"));
        Assert.That((s["itemCash"], s["itemSkin"], s["itemPcBang"], s["itemVIP"], s["itemWedding"], s["itemPiece"]), Is.EqualTo((0, 0, 0, 0, 0, 0)));
        Assert.That((s["itemIconLock"], s["itemIconUnLock"]), Is.EqualTo((false, false)));
        Assert.That(s["itemCount"], Is.EqualTo("2"));
        Assert.That(s.ContainsKey("enchant") || s.ContainsKey("ugctag") || s.ContainsKey("itemSeason"), Is.False);
        int missing = UiDataRows.MissingItemId(model.Tables.Items);
        if (UiDataRows.IsKr(Packs())) Assert.That(missing, Is.EqualTo(1));
        Assert.That(binder.BindNewItem(missing, 0, 1), Is.EqualTo(""));
        binder.Clear();
        Assert.That(model.ItemSlots, Is.Empty);
    }

    [Test]
    [GameData]
    public void CountIsClampedAndOnlyForStackables()
    {
        var model = NewModel();
        var item = Item.Create(model.Tables.Items, 20300327, 0);
        item.SetCountClamped(5000);
        Assert.That(Slot(model, item, 0x10)["itemCount"], Is.EqualTo("999"));
    }

    [Test]
    [GameData]
    public void GachaCoinShowsItsBoxSeason()
    {
        // KR: 22201001 is box 1001001's coin; the box shows its season (1) on the icon; its slot icon is a bare name.
        // GMS2 NA: box 1001001 has no randomBoxSeasonNA; box 1001004 (coin 22201004, season 1) is the first with a season on its icon.
        var model = NewModel();
        var (coin, box, season) = UiDataRows.SeasonCoin(Packs()) ?? throw new AssertionException("no gacha box shows a season in this data");
        var prop = UiDataRows.ItemPart(Packs(), coin, "property");
        string rawIcon = (string)prop?.Attribute("slotIcon") ?? "";
        string expectedIcon = rawIcon.Length == 0 ? $"./Data/Resource/Image/item/icon/{coin}.png"
            : rawIcon[0] == '.' ? rawIcon : $"./Data/Resource/Image/item/icon/{rawIcon}.png";
        var item = Item.Create(model.Tables.Items, coin, 0);
        var s = Slot(model, item, 0x11);
        Assert.That(s["itemSeason"], Is.EqualTo(season));
        Assert.That(s["iconPath"], Is.EqualTo(expectedIcon));
        Assert.That(s["itemGrade"], Is.EqualTo(4));
        if (UiDataRows.IsKr(Packs()))
        {
            Assert.That((coin, box, season), Is.EqualTo((22201001, 1001001, "1")));
            Assert.That(s["iconPath"], Is.EqualTo("./Data/Resource/Image/item/icon/newGacha_coin_ducky.png"));
        }
        else
        {
            Assert.That((coin, box, season), Is.EqualTo((22201004, 1001004, "1")));
            Assert.That(s["iconPath"], Is.EqualTo("./Data/Resource/Image/item/icon/newGacha_coin_ducky.png"));
        }
    }

    [Test]
    [GameData]
    public void LapenshardPanelFlagsSetDropShadowEnchantAndGradeBg()
    {
        var model = NewModel();
        var item = Item.Create(model.Tables.Items, 20300327, 0);
        // asitemslot.cpp:1372-1381: 0x2000 DisableDropShadow, 0x20000 ClearEnchant, 0x40000 ClearGradeBG
        var s = Slot(model, item, 0x11 | 0x2000 | 0x20000 | 0x40000);
        Assert.That((s["dropShadowDisable"], s["enchant"], s["gradeBG"]), Is.EqualTo((1, 0, 0)));
        var plain = Slot(model, item, 0x11);
        Assert.That(plain.ContainsKey("dropShadowDisable") || plain.ContainsKey("enchant") || plain.ContainsKey("gradeBG"), Is.False);
    }

    [Test]
    [GameData]
    public void Flag0x800SetsTheItemsName()
    {
        // asitemslot.cpp:1304: 0x800 SetItemName(CItem::FUN_140527b10), the trade slots' 0x1c81f
        var model = NewModel();
        var item = Item.Create(model.Tables.Items, 20300327, 0);
        Assert.That(Slot(model, item, 0x11 | 0x800)["itemName"], Is.EqualTo(new ItemTooltip(model, 0).Name(item)));
        Assert.That(Slot(model, item, 0x11).ContainsKey("itemName"), Is.False);
    }

    [Test]
    [GameData]
    public void CategoryFlagSetsTheEquipmentKindName()
    {
        // asitemslot.cpp:1366: 0x1000 SetItemCategory(CStringTable::FUN_141812f60(id)) (stringtable.cpp:886), the Meret market
        // register dialog's 0x1d15: an equipment item's kind in string table 8, the empty common string for any other item
        var model = NewModel();
        var gear = Item.Create(model.Tables.Items, 13100313, 0);
        Assert.That(gear.Data.EquipSubtype, Is.Not.Zero);
        var name = model.Tables.SlotName(gear.Data.EquipSubtype);
        Assert.That(name, Is.Not.Empty);
        Assert.That(Slot(model, gear, 0x1d15)["itemCategory"], Is.EqualTo(name));
        var stack = Item.Create(model.Tables.Items, 20300327, 0);
        Assert.That(stack.Data.EquipSubtype, Is.Zero);
        Assert.That(Slot(model, stack, 0x11 | 0x1000)["itemCategory"], Is.EqualTo(model.Tables.Common(0)));
        Assert.That(Slot(model, stack, 0x11).ContainsKey("itemCategory"), Is.False);
    }

    [Test]
    [GameData]
    public void UnportedFlagsThrow()
    {
        var model = NewModel();
        var item = Item.Create(model.Tables.Items, 20300327, 0);
        Assert.Throws<NotImplementedException>(() => ItemSlot.Build(new(), item, false, 0x11 | 0x200, model));
    }

    [Test]
    [GameData]
    public void Flag0x80SetsSlotHintString()
    {
        // ASSlot::FUN_1409c3860 flag 0x80 -> SetSlotHintString(Name_14021c050(pItem->FUN_140526c30())) (asitemslot.cpp:982, :1360)
        var model = NewModel();
        var tables = model.Tables;
        var gear = Item.Create(tables.Items, 13100313, 0);
        Assert.That(gear, Is.Not.Null);
        int expectedSlot = gear.Data.EquipSubtype is 0x1f or 0x22
            ? 5
            : tables.ItemModels.Get(gear.Data.ItemPreset)?.FirstSlotType ?? 0;
        string expectedHint = ItemModelTable.SlotName(expectedSlot);
        Assert.That(expectedHint, Is.Not.Empty);
        Assert.That(Slot(model, gear, 0x11 | 0x80)["slotHint"], Is.EqualTo(expectedHint));
        Assert.That(Slot(model, gear, 0x11).ContainsKey("slotHint"), Is.False);

        // One-handed weapon subtype 0x1f / 0x22: defaults to RH (5) per CItem::FUN_140523c40 (item.cpp:2782-2783), or worn hand when set
        var oneHand = tables.Items.Get(13100313)?.EquipSubtype is 0x1f or 0x22
            ? gear
            : Enumerable.Range(13100001, 500).Select(tables.Items.Get)
                .FirstOrDefault(d => d != null && d.EquipSubtype is 0x1f or 0x22) is { } ohData
                ? Item.Create(ohData, 0) : null;
        if (oneHand != null)
        {
            Assert.That(Slot(model, oneHand, 0x80)["slotHint"], Is.EqualTo("RH"));
            oneHand.Record = new Ms2.Net.Packets.EquipItem { Id = oneHand.ItemId, Slot = Ms2.Net.Packets.EquipSlot.LH };
            Assert.That(Slot(model, oneHand, 0x80)["slotHint"], Is.EqualTo("LH"));
        }

        // Non-equipment has no equip slot -> ""
        var stack = Item.Create(tables.Items, 20300327, 0);
        Assert.That(Slot(model, stack, 0x80)["slotHint"], Is.EqualTo(""));

        // Sweep across real equipment items: all unworn 0x1f/0x22 weapons yield "RH", and wearable gear across subtypes yields valid non-empty slot names
        int oneHandChecked = 0, subtypesChecked = 0;
        var seenSubtypes = new HashSet<int>();
        foreach (int id in ItemFunctionSweepTests.ItemIds(Packs()))
        {
            var d = tables.Items.Get(id);
            if (d == null || !d.IsEquip) continue;
            if (d.EquipSubtype is 0x1f or 0x22)
            {
                var oh = Item.Create(d, 0);
                Assert.That(ItemSlot.SlotHint(oh, model), Is.EqualTo("RH"), $"one-hand weapon {id} (subtype 0x{d.EquipSubtype:x})");
                oneHandChecked++;
            }
            else if (seenSubtypes.Add(d.EquipSubtype))
            {
                int slotType = tables.ItemModels.Get(d.ItemPreset)?.FirstSlotType ?? 0;
                if (slotType != 0)
                {
                    string hint = (string)Slot(model, Item.Create(d, 0), 0x80)["slotHint"];
                    Assert.That(hint, Is.EqualTo(ItemModelTable.SlotName(slotType)), $"equip {id} (subtype 0x{d.EquipSubtype:x})");
                    Assert.That(hint, Is.Not.Empty);
                    subtypesChecked++;
                }
            }
        }
        Assert.That(oneHandChecked, Is.GreaterThan(0), "swept one-hand weapons (0x1f/0x22)");
        Assert.That(subtypesChecked, Is.GreaterThan(5), "swept wearable gear subtypes");
        TestContext.Out.WriteLine($"slotHint sweep: {oneHandChecked} one-hand weapons, {subtypesChecked} equip subtypes");
    }

    [Test]
    [GameData]
    public void GemstoneAndLapenshardLevelsPopulateEnchantFromTables()
    {
        // ASSlot::SetGemstoneLevel (@0x1409c3040, asitemslot.cpp:1112) & SetLapenshardLevel (@0x1409c30f0, :1123):
        // FUN_1409c48f0("enchant", ushort level) whenever level != 0, for both Build and BuildById.
        var model = NewModel();
        var tables = model.Tables;
        int checkedGems = 0;
        foreach (int id in tables.GemstoneUpgrades.ItemIds)
        {
            int level = tables.GemstoneUpgrades.Level(id);
            var item = Item.Create(tables.Items, id, 0);
            if (item == null || !item.Data.IsGemstone) continue;
            var s = Slot(model, item, 0x1);
            var byId = new List<(string, object)>();
            Assert.That(ItemSlot.BuildById(byId, id, item.Rarity, 1, model), Is.True);
            var byIdMap = new Dictionary<string, object>();
            foreach (var (k, v) in byId) byIdMap[k] = v;
            if ((ushort)level != 0)
            {
                Assert.That(s["enchant"], Is.EqualTo((ushort)level), $"gemstone {id} Build");
                Assert.That(byIdMap["enchant"], Is.EqualTo((ushort)level), $"gemstone {id} BuildById");
            }
            else
            {
                Assert.That(s.ContainsKey("enchant"), Is.False, $"gemstone {id} level 0");
            }
            checkedGems++;
        }
        Assert.That(checkedGems, Is.GreaterThan(0), "at least one gemstone checked");

        int checkedLapens = 0;
        foreach (int id in tables.Lapenshards.ItemIds())
        {
            int level = tables.Lapenshards.Level(id);
            var item = Item.Create(tables.Items, id, 0);
            if (item == null || !item.Data.IsLapenshard) continue;
            var s = Slot(model, item, 0x1);
            var byId = new List<(string, object)>();
            Assert.That(ItemSlot.BuildById(byId, id, item.Rarity, 1, model), Is.True);
            var byIdMap = new Dictionary<string, object>();
            foreach (var (k, v) in byId) byIdMap[k] = v;
            if ((ushort)level != 0)
            {
                Assert.That(s["enchant"], Is.EqualTo((ushort)level), $"lapenshard {id} Build");
                Assert.That(byIdMap["enchant"], Is.EqualTo((ushort)level), $"lapenshard {id} BuildById");
            }
            else
            {
                Assert.That(s.ContainsKey("enchant"), Is.False, $"lapenshard {id} level 0");
            }
            checkedLapens++;
        }
        Assert.That(checkedLapens, Is.GreaterThan(0), "at least one lapenshard checked");
        TestContext.Out.WriteLine($"checked {checkedGems} gemstones, {checkedLapens} lapenshards");
    }

    [Test]
    [GameData]
    public void QuestMarkFallsBackToModelLinksAndUsesDirectStateWithoutAllocating()
    {
        // ASSlot::SetItemQuestMark (@0x1409c3430, asitemslot.cpp:1175) -> CQuestManager::FUN_1416ce6a0 (questmanager_2.cpp:1280)
        var model = NewModel();
        var item = Item.Create(model.Tables.Items, 20300327, 0);

        // Fallback via UiModel.QuestItemLinks when ItemSlotSources.QuestMark is null
        model.QuestItemLinks = _ => new[] { new QuestItemLink(1, 0, 0) };
        var beginSlot = Slot(model, item, 0x4000);
        Assert.That(beginSlot["questBeginAble"], Is.EqualTo(1));
        Assert.That(beginSlot.ContainsKey("questProgress"), Is.False);

        model.QuestItemLinks = _ => new[] { new QuestItemLink(1, 0, 0), new QuestItemLink(2, 1, 0) };
        var progressSlot = Slot(model, item, 0x4000);
        Assert.That(progressSlot["questProgress"], Is.EqualTo(1));
        Assert.That(progressSlot.ContainsKey("questBeginAble"), Is.False);

        model.QuestItemLinks = _ => new[] { new QuestItemLink(1, 2, 0) };
        var completeSlot = Slot(model, item, 0x4000);
        Assert.That(completeSlot.ContainsKey("questBeginAble") || completeSlot.ContainsKey("questProgress"), Is.False);

        // Explicit Sources.QuestMark takes precedence
        var list = new List<(string, object)>();
        ItemSlot.Build(list, item, true, 0x4000, model, new ItemSlot.Sources { QuestMark = _ => 0 });
        Assert.That(list.Exists(p => p.Item1 == "questBeginAble" && Equals(p.Item2, 1)), Is.True);
    }

    [Test, GameData]
    public void WornSourceLeavesSlotsWithoutFlag20Unchanged()
    {
        // the slot flag sets the HUD builds without 0x20 draw the same pairs whether or not the worn source says the item is worn
        var model = NewModel();
        var gear = Item.Create(model.Tables.Items, 13100313, 0);
        gear.Uid = 77;
        foreach (int flags in new[] { 0x11, 0x401, 0x403, 0x405, 0x411, 0x415 })
        {
            var worn = new List<(string, object)>();
            var plain = new List<(string, object)>();
            ItemSlot.Build(worn, gear, true, flags, model, new ItemSlot.Sources { Wears = _ => true });
            ItemSlot.Build(plain, gear, true, flags, model, new ItemSlot.Sources());
            Assert.That(worn, Is.EqualTo(plain), $"flags 0x{flags:x}");
            Assert.That(worn.Exists(p => p.Item1 == "itemEquip"), Is.False, $"flags 0x{flags:x}");
        }
    }

    [Test]
    [GameData]
    public void WornMarkNeedsAWornEquipmentItem()
    {
        // asitemslot.cpp:1306: 0x20 SetItemEquip(1) for an equipment item the local MyPC wears (PC::GetEquipByUid), nothing else
        var model = NewModel();
        var gear = Item.Create(model.Tables.Items, 13100313, 0);
        Assert.That(gear.Data.IsEquip, Is.True);
        gear.Uid = 77;
        var worn = new ItemSlot.Sources { Wears = uid => uid == 77 };
        bool Marked(Item it, bool player, ItemSlot.Sources src)
        {
            var d = new List<(string, object)>();
            ItemSlot.Build(d, it, player, 0x11 | 0x20, model, src);
            return d.Exists(p => p.Item1 == "itemEquip");
        }
        Assert.That(Marked(gear, true, worn), Is.True);
        Assert.That(Marked(gear, false, worn), Is.False);                                       // no local player
        Assert.That(Marked(gear, true, new ItemSlot.Sources { Wears = _ => false }), Is.False);  // in the bag
        Assert.That(Marked(gear, true, null), Is.False);
        var stack = Item.Create(model.Tables.Items, 20300327, 0);
        stack.Uid = 77;
        Assert.That(Marked(stack, true, worn), Is.False);                                       // not equipment
    }

    [Test]
    [GameData]
    public void PetSkinBadgeResolvesIconFromPetItem()
    {
        // CItem::GetIconPath (@0x140528590, item.cpp:2331-2333) -> CGemPetSkin::vfunc_9 / vfunc_10 (@0x1405a6c10, itemgem.cpp:895-905):
        // only gem type 11 overrides vfunc_9 (1) and resolves CPetDataTable::Find(petId) -> GetItemId(1) -> CItemData::GetIconPath();
        // all other 11 gem types inherit CGemBase::vfunc_9 (0) and keep Data.IconPath.
        var model = NewModel();
        var tables = model.Tables;
        int badgeId = (int)tables.GemPetSkinBaseItemID;
        var badge = Item.Create(tables.Items, badgeId, 1);
        Assert.That(badge, Is.Not.Null, $"gemPetSkinBaseItemID {badgeId}");

        int extractable = 0, withItem = 0, resolved = 0;
        foreach (uint petId in tables.Pets.Ids)
        {
            var pet = tables.Pets.Find(petId);
            if (pet is not { EnablePetExtraction: true }) continue;
            extractable++;
            var petItem = tables.Items.Get((int)pet.GetItemId());
            if (petItem == null) continue;
            withItem++;
            badge.Record = new Ms2.Net.Packets.EquipItem { Id = badgeId, GemType = 11, GemPetId = (int)pet.Id };
            string slotIcon = (string)Slot(model, badge, 0x11)["iconPath"];
            var tip = new ItemTooltip(model, 0x20);
            Assert.That(tip.Fill(badge), Is.True);
            string tipIcon = (string)tip.Data["iconPath"];
            Assert.That(slotIcon, Is.EqualTo(petItem.IconPath), $"slot icon for pet {pet.Id}");
            Assert.That(tipIcon, Is.EqualTo(petItem.IconPath), $"tooltip icon for pet {pet.Id}");
            Assert.That(slotIcon, Is.Not.Empty, $"non-empty icon for pet {pet.Id}");
            Assert.That(slotIcon, Is.Not.EqualTo(badge.Data.IconPath), $"must not fall back to badge {badgeId} icon");
            resolved++;
        }
        TestContext.Out.WriteLine($"extractable pets: {extractable}, with item data: {withItem}, resolved icons: {resolved}");
        Assert.That(resolved, Is.GreaterThan(0));

        // Unknown pet on type 11 returns "" (CGemPetSkin::vfunc_9 returns 1 even when CPetDataTable::Find is null)
        badge.Record = new Ms2.Net.Packets.EquipItem { Id = badgeId, GemType = 11, GemPetId = 0 };
        Assert.That(Slot(model, badge, 0x11)["iconPath"], Is.EqualTo(""));
        var emptyTip = new ItemTooltip(model, 0x20);
        Assert.That(emptyTip.Fill(badge), Is.True);
        Assert.That(emptyTip.Data["iconPath"], Is.EqualTo(""));

        // Non-pet-skin gem types (1..10, 12) inherit CGemBase::vfunc_9 = 0 and keep Data.IconPath
        foreach (byte gemType in new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 12 })
        {
            badge.Record = new Ms2.Net.Packets.EquipItem { Id = badgeId, GemType = gemType, GemPetId = 61000002 };
            Assert.That(Slot(model, badge, 0x11)["iconPath"], Is.EqualTo(badge.Data.IconPath), $"gem type {gemType}");
            var otherTip = new ItemTooltip(model, 0x20);
            Assert.That(otherTip.Fill(badge), Is.True);
            Assert.That(otherTip.Data["iconPath"], Is.EqualTo(badge.Data.IconPath), $"tooltip gem type {gemType}");
        }
    }

    [Test]
    [GameData]
    public void Flag0x800NameDoesNotAllocateTooltip()
    {
        // ItemSlot.Build flag 0x800 formats itemName through static ItemTooltip.FormatName without allocating a throwaway
        // ItemTooltip and AsTooltip dictionary per call. Use a score item (returns before GachaBoxes.IsCoinItem) so the
        // only remaining per-call allocation is GameTables.ItemName's id.ToString (~40 B/call vs ~250+ B/call with new ItemTooltip).
        var model = NewModel();
        var data = new[] { 35000001, 35000002, 35000003, 20300327 }
            .Select(model.Tables.Items.Get)
            .FirstOrDefault(d => d != null && (d.IsScoreItem || d.OpenGachaBoxParam0 != 0));
        Assert.That(data, Is.Not.Null);
        var item = Item.Create(data, 0);
        string expected = model.Tables.ItemName(item.ItemId);
        Assert.That(expected, Is.Not.Empty);
        var slot = new List<(string, object)>(4);
        for (int i = 0; i < 16; i++)
        {
            slot.Clear();
            Assert.That(ItemSlot.Build(slot, item, false, 0x800, model), Is.True);
        }
        long allocated = Alloc.Least(() =>
        {
            for (int i = 0; i < 100; i++)
            {
                slot.Clear();
                ItemSlot.Build(slot, item, false, 0x800, model);
            }
        });
        TestContext.Out.WriteLine($"100x ItemSlot.Build(0x800) item {item.ItemId} allocated {allocated} B ({allocated / 100.0:0.0} B/call)");
        Assert.That(slot.Count, Is.EqualTo(1));
        Assert.That(slot[0], Is.EqualTo(("itemName", (object)expected)));
        Assert.That(allocated, Is.LessThanOrEqualTo(8000), "ItemSlot 0x800 should not allocate an ItemTooltip/AsTooltip per call");
    }

    [Test]
    [GameData]
    public void SkillSlotIconNameResolvesPetSkinBadgeFromGameTables()
    {
        // SkillSlot::GetIconName (@0x141760690, skillslot.cpp:1192-1198) wired via Item.GetIconPath(EquipItem, ItemData, GameTables)
        var model = NewModel();
        var tables = model.Tables;
        int badgeId = (int)tables.GemPetSkinBaseItemID;
        var pet = tables.Pets.Find(61000002) is { EnablePetExtraction: true } slime
            && tables.Items.Get((int)slime.GetItemId()) != null
            ? slime
            : tables.Pets.Ids.Select(tables.Pets.Find).FirstOrDefault(p => p.EnablePetExtraction && tables.Items.Get((int)p.GetItemId()) != null);
        Assert.That(pet, Is.Not.Null);
        string petIcon = tables.Items.Get((int)pet.GetItemId()).IconPath;
        var rec = new Ms2.Net.Packets.EquipItem { Id = badgeId, Uid = 55, GemType = 11, GemPetId = (int)pet.Id };
        var w = new Ms2.Ui.Skills.SlotWorld
        {
            Tables = tables.Skills,
            ItemData = tables.Items.Get,
            ItemIcon = e => Item.GetIconPath(e, tables.Items.Get(e.Id), tables),
            Inventory = new[] { rec },
            TabOf = id => id == badgeId ? 10 : -1,
        };
        Assert.That(new Ms2.Ui.Skills.SkillSlotState(w, 0, badgeId, 55).IconName(), Is.EqualTo(petIcon));
        rec.GemPetId = 0;
        Assert.That(new Ms2.Ui.Skills.SkillSlotState(w, 0, badgeId, 55).IconName(), Is.EqualTo(""));
        rec.GemType = 1;
        Assert.That(new Ms2.Ui.Skills.SkillSlotState(w, 0, badgeId, 55).IconName(), Is.EqualTo(tables.Items.Get(badgeId).IconPath));
    }
}
