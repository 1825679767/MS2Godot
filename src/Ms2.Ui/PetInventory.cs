using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// CPetInventory (petmanager.cpp:150-475): the summoned pet's bag, a slot array sized from the pet's row (m_nSlotNum) and a
/// uid map. <see cref="Apply"/> is CSceneStateGame::OnPetInventory (scenestategame.cpp:2615-2727, @0x1417132b0) with the item
/// hub's events (vfunc_5 add, vfunc_6 remove, vfunc_7 update) as <see cref="ItemAdded"/>, <see cref="ItemRemoved"/> and
/// <see cref="ItemChanged"/>. The client raises them on its one item hub that every bag listens to; here only the pet bag's
/// own changes raise them.
/// </summary>
public sealed class PetInventory
{
    /// <summary>AddItem's results: 0 added, 0x11 the uid is there or the slot is held, 0x1d a slot out of range, 0xd no empty slot.</summary>
    public const int Added = 0, Duplicate = 0x11, OutOfRange = 0x1d, Full = 0xd;

    readonly Dictionary<long, EquipItem> items = new();
    EquipItem[] slots = Array.Empty<EquipItem>();

    /// <summary>The item's slotMax (CItem::GetSlotMax); without it every item counts as 1.</summary>
    public Func<int, uint> MaxStackOf { get; set; }

    /// <summary>The hub's vfunc_5: OnPetInventory 4 and 0 raise it for each item read, whether AddItem took it or not.</summary>
    public event Action<EquipItem> ItemAdded;
    /// <summary>The hub's vfunc_6: OnPetInventory 1, and 3 for an emptied slot's item.</summary>
    public event Action<EquipItem> ItemRemoved;
    /// <summary>The hub's vfunc_7: OnPetInventory 3 for each moved item and 2 for a new count.</summary>
    public event Action<EquipItem> ItemChanged;
    /// <summary>MyPC m_n15e4 (<see cref="CubeNoticeHold"/>): while held, mode 2 raises no <see cref="ItemChanged"/>. Null = never held.</summary>
    public CubeNoticeHold Hold { get; set; }
    /// <summary>ResetSlots ran (the slot count may have changed).</summary>
    public event Action SlotsReset;

    /// <summary>CPetInventory::GetSlotCount (@0x140c875e0).</summary>
    public int SlotCount => slots.Length;
    /// <summary>GetAllItems (@0x140c87ef0).</summary>
    public IReadOnlyCollection<EquipItem> All => items.Values;

    /// <summary>ResetSlots (@0x140c868d0): every item dropped and <paramref name="slotCount"/> empty slots (the local player's field
    /// pet row's m_nSlotNum, 0 without one).</summary>
    public void ResetSlots(int slotCount)
    {
        items.Clear();
        slots = new EquipItem[Math.Max(0, slotCount)];
        SlotsReset?.Invoke();
    }

    /// <summary>AddItem (@0x140c869e0): a uid already held 0x11; a slot outside the array 0x1d; a held slot 0x11; slot -1 takes
    /// FindEmptySlot (none: 0xd) and the item's slot becomes it.</summary>
    public int AddItem(EquipItem item)
    {
        if (items.ContainsKey(item.Uid)) return Duplicate;
        int slot = item.InventorySlot;
        if (slot != -1)
        {
            if (slot < 0 || slot >= slots.Length) return OutOfRange;
            if (slots[slot] != null) return Duplicate;
        }
        else
        {
            slot = FindEmptySlot();
            if (slot == -1) return Full;
            item.InventorySlot = (short)slot;
        }
        items[item.Uid] = item;
        slots[slot] = item;
        return Added;
    }

    /// <summary>RemoveItem (@0x140c86bb0): the uid's item dropped and its slot cleared.</summary>
    public void RemoveItem(long uid)
    {
        if (!items.Remove(uid, out var it) || it == null) return;
        int s = it.InventorySlot;
        if ((uint)s < (uint)slots.Length && slots[s] == it) slots[s] = null;
    }

    /// <summary>GetItemBySlot (@0x140c86c90): null outside the array.</summary>
    public EquipItem ItemBySlot(int slot) => (uint)slot < (uint)slots.Length ? slots[slot] : null;

    /// <summary>GetItemByUid (@0x140c87250).</summary>
    public EquipItem ItemByUid(long uid) => items.TryGetValue(uid, out var it) ? it : null;

    /// <summary>GetUsedSlotCount (@0x140c874f0).</summary>
    public int UsedSlotCount
    {
        get
        {
            int n = 0;
            foreach (var s in slots) if (s != null) n++;
            return n;
        }
    }

    /// <summary>HasEmptySlot (@0x140c87610): looked for in pairs from both ends inward; the middle slot of an odd count is never
    /// looked at.</summary>
    public bool HasEmptySlot()
    {
        int last = slots.Length - 1;
        for (int i = 0; i < slots.Length / 2; i++)
            if (slots[last - i] == null || slots[i] == null) return true;
        return false;
    }

    /// <summary>FindEmptySlot (@0x140c87b90): the first empty slot, -1 for none.</summary>
    public int FindEmptySlot()
    {
        for (int i = 0; i < slots.Length; i++) if (slots[i] == null) return i;
        return -1;
    }

    int SlotMax(int itemId) => (int)Math.Min(MaxStackOf?.Invoke(itemId) ?? 1u, int.MaxValue);

    /// <summary>GetStackRoom (@0x140c87a00): the room left in the stacks of the item id, never below 0 per stack.</summary>
    public int StackRoom(int itemId)
    {
        int room = 0;
        foreach (var s in slots)
            if (s != null && s.Id == itemId) room += Math.Max(SlotMax(s.Id) - s.Amount, 0);
        return room;
    }

    /// <summary>FindSlotForItem (@0x140c87c80): a stackable item (slotMax above 1) needs <paramref name="need"/> room in its
    /// stacks (else -1) and goes to the first of them with room; anything else (or no stack with room) FindEmptySlot.</summary>
    public int FindSlotForItem(EquipItem item, int need)
    {
        if (item != null && SlotMax(item.Id) > 1)
        {
            if (StackRoom(item.Id) < need) return -1;
            foreach (var s in slots)
                if (s != null && s.Id == item.Id && Math.Max(SlotMax(s.Id) - s.Amount, 0) > 0) return s.InventorySlot;
        }
        return FindEmptySlot();
    }

    /// <summary>CItem::SetCountClamped (0x140526c70): an unsigned compare with slotMax, so a negative count becomes slotMax.</summary>
    int Clamp(int itemId, int count)
    {
        if (MaxStackOf?.Invoke(itemId) is not uint max) return count;
        return (uint)count < max ? count : (int)max;
    }

    /// <summary>
    /// OnPetInventory by mode. 6 ResetSlots(<paramref name="slotCount"/>()); 4 each record added then ItemAdded; 0 the record
    /// added, ItemAdded, then the summoned pet item's has-items flag (CItem::FUN_140528c40) set from the used count by
    /// <paramref name="setHasItems"/>; 1 a held uid removed, ItemRemoved, the flag again; 3 per entry: uid 0 raises
    /// ItemRemoved for the slot's item (it stays), else the held item is removed and gets the slot; then both added, then
    /// ItemChanged for both; 2 a held item's count set (clamped) and ItemChanged. The record's new mark of mode 4 is cleared by
    /// the client (SetNew(0)), and a record is never new here. The caller checks the local player.
    /// Mode 2 skips ItemChanged while MyPC m_n15e4 holds the notices (<see cref="Hold"/>, :2718-2722).
    /// </summary>
    public void Apply(PetInventoryMessage m, Func<int> slotCount, Action<bool> setHasItems)
    {
        switch (m)
        {
            case PetInventoryMessage.Reset: ResetSlots(slotCount?.Invoke() ?? 0); break;
            case PetInventoryMessage.Load l:
                foreach (var it in l.Items)
                {
                    it.IsNew = false;
                    AddItem(it);
                    ItemAdded?.Invoke(it);
                }
                break;
            case PetInventoryMessage.Add a:
                if (a.Item != null)
                {
                    AddItem(a.Item);
                    ItemAdded?.Invoke(a.Item);
                }
                setHasItems?.Invoke(UsedSlotCount > 0);
                break;
            case PetInventoryMessage.Remove r:
            {
                var it = ItemByUid(r.Uid);
                if (it == null) break;
                RemoveItem(r.Uid);
                ItemRemoved?.Invoke(it);
                setHasItems?.Invoke(UsedSlotCount > 0);
                break;
            }
            case PetInventoryMessage.Move mv:
            {
                var moved = new EquipItem[2];
                Span<(long Uid, short Slot)> entries = stackalloc (long, short)[] { (mv.UidA, mv.SlotA), (mv.UidB, mv.SlotB) };
                for (int i = 0; i < 2; i++)
                {
                    var (uid, slot) = entries[i];
                    if (uid == 0)
                    {
                        if (ItemBySlot(slot) is { } gone) ItemRemoved?.Invoke(gone);
                        continue;
                    }
                    moved[i] = ItemByUid(uid);
                    if (moved[i] == null) continue;
                    RemoveItem(uid);
                    moved[i].InventorySlot = slot;
                }
                foreach (var it in moved) if (it != null) AddItem(it);
                foreach (var it in moved) if (it != null) ItemChanged?.Invoke(it);
                break;
            }
            case PetInventoryMessage.Update u:
            {
                var it = ItemByUid(u.Uid);
                if (it == null) break;
                it.Amount = Clamp(it.Id, u.Amount);
                if (Hold?.Held != true) ItemChanged?.Invoke(it);
                break;
            }
        }
    }
}
