using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class InventoryTests
{
    /// <summary>A bag with five of item 20300327 as an OpenItemBox with the given function parameter (empty args: multi open 1).</summary>
    (InventoryController c, List<(long, string)> sent, List<MessageBoxData> boxes, ItemData d, Action restore, UiModel model) OpenBoxSetup(string parameter, params string[] args)
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var d = model.Tables.Items.Get(20300327);
        var savedArgs = d.FunctionArgs.ToList(); string savedParameter = d.FunctionParameter;
        d.FunctionParameter = parameter;
        d.FunctionArgs.Clear(); d.FunctionArgs.AddRange(args);
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(2, new[] { new EquipItem { Id = 20300327, Uid = 30, InventorySlot = 0, Amount = 5, Rarity = 1 } }));
        var (_, c, _) = Load(model, book);
        c.Wearer = () => new PcInfo { Level = 50, JobGroup = 10, Equips = Array.Empty<EquipItem>() };
        var sent = new List<(long, string)>(); c.View.RequestUse = (u, a) => sent.Add((u, a));
        var boxes = new List<MessageBoxData>(); c.ShowBox = boxes.Add;
        c.OpenMultiBox = (_, _, _, _) => { };
        return (c, sent, boxes, d, () => { d.FunctionParameter = savedParameter; d.FunctionArgs.Clear(); d.FunctionArgs.AddRange(savedArgs); }, model);
    }

    /// <summary>OpenItemBoxContents (unit_140d1ae30_itemfunctiondispatch.cpp:694-698): with content 0x6e shut down the open request goes
    /// out at once, without the count box; the count box also does not answer Enter (:722, FUN_141a024a0(0)).</summary>
    [Test]
    [GameData]
    public void TheOpenBoxCountBoxIsSkippedWhileContent0x6eIsShutDown()
    {
        var (c, sent, boxes, d, restore, _) = OpenBoxSetup("0,0,0,0,1", "0", "0", "0", "0", "1");
        try
        {
            var item = c.FindItem(30);
            c.OpenItemBoxContents(item, "a");
            Assert.That((boxes.Select(b => b.Type), sent.Count), Is.EqualTo((new[] { 0x29 }, 0)), "open: the count box");
            Assert.That(boxes[0].EnterAllowed, Is.False, "Enter does not answer it");
            boxes.Clear();
            bool shut = true; c.OpenBoxShutdown = () => shut;
            c.OpenItemBoxContents(item, "a");
            Assert.That((boxes.Count, sent), Is.EqualTo((0, new[] { (30L, "a") })), "shut down: the plain use at once");
        }
        finally { restore(); }
    }

    /// <summary>OpenItemBox (:645): a single box takes the confirm text from the function xml's notifyBox when it has one.</summary>
    [Test]
    [GameData]
    public void TheOpenBoxConfirmTextIsTheFunctionXmlsNotifyBoxKey()
    {
        var (c, _, boxes, d, restore, model) = OpenBoxSetup("<v notifyBox=\"s_msg_item_open_item_box_multi_no_having_count\"/>");
        try
        {
            var item = c.FindItem(30);
            c.UseItem(item, true);
            Assert.That(boxes.Single().Msg, Is.EqualTo(model.Tables.Common("s_msg_item_open_item_box_multi_no_having_count") ?? ""), "the xml's key");
            Assert.That(boxes.Single().Msg, Is.Not.EqualTo(model.Tables.Common("s_msg_item_open_item_box") ?? ""));
        }
        finally { restore(); }
    }
}
