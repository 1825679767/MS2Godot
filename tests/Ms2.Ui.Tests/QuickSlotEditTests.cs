using System.Xml.Linq;
using Maple2.PacketLib.Tools;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Items;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The quick slot edits FUN_14092f690 and SendKeyTableMode5 (unnamed/unit_14092f420_accountsessionstate.cpp:352, :481)
/// over hand-made skill and item rows.</summary>
public class QuickSlotEditTests
{
    static List<XElement> Levels(XElement e, string name, string attr) => e.Elements(name).ToList();

    const string Active = "<skill id=\"100\"><basic mainType=\"1\"/><level value=\"1\"/></skill>";
    const string Passive = "<skill id=\"300\"><basic mainType=\"6\"/><level value=\"1\"/></skill>";
    const string Ride = "<skill id=\"80000001\"><basic mainType=\"1\"/><level value=\"1\"/></skill>";

    static readonly Dictionary<int, ItemData> items = new()
    {
        [20000001] = ItemData.Load(20000001, XElement.Parse("<e><property type=\"2\" slotMax=\"100\"/></e>")),   // consumable
        [11000001] = ItemData.Load(11000001, XElement.Parse("<e><property type=\"1\" slotMax=\"1\"/></e>")),     // gear
        [29000001] = ItemData.Load(29000001, XElement.Parse("<e><property type=\"21\" slotMax=\"1\"/></e>")),    // lapenshard
        [20000002] = ItemData.Load(20000002, XElement.Parse("<e><property type=\"2\" slotMax=\"100\"/><skill skillID=\"100\"/></e>")),   // potion with a skill
        [30000010] = ItemData.Load(30000010, XElement.Parse("<e><property type=\"9\" slotMax=\"1\"/></e>")),     // ride
        [30000011] = ItemData.Load(30000011, XElement.Parse("<e><property type=\"9\" slotMax=\"1\"/><ucc mesh=\"m\"/></e>")),   // ugc ride
        [29000002] = ItemData.Load(29000002, XElement.Parse("<e><property type=\"21\" slotMax=\"1\"/><function name=\"Lapenshard\"/><skill skillID=\"100\"/></e>")),
    };

    static SlotWorld World(params EquipItem[] bag)
    {
        var doc = XDocument.Parse("<ms2>" + Active + Passive + Ride + "</ms2>");
        return new SlotWorld
        {
            Tables = new SkillTables(JobTable.Empty, new SkillDataTable(() => new[] { doc }, Levels)),
            ItemData = id => items.GetValueOrDefault(id), Inventory = bag,
        };
    }

    static byte[] Bytes(IOutPacket p)
    {
        var w = new ByteWriter();
        p.Write(w);
        return w.Buffer.AsSpan(0, w.Length).ToArray();
    }

    [Test]
    public void AKeyItemTheBagLacksFallsThroughAndAFoundOneGivesItsSkill()
    {
        // MyPC::vfunc_104 (mypc.cpp:1687-1701): FindItemByUid of the key's item uid; none found = the key's own skill (0 here),
        // a found item: CanUseItem, then HasFunction refuse, else the item data's skill
        var w = World(new EquipItem { Id = 20000002, Uid = 5 }, new EquipItem { Id = 29000002, Uid = 6 });
        Assert.That((QuickSlotEdit.KeyItemSkill(w, 0, out var r0), r0), Is.EqualTo((0, false)));
        Assert.That((QuickSlotEdit.KeyItemSkill(w, 99, out var r1), r1), Is.EqualTo((0, false)), "not in the bag: falls through");
        Assert.That((QuickSlotEdit.KeyItemSkill(w, 5, out var r2), r2), Is.EqualTo((100, false)));
        Assert.That((QuickSlotEdit.KeyItemSkill(w, 6, out var r3), r3), Is.EqualTo((0, true)), "HasFunction");
        w.CanUseItem = _ => false;
        Assert.That((QuickSlotEdit.KeyItemSkill(w, 5, out var r4), r4), Is.EqualTo((0, true)), "CanUseItem");
    }

    [Test]
    public void AnActiveSkillIsSentAsMode3WithThePageAndSlot()
    {
        var sent = new List<IOutPacket>();
        Assert.That(QuickSlotEdit.Add(World(), _ => false, sent.Add, _ => Assert.Fail("no notice"), 100, 0, 0, 1, 4), Is.True);
        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That(sent[0].Op, Is.EqualTo(Outbound.KeyTable));
        Assert.That((ushort)sent[0].Op, Is.EqualTo(0x3A));           // SendOp::KeyTable (commonfiles/opcodes.h:363)
        var w = new ByteWriter();
        w.WriteByte(3); w.WriteShort(1); w.WriteInt(100); w.WriteInt(0); w.WriteLong(0); w.WriteInt(4);
        Assert.That(Bytes(sent[0]), Is.EqualTo(w.Buffer.AsSpan(0, w.Length).ToArray()));
    }

    [Test]
    public void ABagRightClickAppendsAsMode4UnlessTheQuickSlotsAreFull()
    {
        // FUN_14092fac0 (:418): UIMainPlayerInfo::FUN_1419f29c0 (all 25 slots hold a skill) gives notice 0x9a6; then the
        // checks of FUN_14092f690; then KeyTable mode 4: page, skill, item, uid, -1 (the server picks the slot)
        var sent = new List<IOutPacket>();
        var notices = new List<int>();
        Assert.That(QuickSlotEdit.Append(World(), _ => false, sent.Add, notices.Add, true, 100, 20000002, 5, 1), Is.False);
        Assert.That((notices, sent.Count), Is.EqualTo((new[] { QuickSlotEdit.SlotsFullNotice }, 0)));
        Assert.That(QuickSlotEdit.Append(World(), _ => false, sent.Add, notices.Add, false, 300, 0, 0, 1), Is.False);
        Assert.That(notices.Last(), Is.EqualTo(QuickSlotEdit.PassiveNotice), "a passive skill, as FUN_14092f690");
        Assert.That(QuickSlotEdit.Append(World(), _ => false, sent.Add, notices.Add, false, 0, 11000001, 9, 1), Is.False, "gear is no quick slot item");
        Assert.That(QuickSlotEdit.Append(World(), _ => false, sent.Add, notices.Add, false, 100, 20000002, 5, 1), Is.True);
        var w = new ByteWriter();
        w.WriteByte(4); w.WriteShort(1); w.WriteInt(100); w.WriteInt(20000002); w.WriteLong(5); w.WriteInt(-1);
        Assert.That((sent.Count, sent[0].Op), Is.EqualTo((1, Outbound.KeyTable)));
        Assert.That(Bytes(sent[0]), Is.EqualTo(w.Buffer.AsSpan(0, w.Length).ToArray()));
        var held = World();
        held.SkillSetActive = true;
        Assert.That(QuickSlotEdit.Append(held, _ => false, sent.Add, notices.Add, false, 100, 20000002, 5, 1), Is.True);
        Assert.That(sent, Has.Count.EqualTo(1), "a skill set held: taken, not sent");
    }

    [Test]
    public void APassiveOrUnknownSkillIsRefused()
    {
        var sent = new List<IOutPacket>();
        var notices = new List<int>();
        Assert.That(QuickSlotEdit.Add(World(), _ => false, sent.Add, notices.Add, 300, 0, 0, 0, 0), Is.False);
        Assert.That(notices, Is.EqualTo(new[] { QuickSlotEdit.PassiveNotice }));
        Assert.That(QuickSlotEdit.Add(World(), _ => false, sent.Add, notices.Add, 999, 0, 0, 0, 0), Is.False);   // no row: no notice
        Assert.That(notices, Has.Count.EqualTo(1));
        Assert.That(sent, Is.Empty);
    }

    [Test]
    public void FeatureD3RefusesASkillWhoseItemIsALapenshard()
    {
        var sent = new List<IOutPacket>();
        var w = World(new EquipItem { Id = 29000001, Uid = 7 });
        Assert.That(QuickSlotEdit.Add(w, id => id == QuickSlotEdit.LapenshardFeature, sent.Add, null, 100, 29000001, 0, 0, 0), Is.False);
        Assert.That(QuickSlotEdit.Add(w, _ => false, sent.Add, null, 100, 29000001, 0, 0, 0), Is.True);   // feature off: taken
        Assert.That(sent, Has.Count.EqualTo(1));
    }

    [Test]
    public void AnItemMustBeQuickSlotUsable()
    {
        var sent = new List<IOutPacket>();
        var w = World(new EquipItem { Id = 20000001, Uid = 55 }, new EquipItem { Id = 11000001, Uid = 66 });
        Assert.That(QuickSlotEdit.Add(w, _ => false, sent.Add, null, 0, 20000001, 55, 0, 2), Is.True);
        Assert.That(QuickSlotEdit.Add(w, _ => false, sent.Add, null, 0, 11000001, 66, 0, 3), Is.False);
        Assert.That(QuickSlotEdit.Add(w, _ => false, sent.Add, null, 0, 12345, 0, 0, 3), Is.False);      // no data at all
        // no bag item of the uid: the item id's own data (FUN_14053f870)
        Assert.That(QuickSlotEdit.Add(w, _ => false, sent.Add, null, 0, 20000001, 99, 0, 5), Is.True);
        Assert.That(sent, Has.Count.EqualTo(2));
    }

    [Test]
    public void ASkillSetTakesTheEditWithoutASend()
    {
        var sent = new List<IOutPacket>();
        var w = World();
        w.SkillSetActive = true;
        Assert.That(QuickSlotEdit.Add(w, _ => false, sent.Add, null, 100, 0, 0, 0, 1), Is.True);
        Assert.That(QuickSlotEdit.Remove(w, sent.Add, 100, 0, 0, 0, 1), Is.True);
        Assert.That(sent, Is.Empty);
    }

    [Test]
    public void TheJobItemSlotsAndTheShownSlotMatchAreTheClients()
    {
        // CKeyTable::FUN_141432650 (keytable.cpp:2719) and HasSkillSlotMatch (:1755)
        Assert.That(new[] { 20000028, 20000982, 20000022, 20000692, 20000001 }.Select(QuickSlotEdit.JobItemSlot),
            Is.EqualTo(new[] { 8, 8, 9, 9, -1 }));
        var bar = new QuickSlotEntry[25];
        bar[24] = new QuickSlotEntry(100, 0, 0);
        bar[3] = new QuickSlotEntry(0, 20000001, 55);
        QuickSlotEntry Shown(int i) => bar[i];
        Assert.That(QuickSlotEdit.HasSlotMatch(Shown, 100, 0, 0, 25), Is.True);
        Assert.That(QuickSlotEdit.HasSlotMatch(Shown, 100, 0, 0, 24), Is.False, "slot 24 is the 25th walked");
        Assert.That(QuickSlotEdit.HasSlotMatch(Shown, 0, 0, 55, 8), Is.True, "slot 3 is the 8th walked");
        Assert.That(QuickSlotEdit.HasSlotMatch(Shown, 0, 0, 55, 7), Is.False);
        Assert.That(QuickSlotEdit.HasSlotMatch(Shown, 0, 0, 0, 25), Is.False, "0 matches nothing");
        Assert.That(QuickSlotEdit.HasSlotMatch(Shown, 0, 20000001, 0, 99), Is.True, "the count stops at 25");
    }

    [Test]
    public void RemoveSendsMode5UnlessTheSlotIsEmpty()
    {
        var sent = new List<IOutPacket>();
        Assert.That(QuickSlotEdit.Remove(World(), sent.Add, 0, 0, 0, 2, 6), Is.False);
        Assert.That(QuickSlotEdit.Remove(World(), sent.Add, 100, 20000001, 55, 2, 6), Is.True);
        Assert.That(sent, Has.Count.EqualTo(1));
        var w = new ByteWriter();
        w.WriteByte(5); w.WriteShort(2); w.WriteInt(100); w.WriteLong(55);         // no item id, no slot index
        Assert.That(Bytes(sent[0]), Is.EqualTo(w.Buffer.AsSpan(0, w.Length).ToArray()));
    }
    [Test]
    public void ABagItemDroppedOnASlotIsSentWithTheItemsSkill()
    {
        // SkillSlot::vfunc_18 (skillslot.cpp:561-604) from an InvenSlot: FindItemByUid, FUN_14053e460, FUN_141769320's skill
        var sent = new List<IOutPacket>();
        var boxes = new List<int>();
        var w = World(new EquipItem { Id = 20000001, Uid = 55 }, new EquipItem { Id = 20000002, Uid = 56 }, new EquipItem { Id = 11000001, Uid = 66 },
            new EquipItem { Id = 30000010, Uid = 70 }, new EquipItem { Id = 30000011, Uid = 71 }, new EquipItem { Id = 30000011, Uid = 72, Ugc = new UgcLook { Uid = 9 } });
        QuickSlotEntry? Drop(long uid, int slot) => QuickSlotEdit.AddFromInventory(w, _ => false, sent.Add, null, boxes.Add, uid, 1, slot);

        Assert.That(Drop(55, 2), Is.EqualTo(new QuickSlotEntry(0, 20000001, 55)), "a potion without a skill: the item");
        Assert.That(Drop(56, 3), Is.EqualTo(new QuickSlotEntry(100, 20000002, 56)), "a potion with a skill: both");
        Assert.That(Drop(66, 4), Is.Null, "gear is not quick slot usable");
        Assert.That(Drop(99, 4), Is.Null, "no bag item of the uid");
        Assert.That(Drop(70, 5), Is.EqualTo(new QuickSlotEntry(w.SummonRideSkill, 30000010, 70)), "a ride item: SummonRideSkillID");
        Assert.That(Drop(71, 6), Is.Null, "a UGC ride without a UGC id");
        Assert.That(boxes, Is.EqualTo(new[] { QuickSlotEdit.RideUgcNotice }));
        Assert.That(Drop(72, 6), Is.EqualTo(new QuickSlotEntry(w.SummonRideSkill, 30000011, 72)));
        Assert.That(sent, Is.EqualTo(new IOutPacket[]
        {
            new KeyTableSetQuickSlotRequest(1, 0, 20000001, 55, 2), new KeyTableSetQuickSlotRequest(1, 100, 20000002, 56, 3),
            new KeyTableSetQuickSlotRequest(1, 80000001, 30000010, 70, 5), new KeyTableSetQuickSlotRequest(1, 80000001, 30000011, 72, 6),
        }));
    }

    [Test]
    public void ABagLapenshardGoesOnAsItsSkillOnceEquipped()
    {
        var sent = new List<IOutPacket>();
        var w = World(new EquipItem { Id = 29000002, Uid = 80 });
        w.HasPc = true;
        Assert.That(w.ItemData(29000002).IsQuickSlotUsable, Is.True);
        QuickSlotEntry? Drop() => QuickSlotEdit.AddFromInventory(w, _ => false, sent.Add, null, null, 80, 0, 1);
        w.LapenshardEquipMask = _ => 1;
        Assert.That(Drop(), Is.Null, "not equipped (MyPC::FUN_14152f860)");
        w.LapenshardEquipped = id => id == 29000002;
        w.LapenshardEquipMask = _ => 2;
        Assert.That(Drop(), Is.Null, "equip mask not 1");
        w.LapenshardEquipMask = _ => 1;
        Assert.That(Drop(), Is.EqualTo(new QuickSlotEntry(100, 0, 0)));
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new KeyTableSetQuickSlotRequest(0, 100, 0, 0, 1) }));
    }

    [Test]
    public void AKeylessClickRefusesAChargingSkill()
    {
        // FUN_14092f4e0 (unit_14092f420_accountsessionstate.cpp:327): the level data's skill with SkillData +0xad
        // (m_blockA4.m_bChargingSkill) set refuses the click; a learnt skill without it goes to the cast request
        var doc = XDocument.Parse("<ms2>" + Active + "<skill id=\"101\"><basic mainType=\"1\"><combo chargingSkill=\"1\"/></basic><level value=\"1\"/></skill></ms2>");
        var t = new SkillTables(JobTable.Empty, new SkillDataTable(() => new[] { doc }, Levels));
        var w = new SlotWorld { Tables = t, Jobs = new JobSystem(t), Inventory = Array.Empty<EquipItem>() };
        Assert.That(w.Jobs.IsLearned(101), Is.True);
        var jobs = new List<uint>();
        bool Use(uint id) => QuickSlotEdit.UseSkillById(w, id, null, null, _ => true, _ => { jobs.Add(id); return true; });
        Assert.That((Use(100), Use(101), Use(999)), Is.EqualTo((true, false, false)));
        Assert.That(jobs, Is.EqualTo(new uint[] { 100 }), "only the learnt skill without the charging flag reaches the job cast");
    }
}
