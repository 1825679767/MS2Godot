using Ms2.Net.Packets;

namespace Ms2.Net.Replay;

/// <summary>
/// The fishing rod fields StateFishing::EquipRod (@0x140ddb740, statefishingdata.cpp:464-539) reads: the held rod item
/// (<paramref name="HeldItemId"/>, 0 for none; the rod item when its ItemPreset is set, else the row's itemCode) and the
/// slot of its model's first group (<paramref name="HeldSlot"/>, RH for every rod), the chair nif path
/// (<paramref name="Chair"/>) and the chair effect xml (<paramref name="ChairEffect"/>).
/// </summary>
public readonly record struct FishingModelRow(int HeldItemId, EquipSlot HeldSlot, string Chair, string ChairEffect);

/// <summary>
/// The held rod of StateFishing (state 0x2d) on a field PC, the own one or another (the item preview avatar has its own,
/// ui/AvatarView.Gems). StateFishing::FUN_140ddb620 (@0x140ddb620, statefishingdata.cpp:443-461) reads the worn fishing
/// gem's data id in slot 8 (PCGemEquip::FUN_141270740(8)) first, falling back to the state data's rod id.
/// StateFishing::EquipRod (@0x140ddb740, :464-492) looks up CFishingTable::GetRod(nRod) — returning false when missing
/// so the state leaves to StateIdle (:467-470) — then equips the rod item as Variant 5 on layer 5 (PC::vfunc_127, :480-491).
/// StateFishing::vfunc_3 (@0x140dda950, :268-273) re-equips when the effective rod id changes.
/// StateFishing::vfunc_5 (@0x140dda770, :233-238) takes the rod off (PC::vfunc_128). Zero per-frame allocations.
/// </summary>
public sealed class FishingModels
{
    /// <summary>CFishingTable::GetRod + HeldTool.Rod for an effective rod or fishing gem id; null when missing.</summary>
    public Func<int, FishingModelRow?> Lookup;
    /// <summary>PCGemEquip::FUN_141270740(8)->GetDataId() (statefishingdata.cpp:448-456); 0 when no fishing gem is worn.</summary>
    public Func<int> FishingGemId;
    /// <summary>The held rod changed (<see cref="Held"/>): the owner redresses its body (PC::vfunc_127 / vfunc_128).</summary>
    public Action HeldChanged;

    /// <summary>The fishing rod item worn on layer 5 (StateFishing::m_spItem, Variant 5), null when none.</summary>
    public EquipItem Held { get; private set; }
    /// <summary>The effective rod id currently equipped (StateFishing::m_nRod), 0 when inactive.</summary>
    public int ActiveRodId { get; private set; }
    /// <summary>Whether StateFishing::EquipRod succeeded and holds an active rod row.</summary>
    public bool Active { get; private set; }

    /// <summary>StateFishing::FUN_140ddb620 (@0x140ddb620, statefishingdata.cpp:443-461): fishing gem data id if non-zero,
    /// else the state data's rod id.</summary>
    public int EffectiveRodId(int stateRodId)
    {
        int gem = FishingGemId?.Invoke() ?? 0;
        return gem != 0 ? gem : stateRodId;
    }

    /// <summary>StateFishing::EquipRod (@0x140ddb740, :464-492): equips the effective rod for <paramref name="stateRodId"/>.
    /// Returns false when <see cref="Lookup"/> is set and finds no rod row (caller leaves to StateIdle, :469).</summary>
    public bool Enter(int stateRodId)
    {
        int effective = EffectiveRodId(stateRodId);
        if (Lookup == null)
        {
            Active = effective > 0;
            ActiveRodId = Active ? effective : 0;
            return Active;
        }
        if (effective <= 0 || Lookup(effective) is not { } row)
        {
            Exit();
            return false;
        }
        Active = true;
        ActiveRodId = effective;
        var next = row.HeldItemId != 0
            ? new EquipItem { Id = row.HeldItemId, Slot = row.HeldSlot, Amount = 1, Variant = 5 }
            : null;
        if (Held?.Id != next?.Id || Held?.Slot != next?.Slot)
        {
            Held = next;
            HeldChanged?.Invoke();
        }
        return true;
    }

    /// <summary>StateFishing::vfunc_3 (@0x140dda950, :268-273): re-equips if the worn fishing gem changed.
    /// Returns true when the rod changed (0 allocations when unchanged).</summary>
    public bool SyncRod(int stateRodId)
    {
        if (!Active) return false;
        int effective = EffectiveRodId(stateRodId);
        if (effective == ActiveRodId) return false;
        Enter(stateRodId);
        return true;
    }

    /// <summary>StateFishing::vfunc_5 (@0x140dda770, :233-238): removes the held rod and redresses.</summary>
    public void Exit()
    {
        Active = false;
        ActiveRodId = 0;
        if (Held != null)
        {
            Held = null;
            HeldChanged?.Invoke();
        }
    }

    /// <summary>Owner despawn / field leave: clears state without redressing a dying body.</summary>
    public void Drop()
    {
        Active = false;
        ActiveRodId = 0;
        Held = null;
    }
}
