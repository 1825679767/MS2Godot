using System.Linq;
using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

public class ItemInventoryTests {
    // The item body of an item with default blocks (ItemReader.ReadBody): the length is measured by parsing zeros, then amount is set.
    static readonly int BodyLen = Measure();
    static int Measure() { var r = new ByteReader(new byte[400]); ItemReader.ReadInventory(r); return r.Position - 18; }

    static void Item(ByteWriter w, int id, long uid, short slot, int amount) {
        w.WriteInt(id); w.WriteLong(uid); w.WriteShort(slot); w.WriteInt(1);
        var body = new byte[BodyLen]; System.BitConverter.GetBytes(amount).CopyTo(body, 0); w.WriteBytes(body);
    }
    static ItemMessage Read(ItemBook book, System.Action<ByteWriter> f) {
        var w = new ByteWriter(); f(w);
        var r = new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray());
        return ItemMessage.Read(r, book.Get);
    }

    [Test] public void LoadAddAmountMoveRemove() {
        var book = new ItemBook(); var seen = new List<long>(); book.Changed += seen.Add;
        book.Apply(Read(book, w => { w.WriteByte(6); w.WriteShort(2); Item(w, 20000001, 11, 3, 5); Item(w, 20000002, 12, 4, 1); }));
        Assert.That(book.All.Count, Is.EqualTo(2)); Assert.That(book.Get(11).Amount, Is.EqualTo(5)); Assert.That(book.Get(12).InventorySlot, Is.EqualTo(4));
        book.Apply(Read(book, w => { w.WriteByte(0); Item(w, 20000003, 13, 9, 2); }));
        Assert.That(book.Get(13).Id, Is.EqualTo(20000003));
        book.Apply(Read(book, w => { w.WriteByte(2); w.WriteLong(11); w.WriteInt(8); })); Assert.That(book.Get(11).Amount, Is.EqualTo(8));
        book.Apply(Read(book, w => { w.WriteByte(3); w.WriteLong(11); w.WriteShort(4); w.WriteLong(12); w.WriteShort(3); }));
        Assert.That(book.Get(11).InventorySlot, Is.EqualTo(4)); Assert.That(book.Get(12).InventorySlot, Is.EqualTo(3));
        book.Apply(Read(book, w => { w.WriteByte(14); w.WriteLong(13); var b = new byte[BodyLen]; b[0] = 7; w.WriteBytes(b); }));
        Assert.That(book.Get(13).Amount, Is.EqualTo(7)); Assert.That(book.Get(13).Id, Is.EqualTo(20000003));
        book.Apply(Read(book, w => { w.WriteByte(1); w.WriteLong(12); })); Assert.That(book.Get(12), Is.Null);
        Assert.That(seen, Is.EqualTo(new long[] { 0, 13, 11, 0, 13, 12 }));
    }

    [Test] public void ErrorAndExpandAndResetByTab() {
        var book = new ItemBook(); book.TabOf = id => id / 10000000;
        (int, int, int) err = default; book.ErrorReceived += (c, i, v) => err = (c, i, v);
        book.Apply(Read(book, w => { w.WriteByte(8); w.WriteInt(2); w.WriteShort(1); Item(w, 20000001, 1, 0, 1); }));
        book.Apply(Read(book, w => { w.WriteByte(11); w.WriteInt(2); })); Assert.That(book.All, Is.Empty);
        book.Apply(Read(book, w => { w.WriteByte(12); w.WriteByte(3); w.WriteInt(6); })); Assert.That(book.ExtraSlots[3], Is.EqualTo(6));
        book.Apply(Read(book, w => { w.WriteByte(13); w.WriteInt(0x28); w.WriteInt(555); w.WriteShort(30); })); Assert.That(err, Is.EqualTo((0x28, 555, 30)));
        Assert.That(Read(book, w => w.WriteByte(10)), Is.TypeOf<ItemMessage.ExpandComplete>());
        Assert.That(Read(book, w => w.WriteByte(99)), Is.TypeOf<ItemMessage.Other>());
    }

    // Unk_Inventory::AddItem (0x140a5d120): a duplicate uid, an occupied slot or a slot out of range is refused and the old item stays.
    [Test] public void AddRefusesDuplicateUidOccupiedAndOutOfRangeSlot() {
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = tab => 4 };
        book.Apply(Read(book, w => { w.WriteByte(6); w.WriteShort(1); Item(w, 20000001, 11, 1, 5); }));
        book.Apply(Read(book, w => { w.WriteByte(0); Item(w, 20000009, 11, 2, 9); }));          // same uid
        Assert.That(book.Get(11).Id, Is.EqualTo(20000001)); Assert.That(book.Get(11).Amount, Is.EqualTo(5));
        book.Apply(Read(book, w => { w.WriteByte(0); Item(w, 20000002, 12, 1, 1); }));          // same tab, slot 1 taken
        Assert.That(book.Get(12), Is.Null);
        book.Apply(Read(book, w => { w.WriteByte(0); Item(w, 30000002, 13, 1, 1); }));          // other tab, slot 1 free
        Assert.That(book.Get(13), Is.Not.Null);
        book.Apply(Read(book, w => { w.WriteByte(0); Item(w, 20000003, 14, 4, 1); }));          // slot 4 of 4
        Assert.That(book.Get(14), Is.Null);
        Assert.That(book.TryAdd(new EquipItem { Id = 20000004, Uid = 15, InventorySlot = 3 }), Is.EqualTo(0));
        Assert.That(book.TryAdd(new EquipItem { Id = 20000004, Uid = 15, InventorySlot = 2 }), Is.EqualTo(17));
        Assert.That(book.TryAdd(new EquipItem { Id = 20000004, Uid = 16, InventorySlot = 3 }), Is.EqualTo(17));
        Assert.That(book.TryAdd(new EquipItem { Id = 20000004, Uid = 17, InventorySlot = 9 }), Is.EqualTo(29));
    }

    // CItem::SetCountClamped (0x140526c70): an unsigned compare with the max stack.
    [Test] public void AmountIsClampedUnsignedToTheMaxStack() {
        var book = new ItemBook { MaxStackOf = id => 100 };
        book.Apply(Read(book, w => { w.WriteByte(6); w.WriteShort(1); Item(w, 20000001, 11, 1, 5); }));
        book.Apply(Read(book, w => { w.WriteByte(2); w.WriteLong(11); w.WriteInt(60); })); Assert.That(book.Get(11).Amount, Is.EqualTo(60));
        book.Apply(Read(book, w => { w.WriteByte(2); w.WriteLong(11); w.WriteInt(500); })); Assert.That(book.Get(11).Amount, Is.EqualTo(100));
        book.Apply(Read(book, w => { w.WriteByte(2); w.WriteLong(11); w.WriteInt(-1); })); Assert.That(book.Get(11).Amount, Is.EqualTo(100));
    }

    // Unk_Inventory::SetExtraSlots (0x140a5cb80): tabs outside 0-14 are ignored; a smaller capacity removes the items past it.
    [Test] public void ExpandCountIgnoresBadTabsAndShrinks() {
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = tab => 4 };
        book.Apply(Read(book, w => { w.WriteByte(12); w.WriteByte(2); w.WriteInt(6); }));
        book.Apply(Read(book, w => { w.WriteByte(6); w.WriteShort(2); Item(w, 20000001, 11, 1, 1); Item(w, 20000002, 12, 8, 1); }));
        Assert.That(book.All.Count, Is.EqualTo(2));                                              // slot 8 < 4 + 6
        book.Apply(Read(book, w => { w.WriteByte(12); w.WriteByte(15); w.WriteInt(1); }));
        Assert.That(book.ExtraSlots.ContainsKey(15), Is.False);
        book.Apply(Read(book, w => { w.WriteByte(12); w.WriteByte(2); w.WriteInt(2); }));        // capacity 6: slot 8 goes
        Assert.That(book.Get(12), Is.Null); Assert.That(book.Get(11), Is.Not.Null); Assert.That(book.ExtraSlots[2], Is.EqualTo(2));
    }

    // The item event hub's vfunc_2 (@0x1419cafe0) with false, after the item left: a Remove (scenestategame.cpp:2893) and each item a
    // smaller SetExtraSlots drops (inventory.cpp:453); an unknown uid, a move without the inventory dialog and an amount raise nothing.
    [Test] public void RemoveAndShrinkRaiseTheLeftItemAfterItLeft() {
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = tab => 4 };
        var seen = new List<(long, bool, bool)>();
        book.Removed += (it, moved) => seen.Add((it.Uid, moved, book.Get(it.Uid) != null));
        book.Apply(Read(book, w => { w.WriteByte(12); w.WriteByte(2); w.WriteInt(6); }));
        book.Apply(Read(book, w => { w.WriteByte(6); w.WriteShort(3); Item(w, 20000001, 11, 1, 1); Item(w, 20000002, 12, 8, 1); Item(w, 20000003, 13, 9, 1); }));
        book.Apply(Read(book, w => { w.WriteByte(2); w.WriteLong(11); w.WriteInt(3); }));
        book.Apply(Read(book, w => { w.WriteByte(3); w.WriteLong(11); w.WriteShort(2); w.WriteLong(0); w.WriteShort(1); }));
        book.Apply(Read(book, w => { w.WriteByte(1); w.WriteLong(99); }));
        Assert.That(seen, Is.Empty);
        book.Apply(Read(book, w => { w.WriteByte(1); w.WriteLong(11); }));
        Assert.That(seen, Is.EqualTo(new[] { (11L, false, false) }));
        seen.Clear();
        book.Apply(Read(book, w => { w.WriteByte(12); w.WriteByte(2); w.WriteInt(2); }));        // capacity 6: slots 8 and 9 go
        Assert.That(seen.OrderBy(x => x.Item1), Is.EqualTo(new[] { (12L, false, false), (13L, false, false) }));
    }

    // Mode 3 (scenestategame.cpp:2913-2927): an entry with uid 0 raises vfunc_2(item, true) for the item at that slot of the inventory
    // dialog's selected tab (GetItemAt, categories 0-14), before the other entry's item takes its slot; the item stays in the bag.
    // The second entry's lookup no longer sees the item the first entry took out; another tab, a closed dialog or an empty slot
    // raise nothing.
    [Test] public void AMoveToAnEmptySlotRaisesTheMovedItemFromTheDialogTab() {
        int? tab = null;
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = tab => 8, SelectedTab = () => tab };
        var seen = new List<(long, bool, short)>();
        book.Removed += (it, moved) => seen.Add((it.Uid, moved, it.InventorySlot));
        book.Apply(Read(book, w => { w.WriteByte(6); w.WriteShort(3); Item(w, 20000001, 11, 1, 1); Item(w, 20000002, 12, 2, 1); Item(w, 30000001, 13, 1, 1); }));
        void Move(long uidA, short slotA, long uidB, short slotB) =>
            book.Apply(Read(book, w => { w.WriteByte(3); w.WriteLong(uidA); w.WriteShort(slotA); w.WriteLong(uidB); w.WriteShort(slotB); }));
        Move(0, 1, 11, 5);                                  // the dialog is closed
        Assert.That(seen, Is.Empty);
        tab = 2;
        Move(0, 5, 11, 1);                                  // item 11 back from 5 to 1
        Assert.That(seen, Is.EqualTo(new[] { (11L, true, (short) 5) }));
        Assert.That(book.Get(11).InventorySlot, Is.EqualTo(1));
        seen.Clear();
        Move(11, 3, 0, 1);                                  // second entry: slot 1 held item 11, already taken out
        Assert.That(seen, Is.Empty);
        Move(12, 4, 0, 2);                                  // slot 2 (item 12) was moved to 4 by the first entry
        Assert.That(seen, Is.Empty);
        Move(0, 4, 13, 6);                                  // tab 2's slot 4 holds item 12, raised; item 13 is tab 3
        Assert.That(seen, Is.EqualTo(new[] { (12L, true, (short) 4) }));
        seen.Clear();
        tab = 3; Move(0, 7, 11, 2);                         // an empty slot of the tab
        Assert.That(seen, Is.Empty);
        tab = 15; book.Apply(Read(book, w => { w.WriteByte(6); w.WriteShort(1); Item(w, 150000001, 14, 3, 1); }));
        Move(0, 3, 0, 0);                                   // the survival tab is no client category
        Assert.That(seen, Is.Empty);
        // the extended dialect's instrument (16) and score (17) tabs: its client's slot lookup answers wire tabs 17 and 18
        book.Apply(Read(book, w => { w.WriteByte(6); w.WriteShort(2); Item(w, 160000001, 15, 2, 1); Item(w, 170000001, 16, 4, 1); }));
        tab = ItemBook.InstrumentTab; Move(0, 2, 0, 0);
        Assert.That(seen, Is.EqualTo(new[] { (15L, true, (short) 2) }));
        seen.Clear();
        tab = ItemBook.ScoreTab; Move(0, 4, 0, 0);
        Assert.That(seen, Is.EqualTo(new[] { (16L, true, (short) 4) }));
    }

    // The per-category lookups answer the KMS2 client's 0-14 and the extended dialect's instrument and score tabs, never survival.
    [Test] public void CategoriesAreTheKmsOnesAndTheExtendedInstrumentAndScoreTabs() {
        Assert.That(Enumerable.Range(-1, ItemBook.Tabs + 2).Where(ItemBook.IsCategory),
            Is.EqualTo(Enumerable.Range(0, 15).Append(ItemBook.InstrumentTab).Append(ItemBook.ScoreTab)));
    }

    // CItem::FUN_140523c40 (item.cpp:2759) fails for an item without data and the client shows nothing after it; the server writes its
    // body all the same, so here it and everything after it is read.
    [Test, NonParallelizable] public void AnItemWithoutDataHidesNothing() {
        ItemReader.Known = id => id != 20000002;
        try {
            var book = new ItemBook();
            var w = new ByteWriter(); w.WriteByte(6); w.WriteShort(3); Item(w, 20000001, 11, 1, 1); Item(w, 20000002, 12, 2, 4); Item(w, 20000003, 13, 3, 1);
            var r = new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray());
            var m = (ItemMessage.Load) ItemMessage.Read(r, book.Get); book.Apply(m);
            Assert.That(m.Items.Select(i => (i.Uid, i.Amount)), Is.EqualTo(new[] { (11L, 1), (12L, 4), (13L, 1) }));
            Assert.That(r.Available, Is.Zero);
            var w2 = new ByteWriter(); w2.WriteByte(0); Item(w2, 20000002, 14, 5, 1);
            book.Apply(ItemMessage.Read(new ByteReader(w2.Buffer.AsSpan(0, w2.Length).ToArray()), book.Get));
            Assert.That(book.Get(14)?.InventorySlot, Is.EqualTo(5));
        } finally { ItemReader.Known = null; }
    }

    // The gem of 701xxxxx carries a gem block: without the id's range the next record would start inside it.
    [Test, NonParallelizable] public void AGemWithoutDataIsReadWithItsGemBlock() {
        ItemReader.Known = id => id != 70100999;
        try {
            var gem = new ByteWriter(); Item(gem, 70100999, 12, 2, 1);
            var bytes = gem.Buffer.AsSpan(0, gem.Length).ToArray();
            const int Tail = 36;                                            // the transfer, the socket, the couple and the binding follow the gem block
            var w = new ByteWriter(); w.WriteByte(6); w.WriteShort(2);
            w.WriteBytes(bytes[..^Tail]); w.WriteBool(true); w.WriteByte(3); w.WriteInt(70100999); w.WriteBytes(bytes[^Tail..]);
            Item(w, 20000003, 13, 3, 1);
            var m = (ItemMessage.Load) ItemMessage.Read(new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()), _ => null);
            Assert.That(m.Items.Select(i => (i.Id, i.Uid, i.GemType)), Is.EqualTo(new[] { (70100999, 12L, (byte) 3), (20000003, 13L, (byte) 0) }));
        } finally { ItemReader.Known = null; }
    }

    // A body that does not read keeps what came before it, where one bad record would have cost the whole list.
    [Test, NonParallelizable] public void ABrokenRecordAfterAnItemWithoutDataKeepsTheRest() {
        ItemReader.Known = id => id != 20000002;
        try {
            var w = new ByteWriter(); w.WriteByte(6); w.WriteShort(3); Item(w, 20000001, 11, 1, 1); Item(w, 20000002, 12, 2, 1); w.WriteInt(20000003);
            var m = (ItemMessage.Load) ItemMessage.Read(new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()), _ => null);
            Assert.That(m.Items.Select(i => i.Uid), Is.EqualTo(new long[] { 11, 12 }));
            var all = new ByteWriter(); all.WriteByte(6); all.WriteShort(2); Item(all, 20000001, 11, 1, 1); all.WriteInt(20000003);
            Assert.That(() => ItemMessage.Read(new ByteReader(all.Buffer.AsSpan(0, all.Length).ToArray()), _ => null), Throws.Exception, "a list of known items still says so");
        } finally { ItemReader.Known = null; }
    }

    // An item without data has no tab of its own: it stands where the server's list put it, and never hides another one.
    [Test] public void AnItemWithoutDataStandsInTheTabTheServerPutItIn() {
        const int Odd = 11400999, Known1 = 30000001;
        var book = new ItemBook { Unlisted = id => id == Odd, TabOf = id => id == Odd ? 1 : 7, BaseSlots = _ => 48 };
        EquipItem It(int id, long uid, short slot) => new() { Id = id, Uid = uid, InventorySlot = slot, Rarity = 1, Amount = 1 };
        // Reset and ExpandCount name the tab, the Load after them does not
        book.Apply(new ItemMessage.Reset(0)); book.Apply(new ItemMessage.ExpandCount(0, 0)); book.Apply(new ItemMessage.Load(new[] { It(Odd, 1, 5) }));
        Assert.That((book.TabOf(Odd), book.Get(1) != null), Is.EqualTo((0, true)));
        // sorted: the tab is reset and loaded by its number
        book.Apply(new ItemMessage.Reset(0)); Assert.That(book.Get(1), Is.Null);
        book.Apply(new ItemMessage.LoadTab(0, new[] { It(Odd, 1, 0) })); Assert.That(book.Get(1).InventorySlot, Is.Zero);
        // a list of another tab has it: it moves there
        book.Apply(new ItemMessage.LoadTab(7, new[] { It(Odd, 1, 3) })); Assert.That((book.TabOf(Odd), book.All.Count), Is.EqualTo((7, 1)));
        book.Clear(); Assert.That(book.TabOf(Odd), Is.EqualTo(1), "a new character starts over");
    }

    [Test] public void AGuessedTabNeverHidesAnItem() {
        const int Odd = 20100999;
        var book = new ItemBook { Unlisted = id => id == Odd, TabOf = _ => 7, BaseSlots = _ => 48 };
        EquipItem It(int id, long uid, short slot) => new() { Id = id, Uid = uid, InventorySlot = slot, Rarity = 1, Amount = 1 };
        book.Apply(new ItemMessage.Add(It(30000001, 1, 0)));
        book.Apply(new ItemMessage.Add(It(Odd, 2, 0)));                     // its likely tab has that cell taken: another tab shows it
        Assert.That((book.Get(2) != null, book.TabOf(Odd)), Is.EqualTo((true, 0)));
        book.Clear();
        book.Apply(new ItemMessage.Add(It(Odd, 2, 0))); Assert.That(book.TabOf(Odd), Is.EqualTo(7));
        book.Apply(new ItemMessage.Add(It(30000001, 1, 0)));                // the server puts a known item there: the guess gives way
        Assert.That((book.Get(1) != null, book.Get(2) != null, book.TabOf(Odd)), Is.EqualTo((true, true, 0)));
        book.Clear();
        book.Apply(new ItemMessage.Add(It(Odd, 2, 4))); book.Apply(new ItemMessage.Add(It(30000001, 1, 0)));
        book.Apply(new ItemMessage.Move(0, 0, 1, 4)); Assert.That(book.TabOf(Odd), Is.Zero, "also when an item is moved there");
    }

    [Test] public void PutOnOrOffModesFollowTheClientReader() {
        static ItemPutOnOrOff Rd(System.Action<ByteWriter> f) { var w = new ByteWriter(); f(w); return ItemPutOnOrOff.Read(new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray())); }
        Assert.That(Rd(w => { w.WriteByte(2); w.WriteLong(77); }), Is.EqualTo(new ItemPutOnOrOff.Equip(77)));
        Assert.That(Rd(w => { w.WriteByte(3); w.WriteLong(78); }), Is.EqualTo(new ItemPutOnOrOff.Unequip(78)));
        Assert.That(Rd(w => { w.WriteByte(5); w.WriteInt(9); w.WriteLong(79); w.WriteByte(4); w.WriteByte(1); }), Is.EqualTo(new ItemPutOnOrOff.MoveWorn(9, 79, 4, 1)));
        Assert.That(Rd(w => { w.WriteByte(4); }), Is.EqualTo(new ItemPutOnOrOff.Other(4)));
    }

    // FUN_140a66510 / FUN_140a66750 against the KMS2 table/constants.xml entries (bagSlotTab*Count) and the switch order at 0x140a66510.
    [Test] public void BagSlotsFollowTheClientSwitchAndConstants() {
        var xml = new System.Collections.Generic.Dictionary<string, int[]> {
            ["bagSlotTabGameCount"] = new[] { 48, 48 }, ["bagSlotTabSkinCount"] = new[] { 156, 156 }, ["bagSlotTabSummonCount"] = new[] { 48, 48 },
            ["bagSlotTabMaterialCount"] = new[] { 48, 48 }, ["bagSlotTabMasteryCount"] = new[] { 126, 48 }, ["bagSlotTabLifeCount"] = new[] { 48, 48 },
            ["bagSlotTabQuestCount"] = new[] { 48, 48 }, ["bagSlotTabGemCount"] = new[] { 48, 48 }, ["bagSlotTabPetCount"] = new[] { 60, 78 },
            ["bagSlotTabActiveSkillCount"] = new[] { 84, 48 }, ["bagSlotTabCoinCount"] = new[] { 48, 48 }, ["bagSlotTabBadgeCount"] = new[] { 60, 48 },
            ["bagSlotTabMiscCount"] = new[] { 84, 48 }, ["bagSlotTabLapenShardCount"] = new[] { 48, 48 }, ["bagSlotTabPieceCount"] = new[] { 48, 48 },
        };
        int[] want = { 48, 156, 48, 48, 48, 48, 48, 84, 126, 60, 84, 48, 60, 48, 48 };
        for (int t = 0; t < 15; t++) Assert.That(BagSlots.Base(t, true, k => xml.GetValueOrDefault(k)), Is.EqualTo(want[t]), "tab " + t);
        Assert.That(BagSlots.Max(9, true, k => xml.GetValueOrDefault(k)), Is.EqualTo(78));
        Assert.That(BagSlots.Base(1, false, k => xml.GetValueOrDefault(k)), Is.EqualTo(48));      // BagRenewal01 off
        Assert.That(BagSlots.Base(1, true, k => null), Is.EqualTo(48));                           // entry absent
        Assert.That(BagSlots.Base(ItemBook.SurvivalTab, true, k => xml.GetValueOrDefault(k)), Is.EqualTo(48));   // GMS2 survival: no row
        Assert.Throws<System.ArgumentOutOfRangeException>(() => BagSlots.Base(ItemBook.Tabs, true, k => null));
    }
    /// <summary>Mode 0xe (scenestategame.cpp:2960): CItem::ReadFromStream into the bag's item. The update is a new record of that
    /// item with the body read in, so what the body does not write keeps its value (the new mark and its notified name, a
    /// transfer binding the stream leaves out), and the bag's own item is not changed by the read.</summary>
    [Test] public void UpdateReadsTheBodyIntoTheBagsItem() {
        var book = new ItemBook();
        book.Apply(Read(book, w => { w.WriteByte(6); w.WriteShort(1); Item(w, 20000001, 11, 3, 5); }));
        var held = book.Get(11);
        held.IsNew = true; held.NotifiedName = "named";
        held.Transfer.HasBinding = true; held.Transfer.BindingId = 42; held.Transfer.BindingName = "bound"; held.Transfer.Count = 7;
        var m = (ItemMessage.Update) Read(book, w => {
            w.WriteByte(14); w.WriteLong(11);
            var body = new byte[BodyLen]; System.BitConverter.GetBytes(9).CopyTo(body, 0); w.WriteBytes(body);
        });
        Assert.That(m.Item, Is.Not.SameAs(held));
        Assert.That((m.Item.Amount, m.Item.Id, m.Item.InventorySlot), Is.EqualTo((9, 20000001, (short) 3)));
        Assert.That((m.Item.IsNew, m.Item.NotifiedName), Is.EqualTo((true, "named")), "the client's in-place read keeps the new mark");
        Assert.That((m.Item.Transfer.HasBinding, m.Item.Transfer.BindingId, m.Item.Transfer.BindingName, m.Item.Transfer.Count),
            Is.EqualTo((true, 42L, "bound", 0)), "an earlier binding stays when the stream has none; the count is the stream's");
        Assert.That((held.Amount, held.Transfer.Count), Is.EqualTo((5, 7)), "the read does not touch the bag's item");
        book.Apply(m);
        Assert.That((book.Get(11).Amount, book.Get(11).IsNew), Is.EqualTo((9, true)));
    }

    // OnItemInventory modes 0, 2 and 7 skip the item event hub's call while MyPC m_n15e4 holds (scenestategame.cpp:2828-2833,
    // :2847-2852, :2903-2907), set and cleared by OnResponseCube 0x20 / 0x21 (:10378-10393); the book still changes
    [Test]
    public void ACubeBuildHoldsTheBagsItemNotices() {
        var hold = new CubeNoticeHold();
        var book = new ItemBook { MaxStackOf = id => 100, Hold = hold };
        var seen = new List<string>();
        book.Added += i => seen.Add("add " + i.Uid);
        book.Updated += i => seen.Add("upd " + i.Uid);
        book.NotifiedNew += (uid, _) => seen.Add("new " + uid);
        var changed = new List<long>(); book.Changed += changed.Add;

        Assert.That(hold.Apply(CubeNoticeHold.ModeHold, ownPc: false), Is.False, "no local player: 0x20 does nothing");
        Assert.That(hold.Held, Is.False);
        Assert.That(hold.Apply(CubeNoticeHold.ModeHold, ownPc: true), Is.True, "0x20 closes the inventory dialog");
        book.Apply(new ItemMessage.Add(new EquipItem { Id = 20000001, Uid = 11, Amount = 1 }));
        book.Apply(new ItemMessage.Amount(11, 4));
        book.Apply(new ItemMessage.NotifyNew(11, 1, ""));
        Assert.That(seen, Is.Empty, "held: no hub event");
        Assert.That((book.Get(11)?.Amount, book.Get(11)?.IsNew, changed.Count), Is.EqualTo(((int?)4, (bool?)true, 3)), "the book still changes");

        Assert.That(hold.Apply(CubeNoticeHold.ModeRelease, ownPc: true), Is.False);
        book.Apply(new ItemMessage.Add(new EquipItem { Id = 20000001, Uid = 12, Amount = 1 }));
        book.Apply(new ItemMessage.Amount(11, 5));
        book.Apply(new ItemMessage.NotifyNew(11, 1, ""));
        Assert.That(seen, Is.EqualTo(new[] { "add 12", "upd 11", "new 11", "upd 11" }));

        hold.Apply(CubeNoticeHold.ModeHold, ownPc: true);
        hold.DropOwnPc();
        Assert.That(hold.Held, Is.False, "a new MyPC starts with m_n15e4 0");
    }
}
