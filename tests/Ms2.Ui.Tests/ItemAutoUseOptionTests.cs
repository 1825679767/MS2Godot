using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>UIItemAutoUseOptionDialog (uiitemautouseoptiondialog.cpp) over its movie (needs MS2_DATA): the dropdowns' rows and
/// selection from the pet's options, the row swap and clear, the OK's checks and RequestPet 5, the pet manager's option store.</summary>
[DataFixture]
public class ItemAutoUseOptionTests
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

    static int ConsumableId()
    {
        Packs();
        var model = new UiModel(GameTables.Shared(packs, "en"));
        foreach (int id in ItemFunctionSweepTests.ItemIds(packs))
            if (model.Tables.Items.Get(id) is { IsConsumable: true }) return id;
        Assert.Ignore("no consumable in this data");
        return 0;
    }

    static (ItemAutoUseOptionController c, UiHost host, List<IOutPacket> sent, List<MessageBoxData> boxes) Open(params PetOption[] saved)
    {
        Packs();
        var sent = new List<IOutPacket>();
        var boxes = new List<MessageBoxData>();
        var c = new ItemAutoUseOptionController { Saved = () => saved, Send = sent.Add, ShowData = boxes.Add };
        if (!DataMovies.Held(packs, c.Movie)) Assert.Ignore("no " + c.Movie + " in this data");
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        var host = new UiHost(p, c, new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true });
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        return (c, host, sent, boxes);
    }

    static int Selected(UiHost h, int row) => Rt.ToInt32(h.Get(h.Child("m_dropdownItem" + row), "selectedIndex"));

    /// <summary>vfunc_oa0_25 / 26 (uiitemautouseoptiondialog.cpp:566-582) to Slot::vfunc_23 / 24: a cooldown that starts or ends on the
    /// skill of a row's item runs the row's slot, one on another key does not.</summary>
    [Test, GameData, NonParallelizable]
    public void ACooldownReachesTheRowOfItsItem()
    {
        Packs();
        var tables = GameTables.Shared(packs, "en");
        var skills = tables.Skills;
        int id = ItemFunctionSweepTests.ItemIds(packs).First(i => tables.Items.Get(i) is { Type: 2, SkillId: > 0 } d
            && skills.GetSkillData((uint)d.SkillId) is { Condition.UseCoolDownShowUI: true } s && s.GetLevelData(1) is { Cooldown: > 0 });
        uint skill = (uint)tables.Items.Get(id).SkillId;
        float left = skills.GetSkillData(skill).GetLevelData(1).Cooldown * 0.5f;
        var (c, h, _, _) = Open(new PetOption(3, 60f, id));
        c.FindPetItem = i => i == id ? Ms2.Ui.Items.Item.Create(tables.Items, id, 1) : null;
        c.SlotWorld = () => new Skills.SlotWorld { Tables = skills, ItemData = tables.Items.Get, Level = 99, HasPc = true, IsRiding = true, CooldownRemain = (_, _) => left };
        h.Push(ItemAutoUseOptionController.SlotName(0));
        for (int i = 0; i < 4; i++) h.Player.Tick();
        var calls = new List<string>();
        void Count(string n) { if (n.Contains("onCooldown")) calls.Add(n); }
        Interp.OnCall += Count;
        try
        {
            ulong key = skills.GetSkillData(skill).CooldownKey;
            c.OnCooldownStarted(key);
            Assert.That(calls.Count(n => n.EndsWith("onCooldownStart", StringComparison.Ordinal)), Is.EqualTo(1), string.Join(",", calls));
            c.OnCooldownStarted(key + (3ul << 40));
            Assert.That(calls.Count(n => n.EndsWith("onCooldownStart", StringComparison.Ordinal)), Is.EqualTo(1), "another key");
            left = 0;
            c.OnCooldownEnded(key);
            Assert.That(calls.Count(n => n.EndsWith("onCooldownEnd", StringComparison.Ordinal)), Is.EqualTo(1), string.Join(",", calls));
        }
        finally { Interp.OnCall -= Count; }
    }

    [Test]
    [GameData]
    public void TheDropdownsHoldTenThresholdRowsAndSelectTheSavedType()
    {
        var (c, h, _, _) = Open(new PetOption(3, 60f, 1));
        foreach (int row in new[] { 1, 2 })
        {
            var dp = h.Get(h.Child("m_dropdownItem" + row), "dataProvider");
            Assert.That(Rt.ToInt32(h.Get(dp, "length")), Is.EqualTo(ItemAutoUseOptionController.Thresholds));
        }
        Assert.That((Selected(h, 1), Selected(h, 2)), Is.EqualTo((3, 9)), "the saved row's type, else the last row (off)");
        Assert.That((ItemAutoUseOptionController.Threshold(0), ItemAutoUseOptionController.Threshold(9)), Is.EqualTo((90, 0)));
        Assert.That(c.ItemIdOf(0), Is.EqualTo(1));
    }

    [Test]
    [GameData]
    public void OkSendsTheRowsAsRequestPetFiveAndCloses()
    {
        int id = ConsumableId();
        var (c, h, sent, boxes) = Open(new PetOption(2, 70f, id));
        Assert.That(c.OnCallback("OnClickOk", Array.Empty<object>()), Is.True);
        var req = (PetOptionsRequest) sent.Single();
        Assert.That(req.Options, Is.EqualTo(new[] { new PetOption(2, 70f, id), new PetOption(9, 0f, 0) }));
        Assert.That(boxes, Is.Empty);
        for (int i = 0; i < 300 && !c.IsClosed; i++) h.Player.Tick();   // SetTweenEnabled(1): the close tween ends the dialog
        Assert.That(c.IsClosed, Is.True);
    }

    [Test]
    [GameData]
    public void TwoRowsOnTheSameThresholdAreRefusedButTwoOffRowsAreNot()
    {
        var (c, h, sent, boxes) = Open(new PetOption(2, 70f, 11), new PetOption(2, 70f, 12));
        c.OnCallback("OnClickOk", Array.Empty<object>());
        Assert.That((sent.Count, boxes.Count, c.IsClosed), Is.EqualTo((0, 1, false)), "0xc1e, nothing sent");
        Assert.That(OptionsValid((9, 5), (9, 6)), Is.True);
        Assert.That(OptionsValid((4, 5), (4, 6)), Is.False);
        Assert.That(OptionsValid((4, 0), (4, 6)), Is.True, "a row with no item does not count");
    }

    static bool OptionsValid(params (int type, int item)[] rows)
        => ItemAutoUseOptionController.OptionsValid(rows.Select(r => new PetOption(r.type, r.type * 10f, r.item)));

    [Test]
    [GameData]
    public void RemovingARowClearsItAndResetsItsDropdown()
    {
        var (c, h, sent, _) = Open(new PetOption(3, 60f, 11), new PetOption(4, 50f, 12));
        c.RemoveFromSlot(0);
        Assert.That((c.ItemIdOf(0), Selected(h, 1), Rt.ToBoolean(h.Get(h.Child("m_dropdownItem1"), "enabled"))), Is.EqualTo((0, 9, false)));
        Assert.That((c.ItemIdOf(1), Selected(h, 2)), Is.EqualTo((12, 4)));
    }

    [Test]
    [GameData]
    public void ARowDroppedOnAnotherRowSwapsTheItems()
    {
        var (c, _, _, _) = Open(new PetOption(3, 60f, 11), new PetOption(4, 50f, 12));
        c.SlotDroppedOn(ItemAutoUseOptionController.SlotName(1), ItemAutoUseOptionController.SlotName(0), c);
        Assert.That((c.ItemIdOf(0), c.ItemIdOf(1)), Is.EqualTo((12, 11)));
    }

    [Test]
    [GameData]
    public void AnItemTheRowsAlreadyHoldIsRefusedWithoutChangingThem()
    {
        int id = ConsumableId();
        var (c, h, _, boxes) = Open(new PetOption(3, 60f, id));
        var item = Ms2.Ui.Items.Item.Create(new UiModel(GameTables.Shared(packs, "en")).Tables.Items, id, 1);
        c.FindPetItem = i => i == id ? item : null;
        c.AddFromPetInventory(item);
        Assert.That((boxes.Count, c.ItemIdOf(0), c.ItemIdOf(1)), Is.EqualTo((1, id, 0)), "0xc1d");
    }

    [Test]
    [GameData]
    public void ARowWhoseItemThePetLacksDoesNotBlockTheSameItem()
    {
        int id = ConsumableId();
        var (c, _, _, boxes) = Open(new PetOption(3, 60f, id));
        c.Model.Player.Level = 99;
        var item = Ms2.Ui.Items.Item.Create(c.Model.Tables.Items, id, 1);
        c.AddFromPetInventory(item);
        Assert.That((boxes.Count, c.ItemIdOf(0), c.ItemIdOf(1)), Is.EqualTo((0, id, id)),
            "FUN_140f4faf0 counts only rows whose item FindItemById finds in the pet's inventory");
    }

    [Test]
    [GameData]
    public void ARowSwapAlsoSwapsTheSavedOptionRows()
    {
        int id = ConsumableId();
        var saved = new[] { new PetOption(3, 60f, id), new PetOption(4, 50f, 0) };
        var (c, _, _, _) = Open(saved);
        c.SwapSaved = (a, b) => (saved[a], saved[b]) = (saved[b], saved[a]);
        c.SlotDroppedOn(ItemAutoUseOptionController.SlotName(1), ItemAutoUseOptionController.SlotName(0), c);
        Assert.That(saved, Is.EqualTo(new[] { new PetOption(4, 50f, 0), new PetOption(3, 60f, id) }), "FUN_140f4f030");
        Assert.That(c.GetBinding(ItemAutoUseOptionController.SlotName(0)), Is.Null, "row 0 now holds the empty option");
        Assert.That(c.GetBinding(ItemAutoUseOptionController.SlotName(1)), Is.Not.Null, "row 1 is the moved option's locked slot");
    }

    [Test]
    [GameData]
    public void TheFillLeavesTheMovieRowCountAndValidatesTheMenu()
    {
        var (_, h, _, _) = Open();
        var combo = h.Child("m_dropdownItem1");
        Assert.That(Rt.ToInt32(h.Get(combo, "menuRowCount")), Is.Not.EqualTo(ItemAutoUseOptionController.Thresholds),
            "FUN_140f50230 calls no SetMenuRowCount");
    }

    [Test]
    [GameData]
    public void ASavedRowWithoutAPetItemIsALockedSlot()
    {
        int id = ConsumableId();
        var (c, h, _, _) = Open(new PetOption(3, 60f, id));
        Assert.That(c.GetBinding(ItemAutoUseOptionController.SlotName(0)), Is.Not.Null);
        Assert.That(c.GetBinding(ItemAutoUseOptionController.SlotName(1)), Is.Null, "no option, no item: no slot value");
        Assert.That(Rt.ToBoolean(h.Get(h.Child("m_dropdownItem1"), "enabled")), Is.False, "Slot::vfunc_8's second branch disables the row");
    }

    sealed class PetOwner : IPetSlotOwner
    {
        public long? Uid; public int Refreshed;
        public long? PetSlotUid(string name) => Uid;
        public bool IsDragSlot(string name) => true;
        public void RefreshSlot(string name) { Refreshed++; }
        public void SlotDropUnresolved(string name) { }
    }

    sealed class InvOwner : IInvenSlotOwner
    {
        public long? Uid; public Ms2.Ui.Items.Item Found; public int Refreshed;
        public long? InvenSlotUid(string name) => Uid;
        public Ms2.Ui.Items.Item FindItem(long uid) => Found;
        public bool CanEquipItem(Ms2.Ui.Items.Item item, int slot, int layer) => false;
        public void RequestEquipItem(Ms2.Ui.Items.Item item, int slot, int layer) { }
        public bool IsDragSlot(string name) => true;
        public void RefreshSlot(string name) { Refreshed++; }
        public void SlotDropUnresolved(string name) { }
    }

    [Test]
    [GameData]
    public void APetBagOrInventorySlotDroppedOnARowPutsItsItemThere()
    {
        // Slot::vfunc_18 (@0x140f4e410): a PetSlot's or an InvenSlot's item id, found by FindItemById, goes in the row with its
        // sound after the 0xc1d / 0xc1c / level checks; the source is pushed again
        int id = ConsumableId();
        var (c, _, _, boxes) = Open();
        c.Model.Player.Level = 99;
        var item = Ms2.Ui.Items.Item.Create(c.Model.Tables.Items, id, 1);
        item.Uid = 0x51;
        var sounds = new List<int>();
        c.FindPetItem = i => i == id ? item : null;
        c.FindPetItemByUid = uid => uid == item.Uid ? item : null;
        c.ItemSoundById = sounds.Add;
        var pet = new PetOwner { Uid = item.Uid };
        c.SlotDroppedOn(ItemAutoUseOptionController.SlotName(0), "pet.0", pet);
        Assert.That((c.ItemIdOf(0), sounds.Count, boxes.Count, pet.Refreshed), Is.EqualTo((id, 1, 0, 1)));

        // the same id again: 0xc1d, the row keeps what it had
        var inv = new InvOwner { Uid = 0x77, Found = item };
        c.SlotDroppedOn(ItemAutoUseOptionController.SlotName(1), "InventoryDialog.0", inv);
        Assert.That((c.ItemIdOf(1), boxes.Count, inv.Refreshed), Is.EqualTo((0, 1, 1)));
        Assert.That(boxes[0].Msg, Is.EqualTo(c.Model.Tables.Common(ItemAutoUseOptionController.DuplicateItemId) ?? ""));

        // an empty source slot or an item the pet's inventory does not find: only the source is pushed
        pet.Uid = 0;
        c.SlotDroppedOn(ItemAutoUseOptionController.SlotName(1), "pet.1", pet);
        Assert.That((c.ItemIdOf(1), boxes.Count, pet.Refreshed), Is.EqualTo((0, 1, 2)));

        // no local player: nothing but the source
        c.Model.HasLocalPlayer = false;
        pet.Uid = item.Uid;
        c.SlotDroppedOn(ItemAutoUseOptionController.SlotName(1), "pet.0", pet);
        Assert.That((c.ItemIdOf(1), sounds.Count, pet.Refreshed), Is.EqualTo((0, 1, 3)));
        c.Model.HasLocalPlayer = true;

        // below the item's level: the not-enough-level box
        int limited = 0;
        foreach (int i in ItemFunctionSweepTests.ItemIds(packs))
            if (c.Model.Tables.Items.Get(i) is { IsConsumable: true, LevelLimit: > 1 }) { limited = i; break; }
        if (limited != 0)
        {
            var low = Ms2.Ui.Items.Item.Create(c.Model.Tables.Items, limited, 1);
            low.Uid = 0x52;
            c.FindPetItem = i => i == id ? item : i == limited ? low : null;
            c.FindPetItemByUid = uid => uid == low.Uid ? low : null;
            c.Model.Player.Level = 1;
            pet.Uid = low.Uid;
            c.SlotDroppedOn(ItemAutoUseOptionController.SlotName(1), "pet.2", pet);
            Assert.That((c.ItemIdOf(1), boxes.Count), Is.EqualTo((0, 2)));
            Assert.That(boxes[1].Msg, Is.EqualTo(c.Model.Tables.Common("s_err_not_enough_level") ?? ""));
        }
        else TestContext.WriteLine("no level-limited consumable in this data");
    }

    [Test]
    [GameData]
    public void AShiftClickOnARowLinksItsItemIntoTheChat()
    {
        // Slot::vfunc_15 (@0x140f4e340, uiitemautouseoptiondialog.cpp:277-283): CPetManager::FindItemById of the row's id, then
        // FUN_140d2cfc0 (the chat link); a row whose item the pet does not hold links nothing
        int id = ConsumableId();
        var (c, h, _, _) = Open(new PetOption(2, 70f, id));
        var item = Ms2.Ui.Items.Item.Create(c.Model.Tables.Items, id, 3);
        item.Uid = 0x61;
        c.FindPetItem = i => i == id ? item : null;
        var linked = new List<Ms2.Ui.Items.Item>();
        c.LinkItem = linked.Add;
        Assert.That(c.OnCallback("notifySlotShiftClick", new object[] { ItemAutoUseOptionController.SlotName(0) }), Is.True, "row 0 handled");
        Assert.That(linked.Select(i => i.Uid), Is.EqualTo(new[] { 0x61L }), "row 0's item linked");
        Assert.That(c.OnCallback("notifySlotShiftClick", new object[] { ItemAutoUseOptionController.SlotName(1) }), Is.True, "row 1 handled");
        Assert.That(linked.Count, Is.EqualTo(1), "row 1 holds no item: nothing linked");
        c.FindPetItem = _ => null;
        c.OnCallback("notifySlotShiftClick", new object[] { ItemAutoUseOptionController.SlotName(0) });
        Assert.That(linked.Count, Is.EqualTo(1), "the pet no longer holds row 0's item: nothing linked");
    }
}
