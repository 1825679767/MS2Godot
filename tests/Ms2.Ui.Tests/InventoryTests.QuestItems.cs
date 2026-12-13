using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class InventoryTests
{
    /// <summary>Every item of the data with the function (the sweep's id list); empty when the data has none.</summary>
    static List<int> ItemsOfFunction(string function)
    {
        var packs = Packs();
        var table = new ItemDataTable(packs);
        return ItemFunctionSweepTests.ItemIds(packs).Where(id => table.Get(id) is { HasFunction: true } d && d.FunctionName == function).ToList();
    }

    /// <summary>The quest inputs of the QuestStart / QuestScroll handlers, set by the test.</summary>
    sealed class QuestFake
    {
        public bool? Accept = true;
        public HashSet<int> Records = new(), Active = new(), Startable = new();
        public void Wire(InventoryController c)
        {
            c.CanAcceptQuest = _ => Accept;
            c.HasQuestRecord = Records.Contains;
            c.IsQuestActive = Active.Contains;
            c.CanStartQuest = Startable.Contains;
            c.QuestName = id => $"quest{id}";
        }
    }

    [Test]
    [GameData]
    public void EveryQuestStartItemChecksLevelAcceptAndRepeatThenAsksWithItsQuest()
    {
        // QuestStart @0x140d25eb0: arg 0 quest, arg 1 level (0: 10); boxes s_quest_start_err_level / _invalid / _completed (type 0),
        // else a type 2 box (title s_quest_start_title, s_quest_start_msg of the quest name) with the use_function_item tag
        var ids = ItemsOfFunction("QuestStart");
        if (ids.Count == 0) Assert.Ignore("the data has no QuestStart item");
        foreach (int id in ids)
        {
            var (c, model, item, sent, boxes, raised) = UseSetup("QuestStart", id);
            int quest = item.Data.FunctionArgInt(0, 0);
            int level = (ushort)item.Data.FunctionArgInt(1, 0) is var l && l != 0 ? l : 10;
            var fake = new QuestFake();
            fake.Wire(c);
            var record = new PcInfo { Level = (ushort)(level - 1), JobGroup = 10, Equips = Array.Empty<EquipItem>() };
            c.Wearer = () => record;
            string what = $"item {id} quest {quest} level {level}";
            Assert.That(c.UseItem(item, true), Is.False, what);
            Assert.That((boxes.Single().Type, boxes.Single().Msg), Is.EqualTo((0, model.Tables.Common("s_quest_start_err_level"))), $"{what}: under the level");
            record.Level = (ushort)level;
            fake.Accept = false;
            c.UseItem(item, true);
            Assert.That(boxes.Last().Msg, Is.EqualTo(model.Tables.Common("s_quest_start_err_invalid")), $"{what}: not acceptable");
            fake.Accept = true; fake.Records.Add(quest);
            c.UseItem(item, true);
            Assert.That(boxes.Last().Msg, Is.EqualTo(model.Tables.Common("s_quest_start_err_completed")), $"{what}: a record that cannot start");
            fake.Startable.Add(quest);
            Assert.That(c.UseItem(item, true), Is.True, what);
            var box = boxes.Last();
            Assert.That((boxes.Count, box.Type, box.Title, box.Msg, box.Extra, box.ItemUid, box.EnterAllowed, sent.Count, raised.Count),
                Is.EqualTo((4, 2, model.Tables.Common("s_quest_start_title"),
                            ClientFormat.Format(model.Tables.Common("s_quest_start_msg"), $"quest{quest}"),
                            InventoryController.UseFunctionItemTag, 50L, false, 0, 0)), what);
            var mb = new MessageBoxController { UseFunctionItem = c.ConfirmUseFunctionItem, data = box };
            mb.HandlePlainTag(0, InventoryController.UseFunctionItemTag);
            Assert.That(sent, Is.EqualTo(new[] { (50L, "") }), $"{what}: its yes uses the item");
        }
        TestContext.Out.WriteLine($"QuestStart items checked: {ids.Count} ({string.Join(",", ids.Take(8))})");
    }

    [Test]
    [GameData]
    public void EveryQuestScrollItemRefusesAnActiveOrUnstartableQuestElseUsesItAfterItsWarning()
    {
        // QuestScroll @0x140d21520 and OnQuestScrollConfirm @0x140d1c8e0: warnMsg: a type 1 box (callback, uid) whose yes runs the loop;
        // else the loop at once: questID in progress: common 0x5f3, not startable: 0x5f4, else the plain use
        var ids = ItemsOfFunction("QuestScroll");
        if (ids.Count == 0) Assert.Ignore("the data has no QuestScroll item");
        foreach (int id in ids)
        {
            var (c, model, item, sent, boxes, raised) = UseSetup("QuestScroll", id);
            var quests = item.Data.FunctionXmlInts("questID");
            string warn = item.Data.FunctionXmlString("warnMsg");
            var fake = new QuestFake();
            fake.Wire(c);
            foreach (int q in quests) fake.Startable.Add(q);
            string what = $"item {id} quests {string.Join(",", quests)} warn '{warn}'";
            void Use()
            {
                c.UseItem(item, true);
                if (warn.Length == 0) return;
                var box = boxes.Last();
                Assert.That((box.Type, box.Msg), Is.EqualTo((1, model.Tables.Common(warn))), $"{what}: the warning");
                int before = sent.Count;
                Assert.That(box.InvokeCallback(1, null), Is.True, $"{what}: no answers nothing");
                Assert.That(sent.Count, Is.EqualTo(before), $"{what}: no sends");
                box.InvokeCallback(0, null);
            }
            if (quests.Count > 0)
            {
                fake.Active.Add(quests[^1]);
                Use();
                Assert.That((boxes.Last().Msg, sent.Count), Is.EqualTo((model.Tables.Common(0x5f3), 0)), $"{what}: in progress");
                fake.Active.Clear(); fake.Startable.Remove(quests[0]);
                Use();
                Assert.That((boxes.Last().Msg, sent.Count), Is.EqualTo((model.Tables.Common(0x5f4), 0)), $"{what}: not startable");
                fake.Startable.Add(quests[0]);
            }
            Use();
            Assert.That(sent, Is.EqualTo(new[] { (50L, "") }), $"{what}: used");
        }
        TestContext.Out.WriteLine($"QuestScroll items checked: {ids.Count} ({string.Join(",", ids.Take(8))})");
    }

    [Test]
    [GameData]
    public void QuestItemsWithoutTheQuestHostTakeTheOldNotice()
    {
        // offline (no session): the handlers stay unported, so UseItem raises the slot notice as before
        foreach (string function in new[] { "QuestStart", "QuestScroll" })
        {
            var ids = ItemsOfFunction(function);
            if (ids.Count == 0) continue;
            var (c, _, item, sent, boxes, raised) = UseSetup(function, ids[0]);
            c.UseItem(item, true);
            Assert.That((boxes.Count, sent.Count, raised), Is.EqualTo((0, 0, new[] { "notifySlotUse" })), function);
        }
    }
}
