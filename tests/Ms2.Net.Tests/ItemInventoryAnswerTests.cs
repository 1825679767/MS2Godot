using Maple2.PacketLib.Tools;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// The bag requests and answers of RequestItemInventory / ItemInventory on both profiles: the GMS2 sort and expand commands
/// (upstream ItemInventoryHandler Sort = 10, Expand = 11), the GMS2 tab numbers, OnItemInventory's mode 0xd answers
/// (scenestategame.cpp:2973) and the expand events (modes 0xa and 0xc).
/// </summary>
public class ItemInventoryAnswerTests {
    static byte[] Bytes(IOutPacket p, ProtocolProfile profile) {
        var w = new ByteWriter();
        if (p is IProfileOutPacket pp) pp.Write(w, profile); else p.Write(w);
        return w.ToArray();
    }

    [Test]
    public void SortIsMode8OnKmsAndMode10WithTheWireTabOnGms2() {
        Assert.That(Bytes(new ItemInventorySortRequest(3, true), ProtocolProfile.Kms2525), Is.EqualTo(new byte[] { 8, 3, 1 }));
        // the recorded GMS2 sort: 0a 00 00
        Assert.That(Bytes(new ItemInventorySortRequest(0, false), ProtocolProfile.Gms2), Is.EqualTo(new byte[] { 10, 0, 0 }));
        // client tab 10 (consumable) is the wire's 11; client 13 (lapenshard) is 15
        Assert.That(Bytes(new ItemInventorySortRequest(10, false), ProtocolProfile.Gms2), Is.EqualTo(new byte[] { 10, 11, 0 }));
        Assert.That(Bytes(new ItemInventorySortRequest(13, true), ProtocolProfile.Gms2), Is.EqualTo(new byte[] { 10, 15, 1 }));
    }

    [Test]
    public void ExpandIsMode9OnKmsAndMode11WithTheWireTabOnGms2() {
        Assert.That(Bytes(new ItemInventoryExpandRequest(9), ProtocolProfile.Kms2525), Is.EqualTo(new byte[] { 9, 9 }));
        Assert.That(Bytes(new ItemInventoryExpandRequest(9), ProtocolProfile.Gms2), Is.EqualTo(new byte[] { 11, 10 }));
        Assert.That(Bytes(new ItemInventoryExpandRequest(2), ProtocolProfile.Gms2), Is.EqualTo(new byte[] { 11, 2 }));
    }

    [Test]
    public void DropAndDestroyAreTheSameOnBothProfiles() {
        foreach (var pr in new[] { ProtocolProfile.Kms2525, ProtocolProfile.Gms2 }) {
            Assert.That(Bytes(new ItemInventoryDropRequest(0x0102030405060708L, 5), pr), Is.EqualTo(Convert.FromHexString("04080706050403020105000000")));
            Assert.That(Bytes(new ItemInventoryDestroyRequest(0x0102030405060708L), pr), Is.EqualTo(Convert.FromHexString("050807060504030201")));
        }
    }

    /// <summary>The GMS2 wire numbers 0-16: survival (14) is the book's tab 15; pet equipment (8) has no client tab.</summary>
    [Test]
    public void Gms2TabsSkipWire8AndKeepSurvivalAsTab15() {
        var wire = Enumerable.Range(0, ItemBook.InstrumentTab).Select(Gms2InventoryTab.ToWire).ToArray();
        Assert.That(wire, Is.EqualTo(new[] { 0, 1, 2, 3, 4, 5, 6, 7, 9, 10, 11, 12, 13, 15, 16, 14 }));
        for (int t = 0; t < ItemBook.InstrumentTab; t++) {
            Assert.That(Gms2InventoryTab.FromWire(Gms2InventoryTab.ToWire(t)), Is.EqualTo(t));
            Assert.That(Gms2InventoryTab.FromWire(Gms2InventoryTab.ToWire(t), true), Is.EqualTo(t), "the extended dialect keeps the stock tabs");
        }
        Assert.That(Gms2InventoryTab.FromWire(14), Is.EqualTo(ItemBook.SurvivalTab));
        foreach (int w in new[] { 8, 17, 18, 19, -1 }) Assert.That(Gms2InventoryTab.FromWire(w), Is.EqualTo(-1));
    }

    /// <summary>The extended dialect's instrument and score tabs: wire 17 and 18 are the book's last two tabs; the stock dialect has
    /// no client tab for either (FromWire -1, as before).</summary>
    [Test]
    public void TheExtendedDialectsWire17And18AreTheInstrumentAndScoreTabs() {
        Assert.That(ItemBook.Tabs, Is.EqualTo(18));
        Assert.That((ItemBook.InstrumentTab, ItemBook.ScoreTab), Is.EqualTo((16, 17)));
        Assert.That(Gms2InventoryTab.ToWire(ItemBook.InstrumentTab), Is.EqualTo(17));
        Assert.That(Gms2InventoryTab.ToWire(ItemBook.ScoreTab), Is.EqualTo(18));
        Assert.That(Gms2InventoryTab.FromWire(17, true), Is.EqualTo(ItemBook.InstrumentTab));
        Assert.That(Gms2InventoryTab.FromWire(18, true), Is.EqualTo(ItemBook.ScoreTab));
        foreach (int w in new[] { 8, 19, -1 }) Assert.That(Gms2InventoryTab.FromWire(w, true), Is.EqualTo(-1));
    }

    static ItemMessage Read(byte[] body, ProtocolProfile profile) => ItemMessage.Read(new ByteReader(body), _ => null, profile);

    /// <summary>LoadTab (10), Reset (13) and ExpandCount (14) of wire 17 and 18: the extended profile names the instrument and score tabs,
    /// the stock GMS2 profile no tab (the same bytes).</summary>
    [Test]
    public void LoadTabResetAndExpandCountOfWire17And18FollowTheDialect() {
        foreach (var (wire, tab) in new[] { (17, ItemBook.InstrumentTab), (18, ItemBook.ScoreTab) }) {
            var w = new ByteWriter(); w.WriteByte(13); w.WriteInt(wire);
            var reset = w.ToArray();
            w = new ByteWriter(); w.WriteByte(14); w.WriteByte((byte) wire); w.WriteInt(6);
            var expand = w.ToArray();
            w = new ByteWriter(); w.WriteByte(10); w.WriteInt(wire); w.WriteShort(0);
            var load = w.ToArray();
            Assert.That(Read(reset, ProtocolProfile.Gms2Extended), Is.EqualTo(new ItemMessage.Reset(tab)));
            Assert.That(Read(expand, ProtocolProfile.Gms2Extended), Is.EqualTo(new ItemMessage.ExpandCount(tab, 6)));
            Assert.That(Read(load, ProtocolProfile.Gms2Extended), Is.TypeOf<ItemMessage.LoadTab>().And.Property("Tab").EqualTo(tab));
            Assert.That(Read(reset, ProtocolProfile.Gms2), Is.EqualTo(new ItemMessage.Reset(-1)));
            Assert.That(Read(expand, ProtocolProfile.Gms2), Is.EqualTo(new ItemMessage.ExpandCount(-1, 6)));
            Assert.That(Read(load, ProtocolProfile.Gms2), Is.TypeOf<ItemMessage.LoadTab>().And.Property("Tab").EqualTo(-1));
        }
    }

    /// <summary>An instrument item kept in the book: the extended ExpandCount of wire 17 opens slots there, its Reset empties only that tab.</summary>
    [Test]
    public void AnInstrumentItemSitsInItsTabAndAnExtendedResetEmptiesIt() {
        var book = new ItemBook { TabOf = id => id == 34000001 ? ItemBook.InstrumentTab : 7, BaseSlots = tab => BagSlots.Base(tab, true, _ => null) };
        Assert.That(book.TryAdd(new EquipItem { Id = 34000001, Uid = 1, InventorySlot = 47 }), Is.EqualTo(0));
        Assert.That(book.TryAdd(new EquipItem { Id = 34000001, Uid = 2, InventorySlot = 48 }), Is.EqualTo(29), "48 slots without the row");
        book.Apply(new ItemMessage.Add(new EquipItem { Id = 20210002, Uid = 3, InventorySlot = 0 }));
        var w = new ByteWriter(); w.WriteByte(13); w.WriteInt(17);
        book.Apply(Read(w.ToArray(), ProtocolProfile.Gms2Extended));
        Assert.That(book.All.Select(i => i.Uid), Is.EquivalentTo(new long[] { 3 }));
    }

    static ItemBook SurvivalBook() {
        // 30001102 a survival item (tab 15), 30001200 an item of no client tab (-1), 20210002 a misc item (7)
        var book = new ItemBook { TabOf = id => id switch { 30001102 => ItemBook.SurvivalTab, 30001200 => -1, _ => 7 },
            BaseSlots = tab => BagSlots.Base(tab, true, _ => null) };
        book.Apply(new ItemMessage.Add(new EquipItem { Id = 30001102, Uid = 1, InventorySlot = 0 }));
        book.Apply(new ItemMessage.Add(new EquipItem { Id = 30001200, Uid = 2, InventorySlot = 0 }));
        book.Apply(new ItemMessage.Add(new EquipItem { Id = 20210002, Uid = 3, InventorySlot = 0 }));
        return book;
    }

    static ItemMessage Gms2Reset(int wire) {
        var w = new ByteWriter(); w.WriteByte(13); w.WriteInt(wire);
        return ItemMessage.Read(new ByteReader(w.ToArray()), _ => null, ProtocolProfile.Gms2);
    }

    /// <summary>The GMS2 Reset of wire 8 (a category no item reaches) leaves the survival items and the tab-less ones; RemoveItemsInCategory's
    /// GetItemsInCategory (inventory.cpp:987) finds nothing outside the categories.</summary>
    [Test]
    public void AGms2ResetOfWire8KeepsTheSurvivalItems() {
        var book = SurvivalBook();
        Assert.That(book.All.Select(i => i.Uid), Is.EquivalentTo(new long[] { 1, 2, 3 }));
        book.Apply(Gms2Reset(8));
        Assert.That(book.All.Select(i => i.Uid), Is.EquivalentTo(new long[] { 1, 2, 3 }));
        book.Apply(Gms2Reset(14));
        Assert.That(book.All.Select(i => i.Uid), Is.EquivalentTo(new long[] { 2, 3 }), "wire 14 empties the survival tab");
    }

    /// <summary>A KMS2 Reset or ExpandCount of a number outside the client's 15 categories names no tab (the book's 15 is GMS2's).</summary>
    [Test]
    public void AKmsTabOutsideTheCategoriesNamesNoTab() {
        var w = new ByteWriter(); w.WriteByte(11); w.WriteInt(15);
        Assert.That(ItemMessage.Read(new ByteReader(w.ToArray()), _ => null, ProtocolProfile.Kms2525), Is.EqualTo(new ItemMessage.Reset(-1)));
        w = new ByteWriter(); w.WriteByte(12); w.WriteByte(15); w.WriteInt(3);
        Assert.That(ItemMessage.Read(new ByteReader(w.ToArray()), _ => null, ProtocolProfile.Kms2525), Is.EqualTo(new ItemMessage.ExpandCount(-1, 3)));
        var book = SurvivalBook();
        book.Apply(new ItemMessage.Reset(-1));
        Assert.That(book.All.Select(i => i.Uid), Is.EquivalentTo(new long[] { 1, 2, 3 }));
    }

    /// <summary>The survival tab's slot count: the GMS2 switch @0x140333bb0 reads bagSlotTabSurvivalCount, else 48.</summary>
    [Test]
    public void TheSurvivalTabHas48SlotsWithoutItsConstant() {
        Assert.That(BagSlots.Keys[ItemBook.SurvivalTab], Is.EqualTo("bagSlotTabSurvivalCount"));
        Assert.That(BagSlots.Base(ItemBook.SurvivalTab, true, _ => null), Is.EqualTo(48));
        Assert.That(BagSlots.Base(ItemBook.SurvivalTab, true, k => k == "bagSlotTabSurvivalCount" ? new[] { 24, 36 } : null), Is.EqualTo(24));
    }

    /// <summary>The extended dialect's tabs read bagSlotTabInstrumentCount and bagSlotTabScoreCount, else 48.</summary>
    [Test]
    public void TheInstrumentAndScoreTabsReadTheirOwnSlotConstants() {
        Assert.That(BagSlots.Keys[ItemBook.InstrumentTab], Is.EqualTo("bagSlotTabInstrumentCount"));
        Assert.That(BagSlots.Keys[ItemBook.ScoreTab], Is.EqualTo("bagSlotTabScoreCount"));
        Assert.That(BagSlots.Keys, Has.Length.EqualTo(ItemBook.Tabs));
        Assert.That(BagSlots.Base(ItemBook.ScoreTab, true, _ => null), Is.EqualTo(48));
        Assert.That(BagSlots.Max(ItemBook.InstrumentTab, true, k => k == "bagSlotTabInstrumentCount" ? new[] { 48, 60 } : null), Is.EqualTo(60));
    }

    [Test]
    public void Gms2ResetAndExpandCountNameTheClientTab() {
        var w = new ByteWriter(); w.WriteByte(13); w.WriteInt(11);
        Assert.That(ItemMessage.Read(new ByteReader(w.ToArray()), _ => null, ProtocolProfile.Gms2), Is.EqualTo(new ItemMessage.Reset(10)));
        w = new ByteWriter(); w.WriteByte(14); w.WriteByte(16); w.WriteInt(12);
        Assert.That(ItemMessage.Read(new ByteReader(w.ToArray()), _ => null, ProtocolProfile.Gms2), Is.EqualTo(new ItemMessage.ExpandCount(14, 12)));
        w = new ByteWriter(); w.WriteByte(14); w.WriteByte(8); w.WriteInt(12);
        Assert.That(ItemMessage.Read(new ByteReader(w.ToArray()), _ => null, ProtocolProfile.Gms2), Is.EqualTo(new ItemMessage.ExpandCount(-1, 12)));
        // KMS keeps the number as it is
        w = new ByteWriter(); w.WriteByte(12); w.WriteByte(11); w.WriteInt(12);
        Assert.That(ItemMessage.Read(new ByteReader(w.ToArray()), _ => null, ProtocolProfile.Kms2525), Is.EqualTo(new ItemMessage.ExpandCount(11, 12)));
    }

    [Test]
    public void AGms2ResetEmptiesTheClientTabNotTheWireNumber() {
        var book = new ItemBook { TabOf = id => id / 1000 };
        book.Apply(new ItemMessage.Add(new EquipItem { Id = 10001, Uid = 1, InventorySlot = 0 }));
        book.Apply(new ItemMessage.Add(new EquipItem { Id = 11001, Uid = 2, InventorySlot = 0 }));
        var w = new ByteWriter(); w.WriteByte(13); w.WriteInt(11);
        book.Apply(ItemMessage.Read(new ByteReader(w.ToArray()), _ => null, ProtocolProfile.Gms2));
        Assert.That(book.All.Select(i => i.Uid), Is.EqualTo(new long[] { 2 }));
    }

    [Test]
    public void ExpandModesRaiseTheirEvents() {
        var book = new ItemBook();
        int done = 0; var set = new List<int>();
        book.ExpandCompleted += () => done++;
        book.ExtraSlotsSet += set.Add;
        book.Apply(new ItemMessage.ExpandComplete());
        book.Apply(new ItemMessage.ExpandCount(2, 6));
        Assert.That(done, Is.EqualTo(1));
        Assert.That(set, Is.EqualTo(new[] { 2 }));
        Assert.That(book.ExtraSlots[2], Is.EqualTo(6));
    }

    [Test]
    public void ErrorCodesAnswerAsTheClientSwitch() {
        Assert.That(ItemInventoryAnswer.ExpandDone, Is.EqualTo(new ItemInventoryAnswer(ItemAnswerKind.Box, 0x2a2)));
        Assert.That(ItemInventoryAnswer.Error(0xc, 0, 0), Is.EqualTo(new ItemInventoryAnswer(ItemAnswerKind.Box, 0xeb)));
        Assert.That(ItemInventoryAnswer.Error(0xd, 0, 0), Is.EqualTo(new ItemInventoryAnswer(ItemAnswerKind.Notice, 0x43, Sound: "system_notice_error_warningBag")));
        Assert.That(ItemInventoryAnswer.Error(0x1f, 0, 0).StringId, Is.EqualTo(0x72));
        Assert.That(ItemInventoryAnswer.Error(0x22, 0, 0).Kind, Is.EqualTo(ItemAnswerKind.Service));
        Assert.That(ItemInventoryAnswer.Error(0x23, 0, 0).StringId, Is.EqualTo(0xfd));
        Assert.That(ItemInventoryAnswer.Error(0x24, 0, 0).StringId, Is.EqualTo(0xfe));
        Assert.That(ItemInventoryAnswer.Error(0x25, 0, 0), Is.EqualTo(new ItemInventoryAnswer(ItemAnswerKind.BoxKey, 0, "s_item_err_Invalid_slot_codi")));
        Assert.That(ItemInventoryAnswer.Error(0x26, 0, 0), Is.EqualTo(new ItemInventoryAnswer(ItemAnswerKind.BoxKey, 0, "s_item_err_not_active_tab")));
        Assert.That(ItemInventoryAnswer.Error(0x28, 20000001, 3), Is.EqualTo(new ItemInventoryAnswer(ItemAnswerKind.BoxItem, 0x941, ItemId: 20000001, Number: 3)));
        Assert.That(ItemInventoryAnswer.Error(0x29, 20000001, 3), Is.EqualTo(new ItemInventoryAnswer(ItemAnswerKind.NoticeItem, 0x942, ItemId: 20000001, Number: 3)));
        Assert.That(ItemInventoryAnswer.Error(0x2a, 0, 0).StringId, Is.EqualTo(0xd7));
        Assert.That(ItemInventoryAnswer.Error(17, 0, 0), Is.EqualTo(new ItemInventoryAnswer(ItemAnswerKind.BoxCode, 0xcd, Number: 17)));
    }

    [Test]
    public void ItemScriptReadsOnlyMode4sItemId() {
        var w = new ByteWriter(); w.WriteByte(4); w.WriteInt(20300001);
        var r = new ByteReader(w.ToArray());
        Assert.That((ItemScriptCoupon.TryRead(r, out int id), id, r.Available), Is.EqualTo((true, 20300001, 0)));
        w = new ByteWriter(); w.WriteByte(5); w.WriteInt(1); w.WriteInt(2);
        Assert.That(ItemScriptCoupon.TryRead(new ByteReader(w.ToArray()), out _), Is.False, "the gacha mode is not this handler's");
        Assert.That((ProtocolProfile.Kms2525.Number(Inbound.ItemScript), ProtocolProfile.Gms2.Number(Inbound.ItemScript)), Is.EqualTo(((ushort) 0xF5, (ushort) 0xF7)));
    }
}
