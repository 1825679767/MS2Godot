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
/// The held rod, chair nif and chair effect of StateFishing (state 0x2d) on a field PC, the own one or another (the item
/// preview avatar has its own, ui/AvatarView.Gems). StateFishing::FUN_140ddb620 (@0x140ddb620, statefishingdata.cpp:443-461)
/// reads the worn fishing gem's data id in slot 8 (PCGemEquip::FUN_141270740(8)) first, falling back to the state data's
/// rod id. StateFishing::EquipRod (@0x140ddb740, :464-539) looks up CFishingTable::GetRod(nRod) — returning false when
/// missing so the state leaves to StateIdle (:467-470) — then equips the rod item as Variant 5 on layer 5 (PC::vfunc_127,
/// :480-491), attaches the row's chair nif under CEffectService::GetLeastLoadedRoot at the owner's feet and rotation
/// (:493-528) and starts the row's chair effect on the owner with WorldService::GetObjectKind (:529-538).
/// StateFishing::vfunc_3 (@0x140dda950, :268-298) re-equips when the effective rod id changes, mirrors the owner's cull
/// state onto the chair (:274-282) and rotates the chair when turning to face the fishing guide (:290-295).
/// StateFishing::vfunc_5 (@0x140dda770, :225-259) detaches the chair, stops the chair effect and takes the rod off. Zero
/// per-frame allocations.
/// </summary>
public sealed class FishingModels
{
    /// <summary>CFishingTable::GetRod + HeldTool.Rod for an effective rod or fishing gem id; null when missing.</summary>
    public Func<int, FishingModelRow?> Lookup;
    /// <summary>PCGemEquip::FUN_141270740(8)->GetDataId() (statefishingdata.cpp:448-456); 0 when no fishing gem is worn.</summary>
    public Func<int> FishingGemId;
    /// <summary>The held rod changed (<see cref="Held"/>): the owner redresses its body (PC::vfunc_127 / vfunc_128).</summary>
    public Action HeldChanged;
    /// <summary>The field's effect layer now (null without one): chair and chair effect handles are freed only in the layer they were created in.</summary>
    public Func<object> Layer;
    /// <summary>Spawns the chair nif under the world effect root at the owner's feet and rotation; returns its handle, 0 when missing.</summary>
    public Func<string, int> SpawnChair;
    /// <summary>Rotates the spawned chair handle to <c>yawDeg</c> (MS2 z-yaw in degrees, StateFishing::vfunc_3 :290-295).</summary>
    public Action<int, float> RotateChair;
    /// <summary>Shows or hides the spawned chair handle (StateFishing::vfunc_3 :274-282 SetAppCulled).</summary>
    public Action<int, bool> SetChairVisible;
    /// <summary>Detaches and frees the spawned chair handle (StateFishing::vfunc_5 :247-254 / EquipRod :493-501).</summary>
    public Action<int> FreeChair;
    /// <summary>Spawns the row's chair effect on the owner with the owner's object kind; returns its handle, 0 when none.</summary>
    public Func<string, int> SpawnChairEffect;
    /// <summary>Stops the spawned chair effect handle (CEffectService::FUN_1411a6060, :255-256 / :529-530).</summary>
    public Action<int> StopChairEffect;
    /// <summary>Whether the owner is currently culled/hidden (GameObject::vfunc_25, :523-525).</summary>
    public Func<bool> OwnerHidden;

    int chair, chairEffect;
    object chairLayer, chairEffectLayer;
    bool chairHidden;

    /// <summary>The fishing rod item worn on layer 5 (StateFishing::m_spItem, Variant 5), null when none.</summary>
    public EquipItem Held { get; private set; }
    /// <summary>The effective rod id currently equipped (StateFishing::m_nRod), 0 when inactive.</summary>
    public int ActiveRodId { get; private set; }
    /// <summary>Whether StateFishing::EquipRod succeeded and holds an active rod row.</summary>
    public bool Active { get; private set; }
    /// <summary>The spawned chair nif handle (StateFishing::m_spEffect), 0 when none.</summary>
    public int Chair => chair;
    /// <summary>The spawned chair effect handle (StateFishing::m_nEffect), 0 when none.</summary>
    public int ChairEffect => chairEffect;

    /// <summary>StateFishing::FUN_140ddb620 (@0x140ddb620, statefishingdata.cpp:443-461): fishing gem data id if non-zero,
    /// else the state data's rod id.</summary>
    public int EffectiveRodId(int stateRodId)
    {
        int gem = FishingGemId?.Invoke() ?? 0;
        return gem != 0 ? gem : stateRodId;
    }

    /// <summary>StateFishing::EquipRod (@0x140ddb740, :464-539): equips the effective rod, chair nif and chair effect for
    /// <paramref name="stateRodId"/>. Returns false when <see cref="Lookup"/> is set and finds no rod row (caller leaves
    /// to StateIdle, :469).</summary>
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
        TakeChair();
        if (!string.IsNullOrEmpty(row.Chair))
        {
            chair = SpawnChair?.Invoke(row.Chair) ?? 0;
            chairLayer = chair != 0 ? Layer?.Invoke() : null;
            chairHidden = OwnerHidden?.Invoke() == true;
            if (chair != 0 && chairHidden)
                SetChairVisible?.Invoke(chair, false);
        }
        TakeChairEffect();
        if (!string.IsNullOrEmpty(row.ChairEffect))
        {
            chairEffect = SpawnChairEffect?.Invoke(row.ChairEffect) ?? 0;
            chairEffectLayer = chairEffect != 0 ? Layer?.Invoke() : null;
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

    /// <summary>StateFishing::vfunc_3 (@0x140dda950, :290-295): rotates the chair to match the owner's facing yaw.</summary>
    public void SetYaw(float yawDeg)
    {
        if (chair != 0 && ReferenceEquals(chairLayer, Layer?.Invoke()))
            RotateChair?.Invoke(chair, yawDeg);
    }

    /// <summary>StateFishing::vfunc_3 (@0x140dda950, :274-282): mirrors the owner's hidden/culled flag onto the chair
    /// (0 allocations and no hook call when unchanged).</summary>
    public void SyncHidden(bool hidden)
    {
        if (!Active || chairHidden == hidden) return;
        chairHidden = hidden;
        if (chair != 0 && ReferenceEquals(chairLayer, Layer?.Invoke()))
            SetChairVisible?.Invoke(chair, !hidden);
    }

    /// <summary>StateFishing::vfunc_5 (@0x140dda770, :225-259): detaches chair, stops chair effect, removes held rod and redresses.</summary>
    public void Exit()
    {
        Active = false;
        ActiveRodId = 0;
        TakeChair();
        TakeChairEffect();
        if (Held != null)
        {
            Held = null;
            HeldChanged?.Invoke();
        }
    }

    /// <summary>Owner despawn / field leave: detaches chair, stops chair effect and clears state without redressing a dying body.</summary>
    public void Drop()
    {
        Active = false;
        ActiveRodId = 0;
        TakeChair();
        TakeChairEffect();
        Held = null;
    }

    void TakeChair()
    {
        if (chair != 0 && ReferenceEquals(chairLayer, Layer?.Invoke()))
            FreeChair?.Invoke(chair);
        chair = 0;
        chairLayer = null;
        chairHidden = false;
    }

    void TakeChairEffect()
    {
        if (chairEffect != 0 && ReferenceEquals(chairEffectLayer, Layer?.Invoke()))
            StopChairEffect?.Invoke(chairEffect);
        chairEffect = 0;
        chairEffectLayer = null;
    }
}
