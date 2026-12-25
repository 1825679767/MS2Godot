namespace Ms2.Ui.Items;

/// <summary>
/// ASSlot's item path (ms2/client/ms2/asitemslot.cpp): the members ASSlot::FUN_1409c3860 (:1262) sets on a slot object
/// for an item, in its order, as (name, value) pairs for <see cref="UiHost.Obj"/>. Ported: 1 (the item) and 0x10 (the count),
/// which ItemInfoSlot's item slots use (ItemSlotBinder: 0x11), and the rest of the inventory's 0x1c01f (InvenSlot::vfunc_8,
/// invenslot.cpp:1601): 2, 4, 8, 0x2000, 0x4000, 0x8000, 0x10000, 0x20000, 0x40000; 0x400 (the npc shop's rows, 0x415); 0x20 (the worn mark: the limit break bag's 0x525); 0x80 (the equip slot hint: SetSlotHintString, :982, :1360); 0x800 (the item name: the trade slots' 0x1c81f); 0x100 (the uid: the item preview's 0xd01); and 0x1000 (the
/// category name: the Meret market register dialog's 0x1d15, uimeratmarketregisterdialog.cpp:788). Any other flag throws until its branch is. Live session look-ups come from <see cref="Sources"/> (with table defaults for gemstone/lapenshard levels and <see cref="UiModel.QuestItemLinks"/> fallback for quest marks); a null host look-up sets nothing.
/// </summary>
public static class ItemSlot
{
    /// <summary>The flags <see cref="Build"/> handles.</summary>
    /// <remarks>0x40 is not tested by FUN_1409c3860 (asitemslot.cpp:1262-1384); EquipSlot / GemSlot pass it (0x49).</remarks>
    public const int Ported = 0x1 | 0x2 | 0x4 | 0x8 | 0x10 | 0x20 | 0x40 | 0x80 | 0x100 | 0x400 | 0x800 | 0x1000 | 0x2000 | 0x4000 | 0x8000 | 0x10000 | 0x20000 | 0x40000;
    /// <summary>The feature FUN_1409c3860 tests for pet ranks (CFeatureManager::IsFeatureEnabled(0x8c)).</summary>
    public const int PetRankFeature = 0x8c;

    /// <summary>Host look-ups and overrides for slot badges and state; null leaves host-only members out (table look-ups fall back to <see cref="UiModel.Tables"/>).</summary>
    public sealed class Sources
    {
        /// <summary>FUN_140626f20 (itemsocketsystemutil.cpp:205): a gemstone's level from the gemstone upgrade table.</summary>
        public Func<int, int> GemstoneLevel;
        /// <summary>CItemLapenshardTable::GetLevel (itemlapensharddata.cpp:356).</summary>
        public Func<int, int> LapenshardLevel;
        /// <summary>FUN_1409c2af0 (:1032): the item skill's (remaining, total) cooldown for the local player (JobSystem /
        /// SkillSystem), null when it shows none.</summary>
        public Func<Item, (float Remain, float Total)?> SkillCooldown;
        /// <summary>GetItemUsableState (unit_141274d10_uihelpers.cpp:480) for the local player: 1 lock, 2 disable, 3 condition
        /// lock, else 0. Its Unk_Inventory::GetItemUseError (inventory.cpp:1578) reads the player's gender, job, level, PC-bang
        /// and VIP state, the wedding and learned emotions.</summary>
        public Func<Item, int> UsableState;
        /// <summary>CQuestManager::FUN_1416ce6a0 (questmanager_2.cpp:1280): 0 a quest can begin with the item, 1 one in
        /// progress uses it, else neither.</summary>
        public Func<Item, int> QuestMark;
        /// <summary>The flag-8 colour: for an item whose model head has the customize colour (ItemModelHead flag10,
        /// itemdatastruct.cpp:935, itemmodel/*.xml), CItemExtraData::GetCurrentRgbComponent(0); null = none.</summary>
        public Func<Item, uint?> Color;
        /// <summary>FUN_1409c34e0 (:1197): in the inventory's break / lock / extraction modes (UIInventoryDialog::GetMode
        /// 1-5) an item the mode cannot take is sealed; mode 0 sets nothing.</summary>
        public Func<Item, bool> Sealed;
        /// <summary>CPetManager::GetSummonUid: the summoned pet's item uid (0 = none).</summary>
        public Func<long> SummonUid;
        /// <summary>PC::GetEquipByUid (pc.cpp:1334) of the local player: the uid is worn on any equipment layer.</summary>
        public Func<long, bool> Wears;
    }

    /// <summary>SetItemQuestMark's "none" value (4).</summary>
    public const int NoQuestMark = 4;

    /// <summary>SetItemQuestMark's value (CQuestManager::FUN_1416ce6a0): 0 a quest can begin with the item, 1 one in progress uses it, else 4.</summary>
    public static int QuestMarkOf(Item item, UiModel model, Sources sources) =>
        sources?.QuestMark != null
            ? sources.QuestMark(item)
            : model.QuestItemLinks?.Invoke(item) is { Count: > 0 } links ? ItemTooltip.QuestItemState(links) : NoQuestMark;

    /// <summary>
    /// FUN_1409c3860 (:1262) for <paramref name="item"/>; <paramref name="hasPlayer"/> is a local player being there
    /// (WorldService::GetLocalPlayer, which ItemInfoSlot::vfunc_8 passes). Returns false (the client's 0) without an item.
    /// </summary>
    public static bool Build(List<(string, object)> slot, Item item, bool hasPlayer, int flags, UiModel model, Sources sources = null) =>
        Build(slot, item, hasPlayer, flags, model, sources, out _);

    /// <summary><see cref="Build(List{ValueTuple{string, object}}, Item, bool, int, UiModel, Sources)"/> that also hands back the quest mark it drew (4 without the 0x4000 flag).</summary>
    public static bool Build(List<(string, object)> slot, Item item, bool hasPlayer, int flags, UiModel model, Sources sources, out int questMark)
    {
        questMark = NoQuestMark;
        if (item?.Data == null) return false;
        if ((flags & ~Ported) != 0) throw new NotImplementedException($"ASSlot::FUN_1409c3860 flags 0x{flags & ~Ported:x}");
        var data = item.Data;
        if ((flags & 1) != 0)
        {
            slot.Add(("itemID", (uint)data.Id));                                   // SetItemID: SetMemberUInt
            slot.Add(("itemGrade", item.Rarity));                                  // SetItemGrade: FUN_1409adc90 (int)
            slot.Add(("index", item.Slot));                                        // SetIndex
            if (model.IsFeatureEnabled(PetRankFeature))
            {
                if (data.IsPetItem)
                {
                    slot.Add(("itemPetRank", item.Rarity));                        // SetItemPetRankAndDisableShadow (:897)
                    slot.Add(("dropShadowDisable", 1));                            // DisableDropShadow
                }
            }
            else slot.Add(("itemPet", data.IsPetItem ? 1 : 0));
            slot.Add(("itemPetSkin", data.GemSubtype == 11 ? 1 : 0));
            slot.Add(("itemCash", data.IsCashItem ? 1 : 0));
            slot.Add(("itemSkin", data.HasSkinType ? 1 : 0));
            slot.Add(("itemPcBang", data.PCBang ? 1 : 0));                         // SetItemPcBang(bool): SetIntMember(b != false)
            slot.Add(("itemVIP", data.Vip ? 1 : 0));
            slot.Add(("itemWedding", data.Wedding ? 1 : 0));
            slot.Add(("iconPath", item.GetIconPath(model.Tables)));                // SetIconPathString: SetWStringMember
            if (item.UgcTag != 0) slot.Add(("ugctag", item.UgcTag));               // SetUgcTag (:1000): not for 0
            if (hasPlayer) SkillCooldown(slot, item, model, sources);
            // SetItemEnchant (:1081): a level above 0 is "enchant", with "enchantBroken" for a damaged item
            if (item.EnchantLevel > 0)
            {
                if (ItemOptionReader.IsDamaged(item.Record, model)) slot.Add(("enchantBroken", 1));
                slot.Add(("enchant", item.EnchantLevel));
            }
            if (item.UnlimitedEnchantLevel > 0) slot.Add(("unlimited", item.UnlimitedEnchantLevel));   // SetItemUnlimitedEnchant (:1101)
            IconLock(slot, item, model);
            slot.Add(("itemPiece", data.IsPieceItem ? 1 : 0));
            // SetGemstoneLevel (:1112) / SetLapenshardLevel (:1123): FUN_1409c48f0("enchant", ushort level), not for 0
            if (data.IsGemstone)
            {
                int gem = sources?.GemstoneLevel != null ? sources.GemstoneLevel(data.Id) : model.Tables.GemstoneUpgrades.Level(data.Id);
                if ((ushort)gem != 0) slot.Add(("enchant", (ushort)gem));
            }
            if (data.IsLapenshard)
            {
                int lapen = sources?.LapenshardLevel != null ? sources.LapenshardLevel(data.Id) : model.Tables.Lapenshards.Level(data.Id);
                if ((ushort)lapen != 0) slot.Add(("enchant", (ushort)lapen));
            }
            Season(slot, data, model.Tables.GachaBoxes);
        }
        if ((flags & 0x400) != 0) slot.Add(("disableDrag", 1));                     // DisableDrag (:946)
        if ((flags & 0x800) != 0) slot.Add(("itemName", ItemTooltip.FormatName(model.Tables, item)));   // SetItemName(CItem::FUN_140527b10) (:1305)
        // SetItemEquip (:1306): an equipment item the local MyPC wears (GetEquipByUid); nothing otherwise
        if ((flags & 0x20) != 0 && hasPlayer && data.IsEquip && sources?.Wears is { } wears && wears(item.Uid))
            slot.Add(("itemEquip", 1));
        if ((flags & 0x10000) != 0 && data.IsPetItem && sources?.SummonUid is { } summon && item.Uid == summon())
            slot.Add(("itemSummon", 1));                                           // SetItemSummon
        if ((flags & 2) != 0)
        {
            if (item.IsNew) slot.Add(("itemNew", 1));                              // SetItemNew
            else if (item.IsEvent) slot.Add(("itemEvent", 1));                     // SetItemEvent
        }
        if ((flags & 4) != 0)
        {
            slot.Add(("level", (uint)data.LevelLimit));                            // GetRequiredLevel (item.cpp:1251): limit.levelLimit
            // the usable state for a MyPC and an item whose type is not 0x13 (CItemData::FUN_14053c8b0, itemdata.cpp:594)
            if (hasPlayer && data.Type != 0x13 && sources?.UsableState is { } usable)
                switch (usable(item))
                {
                    case 1: slot.Add(("itemLock", 1)); break;                      // SetItemLock
                    case 2: slot.Add(("disable", 1)); break;                       // SetDisable
                    case 3: slot.Add(("itemConditionLock", 1)); break;             // SetItemConditionLock
                }
        }
        if ((flags & 8) != 0 && sources?.Color?.Invoke(item) is uint color) slot.Add(("itemColor", color));   // SetItemColor
        // SetItemCountFromItem (:873): "{0}" of the count for a stackable item, else ""
        if ((flags & 0x10) != 0) slot.Add(("itemCount", data.IsStackable ? item.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) : ""));
        if ((flags & 0x80) != 0) slot.Add(("slotHint", SlotHint(item, model)));   // SetSlotHintString(Name_14021c050(pItem->FUN_140526c30())) (:982, :1360)
        if ((flags & 0x100) != 0) slot.Add(("itemGUID", MailTexts.IdText(item.Uid)));   // SetItemGUID(FUN_141b71910(uid)) (:1361)
        if ((flags & 0x1000) != 0) slot.Add(("itemCategory", CategoryName(item.ItemId, model)));   // SetItemCategory (:1366)
        if ((flags & 0x2000) != 0) slot.Add(("dropShadowDisable", 1));              // DisableDropShadow (:1372)
        if ((flags & 0x4000) != 0)                                                  // SetItemQuestMark (:1175)
        {
            int mark = questMark = QuestMarkOf(item, model, sources);
            switch (mark)
            {
                case 0: slot.Add(("questBeginAble", 1)); break;
                case 1: slot.Add(("questProgress", 1)); break;
            }
        }
        if ((flags & 0x8000) != 0 && sources?.Sealed?.Invoke(item) == true) slot.Add(("itemSeal", 1));   // FUN_1409c34e0
        if ((flags & 0x20000) != 0) slot.Add(("enchant", 0));                       // ClearEnchant (:1378)
        if ((flags & 0x40000) != 0) slot.Add(("gradeBG", 0));                        // ClearGradeBG (:1380)
        return true;
    }

    /// <summary>
    /// ASSlot::SetItemById (@0x1409c4510, asitemslot.cpp:1431): the members of a slot for an item id at a rank with no item behind it
    /// (a reward, a gift): the id and grade, the pet rank (feature 0x8c) or pet flag, the cash / skin / PC bang / VIP / wedding flags,
    /// the icon path, the name (FUN_141811980(1, id)), the count (SetItemCountValue @0x1409c2190: only above 0, as text), the drag
    /// disabled, the gemstone and lapenshard level, the season and the piece flag. False (the client's 0) when the id has no data.
    /// </summary>
    public static bool BuildById(List<(string, object)> slot, int itemId, int rank, uint count, UiModel model, Sources sources = null)
    {
        var data = model.Tables.Items.Get(itemId);
        if (data == null) return false;
        slot.Add(("itemID", (uint)itemId));                                        // SetItemID
        slot.Add(("itemGrade", rank));                                             // SetItemGrade
        if (model.IsFeatureEnabled(PetRankFeature))
        {
            if (data.IsPetItem)
            {
                slot.Add(("itemPetRank", rank));                                   // SetItemPetRankAndDisableShadow (:897)
                slot.Add(("dropShadowDisable", 1));
            }
        }
        else slot.Add(("itemPet", data.IsPetItem ? 1 : 0));                        // SetItemPet
        slot.Add(("itemCash", data.IsCashItem ? 1 : 0));
        slot.Add(("itemSkin", data.HasSkinType ? 1 : 0));
        slot.Add(("itemPcBang", data.PCBang ? 1 : 0));
        slot.Add(("itemVIP", data.Vip ? 1 : 0));
        slot.Add(("itemWedding", data.Wedding ? 1 : 0));
        slot.Add(("iconPath", data.IconPath));                                     // SetIconPathString
        slot.Add(("itemName", model.Tables.ItemName(itemId)));                     // SetItemName(FUN_141811980(1, id))
        if (count > 0) slot.Add(("itemCount", count.ToString(System.Globalization.CultureInfo.InvariantCulture)));   // SetItemCountValue
        slot.Add(("disableDrag", 1));                                              // DisableDrag
        if (data.IsGemstone)
        {
            int gem = sources?.GemstoneLevel != null ? sources.GemstoneLevel(itemId) : model.Tables.GemstoneUpgrades.Level(itemId);
            if ((ushort)gem != 0) slot.Add(("enchant", (ushort)gem));
        }
        if (data.IsLapenshard)
        {
            int lapen = sources?.LapenshardLevel != null ? sources.LapenshardLevel(itemId) : model.Tables.Lapenshards.Level(itemId);
            if ((ushort)lapen != 0) slot.Add(("enchant", (ushort)lapen));
        }
        Season(slot, data, model.Tables.GachaBoxes);                               // SetItemSeason
        slot.Add(("itemPiece", data.IsPieceItem ? 1 : 0));                         // SetItemPiece
        return true;
    }

    /// <summary>ASSlot::SetSlotHintString(Name_14021c050(pItem->FUN_140526c30())) (@0x1409c2820, asitemslot.cpp:982, :1360):
    /// CItem::m_68 (item.cpp:280, :2782-2785) is 5 (RH) for a one-handed weapon of subtype 0x1f / 0x22 (unless worn in another
    /// hand, e.g. LH), else the item model's first slot group (GetFirstGroupType); formatted by Name_14021c050.</summary>
    public static string SlotHint(Item item, UiModel model)
    {
        if (item?.Data == null) return "";
        int slot = item.Data.EquipSubtype is 0x1f or 0x22
            ? (item.Record is { Slot: > 0 and < Ms2.Net.Packets.EquipSlot.Unknown } ? (int)item.Record.Slot : 5)
            : model?.Tables.ItemModels.Get(item.Data.ItemPreset)?.FirstSlotType ?? 0;
        return ItemModelTable.SlotName(slot);
    }

    /// <summary>CStringTable::FUN_141812f60 (@0x141812f60, stringtable.cpp:886): "" without item data, the empty common
    /// string (GetStringCommon(0)) for an item without an equipment kind (GetEquipSubtype 0: not equipment), else the kind's
    /// name in string table 8 (slotName, FUN_141811980(8, kind)).</summary>
    public static string CategoryName(int itemId, UiModel model)
    {
        var data = model.Tables.Items.Get(itemId);
        if (data == null) return "";
        int kind = data.EquipSubtype;
        return kind == 0 ? model.Tables.Common(0) : model.Tables.SlotName(kind);
    }

    /// <summary>FUN_1409c2af0 (:1032): only for an item with a skill (not a lapenshard) and a cooldown.</summary>
    static void SkillCooldown(List<(string, object)> slot, Item item, UiModel model, Sources sources)
    {
        if (item.Data.IsLapenshard || item.Data.SkillId == 0) return;
        if (sources?.SkillCooldown?.Invoke(item) is not { } cd) return;
        slot.Add(("remainTime", (double)cd.Remain));                              // SetRemainTime: SetMemberFloat
        slot.Add(("totalTime", (double)cd.Total));
        // SetCooldownStrings (:1072): GetStringCommon 0x5cb/0x5ca/0x5cc/0x5ce
        slot.Add(("cooldownSecStr", model.Tables.Common("s_word_sec") ?? ""));
        slot.Add(("cooldownMinStr", model.Tables.Common("s_word_min") ?? ""));
        slot.Add(("cooldownHourStr", model.Tables.Common("s_word_hour") ?? ""));
        slot.Add(("cooldownDayStr", model.Tables.Common("s_word_day") ?? ""));
    }

    /// <summary>FUN_1409c1f40 (:812): unlocked with a pending unlock time shows the unlock icon; lock state 1 the lock.</summary>
    static void IconLock(List<(string, object)> slot, Item item, UiModel model)
    {
        if (item.LockState == 0 && item.UnlockTime > new DateTimeOffset(model.Now).ToUnixTimeSeconds())
        {
            slot.Add(("itemIconLock", false));
            slot.Add(("itemIconUnLock", true));
            return;
        }
        slot.Add(("itemIconLock", item.LockState == 1));
        slot.Add(("itemIconUnLock", false));
    }

    /// <summary>SetItemSeason (:1145): an OpenGachaBox item's box, or the box a coin item buys; its season number when
    /// the box shows it on the icon.</summary>
    static void Season(List<(string, object)> slot, ItemData data, GachaBoxTable table)
    {
        int season = data.OpenGachaBoxParam0;
        if (table.IsCoinItem(data.Id)) season = table.RandomBoxIdByCoinItem(data.Id);
        if (season == 0 || !table.IsSeasonNumberOnIcon(season)) return;
        slot.Add(("itemSeason", table.SeasonText(season)));
    }
}
