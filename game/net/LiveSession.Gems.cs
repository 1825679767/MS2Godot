using System.Collections.Generic;
using Ms2.Net.Packets;

namespace Ms2Godot.Net;

// The worn gems' part of a player's look: the transparency gem's slots (GemEquip.TransparentSlots) left out of the 3D look.
public partial class LiveSession
{
    /// <summary>The own transparency gem's hidden slots; <see cref="OwnLook"/> leaves them out.</summary>
    readonly HashSet<EquipSlot> ownGemHidden = new();

    /// <summary>Counts the changes of the own transparency gem's hidden slots: a window avatar dressed from <see cref="OwnLook"/>
    /// compares it to know its look is old.</summary>
    public int OwnGemHiddenVersion { get; private set; }

    /// <summary>The own transparency gem's slots changed: the open MyInfo avatar wears the gem too (UIMyInfoDialog::vfunc_30 /
    /// vfunc_31, uimyinfodialog.cpp:562-579: PCGemEquip::EquipItem / RemoveItemOfSameGemType on its AvatarPC) and dresses again.</summary>
    public event System.Action OwnGemHiddenChanged;

    /// <summary>
    /// CGemTransparency::vfunc_6 / vfunc_7 on a player's model (itemgem.cpp:300-346: the slot's layer 3 transparent item put on,
    /// PC::vfunc_127, or taken off, vfunc_128): the player's look without the gem's slots, the model dressed again. False when
    /// the player is not here.
    /// </summary>
    public bool SetGemTransparency(int objectId, IReadOnlyCollection<EquipSlot> slots)
    {
        if (objectId != 0 && objectId == SelfObjectId)
        {
            ownGemHidden.Clear();
            foreach (var s in slots) ownGemHidden.Add(s);
            OwnGemHiddenVersion++;
            RedressOwn();
            OwnGemHiddenChanged?.Invoke();
            return true;
        }
        return remote?.SetGemTransparency(objectId, slots) == true;
    }

    /// <summary>
    /// A new MyPC wears no gem effect: the transparency gem's hidden slots and the name tag gem's skin belong to the PC that wore
    /// them (CGemTransparency / CGemNametag live on the PC's model and tag, itemgem.cpp:300-346, @0x1405a4ed0), so the field
    /// leave and the own FieldAddUser start them empty again; the worn gem's own vfunc_6 puts them on once the equipment loads.
    /// </summary>
    void ResetOwnGems()
    {
        if (ownGemHidden.Count > 0) OwnGemHiddenVersion++;
        ownGemHidden.Clear();
        if (OwnNameTagSkin.Length == 0) return;
        OwnNameTagSkin = "";
        OwnNameTagSkinChanged?.Invoke();
    }

    /// <summary>The own name tag gem's skin id (empty for none); the HUD's tag shows it.</summary>
    public string OwnNameTagSkin { get; private set; } = "";

    /// <summary>The own name tag gem's skin changed (<see cref="OwnNameTagSkin"/>).</summary>
    public event System.Action OwnNameTagSkinChanged;

    /// <summary>
    /// CGemNametag::vfunc_6 / vfunc_7 on a player (itemgem.cpp @0x1405a4ed0 / @0x1405a5060: UINameTag::Entity::FUN_141a5f040,
    /// uinametag.cpp:374, with the gem id as text, or empty): the tag's background skin. False when the player has no tag here.
    /// </summary>
    public bool SetNameTagSkin(int objectId, string skin)
    {
        if (objectId != 0 && objectId == SelfObjectId)
        {
            OwnNameTagSkin = skin ?? "";
            OwnNameTagSkinChanged?.Invoke();
            return true;
        }
        return remote?.SetNameTagSkin(objectId, skin) == true;
    }

    /// <summary>
    /// PCGemEquip::FUN_141270740(type) != 0 (@0x141270740, gemslot_2.cpp:228-245): returns true when the local PC wears
    /// a gem item of <paramref name="gemType"/> that passes PC::CanUseItem. Zero allocations.
    /// </summary>
    public bool HasOwnGem(int gemType)
    {
        var gems = Me.Gems;
        if (gems == null) return false;
        var canUse = CanUseOwnItem;
        for (int i = 0; i < gems.Count; i++)
        {
            var g = gems[i];
            if (g != null && g.GemType == gemType && canUse(g)) return true;
        }
        return false;
    }
}
