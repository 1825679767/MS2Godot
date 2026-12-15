using Ms2.Avm2;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class InventoryTests
{
    /// <summary>
    /// ASSlot::FUN_1409c34e0 (@0x1409c34e0, asitemslot.cpp:1188-1230): with the inventory open, its GetMode (m_1a4) seals the
    /// items the open item dialog cannot take, the red itemSeal of a flag-0x8000 slot: 1 break and 2 donation by
    /// CItemBreakManager::CanAddItem (not breakable, or already in the bag), 3 lock by CItemLockManager::CanAddItem, 4 item
    /// extraction by GetExtractionCount &lt; 1, 5 pet extraction for a non-pet item. Mode 0 and a closed inventory seal nothing.
    /// The other movies of the model read the same answer through its slot sources.
    /// </summary>
    [Test]
    [GameData]
    public void TheOpenItemDialogModeSealsTheItemsItCannotTake()
    {
        var (c, model, item, _, _, _) = UseSetup("TitleScroll", PlainUseId);
        Assert.That(c.ShowTab(PlainUseId / 10000000), Is.True);
        var h = c.Host;
        bool Shown() => Rt.ToNumber(h.Get(c.GetBinding("InventoryDialog.0"), "itemSeal")) == 1;
        bool OtherMovie()
        {
            var slot = new List<(string, object)>();
            Assert.That(ItemSlot.Build(slot, c.FindItem(50), true, InventoryController.SlotFlags, model, model.ItemSlotSources), Is.True);
            return slot.Contains(("itemSeal", 1));
        }
        bool breakOpen = false, donationOpen = false, lockOpen = false; int scroll = 0;
        bool canBreak = false, canLock = false;
        c.BreakDialogOpen = () => breakOpen;
        c.DonationDialogOpen = () => donationOpen;
        c.LockDialogOpen = () => lockOpen;
        c.IsDialogOpen = d => d == scroll;
        c.BreakCanAdd = _ => canBreak;
        c.LockCanAdd = _ => canLock;
        void Mode(int expect) { c.ItemDialogChanged(); Assert.That(c.ButtonMode, Is.EqualTo(expect)); }

        Mode(0);
        Assert.That((Shown(), OtherMovie()), Is.EqualTo((false, false)), "mode 0: none");
        breakOpen = true; Mode(1);
        Assert.That((Shown(), OtherMovie()), Is.EqualTo((true, true)), "break: the manager refuses it");
        canBreak = true;
        Assert.That((Shown(), OtherMovie()), Is.EqualTo((false, false)), "break: the manager takes it");
        breakOpen = false; donationOpen = true; canBreak = false; Mode(2);
        Assert.That(Shown(), Is.True, "donation: refused");
        canBreak = true;
        Assert.That(Shown(), Is.False, "donation: taken");
        donationOpen = false; lockOpen = true; Mode(3);
        Assert.That(Shown(), Is.True, "lock: refused");
        canLock = true;
        Assert.That(Shown(), Is.False, "lock: taken");
        lockOpen = false; scroll = ItemExtractionScrollDialogController.UiId; Mode(4);
        Assert.That(Shown(), Is.True, "item extraction: no extraction left");
        c.FindItem(50).Record.GlamorForges = 1;
        Assert.That(Shown(), Is.False, "item extraction: one left");
        scroll = PetExtractionScrollDialogController.UiId; Mode(5);
        Assert.That((item.Data.IsPetItem, Shown()), Is.EqualTo((false, true)), "pet extraction: not a pet item");
        scroll = 0; breakOpen = true; canBreak = false; Mode(1);
        var kept = c.FindItem(50);
        c.Close();
        Assert.That(c.Sealed(kept), Is.True, "vfunc_55: still open while the close tween runs");
        for (int i = 0; i < 300 && !c.IsClosed; i++) { h.Player.Tick(); c.Process(); }
        Assert.That(c.IsClosed, Is.True);
        Assert.That((c.Sealed(kept), model.ItemSlotSources.Sealed(kept)), Is.EqualTo((false, false)), "a closed inventory seals nothing");
    }

    /// <summary>Mode 5 over the item of every pet row of the data: sealed unless its CPetData row has enablePetExtraction.</summary>
    [Test]
    [GameData]
    public void PetExtractionSealsEveryPetItemWithoutExtraction()
    {
        var (c, model, _, _, _, _) = UseSetup("TitleScroll", PlainUseId);
        int scroll = PetExtractionScrollDialogController.UiId;
        c.IsDialogOpen = d => d == scroll;
        c.ItemDialogChanged();
        Assert.That(c.ButtonMode, Is.EqualTo(5));
        int pets = 0, open = 0, wrong = 0;
        foreach (uint id in model.Tables.Pets.Ids)
        {
            if (model.Tables.Items.Get((int)model.Tables.Pets.Find(id).GetItemId()) is not { IsPetItem: true } d) continue;
            pets++;
            bool extractable = model.Tables.Pets.Find((uint)d.PetId) is { EnablePetExtraction: true };
            if (extractable) open++;
            if (c.Sealed(Item.Create(d, d.Rank)) == extractable) wrong++;
        }
        TestContext.Out.WriteLine($"pet items {pets}, extractable {open}");
        Assert.That((pets > 0, wrong), Is.EqualTo((true, 0)));
    }
}
