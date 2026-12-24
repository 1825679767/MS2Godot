using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The item colour dialog's Customize over the own avatar (<see cref="BeautyCustomize"/>): the worn item being dyed and the
/// colour edit of Customize::ApplyPalette (@0x140cd3220), Customize::SetColors (@0x140cd32f0) and Customize::GetModifiedAndSelect
/// (@0x140cd2360), which go to EditItems::ApplyPalette (customize.cpp:441) and EditItems::SetColors (customize.cpp:460, @0x140ccbc00),
/// plus avatar colour item preview (FUN_141423760 / FUN_141423650, itemugcmesh.cpp:560,587). Palette lock checks and AS3 colour
/// payloads live in <see cref="ItemColoringPayload"/>.
/// <para>One colour slot is the whole dye: CItemData::IsCustomizable (itemdata.cpp:1286-1294) refuses an item with more than one default
/// colour, and the item's record on the wire carries slot 0 only (itemextradata.cpp:203). The colours of such an item run by themselves.</para>
/// <para>STILL-OPEN: the colour delay (m_n2c) and the hair-apply effect.</para>
/// </summary>
public sealed class ItemColoringOwnCustomize : IItemColoringCustomize
{
    readonly BeautyCustomize cust;
    /// <summary>The palette of the hair colours: FUN_140f02bc0 (uibeautyshopstyledialog.cpp:768).</summary>
    public const int HairPalette = 100000000;

    /// <summary>
    /// Customize::GetPalette (customize.cpp:2122) as the beauty shop sets it (uibeautyshopdialog.cpp:1655): the talking npc's palette,
    /// 0 without one. The client also stores the palette of the item worn at the open there, which would put that palette's colours on
    /// another item picked later; here the palette the colour was picked from stays.
    /// </summary>
    public int OwnerPalette;

    readonly ColorPaletteTable palettes;
    readonly Func<int, bool> isEyeItem;

    /// <param name="isEyeItem">CItemData::FUN_14053d020 of an item id: the model's first group type is 2.</param>
    public ItemColoringOwnCustomize(BeautyCustomize cust, ColorPaletteTable palettes, Func<int, bool> isEyeItem)
    {
        this.cust = cust; this.palettes = palettes; this.isEyeItem = isEyeItem;
    }

    public bool HasEditItem => cust.EditItemUid != 0 || IsEditAvatarColor;
    public long EditItemUid => cust.EditItemUid;
    public int EditItemId => cust.EditItemId;
    public int EditItemRarity => cust.WornEditItem()?.Rarity ?? 1;
    /// <summary>The worn item currently selected on the underlying <see cref="BeautyCustomize"/>.</summary>
    public EquipItem EditItem => cust.WornEditItem();
    /// <summary>Avatar skin colour channel (0 or 1) for avatar-colour items.</summary>
    public int GetSkinColor(int index) => cust.GetSkinColor(index);
    public bool HasChanges => cust.HasChanges;
    public bool IsEditItemColorChanged => cust.IsEditItemColorChanged;
    public bool IsDragging => cust.IsDragging;
    /// <summary>The edit item's drag on the avatar, null when nothing of it can be dragged.</summary>
    public ItemPartDrag Drag => cust.Drag;
    public void UpdateEditItems() => cust.UpdateEditItems();
    public void StopDrag() => cust.StopDrag();
    public void SelectUid(long uid) => cust.SelectUid(uid);
    public void RestoreUid(long uid) => cust.RestoreUid(uid);
    public void ResetEdit() => cust.ResetEdit();
    public void RestoreAll() => cust.RestoreAll();
    /// <summary>Customize::vfunc_24 (@0x140cd3c60, customize.cpp:2201) -> CloneItems::UpdateItem (:1045).</summary>
    public void SyncItem(EquipItem updated) => cust.SyncItem(updated);
    /// <summary>Customize::vfunc_24 (@0x140cd3c60, customize.cpp:2201) -> CloneItems::UpdateItem (:1045) for every worn item with <paramref name="itemId"/>.</summary>
    public void SyncItemById(int itemId) => cust.SyncItemById(itemId);
    /// <summary>Customize::FUN_140cd3820 (@0x140cd3820, customize.cpp:2109-2117) -> RebuildEquipment.</summary>
    public void SyncEquipment() => cust.SyncEquipment();

    static Rgba Rgb(int v) => new((byte)v, (byte)(v >> 8), (byte)(v >> 16), (byte)(v >> 24));

    public bool IsEditAvatarColor => cust.EditItemId != 0 && cust.IsAvatarColorId(cust.EditItemId);
    bool CanEditWorn => cust.EditItemUid != 0 && !cust.IsAvatarColorId(cust.EditItemId);

    /// <summary>
    /// EditItems::ApplyPalette (customize.cpp:441): needs the edit item and a palette; for an avatar colour item applies
    /// both skin channels (FUN_141423760, itemugcmesh.cpp:587); otherwise puts the row of the palette and colour serial
    /// number (GetPaletteColorBySN) on the worn item as FUN_141423cf0 does, with the eye values for slots 0 and 2 when
    /// the palette is the hair palette and the item is an eye item. <see cref="OwnerPalette"/> replaces any palette but the
    /// hair palette (:448-450).
    /// </summary>
    public void ApplyPalette(uint palette, uint color)
    {
        if (palette == 0) return;
        if (OwnerPalette > 0 && palette != HairPalette) palette = (uint)OwnerPalette;
        var row = palettes.BySN((int)palette, (int)color);
        if (row == null) return;
        if (IsEditAvatarColor)
        {
            cust.SetSkinColors((int)row.Ch0, (int)row.Ch1);
            return;
        }
        if (!CanEditWorn) return;
        bool eye = row.PaletteId == HairPalette && isEyeItem(cust.EditItemId);
        cust.DyeWorn(cust.EditItemUid, _ => new EquipColor(Rgb((int)(eye ? row.Eye0 : row.Ch0)), Rgb((int)row.Ch1),
            Rgb((int)(eye ? row.Eye2 : row.Ch2)), row.ColorSN, row.PaletteId));
    }

    /// <summary>
    /// EditItems::SetColors (customize.cpp:460) as Customize::SetColors(color, slot): for an avatar colour item sets
    /// skin slot 0 or 1 (FUN_141423650, itemugcmesh.cpp:560); otherwise CItemExtraData::SetSlotRgbComponent sets one
    /// of the three values (slot 0 to 2) and clears the serial number (-1) and palette id (0).
    /// </summary>
    public void SetColors(int palette, int color)
    {
        if (IsEditAvatarColor)
        {
            if (color is >= 0 and <= 2) cust.SetSkinColor(color == 0 ? 0 : 1, palette);
            return;
        }
        if (!CanEditWorn || color is < 0 or > 2) return;
        int value = palette;
        cust.DyeWorn(cust.EditItemUid, c =>
        {
            var v = Rgb(value);
            return new EquipColor(color == 0 ? v : c.Primary, color == 1 ? v : c.Secondary, color == 2 ? v : c.Tertiary, -1, 0);
        });
    }

    /// <summary>
    /// Customize::GetModifiedAndSelect (@0x140cd2360): Equipment::GetModified (customize.cpp:1253) resets the edit and gives the
    /// worn item when it differs from its copy, else null; the hidden slots go back and the uid is selected. The item carries the
    /// slot 0 colour and the slot's appearance floats as the extra data.
    /// </summary>
    public BeautyColorItem GetModifiedAndSelect(long uid)
    {
        var modified = cust.GetModifiedByUid(uid);
        cust.ResetEdit();
        cust.ReapplyHidden();
        cust.SelectUid(uid);
        if (modified == null) return null;
        var color = modified.Color;
        var appearance = modified.Appearance ?? Array.Empty<float>();
        // The extra data is CItem::GetProxy()->vfunc_5 (uiitemcoloringdialog.cpp:1038), typed by CreateExtraData
        // (itemdata.cpp:1430): the colour, then the slot's floats: hair 14 (itemextradata.cpp:646), face decal 4 (:513), cap 13 (:784).
        // An item whose floats are not the slot's count cannot be written as the client would; it is not sent (no padding).
        // STILL-OPEN: the client always writes the full struct, so such an item should send the slot's default appearance (the
        // CItemExtraData default of the slot, not recovered) instead of staying in the basket; and CHairExtraData::vfunc_6
        // (@0x14059af30, itemextradata.cpp:663) keeps a read value only when FUN_14059d190 / FUN_14059d150 and the m_bUse* flags of
        // the item data allow it, then ClampScales (@0x14059aa20): the read side (ItemReader) takes the floats as they come.
        if (appearance.Length != CreateItem.AppearanceLength(modified.Slot)) return null;
        return new BeautyColorItem(false, false, modified.Uid, modified.Id, w =>
        {
            w.WriteEquipColor(color);
            foreach (float f in appearance) w.WriteFloat(f);
        });
    }

    public bool TryGetEditSlotColor(out uint palette, out uint color)
    {
        palette = color = 0;
        var worn = cust.WornEditItem();
        if (worn == null) return false;
        palette = (uint)worn.Color.PaletteId; color = (uint)worn.Color.Index;
        return true;
    }
}
