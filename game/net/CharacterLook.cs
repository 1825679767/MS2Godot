using Ms2.Net.Packets;

namespace Ms2Godot.Net;

/// <summary>
/// What a body model is built from for one character on the field: the user block's gender, job and skin colour and the worn items
/// the layer shows (<see cref="WornEquips.Look"/>). The own character's come from MyCharacter, another player's from the layer's
/// record of its FieldAddUser and the item updates since.
/// </summary>
public sealed record CharacterLook(long CharacterId, string Name, byte Gender, int Job, IReadOnlyList<EquipItem> Items, SkinColor Skin)
{
    /// <summary>
    /// UIPCInfoDialog::FUN_14132c330 (@0x14132c330, uipcinfodialog.cpp:332-371, 447-469): builds the remote UIAvatarPC look
    /// from the CharacterInfo record's gender, sub-job, worn equips (plus layer-2 outfits when m_508 / CodiActive is set) and
    /// unpacked skin colour pair (m_an410[0..1], FUN_141b6dea0), without the slots the record's transparency gem hides
    /// (<paramref name="gemHidden"/>, uipcinfodialog.cpp:436-446, <see cref="Ms2.Ui.Hud.GemEquip.TransparentSlotsOf"/>).
    /// </summary>
    public static CharacterLook FromPcInfo(PcInfo pc, IReadOnlyCollection<EquipSlot> gemHidden = null) => pc == null ? null
        : new CharacterLook(pc.CharacterId, pc.Name ?? "", pc.Gender, pc.SubJob,
            WornEquips.Look(pc.Equips, pc.Outfit2, pc.CodiActive, gemHidden).ToList(), pc.Skin);
}
