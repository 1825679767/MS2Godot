using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>CPetInventory (petmanager.cpp:150-475) and its OnPetInventory modes (scenestategame.cpp:2615-2727).</summary>
public class PetInventoryTests
{
    const int Potion = 20000001, Sword = 13000001;

    static PetInventory Bag(int slots)
    {
        var b = new PetInventory { MaxStackOf = id => id == Potion ? 100u : 1u };
        b.ResetSlots(slots);
        return b;
    }

    static EquipItem It(long uid, int id, short slot, int amount = 1) =>
        new() { Uid = uid, Id = id, InventorySlot = slot, Amount = amount };

    [Test]
    public void AddItemAnswersTheClientsCodes()
    {
        var b = Bag(3);
        Assert.That(b.AddItem(It(1, Sword, 1)), Is.EqualTo(PetInventory.Added));
        Assert.That(b.AddItem(It(1, Sword, 2)), Is.EqualTo(PetInventory.Duplicate), "a uid already held");
        Assert.That(b.AddItem(It(2, Sword, 1)), Is.EqualTo(PetInventory.Duplicate), "a held slot");
        Assert.That(b.AddItem(It(3, Sword, 3)), Is.EqualTo(PetInventory.OutOfRange));
        Assert.That(b.AddItem(It(4, Sword, -2)), Is.EqualTo(PetInventory.OutOfRange));
        var free = It(5, Sword, -1);
        Assert.That(b.AddItem(free), Is.EqualTo(PetInventory.Added));
        Assert.That(free.InventorySlot, Is.EqualTo((short)0), "slot -1 takes FindEmptySlot");
        Assert.That(b.AddItem(It(6, Sword, -1)), Is.EqualTo(PetInventory.Added));
        Assert.That(b.AddItem(It(7, Sword, -1)), Is.EqualTo(PetInventory.Full));
        Assert.That((b.UsedSlotCount, b.FindEmptySlot()), Is.EqualTo((3, -1)));
        b.RemoveItem(1);
        Assert.That((b.ItemBySlot(1), b.ItemByUid(1), b.FindEmptySlot()), Is.EqualTo(((EquipItem)null, (EquipItem)null, 1)));
        Assert.That(b.ItemBySlot(9), Is.Null);
    }

    [Test]
    public void HasEmptySlotNeverLooksAtTheMiddleOfAnOddCount()
    {
        var b = Bag(3);
        b.AddItem(It(1, Sword, 0));
        b.AddItem(It(2, Sword, 2));
        Assert.That(b.FindEmptySlot(), Is.EqualTo(1));
        Assert.That(b.HasEmptySlot(), Is.False, "@0x140c87610 looks at 0/2 only");
        b.RemoveItem(2);
        Assert.That(b.HasEmptySlot(), Is.True);
    }

    [Test]
    public void FindSlotForItemNeedsStackRoomForAStackable()
    {
        var b = Bag(4);
        b.AddItem(It(1, Potion, 2, 100));
        b.AddItem(It(2, Potion, 3, 95));
        Assert.That(b.StackRoom(Potion), Is.EqualTo(5));
        Assert.That(b.FindSlotForItem(It(9, Potion, -1), 5), Is.EqualTo(3), "the first stack with room");
        Assert.That(b.FindSlotForItem(It(9, Potion, -1), 6), Is.EqualTo(-1), "less room than asked");
        Assert.That(b.FindSlotForItem(It(9, Sword, -1), 1), Is.EqualTo(0), "not stackable: FindEmptySlot");
    }

    [Test]
    public void ApplyRaisesTheHubEventsByMode()
    {
        var b = Bag(0);
        var log = new List<string>();
        var flags = new List<bool>();
        b.ItemAdded += e => log.Add("add " + e.Uid);
        b.ItemRemoved += e => log.Add("rem " + e.Uid);
        b.ItemChanged += e => log.Add("chg " + e.Uid + "@" + e.InventorySlot);
        b.SlotsReset += () => log.Add("reset");

        b.Apply(new PetInventoryMessage.Reset(), () => 4, flags.Add);
        Assert.That(b.SlotCount, Is.EqualTo(4));
        var loaded = It(1, Potion, 0, 10); loaded.IsNew = true;
        b.Apply(new PetInventoryMessage.Load(new[] { loaded, It(2, Sword, 0) }), null, flags.Add);
        Assert.That(loaded.IsNew, Is.False, "mode 4: SetNew(0)");
        Assert.That(b.ItemByUid(2), Is.Null, "the held slot refused it");
        b.Apply(new PetInventoryMessage.Add(It(3, Sword, 2)), null, flags.Add);
        b.Apply(new PetInventoryMessage.Move(3, 1, 0, 2), null, flags.Add);
        Assert.That((b.ItemBySlot(1)?.Uid, b.ItemBySlot(2)), Is.EqualTo(((long?)3, (EquipItem)null)));
        b.Apply(new PetInventoryMessage.Update(1, 500), null, flags.Add);
        Assert.That(b.ItemByUid(1).Amount, Is.EqualTo(100), "SetCountClamped to slotMax");
        b.Apply(new PetInventoryMessage.Update(1, -1), null, flags.Add);
        Assert.That(b.ItemByUid(1).Amount, Is.EqualTo(100), "an unsigned compare: -1 is slotMax");
        b.Apply(new PetInventoryMessage.Remove(3), null, flags.Add);
        b.Apply(new PetInventoryMessage.Remove(3), null, flags.Add);
        b.Apply(new PetInventoryMessage.Remove(1), null, flags.Add);

        Assert.That(log, Is.EqualTo(new[] { "reset", "add 1", "add 2", "add 3", "chg 3@1", "chg 1@0", "chg 1@0", "rem 3", "rem 1" }));
        Assert.That(flags, Is.EqualTo(new[] { true, true, false }), "mode 0 and 1 set the pet item's has-items flag");
    }

    [Test]
    public void MoveSwapsTwoHeldItemsAndRaisesARemoveForAnEmptiedSlot()
    {
        var b = Bag(3);
        b.AddItem(It(1, Sword, 0));
        b.AddItem(It(2, Sword, 1));
        var log = new List<string>();
        b.ItemRemoved += e => log.Add("rem " + e.Uid);
        b.ItemChanged += e => log.Add("chg " + e.Uid + "@" + e.InventorySlot);
        b.Apply(new PetInventoryMessage.Move(1, 1, 2, 0), null, null);
        Assert.That((b.ItemBySlot(0).Uid, b.ItemBySlot(1).Uid), Is.EqualTo((2L, 1L)));
        Assert.That(log, Is.EqualTo(new[] { "chg 1@1", "chg 2@0" }));
        log.Clear();
        b.Apply(new PetInventoryMessage.Move(0, 0, 0, 2), null, null);
        Assert.That(log, Is.EqualTo(new[] { "rem 2" }), "uid 0: the slot's item raised, not removed");
        Assert.That(b.ItemBySlot(0).Uid, Is.EqualTo(2L));
    }

    [Test]
    public void WtoiReadsLikeTheCrt()
    {
        Assert.That(Ms2.Ui.Hud.PetSystemDialogController.Wtoi("  -12x"), Is.EqualTo(-12));
        Assert.That(Ms2.Ui.Hud.PetSystemDialogController.Wtoi("+7"), Is.EqualTo(7));
        Assert.That(Ms2.Ui.Hud.PetSystemDialogController.Wtoi("x1"), Is.EqualTo(0));
        Assert.That(Ms2.Ui.Hud.PetSystemDialogController.Wtoi("99999999999"), Is.EqualTo(int.MaxValue));
        Assert.That(Ms2.Ui.Hud.PetSystemDialogController.Wtoi("-99999999999"), Is.EqualTo(int.MinValue));
    }

    [Test]
    public void ACubeBuildHoldsModeTwosItemChanged()
    {
        // OnPetInventory mode 2 (scenestategame.cpp:2711-2725): the count is set, vfunc_7 only while MyPC m_n15e4 is 0
        var hold = new CubeNoticeHold();
        var b = Bag(4); b.Hold = hold;
        var log = new List<long>();
        b.ItemChanged += e => log.Add(e.Amount);
        b.Apply(new PetInventoryMessage.Add(It(1, Potion, 0, 10)), null, null);
        hold.Apply(CubeNoticeHold.ModeHold, ownPc: true);
        b.Apply(new PetInventoryMessage.Update(1, 20), null, null);
        Assert.That((b.ItemByUid(1).Amount, log.Count), Is.EqualTo((20, 0)), "held: the count changes, no ItemChanged");
        hold.Apply(CubeNoticeHold.ModeRelease, ownPc: true);
        b.Apply(new PetInventoryMessage.Update(1, 30), null, null);
        Assert.That(log, Is.EqualTo(new long[] { 30 }));
    }
}
