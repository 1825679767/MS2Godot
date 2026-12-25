using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Ui.Skills;

/// <summary>
/// The quick slot edits the skill slots send (unnamed/unit_14092f420_accountsessionstate.cpp): putting a skill or item on a
/// slot (FUN_14092f690) and emptying one (SendKeyTableMode5). Both check, then send KeyTable unless the skill system holds a
/// skill set (FUN_140930d70, <see cref="SlotWorld.SkillSetActive"/>), and return whether the slot takes the change.
/// A tutorial's limits 10 to 12 (CGuideManager::IsRestricted, <see cref="SlotWorld.GuideLimited"/>) refuse an edit with the
/// <see cref="ItemRestrictedNotice"/>; an edit that passes plays the click (PlaySystemSound), with a skill set held too.
/// </summary>
public static class QuickSlotEdit
{
    /// <summary>FUN_141275260(0x9a7, 1, 1): the notice of a passive skill put on a quick slot.</summary>
    public const int PassiveNotice = 0x9a7;
    /// <summary>The system sound of a taken edit (:402, :465, :490).</summary>
    public const string EditSound = "button_click";
    /// <summary>CFeatureManager feature 0xd3: a lapenshard item is not put on a quick slot by a skill drop.</summary>
    public const int LapenshardFeature = 0xd3;

    /// <summary>
    /// FUN_14092f690 @0x14092f690 (:352) with (skill, item, uid, page, slot index):
    /// - first the tutorial's limits (:354-368): ShortcutModify refuses every slot, ShortcutModifyExceptIndex8 / 9 every slot
    ///   but that one;
    /// - a skill: its row must exist; a passive skill (SkillData::FUN_1407e9de0, commonfiles/skilloverlapcompare.cpp:1053,
    ///   main type 6) gives the 0x9a7 notice; with feature 0xd3, an item of that id in the bag (FUN_140a5e2e0) that is a
    ///   lapenshard refuses;
    /// - else an item: its data, from the bag item of that uid (FindItemByUid) or else the item id's (FUN_14053f870), must
    ///   exist and pass FUN_14053e460 (<see cref="Items.ItemData.IsQuickSlotUsable"/>);
    /// - then mode 3 (<see cref="KeyTableSetQuickSlotRequest"/>) unless a skill set is held. Returns true (1).
    /// </summary>
    public static bool Add(SlotWorld w, Func<int, bool> feature, Action<IOutPacket> send, Action<int> notice,
        int skillId, int itemId, long itemUid, int page, int slot)
    {
        if (w.GuideLimited((int)Guide.GuideLimit.ShortcutModify)
            || w.GuideLimited((int)Guide.GuideLimit.ShortcutModifyExceptIndex8) && slot != 8
            || w.GuideLimited((int)Guide.GuideLimit.ShortcutModifyExceptIndex9) && slot != 9)
        {
            notice?.Invoke(ItemRestrictedNotice);
            return false;
        }
        if (skillId != 0)
        {
            var row = w.Tables.GetSkillData((uint)skillId);
            if (row == null) return false;
            if (row.IsPassive)
            {
                notice?.Invoke(PassiveNotice);
                return false;
            }
            if (feature(LapenshardFeature))
            {
                var bagItem = FindItem(w, i => i.Id == itemId);
                if (bagItem != null && w.ItemData(bagItem.Id) is { IsLapenshard: true }) return false;
            }
        }
        else
        {
            var bagItem = FindItem(w, i => i.Uid == itemUid);
            var data = bagItem != null ? w.ItemData(bagItem.Id) : w.ItemData(itemId);
            if (data == null || !data.IsQuickSlotUsable) return false;
        }
        UiSound.Play(EditSound);
        if (!w.SkillSetActive) send(new KeyTableSetQuickSlotRequest((short)page, skillId, itemId, itemUid, slot));
        return true;
    }

    /// <summary>FUN_141275260(0x9a6, 1, 1): the notice of an item put on full quick slots.</summary>
    public const int SlotsFullNotice = 0x9a6;

    /// <summary>
    /// FUN_14092fac0 @0x14092fac0 (:418) with (skill, item, uid, page), the bag's right click of a quick slot item: the main
    /// player info's quick slots all holding a skill (UIMainPlayerInfo::FUN_1419f29c0, <paramref name="slotsFull"/>; false
    /// without that dialog) give the 0x9a6 notice; then the skill and item checks of <see cref="Add"/>; then any of the
    /// tutorial's limits 10 to 12 refuses (:459: the slot is the server's choice, so no slot is let through); then mode 4
    /// (<see cref="KeyTableAddQuickSlotRequest"/>: the server puts it on the page's first free slot) unless a skill set is
    /// held. Returns true (1).
    /// </summary>
    public static bool Append(SlotWorld w, Func<int, bool> feature, Action<IOutPacket> send, Action<int> notice, bool slotsFull,
        int skillId, int itemId, long itemUid, int page)
    {
        if (slotsFull) { notice?.Invoke(SlotsFullNotice); return false; }
        if (skillId != 0)
        {
            var row = w.Tables.GetSkillData((uint)skillId);
            if (row == null) return false;
            if (row.IsPassive) { notice?.Invoke(PassiveNotice); return false; }
            if (feature(LapenshardFeature))
            {
                var bagItem = FindItem(w, i => i.Id == itemId);
                if (bagItem != null && w.ItemData(bagItem.Id) is { IsLapenshard: true }) return false;
            }
        }
        else
        {
            var bagItem = FindItem(w, i => i.Uid == itemUid);
            var data = bagItem != null ? w.ItemData(bagItem.Id) : w.ItemData(itemId);
            if (data == null || !data.IsQuickSlotUsable) return false;
        }
        if (w.GuideLimited((int)Guide.GuideLimit.ShortcutModify)
            || w.GuideLimited((int)Guide.GuideLimit.ShortcutModifyExceptIndex8)
            || w.GuideLimited((int)Guide.GuideLimit.ShortcutModifyExceptIndex9))
        {
            notice?.Invoke(ItemRestrictedNotice);
            return false;
        }
        UiSound.Play(EditSound);
        if (!w.SkillSetActive) send(new KeyTableAddQuickSlotRequest(page, new QuickSlotEntry(skillId, itemId, itemUid)));
        return true;
    }

    /// <summary>
    /// SendKeyTableMode5 @0x14092fef0 (:481) with (skill, item, uid, page, slot index): an empty slot (all three 0) is 0;
    /// the tutorial's limit ShortcutModify refuses (:485; the limits of slot 8 and 9 do not);
    /// else mode 5 (<see cref="KeyTableRemoveQuickSlotRequest"/>) unless a skill set is held, and after that send
    /// CKeyTable::FUN_14142f470(page, slot) (<paramref name="afterSend"/>, <see cref="PutBackJobItem"/>). Returns true (1).
    /// </summary>
    public static bool Remove(SlotWorld w, Action<IOutPacket> send, Action<int> notice, int skillId, int itemId, long itemUid,
        int page, int slot, Action afterSend = null)
    {
        if (skillId == 0 && itemUid == 0 && itemId == 0) return false;
        if (w.GuideLimited((int)Guide.GuideLimit.ShortcutModify))
        {
            notice?.Invoke(ItemRestrictedNotice);
            return false;
        }
        UiSound.Play(EditSound);
        if (!w.SkillSetActive)
        {
            send(new KeyTableRemoveQuickSlotRequest((short)page, skillId, itemUid));
            afterSend?.Invoke();
        }
        return true;
    }

    /// <summary>The shown quick slot count HasSkillSlotMatch walks (0x19).</summary>
    public const int ShownSlotCount = 25;
    static readonly int[] MatchOrder = { 4, 5, 6, 7, 0, 1, 2, 3, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24 };

    /// <summary>CKeyTable::FUN_141432650 @0x141432650 (client/ms2/keytable.cpp:2719): the fixed quick slot of a job item
    /// (20000028 or 20000982: 8; 20000022 or 20000692: 9), else -1.</summary>
    public static int JobItemSlot(int itemId) => itemId switch
    {
        0x1312d1c or 0x13130d6 => 8,
        0x1312d16 or 0x1312fb4 => 9,
        _ => -1,
    };

    /// <summary>CKeyTable::HasSkillSlotMatch @0x14142e7c0 (keytable.cpp:1755): one of the first <paramref name="count"/> shown
    /// slots (in the order 4-7, 0-3, 8-24) holds the item id, the skill or the uid (each only when not 0).</summary>
    public static bool HasSlotMatch(Func<int, QuickSlotEntry> shown, int skillId, int itemId, long itemUid, int count)
    {
        if (count > ShownSlotCount) count = ShownSlotCount;
        for (int i = 0; i < count; i++)
        {
            var e = shown(MatchOrder[i]);
            if (itemId != 0 && e.ItemId == itemId) return true;
            if (skillId != 0 && e.SkillId == skillId) return true;
            if (itemUid != 0 && e.ItemUid == itemUid) return true;
        }
        return false;
    }

    /// <summary>The first shown slot (in the order 4-7, 0-3, 8-24) with nothing on it, or -1.</summary>
    public static int FirstFreeSlot(Func<int, QuickSlotEntry> shown)
    {
        foreach (int i in MatchOrder)
            if (shown(i).IsEmpty) return i;
        return -1;
    }

    /// <summary>The uid a quick slot keeps of an item put there without a chosen slot. Korean client (InvenSlot::vfunc_14 case 7,
    /// invenslot.cpp:960): 0 for a consumable (FUN_14053d270, type 2) whose skill is not of the item count kinds (FUN_1407e9ea0),
    /// else the item's. Global client (the same case, and UIMainPlayerInfo::vfunc_2): 0 for an item of subtype 2
    /// (IsSubtype2ItemId @gms 0x140346a90) unless level 1 of its skill consumes the item (<see cref="SkillLevelData.UseItem"/>).</summary>
    public static long SlotUid(SlotWorld w, Items.ItemData d, int skillId, long itemUid) =>
        (d.IsGms2File ? d.Subtype == 2 && w.Tables?.GetSkillData((uint)skillId)?.GetLevelData(1) is not { UseItem: true }
            : d.IsConsumable && w.Tables?.GetSkillData((uint)skillId)?.IsItemCountKind != true) ? 0 : itemUid;

    /// <summary>The quests a job must have been rewarded for before its job item goes on its quick slot by itself
    /// (CKeyTable::FUN_14142f1c0, keytable.cpp: Rune Blader 90, Soul Binder 110, Striker 100).</summary>
    public static bool JobItemQuestsDone(int jobGroup, Func<int, bool> questRewarded) => jobGroup switch
    {
        90 => questRewarded(90000414) && questRewarded(90000415),
        110 => questRewarded(90000444),
        100 => questRewarded(90000431),
        _ => true,
    };

    /// <summary>
    /// CKeyTable::FUN_14142f470 @0x14142f470 (keytable.cpp:1976) with (page, slot): for each bag item of category 10
    /// (GetItemsInCategory, in slot order) whose job slot (<see cref="JobItemSlot"/>) is <paramref name="slot"/> and that no
    /// shown slot holds (<see cref="HasSlotMatch"/> over 25), the page's slot takes it (<paramref name="put"/>: SetAt, and on the
    /// current page the shown slot with SetFixed(0) and vfunc_10), then <paramref name="rebuildActionKeyMaps"/> runs
    /// CKeyTable::RebuildActionKeyMaps (@0x1414321f0, keytable.cpp:2654), then <see cref="Add"/> sends it. <paramref name="shown"/>
    /// reads the shown slots as they are: the removed slot still holds its old entry (SkillSlot::vfunc_17 empties it with
    /// vfunc_11 only after SendKeyTableMode5), so removing the job item itself does not put it back. True when one was put back.
    /// </summary>
    public static bool PutBackJobItem(SlotWorld w, Func<int, bool> feature, Action<IOutPacket> send, Action<int> notice,
        Func<int, QuickSlotEntry> shown, Action<int, QuickSlotEntry> put, int page, int slot, Action rebuildActionKeyMaps = null)
    {
        bool any = false;
        foreach (var item in w.Inventory.Where(i => w.TabOf(i.Id) == 10).OrderBy(i => i.InventorySlot))
        {
            if (w.ItemData(item.Id) is not { } d) continue;
            int skillId = d.SkillId, itemId = item.Id;
            long itemUid = item.Uid;
            int jobSlot = JobItemSlot(itemId);
            if (jobSlot == -1 || slot != jobSlot) continue;
            if (HasSlotMatch(shown, skillId, itemId, itemUid, ShownSlotCount)) continue;
            put(slot, new QuickSlotEntry(skillId, itemId, itemUid));
            rebuildActionKeyMaps?.Invoke();
            any = true;
            Add(w, feature, send, notice, skillId, itemId, itemUid, page, slot);
        }
        return any;
    }

    /// <summary>FUN_140d73bc0(0x2e8, 0, 0, ""): the notice box of a ride item with a UGC mesh but no UGC id dropped on a slot.</summary>
    public const int RideUgcNotice = 0x2e8;

    /// <summary>
    /// SkillSlot::vfunc_18 @0x14175d530 (client/ms2/skillslot.cpp:561-604), a bag slot (InvenSlot) dropped on a quick slot:
    /// FindItemByUid of the slot's uid must find an item whose data passes FUN_14053e460
    /// (<see cref="Items.ItemData.IsQuickSlotUsable"/>); its skill is FUN_141769320's (<see cref="ItemSkillId"/>);
    /// - a ride item with a UGC mesh (HasCubeTextureMesh) and no UGC id (HasUgcId, item.cpp:1350) is refused with the
    ///   <see cref="RideUgcNotice"/> box;
    /// - else a lapenshard goes on as its skill alone (item id and uid 0), refused for a PC that has not equipped it
    ///   (MyPC::FUN_14152f860) or whose lapenshard row's equip mask is not 1;
    /// - then <see cref="Add"/> on the slot. The taken entry, else null (the slot keeps its entry; there is no swap).
    /// </summary>
    public static QuickSlotEntry? AddFromInventory(SlotWorld w, Func<int, bool> feature, Action<IOutPacket> send, Action<int> notice,
        Action<int> noticeBox, long uid, int page, int slot)
    {
        var item = uid == 0 ? null : FindItem(w, i => i.Uid == uid);
        if (item == null || w.ItemData(item.Id) is not { IsQuickSlotUsable: true } d) return null;
        int skillId = ItemSkillId(w, d), itemId = item.Id;
        long itemUid = uid;
        bool usable = true;
        if (d.IsRideItem)
        {
            if (d.HasCubeTextureMesh && item.Ugc is not { Uid: > 0 })
            {
                usable = false;
                noticeBox?.Invoke(RideUgcNotice);
            }
        }
        else if (d.IsLapenshard)
        {
            itemId = 0;
            itemUid = 0;
            if (w.HasPc)
            {
                if (!w.LapenshardEquipped(item.Id)) usable = false;
                if (w.LapenshardEquipMask(item.Id) != 1) usable = false;
            }
        }
        if (!usable || !Add(w, feature, send, notice, skillId, itemId, itemUid, page, slot)) return null;
        return new QuickSlotEntry(skillId, itemId, itemUid);
    }

    /// <summary>FUN_141769320 @0x141769320 (skillslot.cpp:2865): a ride item's skill is SummonRideSkillID, a pet item's
    /// SummonPetSkillID, a type 5 (skill) item's GlideItemSkillID (or the item's own skill when the skill table holds it,
    /// as on GMS2 per-skill rows where each glide item names its own gosGlide skill; INFERRED from the data, STILL-OPEN: the
    /// GMS2 client's FUN_141769320 is not in the restored source), else the item's own skill.</summary>
    public static int ItemSkillId(SlotWorld w, Items.ItemData d) =>
        d.IsRideItem ? w.SummonRideSkill : d.IsPetItem ? w.SummonPetSkill
        : d.Type == 5 ? (d.SkillId != 0 && w.Tables?.GetSkillData((uint)d.SkillId) != null ? d.SkillId : w.GlideItemSkill)
        : d.SkillId;

    /// <summary>FUN_141275260(2184, 1, 1): guide restriction 8 notice when using an item skill (inventory.cpp:1315).</summary>
    public const int ItemRestrictedNotice = 2184;

    /// <summary>
    /// FUN_14092f4e0 @0x14092f4e0 (unit_14092f420_accountsessionstate.cpp:314-335), the skill by id that a clicked keyless quick
    /// slot (SkillSlot::vfunc_13, skillslot.cpp:444) and the fishing bait (fishingmanager.cpp:993) use:
    /// 1. g_143ab2a90.FUN_140a62d30 (inventory.cpp:1310-1329): the bag item of the skill (FindItemBySkillId,
    ///    <see cref="BagItemOfSkill"/>); guide limit 8 gives notice 2184 and 0; a consumable, skill or ride item is cast by
    ///    <paramref name="useItem"/> (the skill at level 1 with the row's sequence flag and the item uid, no skill swap, then
    ///    vfunc_102); its result when not 0 ends here (:316-317).
    /// 2. Every 0 of step 1 (no item, the limit, another item kind, no row, a refused record or vfunc_102's 0) falls through to
    ///    the job skill (:318-331, <see cref="JobSkillUse"/>): <paramref name="useJob"/> with the remap (MyPC::FUN_141525480).
    /// True when either went.
    /// </summary>
    public static bool UseSkillById(SlotWorld w, uint skillId, Func<bool> itemRestricted, Action<int> restrictedNotice,
        Func<EquipItem, bool> useItem, Func<bool, bool> useJob)
    {
        if (BagItemOfSkill(w, skillId) is { } item && w.ItemData(item.Id) is { } d)
        {
            if (itemRestricted?.Invoke() == true) restrictedNotice?.Invoke(ItemRestrictedNotice);   // inventory.cpp:1315
            else if ((d.IsConsumable || d.IsSkillItem || d.IsRideItem) && useItem(item)) return true;
        }
        return JobSkillUse(w, skillId, out bool remap) && useJob(remap);
    }

    /// <summary>
    /// The job branch of FUN_14092f4e0 (unit_14092f420_accountsessionstate.cpp:320-331): a skill JobSystemCli has learnt
    /// (vfunc_2) whose level row's skill is not blocked (m_bBlocked, the charging skill flag, Combo.ChargingSkill) casts through
    /// MyPC::FUN_141525480 with <paramref name="remap"/> = that level's HasSequenceName, true when the book has no level row.
    /// </summary>
    public static bool JobSkillUse(SlotWorld w, uint skillId, out bool remap)
    {
        remap = false;
        if (w.Jobs == null || !w.Jobs.IsLearned(skillId)) return false;
        var lv = w.Jobs.LevelData(skillId);
        if (lv is { Combo.ChargingSkill: true }) return false;
        remap = lv?.HasSequenceName ?? true;
        return true;
    }

    /// <summary>
    /// MyPC::vfunc_104 @0x1415219d0 (client/ms2/mypc.cpp:1687-1700), a key's quick slot item: a non-zero
    /// <paramref name="itemUid"/> (CKeyTable::GetQuickSlotItemUidByKey) is looked up in the bag (FindItemByUid); a found item the
    /// player cannot use (MyPC::CanUseItem, <see cref="SlotWorld.CanUse"/>) or whose data has a function (CItemData::HasFunction)
    /// refuses the press (<paramref name="refused"/>, the request returns 0); else its data's skill. 0 when no item is found, so the
    /// caller falls through to the key's skill (GetSkillIdByKey, :1701).
    /// </summary>
    public static int KeyItemSkill(SlotWorld w, long itemUid, out bool refused)
    {
        refused = false;
        var item = SkillSlotState.FindByUid(w, itemUid);   // no closure: the held key asks this each frame
        if (item == null) return 0;
        var d = w.ItemData(item.Id);
        if (!w.CanUse(item) || d == null || d.HasFunction)
        {
            refused = true;
            return 0;
        }
        return d.SkillId;
    }

    /// <summary>FUN_141275260(0xe6, 1, 1) (keytable.cpp:999): the notice when a pressed quick-slot item is absent from the bag.</summary>
    public const int MissingItemNoticeId = 0xe6;

    /// <summary>What <see cref="ResolveQuickSlotItemKey"/> asks the host to run for a quick-slot item key press.</summary>
    public enum QuickSlotItemKeyOutcome
    {
        /// <summary>Empty slot, unknown item data, or a non-function bag item (falls through to skill cast).</summary>
        None,
        /// <summary>CKeyTable::FUN_14142bb10 (keytable.cpp:980-989): item found in the bag and HasFunction -> UseItem(item, 0).</summary>
        UseFunctionItem,
        /// <summary>CKeyTable::FUN_14142bb10 (keytable.cpp:991-996): absent from the bag, tag 0xd9 and arg 0 == "ugcevent".</summary>
        UgcOxEvent,
        /// <summary>CKeyTable::FUN_14142bb10 (keytable.cpp:997-1000): absent from the bag -> notice 0xe6.</summary>
        MissingItemNotice,
    }

    /// <summary>
    /// CKeyTable::FUN_14142bb10 (@0x14142bb10, client/ms2/keytable.cpp:919-932, :969) entry and per-key gates:
    /// FUN_141431fc0 (<paramref name="actionKeys"/>), local player present, not in cube mode, camera mode not 6 or 7,
    /// and the key is not a dialog short key (<paramref name="isShortKey"/>). Zero allocations.
    /// </summary>
    public static bool CanRunQuickSlotItemKeys(bool actionKeys, bool hasPlayer, bool inCubeMode, int cameraMode, bool isShortKey) =>
        actionKeys && hasPlayer && !inCubeMode && cameraMode is not (6 or 7) && !isShortKey;

    /// <summary>
    /// CKeyTable::FUN_14142bb10 (@0x14142bb10, client/ms2/keytable.cpp:971-1002) for a pressed quick slot holding
    /// <paramref name="itemId"/> / <paramref name="itemUid"/>: looks up by uid (Unk_Inventory::FindItemByUid, :977),
    /// else first usable item of <paramref name="itemId"/> in the bag (Unk_Inventory::FUN_140a5e2e0 @0x140a5e2e0,
    /// inventory.cpp:650-668, checking PC::CanUseItem). A found item with <see cref="ItemData.HasFunction"/> gives
    /// <see cref="QuickSlotItemKeyOutcome.UseFunctionItem"/> (UseItem(item, 0)); a found non-function item gives
    /// <see cref="QuickSlotItemKeyOutcome.None"/> so MyPC::vfunc_104 can cast its skill; an absent item gives
    /// <see cref="QuickSlotItemKeyOutcome.UgcOxEvent"/> for tag 0xd9 with arg0 "ugcevent" else
    /// <see cref="QuickSlotItemKeyOutcome.MissingItemNotice"/> (0xe6). Zero allocations.
    /// </summary>
    public static QuickSlotItemKeyOutcome ResolveQuickSlotItemKey(SlotWorld w, int itemId, long itemUid,
        out EquipItem found, out Items.ItemData data)
    {
        found = null;
        data = null;
        if (w == null || !w.HasPc || itemId == 0) return QuickSlotItemKeyOutcome.None;
        data = w.ItemData(itemId);
        if (data == null) return QuickSlotItemKeyOutcome.None;
        if (w.Inventory is IReadOnlyList<EquipItem> list)
        {
            if (itemUid != 0)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    var it = list[i];
                    if (it != null && it.Uid == itemUid) { found = it; break; }
                }
            }
            if (found == null)
            {
                short bestSlot = short.MaxValue;
                for (int i = 0; i < list.Count; i++)
                {
                    var it = list[i];
                    if (it != null && it.Id == itemId && w.CanUse(it) && (found == null || it.InventorySlot < bestSlot))
                    {
                        found = it;
                        bestSlot = it.InventorySlot;
                    }
                }
            }
        }
        else if (w.Inventory is Dictionary<long, EquipItem>.ValueCollection vals)
        {
            // Concrete struct enumerator over ItemBook.All / ItemBook.Values (0 B; avoids boxing IEnumerator)
            if (itemUid != 0)
            {
                foreach (var it in vals)
                    if (it != null && it.Uid == itemUid) { found = it; break; }
            }
            if (found == null)
            {
                short bestSlot = short.MaxValue;
                foreach (var it in vals)
                {
                    if (it != null && it.Id == itemId && w.CanUse(it) && (found == null || it.InventorySlot < bestSlot))
                    {
                        found = it;
                        bestSlot = it.InventorySlot;
                    }
                }
            }
        }
        else if (w.Inventory != null)
        {
            if (itemUid != 0)
            {
                foreach (var it in w.Inventory)
                    if (it != null && it.Uid == itemUid) { found = it; break; }
            }
            if (found == null)
            {
                short bestSlot = short.MaxValue;
                foreach (var it in w.Inventory)
                {
                    if (it != null && it.Id == itemId && w.CanUse(it) && (found == null || it.InventorySlot < bestSlot))
                    {
                        found = it;
                        bestSlot = it.InventorySlot;
                    }
                }
            }
        }
        if (found != null)
            return data.HasFunction ? QuickSlotItemKeyOutcome.UseFunctionItem : QuickSlotItemKeyOutcome.None;
        if (data.IsUgcMapOX && data.FunctionArgs.Count > 0 && string.Equals(data.FunctionArgs[0], "ugcevent", StringComparison.Ordinal))
            return QuickSlotItemKeyOutcome.UgcOxEvent;
        return QuickSlotItemKeyOutcome.MissingItemNotice;
    }

    /// <summary>The first bag item that matches (Unk_Inventory's lookups walk the bag; the first match is kept).</summary>
    /// <summary>
    /// Unk_Inventory::FindItemBySkillId(skill, 0) (inventory.cpp:570) as FUN_140a62d30 (inventory.cpp:1313) asks it: the first bag
    /// item whose data has the skill, is not a lapenshard and the player can use (<see cref="SlotWorld.CanUse"/>); null for 0.
    /// </summary>
    public static EquipItem BagItemOfSkill(SlotWorld w, uint skill)
    {
        if (skill == 0 || !w.HasPc) return null;
        foreach (var i in w.Inventory)
            if (w.ItemData(i.Id) is { } d && d.SkillId != 0 && d.SkillId == (int)skill && !d.IsLapenshard && w.CanUse(i)) return i;
        return null;
    }

    static EquipItem FindItem(SlotWorld w, Func<EquipItem, bool> match)
    {
        foreach (var i in w.Inventory) if (match(i)) return i;
        return null;
    }
}
