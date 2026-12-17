using Godot;
using Ms2.Ui.Items;

namespace Ms2Godot.Ui;

/// <summary>
/// The pet's auto potion (CPet::FUN_140b11180, unit_140b0f4c0_petactor.cpp:656-681) as StateIdlePet::vfunc_3 runs it
/// (stateidle.cpp:812-822): each frame while the own pet idles. The rule pick and its tests are <see cref="PetAutoPotion"/>;
/// the use is CPetManager::UseItemById (petmanager.cpp:675-680, <see cref="PetAutoPotion.Use"/>): the pet bag's item first
/// (CPetInventory::UseItemSkill :644-667), then the inventory's (FUN_140a63000), each through <see cref="UseConsumableItemSkill"/>,
/// which hands the record to MyPC::vfunc_102 directly (not the running skill state's press).
/// </summary>
public partial class HudScene
{
    uint petPotionLast;                     // m_tm10a8 (Unk_IntervalTimer): 0 before the first check
    System.Func<int, bool> petPotionUsable;
    System.Func<uint, ushort, bool> petPotionBuffOn;
    Ms2Godot.Net.LiveSession petPotionLive;

    /// <summary>The auto potion uses so far (the check scenes and live runs read it).</summary>
    internal int PetAutoPotionUses { get; private set; }

    void TickPetAutoPotion()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live == null || hudModel == null || !live.OwnPetIdles) return;          // StateIdlePet's owner test: the own pet (MyPC owner)
        if (live.Me.Dead) return;                                                    // pOwner->IsDead()
        if (live.ContentShutdown.IsShutdown(3)) return;                              // CContentShutdown content 3
        if (!PetAutoPotion.Due(ref petPotionLast, (uint)Time.GetTicksMsec())) return;
        petPotionLive = live;
        petPotionUsable ??= PetPotionUsable;
        var p = hudModel.Player;
        int id = PetAutoPotion.Pick(live.Pets.Options, p.HpCur, p.HpMax, petPotionUsable);
        if (id == 0) return;
        if (hudModel.Tables.Items.Get(id) is not { } data) return;                  // FUN_14053f870
        var level = hudModel.Tables.Skills.Skills.GetSkillLevelData((uint)data.SkillId, (ushort)data.SkillLevel);
        if (!PetAutoPotion.CanUseSkill(live.OwnCurStateIdNow, level?.HasSequenceName ?? false)) return;
        if (GetTree().GetFirstNodeInGroup(Player.Group) is not Player me) return;
        var table = hudModel.Tables.Items;
        var pc = live.OwnItemUsePc();
        var petItem = InventoryCount.FirstById(live.Pets.Inventory?.All, table, id, live.CharacterId, live.ServerTime, pc);   // FindUsableItemById (:252)
        var bagItem = InventoryCount.FirstById(live.Items.All, table, id, live.CharacterId, live.ServerTime, pc);             // FUN_140a5e2e0
        if (petItem == null && bagItem == null) return;
        bool used = PetAutoPotion.Use(petItem != null ? Ms2.Ui.Hud.InventoryController.ToItem(petItem, table) : null,
            bagItem != null ? Ms2.Ui.Hud.InventoryController.ToItem(bagItem, table) : null, i => UseConsumableItemSkill(me, i));
        if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"pet auto potion: item {id} at hp {p.HpCur}/{p.HpMax}{(petItem != null ? " (pet bag)" : "")} used={used}");
        if (used) PetAutoPotionUses++;
    }

    /// <summary>
    /// CPetInventory::UseItemSkill (petmanager.cpp:644-667) and Unk_Inventory::FUN_140a63000 (inventory.cpp:1333-1352) past the
    /// item lookup: the guide's item limit (IsRestricted(8)) refuses with its notice 2184, then <see cref="Ms2.Ui.Skills.SkillCast.ConsumableRequest"/>
    /// (a consumable's level 1 item skill, itemUse set so vfunc_102 finds a pet bag item) goes to MyPC::vfunc_102
    /// (<see cref="UseOwnRecord"/>) directly, also while the own skill state runs.
    /// </summary>
    bool UseConsumableItemSkill(Player me, Ms2.Ui.Items.Item item)
    {
        if (item?.Data == null || item.Uid == 0) return false;
        if (hudModel?.Keys?.ShortcutsRestricted?.Invoke() == true) { hudModel.Keys.ShortcutsRestrictedNotice?.Invoke(); return false; }
        var w = QuickSlotWorld();
        var req = OwnCastRequest(me, 0, 1, 0);
        FillCastWorld(w, me, false);   // the use runs outside any state's input step: the ctor's flags
        return Ms2.Ui.Skills.SkillCast.ConsumableRequest(w, castWorld, req, item.Data, item.Uid).Record is { } r && UseOwnRecord(me, r);
    }

    /// <summary>FUN_140b11c20's per-rule tests past the id and rate: FindItemById finds the item, CItem::CanUseAtLevel(owner level),
    /// the item skill not cooling down (FUN_140b118f0: FUN_141765fe0(skill, 0) &gt; 0) and its additional not on the owner
    /// (HasAdditionalSkill).</summary>
    bool PetPotionUsable(int itemId)
    {
        var live = petPotionLive;
        if (PetBagItemById(live, itemId) is not { Data: { } data }) return false;
        if (!data.IsLevelAllowed(hudModel.Player.Level)) return false;
        if (live.Cooltimes.Remain((uint)data.SkillId, false, (uint)Ms2Godot.Net.LiveSession.CastTick()) > 0f) return false;
        var level = hudModel.Tables.Skills.Skills.GetSkillLevelData((uint)data.SkillId, (ushort)data.SkillLevel);
        if (level == null) return true;                                              // HasAdditionalSkill: no level row, not on
        petPotionBuffOn ??= (buff, lv) => ownBuffs != null && ownBuffs.Has(buff, lv, 0, 1);
        return !PetAutoPotion.HasAdditionalOn(level.Additional, petPotionBuffOn);
    }
}
