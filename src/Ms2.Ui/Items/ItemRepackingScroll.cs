namespace Ms2.Ui.Items;

/// <summary>
/// CItemRePackingScrollData (itemrepackingscrolldata.cpp): one &lt;rePackingScroll&gt; row of Table/itemRePackingScroll.xml as
/// CItemRePackingScrollTable::Load (@0x14061d130, :83) reads it: id, minLv and maxLv (unsigned short), the rank and slot lists
/// (XmlTokenList) and petType (m_nPet 1 when it reads 1).
/// </summary>
public sealed record ItemRepackingScrollData(int Id, int LevelMin, int LevelMax, uint[] Ranks, uint[] Slots, bool Pet);

/// <summary>CItemRePackingScrollTable::Check (@0x14061d670, itemrepackingscrolldata.cpp:145) and the counts it reads.</summary>
public static class ItemRepackingScroll
{
    /// <summary>The codes of <see cref="Check"/>, as the window's key map FUN_140f62710 names them
    /// (s_item_repacking_scroll_error_*).</summary>
    public const int Ok = 0, InvalidTarget = 1, InvalidTargetData = 2, ImpossibleSlot = 3, ImpossibleRank = 4, ImpossibleLevel = 5,
        InvalidScroll = 7, NotLimitTradable = 8, Tradable = 9, RemainCount = 10, NotUnlockItem = 0xb;

    /// <summary>CFeatureManager feature 0xa4: a pet row is usable.</summary>
    public const int PetFeature = 0xa4;

    /// <summary>
    /// CItemRePackingScrollTable::Check (@0x14061d670), in its order: no item 1; no row 7; the item not usable
    /// (CItem::FUN_140528980: expired and neither a pet nor a maid summon; <see cref="ItemLevels.Usable"/>) or damaged
    /// (FUN_140527030, <see cref="ItemOptionReader.IsDamaged(Ms2.Net.Packets.EquipItem, UiModel)"/>) 2; an enchant whose history is off 10; no data 2; the item names repack scrolls (rePackingScrollID) and the row
    /// is not one of them 1; a plain row: the equip subtype not in its slots 3; a pet row: feature 0xa4 off 7, not a pet 3; the
    /// rarity not in the ranks 4; the level limit outside minLv-maxLv 5; a transfer type other than 3 or 5 (FUN_14053d800) 8; no
    /// transfer block 2; a trade count left 9; bound (FUN_140634230) 1; no repack left 10; locked (lock state 1, or an unlock time
    /// after the server time <paramref name="now"/>) 11. Else 0. The music score half of FUN_140528980 is left out: a score item
    /// is neither an equip nor a pet, so it fails at the slot or the pet test instead (3, a refusal all the same).
    /// </summary>
    public static int Check(Item item, ItemRepackingScrollData row, Func<int, bool> featureOn, long now)
    {
        if (item == null) return InvalidTarget;
        if (row == null) return InvalidScroll;
        var d = item.Data;
        if (d == null) return InvalidTargetData;
        if (!ItemLevels.Usable(item, now) || ItemOptionReader.IsDamaged(item.Record, featureOn)) return InvalidTargetData;
        var r = item.Record;
        if (r != null && !r.Enchant.HistoryEnabled) return RemainCount;                // CItemEnchantInfo::IsEnabled
        if (d.RePackingScrollIds.Length != 0 && Array.IndexOf(d.RePackingScrollIds, row.Id) == -1) return InvalidTarget;
        if (!row.Pet)
        {
            if (Array.IndexOf(row.Slots, (uint)d.EquipSubtype) == -1) return ImpossibleSlot;
        }
        else
        {
            if (!featureOn(PetFeature)) return InvalidScroll;
            if (!d.IsPetItem) return ImpossibleSlot;
        }
        if (Array.IndexOf(row.Ranks, (uint)item.Rarity) == -1) return ImpossibleRank;
        if (d.LevelLimit < row.LevelMin || d.LevelLimit > row.LevelMax) return ImpossibleLevel;
        if (!ItemTradeRules.IsTradeCounted(d)) return NotLimitTradable;
        if (r == null) return InvalidTargetData;                                        // GetTransfer: a made item has none
        if (r.Transfer.Count > 0) return Tradable;
        if (Bound(r)) return InvalidTarget;
        if (RemainingCount(item) == 0) return RemainCount;
        if (item.LockState == 1 || item.UnlockTime > now) return NotUnlockItem;
        return Ok;
    }

    /// <summary>FUN_140634230 / FUN_140634290 (itemsocketsystemutil.cpp:2500): the transfer is bound (IsBound), or the socket
    /// holds a bound gem (HasBoundGem).</summary>
    public static bool Bound(Ms2.Net.Packets.EquipItem r) =>
        r.Transfer.HasBinding || (r.Socket?.Gems.Any(g => g != null && g.GemId != 0 && ItemTradeRules.GemBound(g)) ?? false);

    /// <summary>CItem::GetRemainingRePackingCount (item.cpp:1216): the repack limit less the transfer max, at least 0.</summary>
    public static int RemainingCount(Item item) =>
        Math.Max(0, (item.Data?.RePackingLimitCount ?? 0) - (item.Record?.Transfer.Max ?? 0));
}
