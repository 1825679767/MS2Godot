using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Items;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

[TestFixture]
public sealed class QuickSlotEditPortTests
{
    static List<XElement> Levels(XElement e, string name, string attr) => e.Elements(name).ToList();

    static KeyTable MakeKeyTable() => new(new Dictionary<string, string>
    {
        ["2"] = "1", ["3"] = "2", ["16"] = "Q",
        ["500001"] = "QuickSlot1", ["500002"] = "QuickSlot2", ["400001"] = "Inventory",
    });

    static SlotWorld MakeWorld(string skillsXml, Dictionary<int, ItemData> itemMap, params EquipItem[] bag)
    {
        var doc = XDocument.Parse("<ms2>" + skillsXml + "</ms2>");
        return new SlotWorld
        {
            Tables = new SkillTables(JobTable.Empty, new SkillDataTable(() => new[] { doc }, Levels)),
            ItemData = id => itemMap.GetValueOrDefault(id),
            Inventory = bag,
        };
    }

    [Test]
    public void RebuildActionKeyMaps_IndexesNonZeroCodesByActionAndSlot()
    {
        var kt = MakeKeyTable();
        int rebuilt = 0;
        kt.ActionKeyMapsRebuilt += () => rebuilt++;

        Assert.That(kt.SetBinding(2, 1, 500001, 0, 0), Is.True);
        Assert.That(kt.SetBinding(3, 2, 400001, 7, 1), Is.True);
        Assert.That(rebuilt, Is.EqualTo(2));

        Assert.That(kt.FindKeyByActionAndPriority(500001, 0), Is.EqualTo(2));
        Assert.That(kt.KeysOfAction(400001).ToArray(), Is.EqualTo(new[] { 3 }));
        Assert.That(kt.KeysOfSlot(7), Is.EqualTo(new[] { 3 }));

        kt.ClearAllBindings();
        Assert.That(kt.KeysOfAction(500001), Is.Empty);
        Assert.That(kt.KeysOfSlot(7), Is.Empty);
        Assert.That(rebuilt, Is.EqualTo(3));

        kt.RebuildActionKeyMaps();
        Assert.That(rebuilt, Is.EqualTo(4));
    }

    [Test]
    public void PutBackJobItem_CallsRebuildActionKeyMapsBetweenPutAndSend()
    {
        var order = new List<string>();
        var sent = new List<IOutPacket>();
        var items = new Dictionary<int, ItemData>
        {
            [20000028] = ItemData.Load(20000028, XElement.Parse("<e><property type=\"2\" slotMax=\"100\"/><skill skillID=\"100001\"/></e>")),
        };
        var w = MakeWorld(
            "<skill id=\"100001\"><basic mainType=\"1\"/><level value=\"1\"/></skill>",
            items,
            new EquipItem { Id = 20000028, Uid = 9001, InventorySlot = 0 });
        w.TabOf = _ => 10;

        bool ok = QuickSlotEdit.PutBackJobItem(
            w,
            feature: _ => false,
            send: p => { order.Add("send"); sent.Add(p); },
            notice: _ => { },
            shown: _ => default,
            put: (_, _) => order.Add("put"),
            page: 0,
            slot: 8,
            rebuildActionKeyMaps: () => order.Add("rebuild"));

        Assert.That(ok, Is.True);
        Assert.That(order, Is.EqualTo(new[] { "put", "rebuild", "send" }));
        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That(sent[0], Is.TypeOf<KeyTableSetQuickSlotRequest>());
    }

    /// <summary>
    /// FUN_14092f4e0 (unit_14092f420_accountsessionstate.cpp:314-335): FUN_140a62d30's item use first, and every 0 of it (the
    /// guide limit, another item kind, a refused or unused record) falls through to the learnt job skill; an item use that went
    /// ends it.
    /// </summary>
    [Test]
    public void UseSkillById_FallsThroughToTheJobSkillOnEveryItemZero()
    {
        const uint skillId = 200001;
        var items = new Dictionary<int, ItemData>
        {
            [30000001] = ItemData.Load(30000001, XElement.Parse("<e><property type=\"2\" slotMax=\"100\"/><skill skillID=\"200001\"/></e>")),
            [30000002] = ItemData.Load(30000002, XElement.Parse("<e><property type=\"1\" slotMax=\"1\"/><skill skillID=\"200001\"/></e>")),
        };
        const string skill = "<skill id=\"200001\"><basic mainType=\"1\"/><level value=\"1\"><motion sequenceName=\"seq_a\"/></level></skill>";
        var w = MakeWorld(skill, items, new EquipItem { Id = 30000001, Uid = 77777 });
        w.Jobs = new JobSystem(w.Tables);
        var calls = new List<string>();
        int notice = 0;
        bool Run(bool restricted, bool itemGoes, bool jobGoes) => QuickSlotEdit.UseSkillById(w, skillId,
            () => restricted, n => { notice = n; calls.Add("notice"); },
            i => { calls.Add($"item {i.Uid}"); return itemGoes; },
            remap => { calls.Add($"job {remap}"); return jobGoes; });

        // the item use gives 0 (a refused record or vfunc_102's 0): the job skill with its row's sequence flag
        Assert.That(Run(false, false, true), Is.True);
        Assert.That(calls, Is.EqualTo(new[] { "item 77777", "job True" }));

        // the item use went: no job skill
        calls.Clear();
        Assert.That(Run(false, true, true), Is.True);
        Assert.That(calls, Is.EqualTo(new[] { "item 77777" }));

        // the guide limit: notice 2184, no item use, then the job skill (inventory.cpp:1315 returns 0)
        calls.Clear();
        Assert.That(Run(true, true, true), Is.True);
        Assert.That(calls, Is.EqualTo(new[] { "notice", "job True" }));
        Assert.That(notice, Is.EqualTo(QuickSlotEdit.ItemRestrictedNotice));

        // an item that is no consumable, skill or ride item: no item use, the job skill
        var other = MakeWorld(skill, items, new EquipItem { Id = 30000002, Uid = 88888 });
        other.Jobs = new JobSystem(other.Tables);
        calls.Clear();
        Assert.That(QuickSlotEdit.UseSkillById(other, skillId, () => false, _ => calls.Add("notice"),
            i => { calls.Add("item"); return true; }, remap => { calls.Add("job"); return true; }), Is.True);
        Assert.That(calls, Is.EqualTo(new[] { "job" }));

        // no job book: the item's 0 is the result
        w.Jobs = null;
        calls.Clear();
        Assert.That(Run(false, false, true), Is.False);
        Assert.That(calls, Is.EqualTo(new[] { "item 77777" }));
    }

    [Test]
    public void ResolveSlotSkill_UsesItemSkillPathBeforeJobSkillAndChecksRestriction()
    {
        const uint skillId = 200001;
        var items = new Dictionary<int, ItemData>
        {
            [30000001] = ItemData.Load(30000001, XElement.Parse("<e><property type=\"2\" slotMax=\"100\"/><skill skillID=\"200001\"/></e>")),
            [30000002] = ItemData.Load(30000002, XElement.Parse("<e><property type=\"1\" slotMax=\"1\"/><skill skillID=\"200001\"/></e>")),
        };
        var w = MakeWorld(
            "<skill id=\"200001\"><basic mainType=\"1\"/><level value=\"1\"><motion sequenceName=\"seq_a\"/></level></skill>",
            items,
            new EquipItem { Id = 30000001, Uid = 77777 });

        // Guide restriction 8 blocks the item skill and raises notice 2184 (inventory.cpp:1315)
        int noticed = 0;
        var blocked = QuickSlotEdit.ResolveSlotSkill(w, skillId, itemRestricted: () => true, restrictedNotice: n => noticed = n);
        Assert.That(blocked.Kind, Is.EqualTo(QuickSlotEdit.SlotUseKind.Restricted));
        Assert.That(noticed, Is.EqualTo(QuickSlotEdit.ItemRestrictedNotice));

        // Unrestricted resolves to ItemSkill with the bag item's UID and HasSequenceName (inventory.cpp:1316-1326)
        var itemOutcome = QuickSlotEdit.ResolveSlotSkill(w, skillId);
        Assert.That(itemOutcome.Kind, Is.EqualTo(QuickSlotEdit.SlotUseKind.ItemSkill));
        Assert.That(itemOutcome.SkillId, Is.EqualTo(skillId));
        Assert.That(itemOutcome.ItemUid, Is.EqualTo(77777));
        Assert.That(itemOutcome.HasSequence, Is.True);
        Assert.That(QuickSlotEdit.UseSkill(w, skillId), Is.True);

        // Non-consumable/non-skill/non-ride item does not use item path
        w.Inventory = new[] { new EquipItem { Id = 30000002, Uid = 88888 } };
        var none = QuickSlotEdit.ResolveSlotSkill(w, skillId);
        Assert.That(none.Kind, Is.EqualTo(QuickSlotEdit.SlotUseKind.None));
    }
}
