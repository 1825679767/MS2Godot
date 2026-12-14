using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2.Ui.Skills;

/// <summary>
/// The item part of MyPC::vfunc_102 (mypc.cpp:1168-1193) for a record that came from an item, and the bind box's yes
/// (UIMessageBox::HandleUseBindItemSkillButton @0x1419fdbe0, uimessagebox.cpp:1836-1865).
/// </summary>
public static class ItemSkillBind
{
    /// <summary>s_strUseBindItemSkill (mypc.cpp:846), which UIMessageBox::HandlePlainTag answers (uimessagebox.cpp:1048-1052).</summary>
    public const string Tag = "useBindItemSkill";

    public enum Step { Go, Refused, Ask }

    /// <summary>
    /// An item kind skill (FUN_1407e9d70) with no item uid is refused (:1168); with one, the item is found (<see cref="Find"/>),
    /// none refuses (:1175). A found item that is not a pet item, whose record does not skip the check (m_bNoBindCheck,
    /// <see cref="CastRecord.NoBindCheck"/>), binds on use (rule 8) and is not bound yet is asked about first (<see cref="Step.Ask"/>);
    /// else the cast goes on.
    /// </summary>
    public static Step Check(CastRecord r, Func<long, Item> find, Func<long, Item> findPet = null)
    {
        if (r.Skill.IsItemKind && r.ItemUid == 0) return Step.Refused;
        if (r.ItemUid == 0) return Step.Go;
        if (Find(r, find, findPet) is not { } item) return Step.Refused;
        return !item.Data.IsPetItem && !r.NoBindCheck && InventoryController.NeedsBindConfirm(item) ? Step.Ask : Step.Go;
    }

    /// <summary>:1172-1174: the record's item in the bag (<paramref name="find"/>, g_143ab2a90.FindItemByUid), else, for a record of
    /// an item use (m_bStorageItem, <see cref="CastRecord.Flag"/>: CPetInventory::UseItemSkill and FUN_140a63000 set it), the pet
    /// bag's (<paramref name="findPet"/>, CPetInventory::GetItemByUid).</summary>
    public static Item Find(CastRecord r, Func<long, Item> find, Func<long, Item> findPet = null) =>
        find(r.ItemUid) ?? (r.Flag ? findPet?.Invoke(r.ItemUid) : null);

    /// <summary>The box of :1180-1189: the bind-on-use box of the item (type 0x11, the player's name in the text, the item's
    /// entry, the yes / no labels) with this tag and the skill id appended.</summary>
    public static MessageBoxData Box(UiModel model, Item item, uint skillId)
    {
        var box = InventoryEquip.BindBox(model, item, InventoryController.BindOnUseKey, Tag);
        box.Append(skillId);
        return box;
    }
}
