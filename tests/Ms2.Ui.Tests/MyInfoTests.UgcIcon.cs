using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class MyInfoTests
{
    /// <summary>
    /// A worn UGC item's equip slot shows the design's icon (CItem::GetIconPath, item.cpp:2323-2328: CUgcItemLook::GetLocalPath)
    /// and, when that icon's download is ready, <see cref="MyInfoController.RefreshUgcIcon"/> pushes that slot again (ours: the
    /// retail equip slots do not listen to UIUGCEventDispatcher::OnItemIcon; the bag and quick slots do). Other icons push nothing.
    /// </summary>
    [Test]
    [GameData]
    public void AWornDesignShowsItsIconAndItsReadyIconPushesOnlyItsSlot()
    {
        Packs();
        var saved = Item.UgcIconOnDisk;
        bool onDisk = false;
        Item.UgcIconOnDisk = _ => onDisk;   // parallel-ok: MyInfoTests is [NonParallelizable] (MyInfoTests.cs)
        try
        {
            var (h, c, me, errors) = Load();
            Assert.That(errors, Is.Empty);
            var rh = me.Equips.First(e => e.Slot == EquipSlot.RH);
            rh.HasUgc = true;
            rh.Ugc = new UgcLook { Uid = 77, Url = "item/ms2/01/15000001/77.m2u", Flag30 = 1, ItemName = "design" };
            c.MarkDirty(16);
            c.Process(16);
            string name = MyInfoController.EquipBag + ".5";
            string dataIcon = c.Model.Tables.Items.Get(15000001).IconPath;
            Assert.That(Rt.ToString(h.Get(c.GetBinding(name), "iconPath")), Is.EqualTo(dataIcon), "pending: the item data's icon");

            var pushed = new List<string>();
            var create = (AsFunction)h.RT.GetProperty(h.RT.GetClass("scaleform.clik.data.DataBinding"), Name.Public("createBindingImpl"));
            for (int s = 0; s <= 0x11; s++)
            {
                string n = MyInfoController.EquipBag + "." + s.ToString(System.Globalization.CultureInfo.InvariantCulture);
                create.Call(null, new object[] { n, new AsPlainFunction(h.RT, new NativeMethod("seen", (_, _) => { pushed.Add(n); return null; })), null });
            }
            pushed.Clear();
            c.RefreshUgcIcon(UgcProductIcons.ItemIconKind, "itemicon/ms2/01/15000001/78.png");
            c.RefreshUgcIcon(UgcProductIcons.BlueprintIconKind, "itemicon/ms2/01/15000001/77.png");
            Assert.That(pushed, Is.Empty, "another design's icon");

            onDisk = true;
            c.RefreshUgcIcon(UgcProductIcons.ItemIconKind, "itemicon/ms2/01/15000001/77.png");
            // an empty LH slot shows a two-handed RH item (EquipSlot::FUN_14120ce90), so it pushes with RH
            Assert.That(pushed, Does.Contain(name));
            Assert.That(pushed.Distinct().Count(), Is.EqualTo(pushed.Count), "each slot once");
            Assert.That(Rt.ToString(h.Get(c.GetBinding(name), "iconPath")), Is.EqualTo("./Custom/Download/Icon/ms201_15000001_77.png"));
        }
        finally { Item.UgcIconOnDisk = saved; }   // parallel-ok: MyInfoTests is [NonParallelizable] (MyInfoTests.cs)
    }
}
