using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The pet window's bag (needs MS2_DATA): PetInfoInventory::vfunc_4 (tabcontentspetinfo.cpp:757-769) making the PetSlot
/// bag, its item event listeners (petslot.cpp vfunc_il6/7/8), the slot's use, right click and drop (vfunc_13/14/18) and the
/// CPetInventory moves and sends (petmanager.cpp:476-590).</summary>
[DataFixture]
public class PetBagTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    const long PetUid = 7, OtherPetUid = 8, StackUid = 20, BagUid = 30, BagUid2 = 31;

    static void Packs()
    {
        if (packs != null) return;
        packs = TestData.Packs(DataSets.Dir());
        src = TestData.Movies(packs);
    }

    static PetData BattlePet(GameTables t) =>
        t.Pets.Ids.Select(t.Pets.Find)
            .FirstOrDefault(p => p.Type == 1 && t.Items.Get((int)p.GetItemId()) is { IsPetItem: true } d && d.PetId == p.Id);

    static int Stackable(GameTables t) => Enumerable.Range(20000000, 1000000).FirstOrDefault(i => t.Items.Get(i) is { } d
        && d.SlotMax > 1 && !d.IsPetItem && !d.IsScoreItem && !d.IsEquip);

    sealed class Rig
    {
        public readonly PetSystemDialogController C;
        public readonly UiModel Model;
        public readonly UiHost Host;
        public readonly PetData Row;
        public readonly int StackId;
        public readonly PetInventory Bag = new();
        public readonly List<IOutPacket> Sent = new();
        public readonly List<MessageBoxData> Boxes = new();
        public readonly List<string> Notices = new();
        public readonly List<long> Sounds = new();
        public readonly Dictionary<long, Item> Items = new();
        public readonly ItemBook Book = new() { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
        public string Input = "";
        public bool Shift;

        public Rig(int bagSlots = 4)
        {
            Packs();
            Model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
            Row = BattlePet(Model.Tables);
            if (Row == null) Assert.Ignore("no battle pet item in this data");
            StackId = Stackable(Model.Tables);
            if (StackId == 0) Assert.Ignore("no stackable item in this data");
            Add(PetUid, (int)Row.GetItemId(), 1);
            Add(OtherPetUid, (int)Row.GetItemId(), 1);
            Add(StackUid, StackId, 5);
            Bag.MaxStackOf = id => Model.Tables.Items.Get(id)?.SlotMax ?? 1;
            Bag.ResetSlots(bagSlots);
            Bag.AddItem(new EquipItem { Id = StackId, Uid = BagUid, InventorySlot = 0, Amount = 1 });
            var view = new InventoryView(Book);
            C = new PetSystemDialogController
            {
                Pet = () => Items.GetValueOrDefault(PetUid),
                Info = () => new PetIdentity("pet", 40, 0, 10, 1, 1),
                Send = p => { Sent.Add(p); return true; },
                ShowBox = Boxes.Add,
                InputText = _ => Input,
                Checker = BanTextChecker.FromPacks(packs, "en"),
                FindItem = uid => Items.GetValueOrDefault(uid),
                SummonUid = () => PetUid,
                ServerTime = () => 1000,
                Notice = Notices.Add,
                NoticeText = Notices.Add,
                PetBag = () => Bag,
                InventoryBag = () => view,
                ItemSoundByUid = Sounds.Add,
                ShiftHeld = () => Shift,
            };
            var (rt, p) = src.Open(C.Movie, r => r.Budget = 20_000_000, C.Libraries);
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.TrimStart('$');
            Host = new UiHost(p, C, Model);
            Assert.That(Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) p.Tick();
        }

        public Item Add(long uid, int id, uint count)
        {
            var it = Item.Create(Model.Tables.Items, id, 1);
            it.Uid = uid;
            it.Count = count;
            it.Record = new EquipItem { Id = id, Uid = uid, Amount = (int)count, PetLevel = 10, PetName = "pet" };
            Items[uid] = it;
            return it;
        }

        public T Only<T>() where T : IOutPacket
        {
            Assert.That(Sent, Has.Count.EqualTo(1), "one send");
            return (T)Sent.Single();
        }
    }

    static string Slot(int i) => PetSystemDialogController.PetBagSlot(i);

    /// <summary>The dagger swap sound of a pet bag slot (petslot.cpp:326-333): each tooltip hands its item and the worn item it
    /// is compared with to the bag's own check, once.</summary>
    [Test, GameData]
    public void APetBagTooltipAsksForTheDaggerSwapSoundOnce()
    {
        var r = new Rig();
        var asked = new List<(long, Item)>();
        var hand = r.Add(77, r.StackId, 1);
        r.C.WornFor = _ => hand;
        r.C.DaggerSwap = (item, worn) => asked.Add((item.Uid, worn));
        r.C.GetSlotTooltip(Slot(0));
        Assert.That(asked, Is.EqualTo(new[] { (BagUid, hand) }));
        Assert.That(HudSource.File("HudScene.PetSystem.cs"), Does.Contain("PlayDaggerSwap"));
    }

    /// <summary>petslot.cpp:326: a skill book of the global data shows the skill it teaches beside it.</summary>
    [Test, GameData("gms2")]
    public void ASkillBookInThePetBagShowsItsSkill()
    {
        var r = new Rig();
        Gms2SkillBookTooltipTests.SetPlayer(r.Model);
        r.Add(BagUid2, Gms2SkillBookTooltipTests.Book, 1);
        r.Bag.Apply(new PetInventoryMessage.Add(new EquipItem { Id = Gms2SkillBookTooltipTests.Book, Uid = BagUid2, InventorySlot = 1, Amount = 1 }), () => 4, _ => { });
        Gms2SkillBookTooltipTests.IsBook(r.C.GetSlotTooltip(Slot(1)), r.Model, Gms2SkillBookTooltipTests.Book);
    }

    /// <summary>PetSlot::vfunc_23 / 24 (petslot.cpp:360-369): a cooldown on the slot item's skill runs the slot's
    /// onCooldownStart(remain, total) and onCooldownEnd; another key runs nothing.</summary>
    [Test, GameData]
    public void APetBagPotionShowsItsSkillsCooldown()
    {
        var r = new Rig();
        var skills = r.Model.Tables.Skills;
        int id = Enumerable.Range(20000000, 1000000).First(i => r.Model.Tables.Items.Get(i) is { Type: 2, SkillId: > 0 } d
            && skills.GetSkillData((uint)d.SkillId) is { Condition.UseCoolDownShowUI: true } s && s.GetLevelData(1) is { Cooldown: > 0 });
        var skill = skills.GetSkillData((uint)r.Model.Tables.Items.Get(id).SkillId);
        float left = 3;
        r.C.SlotWorld = () => new Skills.SlotWorld
        {
            Tables = skills, ItemData = r.Model.Tables.Items.Get, Level = 99, HasPc = true, IsRiding = true,
            CooldownRemain = (_, _) => left,
        };
        r.Bag.Apply(new PetInventoryMessage.Add(new EquipItem { Id = id, Uid = BagUid2, InventorySlot = 2, Amount = 3 }), null, null);
        for (int i = 0; i < 4; i++) r.Host.Player.Tick();
        var calls = new List<string>();
        var slots = new HashSet<object>(ReferenceEqualityComparer.Instance);
        r.Host.Invoked += (slot, method, _) => { if (method.StartsWith("onCooldown", StringComparison.Ordinal)) { calls.Add(method); slots.Add(slot); } };
        // the rig's stack in slot 0 may be a potion of the same cooldown: each slot is told once
        int sameKey = r.Model.Tables.Items.Get(r.StackId) is { SkillId: > 0 } stack
            && skills.GetSkillData((uint)stack.SkillId) is { } other && other.CooldownKey == skill.CooldownKey ? 2 : 1;
        r.C.OnCooldownStarted(skill.CooldownKey);
        Assert.That((calls.Count, slots.Count), Is.EqualTo((sameKey, sameKey)), "a call for each slot of the cooldown");
        r.Bag.RemoveItem(BagUid);
        calls.Clear();
        slots.Clear();
        r.C.OnCooldownStarted(skill.CooldownKey + (3ul << 40));
        Assert.That(calls, Is.Empty, "another key");
        r.C.OnCooldownStarted(skill.CooldownKey);
        left = 0;
        r.C.OnCooldownEnded(skill.CooldownKey);
        Assert.That(calls, Is.EqualTo(new[] { "onCooldownStart", "onCooldownEnd" }));
        Assert.That(slots, Has.Count.EqualTo(1), "the potion's slot alone");
    }

    /// <summary>PetSlot's UIQuestEventListener slots 1, 2 and 5 (petslot.cpp:372-393) refresh a slot only when a quest uses its
    /// item (RefreshIfUsedByQuest, :395).</summary>
    [Test, GameData]
    public void AQuestChangeRebuildsOnlyTheQuestItemSlotsOfThePetBag()
    {
        var r = new Rig();
        int marks = 0;
        (r.Model.ItemSlotSources ??= new()).QuestMark = _ => { marks++; return 4; };
        r.C.OnQuestChanged();
        Assert.That(marks, Is.EqualTo(0), "no quest uses an item: no slot is rebuilt");
        r.Model.QuestItemLinks = it => it.ItemId == r.StackId ? new[] { new QuestItemLink(1, 0, 0) } : null;
        r.C.OnQuestChanged();
        Assert.That(marks, Is.EqualTo(1), "the one slot holding the quest item is rebuilt");
    }

    [Test, GameData]
    public void TheInfoTabMakesTheBagFromThePetInventoryAndFollowsItsEvents()
    {
        var r = new Rig();
        Assert.That(r.C.HasPetBagSlots, Is.True, "PetInfoInventory::vfunc_4: CreatePetSlotBag");
        Assert.That((r.C.BagSlots, r.C.BagUsed), Is.EqualTo((4, 1)), "own pet: the pet bag's counts (GetSlotCount :359)");
        Assert.That(r.C.GetBagSlotBindings(PetSystemDialogController.PetBagName), Is.EqualTo(Enumerable.Range(0, 4).Select(Slot)));
        Assert.That(r.C.PetSlotUid(Slot(0)), Is.EqualTo(BagUid), "GetItemUidByIndex");
        Assert.That(r.C.PetSlotUid(Slot(1)), Is.EqualTo(0L));
        Assert.That(r.C.PetSlotUid(Slot(4)), Is.Null, "past the bag");
        Assert.That(r.C.IsDragSlot(Slot(1)), Is.True);
        Assert.That(r.C.GetBinding(Slot(0)), Is.Not.Null, "vfunc_8: the slot's item");
        Assert.That(r.C.GetBinding(Slot(1)), Is.Null, "an empty slot");

        r.Bag.Apply(new PetInventoryMessage.Add(new EquipItem { Id = r.StackId, Uid = BagUid2, InventorySlot = 2, Amount = 3 }), null, null);
        Assert.That(r.C.PetSlotUid(Slot(2)), Is.EqualTo(BagUid2), "vfunc_il6");
        r.Bag.Apply(new PetInventoryMessage.Move(0, 2, BagUid2, 3), null, null);
        Assert.That((r.C.PetSlotUid(Slot(2)), r.C.PetSlotUid(Slot(3))), Is.EqualTo(((long?)0, (long?)BagUid2)), "vfunc_il7 then il8");
        r.Bag.Apply(new PetInventoryMessage.Remove(BagUid), null, null);
        Assert.That(r.C.PetSlotUid(Slot(0)), Is.EqualTo(0L));

        r.C.Close();
        Assert.That(r.C.HasPetBagSlots, Is.False, "FUN_140dbc420 on the close");
        r.Bag.Apply(new PetInventoryMessage.Add(new EquipItem { Id = r.StackId, Uid = 40, InventorySlot = 0, Amount = 1 }), null, null);
        Assert.That(r.C.PetSlotUid(Slot(0)), Is.Null, "no listener left");
    }

    [Test, GameData]
    public void ThePutSendChecksTheCountThePetTheSlotAndThePetsExpiry()
    {
        var r = new Rig();
        r.C.SendPetBagPut(StackUid, 1, 0);
        r.C.SendPetBagPut(PetUid, 1, 1);
        r.C.SendPetBagPut(99, 1, 1);
        Assert.That(r.Sent, Is.Empty, "count < 1, the summoned pet, no item");
        r.C.SendPetBagPut(OtherPetUid, 1, 1);
        Assert.That((r.Sent.Count, r.Boxes.Single().Msg), Is.EqualTo((0, r.Model.Tables.Common(0xc16))), "a pet item: box 0xc16");

        r.C.SendPetBagPut(StackUid, -1, 2);
        var put = r.Only<PetInventoryPutRequest>();
        Assert.That(put, Is.EqualTo(new PetInventoryPutRequest(StackUid, 0, 2)), "slot -1: FindSlotForItem, the stack with room");

        r.Sent.Clear();
        r.Items[PetUid].ExpiryTime = 1000;
        r.C.SendPetBagPut(StackUid, 2, 2);
        Assert.That(r.Sent, Is.Empty, "the summoned pet expired");
        r.Items[PetUid].ExpiryTime = 0;
        r.Items.Remove(PetUid);
        r.C.SendPetBagPut(StackUid, 2, 2);
        Assert.That(r.Sent, Is.Empty, "no summoned pet item");
    }

    [Test, GameData]
    public void AFullBagIsNoticeF2ForANewItem()
    {
        var r = new Rig(bagSlots: 1);
        r.Bag.RemoveItem(BagUid);
        r.Bag.AddItem(new EquipItem { Id = r.StackId, Uid = BagUid, InventorySlot = 0, Amount = (int)r.Model.Tables.Items.Get(r.StackId).SlotMax });
        r.C.SendPetBagPut(StackUid, -1, 1);
        Assert.That((r.Sent.Count, r.Notices.Single()), Is.EqualTo((0, r.Model.Tables.Common(0xf2))), "no room: notice 0xf2");
        r.Notices.Clear();
        Assert.That(r.C.PutFromInventory(r.Items[OtherPetUid]), Is.False, "invenslot.cpp:1056: no empty slot for a slotMax 1 item");
        Assert.That(r.Notices.Single(), Is.EqualTo(r.Model.Tables.Common(0xf2)));
    }

    [Test, GameData]
    public void AStackAsksTheCountAndTheAnswerSendsIt()
    {
        var r = new Rig();
        Assert.That(r.C.PutFromInventory(r.Items[StackUid]), Is.True);
        Assert.That(r.Sent, Is.Empty, "count 5: the count box");
        var box = r.Boxes.Single();
        Assert.That((box.Type, box.Msg, box.ItemUid, box.InventorySlot), Is.EqualTo((5, r.Model.Tables.Common(0xc0f), StackUid, 0)));
        r.Input = "3,";
        Assert.That(r.C.OnMoveToPetCountResult(1, box), Is.True);
        Assert.That(r.Sent, Is.Empty, "no");
        Assert.That(r.C.OnMoveToPetCountResult(0, box), Is.True);
        Assert.That(r.Only<PetInventoryPutRequest>(), Is.EqualTo(new PetInventoryPutRequest(StackUid, 0, 3)));

        r.Sent.Clear();
        r.Boxes.Clear();
        r.C.MoveToPetInventory(r.Items[OtherPetUid], 1);
        Assert.That(r.Boxes.Single().Msg, Is.EqualTo(r.Model.Tables.Common(0xc16)), "MoveItemToPetInventory: a pet item");
        r.Boxes.Clear();
        r.Items[PetUid].ExpiryTime = 10;
        r.C.SurvivalRefused = id => id == r.StackId;
        r.C.MoveToPetInventory(r.Items[StackUid], 1);
        r.C.MoveFromPetInventory(r.Bag.All.First(), 1);
        Assert.That((r.Boxes.Count, r.Sent.Count), Is.EqualTo((0, 0)), "a closed survival tab: nothing, before the expired pet's box");
        r.C.SurvivalRefused = _ => false;
        r.C.MoveToPetInventory(r.Items[StackUid], 1);
        Assert.That(r.Boxes.Single().Msg, Is.EqualTo(r.Model.Tables.Common(0xc15)), "an expired pet: 0xc15");
        r.Boxes.Clear();
        r.Items[PetUid].ExpiryTime = 0;
        r.Items[StackUid].Count = 1;
        r.C.MoveToPetInventory(r.Items[StackUid], 1);
        Assert.That(r.Only<PetInventoryPutRequest>(), Is.EqualTo(new PetInventoryPutRequest(StackUid, 1, 1)), "a count of 1 goes at once");
        Assert.That(r.Boxes, Is.Empty);
    }

    [Test, GameData]
    public void WithTheAutoItemUseDialogOpenTheRightClickGivesItTheItem()
    {
        // PetSlot::vfunc_14 (@0x140dbb340): with 0x4ef4 shown the item goes to FUN_140f4fc40, nothing is moved
        var r = new Rig();
        var added = new List<long>();
        r.C.AutoItemUseOpen = () => true;
        r.C.AutoItemUseAdd = it => added.Add(it.Uid);
        r.C.OnCallback("notifySlotUse", new object[] { Slot(1), 1 });
        Assert.That(added, Is.Empty, "an empty slot");
        r.C.OnCallback("notifySlotUse", new object[] { Slot(0), 1 });
        Assert.That(r.Sent, Is.Empty);
        Assert.That(added, Is.EqualTo(new[] { BagUid }));
    }

    [Test, GameData]
    public void TheRightClickTakesTheItemBackAndTheDropsMoveIt()
    {
        var r = new Rig();
        r.C.OnCallback("notifySlotUse", new object[] { Slot(1), 1 });
        Assert.That(r.Sent, Is.Empty, "an empty slot");
        r.C.OnCallback("notifySlotUse", new object[] { Slot(0), 1 });
        var take = r.Only<PetInventoryTakeRequest>();
        Assert.That((take.ItemUid, take.Count), Is.EqualTo((BagUid, 1)), "vfunc_14: MoveItemFromPetInventory of the whole count");
        Assert.That(take.Slot, Is.GreaterThanOrEqualTo((short)0), "the inventory slot for it");

        r.Sent.Clear();
        r.C.SlotDroppedOn(Slot(3), Slot(0), r.C);
        Assert.That(r.Only<PetInventoryMoveRequest>(), Is.EqualTo(new PetInventoryMoveRequest(BagUid, 3)), "vfunc_18: mode 3");
        Assert.That(r.Sounds, Is.EqualTo(new[] { BagUid }));

        r.Sent.Clear();
        r.Sounds.Clear();
        r.Items[StackUid].Count = 1;
        var inv = new InvOwner { Uid = StackUid, Found = r.Items[StackUid] };
        r.C.SlotDroppedOn(Slot(2), "InventoryDialog.0", inv);
        Assert.That(r.Only<PetInventoryPutRequest>(), Is.EqualTo(new PetInventoryPutRequest(StackUid, 2, 1)), "an inventory slot: moved in");
        Assert.That((r.Sounds.Single(), inv.Refreshed), Is.EqualTo((StackUid, 1)));

        r.Sent.Clear();
        r.Model.HasLocalPlayer = false;
        r.C.SlotDroppedOn(Slot(2), "InventoryDialog.0", inv);
        Assert.That((r.Sent.Count, inv.Refreshed), Is.EqualTo((0, 2)), "no player: only the source pushed");
        r.Model.HasLocalPlayer = true;

        r.C.PetSlotDroppedOnInventory(99, 4);
        Assert.That(r.Sent, Is.Empty);
        r.C.PetSlotDroppedOnInventory(BagUid, 4);
        Assert.That(r.Only<PetInventoryTakeRequest>(), Is.EqualTo(new PetInventoryTakeRequest(BagUid, 4, 1)), "invenslot.cpp:1261");
    }

    [Test, GameData]
    public void TheTakeAndMoveSkipTheSummonedPet()
    {
        var r = new Rig();
        r.C.SendPetBagTake(BagUid, 0, 0);
        r.C.SendPetBagTake(PetUid, 0, 1);
        r.C.SendPetBagMove(PetUid, 1);
        Assert.That(r.Sent, Is.Empty);
        r.C.SendPetBagMove(BagUid, 1);
        Assert.That(r.Only<PetInventoryMoveRequest>(), Is.EqualTo(new PetInventoryMoveRequest(BagUid, 1)));
    }

    sealed class InvOwner : IInvenSlotOwner
    {
        public long? Uid; public Item Found; public int Refreshed;
        public long? InvenSlotUid(string name) => Uid;
        public Item FindItem(long uid) => Found;
        public bool CanEquipItem(Item item, int slot, int layer) => false;
        public void RequestEquipItem(Item item, int slot, int layer) { }
        public bool IsDragSlot(string name) => true;
        public void RefreshSlot(string name) { Refreshed++; }
        public void SlotDropUnresolved(string name) { }
    }
}
