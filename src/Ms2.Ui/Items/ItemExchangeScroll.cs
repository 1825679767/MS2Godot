namespace Ms2.Ui.Items;

/// <summary>Unk_ExchangeItemRef (itemexchangescrolltable.cpp, ctor @0x140595b80): an item id, rank (Unk_ReadRank, 0 when the
/// attribute is empty) and count.</summary>
public readonly record struct ExchangeItemRef(int Id, int Rank, int Count);

/// <summary>
/// CExchangeItemInfo (itemexchangescrolltable.cpp, ctor @0x140595ac0): one &lt;exchange&gt; row of Table/itemExchangeScrollTable.xml
/// as CItemExchangeScrollTable::Load (@0x1405951f0) reads it: id, type (Parse_14021a270: exchange 1, upgrade 2, trading 3, else
/// 0), maxGrade and tradableCountDeduction; the receipe, exchange and requireEquip refs; the require meso (i64) and its item
/// ingredients (CIngredientContainer::FUN_14026b9d0: "id[:tag],rank,count", kept only with three parts and a nonzero id).
/// </summary>
public sealed record ItemExchangeScrollData(int Id, int Type, int MaxGrade, int TradableCountDeduction, ExchangeItemRef Receipe,
    ExchangeItemRef Exchange, ExchangeItemRef RequireEquip, long Meso, IReadOnlyList<MasteryRecipeTable.Ingredient> Require);

/// <summary>The price and requirement rules of UIItemExchangeScrollDialog (uiitemexchangescrolldialog.cpp) over a row.</summary>
public static class ItemExchangeScroll
{
    /// <summary>
    /// A made slot item shown for the upgrade target (FUN_140f53c00's not-required branch, uiitemexchangescrolldialog.cpp:282-292):
    /// the target's enchant level (SetEnchantLevel), its damage (FUN_140527030 on the target, then FUN_14058c870 on the made one: ours
    /// is <paramref name="damaged"/>) and its group 4 (merge) options (CItemStatus::CopyGroup4From). The made item's status is the one a made CItem has
    /// (<paramref name="madeRecord"/>, <see cref="ItemTooltip.MadeRecord"/>); it is built only when there is something to copy,
    /// as a status without one shows the same.
    /// </summary>
    public static void TakeTargetStatus(Item made, Item target, Func<Item, Ms2.Net.Packets.EquipItem> madeRecord, bool damaged = false)
    {
        if (made == null || target == null) return;
        made.EnchantLevel = target.EnchantLevel;
        if (damaged)
        {
            made.Record ??= madeRecord(made);
            if (made.Record.Enchant.HistoryItemId == 0) made.Record.Enchant.HistoryItemId = long.MaxValue;
        }
        var from = target.Record?.Options;
        if (from == null || from.Stat.Length <= 4 || (from.Stat[4].Count == 0 && from.Special[4].Count == 0)) return;
        made.Record ??= madeRecord(made);
        made.Record.Options.CopyGroup4From(from);
    }

    /// <summary>The row types (Parse_14021a270).</summary>
    public const int TypeExchange = 1, TypeUpgrade = 2, TypeTrading = 3;

    /// <summary>Parse_14021a270: the type name of a row.</summary>
    public static int ParseType(string s) => s switch { "exchange" => TypeExchange, "upgrade" => TypeUpgrade, "trading" => TypeTrading, _ => 0 };

    /// <summary>The codes of CheckExchangeRequirements and of the ItemExchange result (u16), as FUN_140f55670 names them.</summary>
    public const int Ok = 0, ScrollInvalid = 1, UpgradeInvalid = 2, MoneyInvalid = 3, CountInvalid = 4, GradeInvalid = 5,
        LockStateItem = 6, CountCheck = 7, Unknown = 8;

    /// <summary>FUN_140f55670 (@0x140f55670): the common string key of a result code (8 and any other: unknown).</summary>
    public static string NoticeKey(int code) => code switch
    {
        Ok => "s_itemslot_exchange_ok",
        ScrollInvalid => "s_itemslot_exchange_scroll_invalid",
        UpgradeInvalid => "s_itemslot_exchange_upgrade_invalid",
        MoneyInvalid => "s_itemslot_exchange_money_invalid",
        CountInvalid => "s_itemslot_exchange_count_invalid",
        GradeInvalid => "s_itemslot_exchange_grade_invalid",
        LockStateItem => "s_itemslot_exchange_lockstate_item",
        CountCheck => "s_itemslot_exchange_count_check",
        _ => "s_itemslot_exchange_unknown",
    };

    /// <summary>ApplyDiscount (@0x1405957d0): the price with a rate (per 10000) taken off.</summary>
    public static long ApplyDiscount(long meso, uint rate) => (long)(meso * (1.0 - rate / 10000.0) + 1e-06);

    /// <summary>CExchangeItemInfo::GetMeso (@0x140595050): the row's meso, discounted when its id has a sale rate.</summary>
    public static long Meso(ItemExchangeScrollData row, int saleRate) =>
        saleRate != 0 ? ApplyDiscount(row.Meso, (uint)saleRate) : row.Meso;

    /// <summary>CExchangeItemInfo::GetTotalMeso (@0x1405950b0): 0 for a count of 0 or less, else GetMeso times the count.</summary>
    public static long TotalMeso(ItemExchangeScrollData row, int saleRate, int n) => n <= 0 ? 0 : Meso(row, saleRate) * n;

    /// <summary>The held count of an ingredient: by tag (GetItemCountByTag) when it has one, else by its id (GetItemCountByFilter
    /// of CIngredientInfo::GetItemId: m_a, nonzero in the table's rows, FUN_14026b9d0 keeping only those).</summary>
    public static int Have(MasteryRecipeTable.Ingredient ing, Func<int, int> countById, Func<int, int> countByTag) =>
        ing.Tag != 0 ? countByTag(ing.Tag) : countById(ing.ItemId);

    /// <summary>
    /// CheckExchangeRequirements (@0x140f52610) with the row's GetMeso, receipe and require (GetExchangeErrorCode @0x140f52520,
    /// no row 1): a price above the money for <paramref name="n"/> 3; fewer receipes than their count times n 1; an ingredient
    /// short of its count times n 4; else 0.
    /// </summary>
    public static int Check(ItemExchangeScrollData row, int saleRate, long money, Func<int, int> countById, Func<int, int> countByTag, uint n)
    {
        if (row == null) return ScrollInvalid;
        long meso = Meso(row, saleRate);
        if (meso > 0 && money < meso * n) return MoneyInvalid;
        if (countById(row.Receipe.Id) < (int)(row.Receipe.Count * n)) return ScrollInvalid;
        foreach (var ing in row.Require)
            if (Have(ing, countById, countByTag) < (int)(ing.Count * n)) return CountInvalid;
        return Ok;
    }

    /// <summary>
    /// GetMaxMakeCount (@0x140f55220) without the scroll test: the receipes held over their count (0 for a count of 0 or less);
    /// the least of that and each ingredient's held over its count; cut to the money over the price when the price for it is
    /// more than the money; then cut to the exchange item's SlotMax (over the exchange count when that is more than 1; 0 with no
    /// item data).
    /// </summary>
    public static int MaxMakeCount(ItemExchangeScrollData row, int saleRate, long money, Func<int, int> countById,
        Func<int, int> countByTag, Func<int, ItemData> itemData)
    {
        if (row == null) return 0;
        int nMax = row.Receipe.Count > 0 ? countById(row.Receipe.Id) / row.Receipe.Count : 0;
        foreach (var ing in row.Require)
        {
            int min = ing.Count > 0 ? Have(ing, countById, countByTag) / ing.Count : 0;
            nMax = Math.Min(nMax, min);
        }
        long price = Meso(row, saleRate);
        if (price > 0 && money < price * nMax) nMax = (int)Math.Min(nMax, money / price);
        int stack = 0;
        if (itemData(row.Exchange.Id) is { } d)
            stack = row.Exchange.Count > 1 ? (int)(d.SlotMax / (uint)row.Exchange.Count) : (int)d.SlotMax;
        return Math.Min(stack, nMax);
    }
}
