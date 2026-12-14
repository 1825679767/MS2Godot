using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>A pet item used from the bag: InvenSlot::vfunc_13 (invenslot.cpp:868-871), vfunc_14's mode 16 (:1071-1078) and the
/// bind box's yes (UIMessageBox::HandleSummonBindPetButton, uimessagebox.cpp:1669-1686) (needs MS2_DATA).</summary>
public partial class InventoryTests
{
    const int PetItemId = 61000159;

    (UiHost, InventoryController, List<string> raised, List<(long Uid, bool Confirmed, bool Binds)> used, List<MessageBoxData> shown)
        LoadPet(UiModel model, bool bindsOnUse, PetItemUse.Outcome answer)
    {
        if (model.Tables.Items.Get(PetItemId) is not { IsPetItem: true }) Assert.Ignore($"no pet item {PetItemId} in this data");
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
        var rec = new EquipItem { Id = PetItemId, Uid = 40, InventorySlot = 0, Amount = 1, Rarity = 1 };
        if (bindsOnUse) rec.Transfer = new ItemTransfer { Rule = 8 };
        book.Apply(new ItemMessage.LoadTab(PetItemId / 10000000, new[] { rec }));
        var (h, c, _) = Load(model, book);
        var raised = new List<string>(); c.Button += raised.Add;
        var used = new List<(long, bool, bool)>();
        var shown = new List<MessageBoxData>(); c.ShowBox = shown.Add;
        c.UsePet = (i, confirmed, binds) => { used.Add((i.Uid, confirmed, binds)); return answer; };
        c.ShowTab(PetItemId / 10000000); c.Process();
        return (h, c, raised, used, shown);
    }

    [Test]
    [GameData]
    public void APetItemsDoubleClickUsesIt()
    {
        Packs();
        var model = NewModel(); model.HasLocalPlayer = true;
        var (_, c, raised, used, shown) = LoadPet(model, false, PetItemUse.Outcome.Summon);
        c.OnCallback("notifySlotUse", new object[] { c.SlotNameOfItem(PetItemId) });
        Assert.That(used, Is.EqualTo(new[] { (40L, false, false) }), "MyPC::FUN_14152aa90(item, 0)");
        Assert.That((raised.Count, shown.Count), Is.EqualTo((0, 0)), "no longer raised");
    }

    [Test]
    [GameData]
    public void ABindOnUsePetAsksAndItsYesUsesItConfirmed()
    {
        Packs();
        var model = NewModel(); model.HasLocalPlayer = true;
        var (_, c, _, used, shown) = LoadPet(model, true, PetItemUse.Outcome.BindConfirm);
        c.OnCallback("notifySlotUse", new object[] { c.SlotNameOfItem(PetItemId) });
        Assert.That(used, Is.EqualTo(new[] { (40L, false, true) }));
        var box = shown.Single();
        Assert.That((box.Extra, box.ItemUid), Is.EqualTo((PetItemUse.BindBoxTag, 40L)), "mypc.cpp:3755-3768: the summonBindPet box");

        var boxes = new MessageBoxController { SummonBindPet = c.ConfirmSummonBindPet, data = box };
        Assert.That(boxes.HandlePlainTag(1, PetItemUse.BindBoxTag), Is.True, "no: 1, nothing used");
        Assert.That(used.Count, Is.EqualTo(1));
        Assert.That(boxes.HandlePlainTag(0, PetItemUse.BindBoxTag), Is.True);
        Assert.That(used[^1], Is.EqualTo((40L, true, true)), "yes: the item used confirmed");
        Assert.That(c.ConfirmSummonBindPet(99, 0), Is.False, "FindItemByUid null: 0");
        model.HasLocalPlayer = false;
        Assert.That(c.ConfirmSummonBindPet(40, 0), Is.False, "no local player: 0");
        Assert.That(used.Count, Is.EqualTo(2));
        boxes.data = null;
        Assert.That(boxes.HandlePlainTag(0, PetItemUse.BindBoxTag), Is.True, "no record: 1");
        Assert.That(used.Count, Is.EqualTo(2));
    }

    [Test]
    [GameData]
    public void AKeyedSlotsPetItemTakesThePetUseNotTheRideUse()
    {
        // UseStateSkill kind 0x26 (stateskill.cpp:2009-2021): the record's item is a ride item first (UseRideeItem), else a pet
        // item (MyPC::FUN_14152aa90(item, 0)); a keyed slot's press puts any slot item's uid on the record (mypc.cpp:1688-1700)
        Packs();
        var model = NewModel(); model.HasLocalPlayer = true;
        if (model.Tables.Items.Get(PetItemId) is not { IsPetItem: true } pet) { Assert.Ignore($"no pet item {PetItemId} in this data"); return; }
        Assert.That(model.Tables.Skills.GetSkillData((uint)new Skills.SlotWorld().SummonPetSkill)?.ActionKind, Is.EqualTo(0x26),
            "a pet item's slot skill (SummonPetSkillID, FUN_141769320) is kind 0x26");
        Assert.That(RideItemUse.StateSkillItemKind(pet), Is.EqualTo(SummonItemKind.Pet), "the pet summon, not UseRideeItem");
        Assert.That(RideItemUse.StateSkillItemKind(new Ms2.Ui.Items.ItemData { Type = 9 }), Is.EqualTo(SummonItemKind.Ride));
        Assert.That(RideItemUse.StateSkillItemKind(new Ms2.Ui.Items.ItemData { Type = 2 }), Is.EqualTo(SummonItemKind.None), "a consumable: nothing");
        Assert.That(RideItemUse.StateSkillItemKind(null), Is.EqualTo(SummonItemKind.None), "FindItemByUid null: nothing");

        // FUN_14152aa90(item, 0) outside the bag dialog: the item's bind rule is passed and its bind box shown (mypc.cpp:3755-3768)
        var item = Ms2.Ui.Items.Item.Create(model.Tables.Items, PetItemId, 1);
        item.Uid = 40;
        item.Record = new EquipItem { Id = PetItemId, Uid = 40, Amount = 1, Rarity = 1, Transfer = new ItemTransfer { Rule = 8 } };
        var used = new List<(long, bool, bool)>();
        var shown = new List<MessageBoxData>();
        var answer = PetItemUse.Outcome.BindConfirm;
        Func<Ms2.Ui.Items.Item, bool, bool, PetItemUse.Outcome> use = (i, confirmed, binds) => { used.Add((i.Uid, confirmed, binds)); return answer; };
        Assert.That(InventoryController.UsePetItem(model, item, false, use, shown.Add), Is.EqualTo(PetItemUse.Outcome.BindConfirm));
        Assert.That(used, Is.EqualTo(new[] { (40L, false, true) }));
        Assert.That((shown.Single().Extra, shown.Single().ItemUid), Is.EqualTo((PetItemUse.BindBoxTag, 40L)), "the summonBindPet box");
        answer = PetItemUse.Outcome.Summon;
        InventoryController.UsePetItem(model, item, true, use, shown.Add);
        Assert.That((used[^1], shown.Count), Is.EqualTo(((40L, true, true), 1)), "the yes: used confirmed, no second box");
    }

    [Test]
    [GameData]
    public void WithThePetDialogAtTheHeadARightClickUsesThePetItem()
    {
        Packs();
        var model = NewModel(); model.HasLocalPlayer = true;
        var (_, c, raised, used, _) = LoadPet(model, false, PetItemUse.Outcome.Summon);
        var item = c.FindSlotItem(c.SlotNameOfItem(PetItemId));
        Assert.That(c.UseMode(item, false), Is.Not.EqualTo(16), "no pet dialog: not mode 16");
        c.DialogHead = () => InventoryController.PetDialogId;
        Assert.That(c.UseMode(item, false), Is.EqualTo(16), "invenslot.cpp:2015-2021: 16 for a pet item");
        c.OnCallback("notifySlotUse", new object[] { c.SlotNameOfItem(PetItemId), 1 });
        Assert.That(used, Is.EqualTo(new[] { (40L, false, false) }), "case 16: FUN_14152aa90(item, 0)");
        model.HasLocalPlayer = false;
        c.OnCallback("notifySlotUse", new object[] { c.SlotNameOfItem(PetItemId), 1 });
        Assert.That((used.Count, raised.Count), Is.EqualTo((1, 0)), "no local player: nothing");
    }

    /// <summary>invenslot.cpp:2015-2021 and case 14 (:1056-1066): with the pet dialog at the head and a pet bag, a plain item's
    /// right click goes into the pet bag; a pet bag slot dropped on a cell (:1261-1269) takes its item out to that cell.</summary>
    [Test]
    [GameData]
    public void WithThePetDialogAndABagARightClickPutsTheItemInThePetBag()
    {
        Packs();
        var model = NewModel(); model.HasLocalPlayer = true;
        int id = Droppable(model);
        if (id == 0) Assert.Ignore("no stackable item in this data");
        var (_, c) = DragBag(model, Bag(id, 50, 0, 3));
        var item = c.FindItem(50);
        var put = new List<long>();
        c.PetBagPut = i => put.Add(i.Uid);
        c.DialogHead = () => InventoryController.PetDialogId;
        Assert.That(c.UseMode(item, false), Is.Not.EqualTo(14), "no pet bag slots: not 14");
        c.PetBagSlots = () => 4;
        Assert.That(c.UseMode(item, false), Is.EqualTo(14));
        c.OnCallback("notifySlotUse", new object[] { c.SlotNameOfItem(id), 1 });
        Assert.That(put, Is.EqualTo(new[] { 50L }), "case 14: MoveItemToPetInventory");

        var taken = new List<(long, int)>();
        c.PetSlotDropped = (uid, to) => taken.Add((uid, to));
        var pets = new PetSlots { Uid = 77 };
        c.SlotDroppedOn(InventoryController.BagName + ".5", "PetInfoInventory.0", pets);
        Assert.That((taken.Single(), pets.Refreshed), Is.EqualTo(((77L, 5), 1)));
    }

    sealed class PetSlots : IPetSlotOwner
    {
        public long? Uid; public int Refreshed;
        public long? PetSlotUid(string name) => Uid;
        public bool IsDragSlot(string name) => true;
        public void RefreshSlot(string name) { Refreshed++; }
        public void SlotDropUnresolved(string name) { }
    }
}
