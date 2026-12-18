using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class InventoryTests
{
    /// <summary>
    /// A bag design's icon and the cell's usable-state mark come from one slot fill (ASSlot::FUN_1409c3860, asitemslot.cpp:1290
    /// icon then :1342 GetItemUsableState mark; InventorySlotBag::RefreshSlotForItem runs it through the slot's vfunc_10), so the
    /// two re-pushes of a cell keep each other: the
    /// icon's arrival (UIUGCEventDispatcher::OnItemIcon, <see cref="InventoryController.RefreshItemSlot"/>) keeps the mark, and a
    /// level change's re-push of the open bag (UIInventoryDialog::vfunc_oa0_9 @0x141997800, uiinventorydialog.cpp:626) moves the
    /// mark and keeps the design's icon.
    /// </summary>
    [Test]
    [GameData]
    public void ADesignsIconArrivalKeepsTheCellsMarkAndALevelChangeKeepsTheIcon()
    {
        var packs = Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var t = model.Tables;
        int id = EmotionCastTests.ItemIds(packs).FirstOrDefault(i => t.Items.Get(i) is { IsEquip: true, HasCubeTextureMesh: true, IsScoreItem: false });
        if (id == 0) Assert.Inconclusive("no designable equip item in this data");
        var d = t.Items.Get(id);
        model.Player.Level = 10;
        model.ItemSlotSources = new ItemSlot.Sources { UsableState = _ => model.Player.Level < 50 ? 2 : 0 };
        var saved = Item.UgcIconOnDisk;
        bool onDisk = false;
        Item.UgcIconOnDisk = _ => onDisk;   // parallel-ok: InventoryTests is [NonParallelizable] (InventoryTests.cs)
        try
        {
            const long Uid = 70;
            var book = new ItemBook { TabOf = i => i / 10000000, BaseSlots = _ => 48 };
            book.Apply(new ItemMessage.LoadTab(id / 10000000, new[] {
                new EquipItem { Id = id, Uid = Uid, InventorySlot = 0, Amount = 1, Rarity = 1, HasUgc = true,
                    Ugc = new UgcLook { Uid = Uid, Url = $"item/ms2/01/{id}/{Uid}.m2u", Flag30 = 1, ItemName = "design" } } }));
            var (h, c, _) = Load(model, book);
            int tab = c.Tabs.Select((x, i) => (x, i)).First(x => x.x.Tab == id / 10000000).i;
            h.Set(h.Child("m_tab"), "selectedIndex", tab);
            for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
            (string, bool) Cell()
            {
                var b = c.GetBinding(InventoryController.SlotName(0));
                return (Rt.ToString(h.Get(b, "iconPath")), Rt.ToNumber(h.Get(b, "disable")) == 1);
            }
            string design = $"./Custom/Download/Icon/ms201_{id}_{Uid}.png";

            Assert.That(Cell(), Is.EqualTo((d.IconPath, true)), "pending: the data icon, under the level mark");
            onDisk = true;
            c.RefreshItemSlot(Uid);
            Assert.That(Cell(), Is.EqualTo((design, true)), "the icon arrived: the design, the mark kept");
            model.Player.Level = 60;
            model.Notify(StatusEvent.Level);
            Assert.That(Cell(), Is.EqualTo((design, false)), "the level change: the mark goes, the design stays");
            model.Player.Level = 10;
            model.Notify(StatusEvent.Level);
            Assert.That(Cell(), Is.EqualTo((design, true)), "back under the level: the mark is back on the design");
        }
        finally { Item.UgcIconOnDisk = saved; }   // parallel-ok: InventoryTests is [NonParallelizable] (InventoryTests.cs)
    }
}
