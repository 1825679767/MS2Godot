using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class InventoryTests
{
    [Test]
    [GameData]
    public void EveryItemChangeBeautyItemRefusesABadStateThenAsksForConfirmation()
    {
        // ItemChangeBeauty @0x140d1e8d0 (itemfunctiondispatch.cpp:873): a scale outside (0.9, 1.1), dead, battle stance, cube mode, a
        // craft lift, a live breakable under the player and a state that cannot enter the call state take the notice
        // s_msg_item_err_change_beauty_invalid_state; else a type 0x11 box tagged "use_function_item" (Enter not answering it).
        var ids = ItemsOfFunction("ItemChangeBeauty");
        if (ids.Count == 0) Assert.Ignore("the data has no ItemChangeBeauty item");
        foreach (int id in ids)
        {
            var (c, model, item, sent, boxes, raised) = UseSetup("ItemChangeBeauty", id);
            var notices = new List<string>();
            c.NoticeText += notices.Add;
            var good = new ChangeBeautyFacts(true, 1f, false, false, false, false, false, 1, 0);
            var world = good;
            c.ChangeBeautyWorld = () => world;
            string K(string key) => model.Tables.Common(key) ?? "";
            void Refuses(ChangeBeautyFacts w, string why)
            {
                world = w; notices.Clear();
                Assert.That(c.UseItem(item, true), Is.False, $"item {id}: {why}");
                Assert.That((notices.SingleOrDefault(), boxes.Count, sent.Count, raised.Count),
                    Is.EqualTo((K(InventoryController.ChangeBeautyInvalidStateKey), 0, 0, 0)), $"item {id}: {why}");
            }
            Refuses(good with { Scale = 0.9f }, "scale 0.9");
            Refuses(good with { Scale = 1.1f }, "scale 1.1");
            Refuses(good with { Dead = true }, "dead");
            Refuses(good with { Battle = true }, "battle stance");
            Refuses(good with { CubeMode = true }, "cube mode");
            Refuses(good with { HoldsLift = true }, "craft lift");
            Refuses(good with { OnLiveBreakable = true }, "breakable");
            Refuses(good with { StateId = 0x10 }, "state skill");
            Refuses(good with { SubState = 7 }, "sub state 7");   // FUN_141527160(0x25): the sub state 7 refuses
            world = good with { HasPlayer = false }; notices.Clear();
            Assert.That((c.UseItem(item, true), notices.Count, boxes.Count), Is.EqualTo((false, 0, 0)), $"item {id}: no player is silent");

            world = good; notices.Clear();
            Assert.That(c.UseItem(item, true), Is.True, $"item {id}");
            var box = boxes.Single();
            Assert.That((box.Type, box.Extra, box.ItemUid, box.Msg, box.EnterAllowed, notices.Count, sent.Count),
                Is.EqualTo((0x11, InventoryController.UseFunctionItemTag, 50L, K(InventoryController.ChangeBeautyKey), false, 0, 0)), $"item {id}");
        }
        TestContext.Out.WriteLine($"ItemChangeBeauty items checked: {ids.Count}");
    }

    [Test]
    [GameData]
    public void ItemChangeBeautyWithoutTheWorldHostTakesTheOldNotice()
    {
        var ids = ItemsOfFunction("ItemChangeBeauty");
        if (ids.Count == 0) Assert.Ignore("the data has no ItemChangeBeauty item");
        var (c, _, item, sent, boxes, raised) = UseSetup("ItemChangeBeauty", ids[0]);
        c.UseItem(item, true);
        Assert.That((raised, sent.Count, boxes.Count), Is.EqualTo((new[] { "notifySlotUse" }, 0, 0)));
    }
}
