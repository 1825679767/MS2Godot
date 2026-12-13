using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The inventory's CBlockManager checks: the drag out (FindBlockedAction(0x14), ShowBlockNotice: invenslot.cpp:1122), the name
/// change item (FindBlockedAction(10), FUN_140a30ad0: unit_140d1ae30_itemfunctiondispatch.cpp:1486) and the equip of an item with
/// a cube texture mesh (FindBlockedAction(4), ShowBlockNotice: inventory.cpp:1555).
/// </summary>
public partial class InventoryTests
{
    /// <summary>A block book on the model holding one live block of the kind (start 0, expiry 200, the clock at 100).</summary>
    static BlockBook BlockOn(UiModel model, List<MessageBoxData> boxes, int kind)
    {
        var b = new BlockBook { ServerNow = () => 100, Common = model.Tables.Common, ShowBox = boxes.Add };
        b.Set(new AccountBlock(1, kind, 0, "", 0, 200));
        model.BlockManager = () => b;
        return b;
    }

    [Test]
    [GameData]
    public void ABlockedDropShowsTheBlockNoticeAndKeepsTheItem()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        int id = Droppable(model);
        if (id == 0) Assert.Ignore("no stackable item in this data");
        var (_, c) = DragBag(model, Bag(id, 50, 0, 1));
        var drops = new List<(long, int)>(); c.View.RequestDrop = (u, n) => drops.Add((u, n));
        var boxes = new List<MessageBoxData>(); c.ShowBox = boxes.Add;
        c.CursorOverUi = () => false;
        // every kind: the ones whose action set holds 0x14 (5, 8 and 10) stop the drop with their notice
        var stopped = new List<int>();
        for (int kind = 1; kind <= 10; kind++)
        {
            BlockOn(model, boxes, kind);
            int before = drops.Count;
            c.SlotDropUnresolved("InventoryDialog.0");
            if (drops.Count == before) stopped.Add(kind);
        }
        Assert.That(stopped, Is.EqualTo(new[] { 5, 8, 10 }));
        Assert.That(boxes.Select(b => (b.Type, b.Title ?? "", b.Msg)), Is.EqualTo(new[]
        {
            (0x10, model.Tables.Common(0x43d), boxes[0].Msg),         // kind 5 outside Korea: the dated box 0x43d / 0x43e
            (0, "", model.Tables.Common(0x452)),                      // kind 8: GetBlockMessageId 0x452
            (0, "", model.Tables.Common(0x451)),                      // kind 10, action 0x14: 0x451
        }));
        Assert.That(drops, Has.Count.EqualTo(7), "the other kinds drop");
        model.BlockManager = () => null;
        c.SlotDropUnresolved("InventoryDialog.0");
        Assert.That(drops, Has.Count.EqualTo(8), "no block book: the drop goes");
    }

    [Test]
    [GameData]
    public void ANameChangeItemWhileAction10IsBlockedShowsOnlyTheBlockBox()
    {
        Packs();
        var tables = NewModel().Tables;
        int id = new[] { 20300006, 20300222, 20300576, 20301429 }.FirstOrDefault(i => tables.Items.Get(i)?.FunctionName == "ChangeCharName");
        if (id == 0) Assert.Ignore("no name change item in this data");
        var (c, model, item, sent, boxes, raised) = UseSetup("ChangeCharName", id);
        var book = BlockOn(model, boxes, 4);
        Assert.That(c.UseItem(item, true), Is.True);
        Assert.That((boxes.Single().Type, boxes.Single().Msg, boxes.Single().Extra, sent.Count, raised.Count),
            Is.EqualTo((0, book.ActionMessage(book.Record(4), 10), "", 0, 0)));
        // kind 9 blocks action 1 only: the name box
        boxes.Clear();
        BlockOn(model, boxes, 9);
        Assert.That(c.UseItem(item, true), Is.True);
        Assert.That(boxes.Single().Extra, Is.EqualTo("changeCharName"));
    }

    [Test]
    [GameData]
    public void AnItemWithACubeTextureMeshIsNotPutOnWhileAction4IsBlocked()
    {
        var packs = Packs();
        var model = NewModel();
        var m = model.Tables.ItemModels;
        var d = EmotionCastTests.ItemIds(packs).Distinct().Select(model.Tables.Items.Get)
            .FirstOrDefault(x => x is { Type: 1, HasCubeTextureMesh: true } && !WornEquipment.IsWeapon(x, m) && m.Get(x.ItemPreset) is { SlotTypes.Count: > 0 } mm && !mm.SlotTypes.Contains(0));
        if (d == null) Assert.Ignore("no equip item with a cube texture mesh in this data");
        var plain = EmotionCastTests.ItemIds(packs).Distinct().Select(model.Tables.Items.Get)
            .First(x => x is { Type: 1, HasCubeTextureMesh: false } && x.HasSkinType == d.HasSkinType
                && m.Get(x.ItemPreset) is { SlotTypes.Count: > 0 } mm && !mm.SlotTypes.Contains(0) && !WornEquipment.IsWeapon(x, m));
        var boxes = new List<MessageBoxData>();
        var equip = new InventoryEquip { Model = () => model, ShowBox = boxes.Add };
        Item Of(ItemData x) => InventoryController.ToItem(new EquipItem { Id = x.Id, Uid = 7, Amount = 1, Rarity = 1 }, model.Tables.Items);
        int Slot(ItemData x) => m.Get(x.ItemPreset).SlotTypes[0];
        int layer = d.HasSkinType ? 1 : 0;
        TestContext.WriteLine($"{DataSets.Name}: cube texture item {d.Id}, plain {plain.Id}");
        Assert.That(equip.CanEquipItem(Of(d), Slot(d), layer), Is.True, "no block");
        BlockOn(model, boxes, 2);
        Assert.That(equip.CanEquipItem(Of(d), Slot(d), layer), Is.False);
        Assert.That((boxes.Single().Type, boxes.Single().Title), Is.EqualTo((0x10, model.Tables.Common(0x436))), "kind 2: its dated box");
        Assert.That(equip.CanEquipItem(Of(plain), Slot(plain), layer), Is.True, "no cube texture mesh: no block check");
        BlockOn(model, boxes, 1);
        Assert.That(equip.CanEquipItem(Of(d), Slot(d), layer), Is.True, "kind 1 does not block action 4");
        Assert.That(boxes, Has.Count.EqualTo(1));
    }
}
