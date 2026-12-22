using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Hud;

namespace Ms2.Ui.Items;

/// <summary>
/// CItemBreakIngredientTable (ms2/commonfiles/item.cpp): what breaking an item gives. LoadBreakItems (@0x14052e010) reads
/// Table/itemBreakIngredient.xml's available &lt;item&gt; rows by ItemID (not 0), each with its IngredientItemID{n} /
/// IngredientCount{n} pairs from 1 up to the first pair with a 0; LoadGachaBoxes (@0x14052e490) gives every gacha box its
/// coin item and amount. Read on first use.
/// </summary>
public sealed class ItemBreakIngredientTable
{
    /// <summary>Precompiled Lua globals ItemBreak_luckyBagCoupon_ID and ItemBreak_freeluckyBagCoupon_ID.</summary>
    public const int LuckyBagCouponId = 40100027, FreeLuckyBagCouponId = 40100032;
    /// <summary>Precompiled Lua calcMeratSkinItemBreakRefundPercent (CLua::CalcMeratSkinItemBreakRefundPercent, luautil.cpp): 75
    /// in the KMS chunk; the GMS2 chunk returns 0 when its g_locale (set_locale) is NA.</summary>
    public static int SkinBreakRefundPercent(bool isNaLocale) => isNaLocale ? 0 : 75;

    readonly PackSet packs;
    readonly GachaBoxTable gacha;
    readonly ItemDataTable itemData;
    readonly bool isNaLocale;
    Dictionary<int, IReadOnlyList<(int ItemId, int Count)>> items;

    public static readonly ItemBreakIngredientTable Empty = new(null, GachaBoxTable.Empty);

    public ItemBreakIngredientTable(PackSet packs, GachaBoxTable gacha, ItemDataTable itemData = null, bool isNaLocale = false)
    {
        this.packs = packs;
        this.gacha = gacha;
        this.itemData = itemData;
        this.isNaLocale = isNaLocale;
    }

    /// <summary>GetBreakItem (@0x14052e650): the item's row, null for none.</summary>
    public IReadOnlyList<(int ItemId, int Count)> BreakItem(int itemId) => Items().TryGetValue(itemId, out var r) ? r : null;

    /// <summary>GetGachaBox (@0x14052e730): the box's coin item and amount, null for no box.</summary>
    public IReadOnlyList<(int ItemId, int Count)> GachaBox(int boxId) =>
        gacha.Coin(boxId) is { } c ? new[] { c } : null;

    /// <summary>
    /// Port of precompiled Lua <c>calcMeratSkinItemBreakReward(category, grade, value, skinType)</c> (CLua::CalcMeratSkinItemBreakReward
    /// @0x140678e40, luautil.cpp:994). On GMS2 (NA locale) returns empty; on KMS returns the skin break reward item and count
    /// for skinType 1..5 and 99 (count 0 for 99, still a non-empty entry).
    /// </summary>
    public static (int ItemId, int Count)? CalcMeratSkinReward(int skinType, int grade, bool isNaLocale)
    {
        if (isNaLocale) return null;
        return skinType switch
        {
            1 => (LuckyBagCouponId, grade == 3 ? 10 : grade >= 4 ? 20 : 1),
            2 => (LuckyBagCouponId, grade == 1 ? 4 : grade == 2 ? 5 : grade == 3 ? 10 : grade >= 4 ? 20 : 1),
            3 or 4 => (FreeLuckyBagCouponId, grade == 1 ? 1 : grade == 2 ? 2 : grade == 3 ? 3 : grade >= 4 ? 4 : 1),
            5 => (LuckyBagCouponId, grade == 1 ? 1 : grade == 2 ? 2 : grade == 3 ? 3 : grade >= 4 ? 4 : 1),
            99 => (LuckyBagCouponId, 0),
            _ => null,
        };
    }

    /// <summary>
    /// CItemBreakManager::HasBreakReward skin branch (itembreakmanager.cpp:303-310): true when skinType != 0 and
    /// CalcMeratSkinItemBreakReward produces a non-empty ingredient list.
    /// </summary>
    public static bool HasMeratSkinBreakReward(ItemData data, int grade, bool isNaLocale) =>
        data != null && data.SkinType != 0 && CalcMeratSkinReward(data.SkinType, grade, isNaLocale) != null;

    /// <summary>
    /// FUN_140530c90 (@0x140530c90, itembreakmanager.cpp:230-266): skin break reward calculation.
    /// Requires feature 0x3a and skinType != 0; adds CalcMeratSkinReward plus socket-unlock refund
    /// (GetSocketUnlockCost scaled by <see cref="SkinBreakRefundPercent"/> per open socket, clamped to at least 1 per socket)
    /// merged by item id. At 0 percent every refund count is 0 (:252) and CIngredientContainer::Merge (commonstruct_wa.cpp:269)
    /// skips an entry without a count, so nothing is added.
    /// </summary>
    public static IReadOnlyList<(int ItemId, int Count)> CalcSkinIngredients(
        ItemData data, int grade, int openSockets, bool skinFeature, bool isNaLocale, ItemDataTable items)
    {
        if (data == null || !skinFeature || data.SkinType == 0) return null;
        var list = new List<(int ItemId, int Count)>();
        if (CalcMeratSkinReward(data.SkinType, grade, isNaLocale) is { } baseReward)
            list.Add(baseReward);
        int percent = SkinBreakRefundPercent(isNaLocale);
        if (openSockets > 0 && percent != 0)
        {
            var extra = SocketUnlockPage.UnlockCost(grade, data.LevelLimit, data.SkinType, isNaLocale ? 1 : 0);
            foreach (var (tag, rawCount) in extra)
            {
                int ingId = items != null ? items.TagItemId(tag) : 0;
                if (ingId == 0) continue;
                int perSocket = Math.Max(1, rawCount * percent / 100);
                int amount = perSocket * openSockets;
                int existing = list.FindIndex(x => x.ItemId == ingId);
                if (existing >= 0) list[existing] = (ingId, list[existing].Count + amount);
                else list.Add((ingId, amount));
            }
        }
        return list.Count > 0 ? list : null;
    }

    /// <summary>
    /// GetIngredients (@0x14052e810, item.cpp:2999-3020): the item's row (<see cref="BreakItem"/>). Without a row, returns
    /// null when the item has no data or EnableBreak is 0 or 2; for a skin item computes <see cref="CalcSkinIngredients"/>
    /// (FUN_140530c90, itembreakmanager.cpp:230).
    /// </summary>
    public IReadOnlyList<(int ItemId, int Count)> Ingredients(int itemId, int grade, int sockets, bool skinFeature = true)
    {
        var direct = BreakItem(itemId);
        if (direct != null) return direct;
        var d = itemData?.Get(itemId);
        if (d == null || d.EnableBreak is 0 or 2) return null;
        return d.HasSkinType ? CalcSkinIngredients(d, grade, sockets, skinFeature, isNaLocale, itemData) : null;
    }

    Dictionary<int, IReadOnlyList<(int, int)>> Items() => items ??= LoadItems();

    // built whole, then published by one write: a thread that finds it set reads every row (GameTables.Shared)
    Dictionary<int, IReadOnlyList<(int, int)>> LoadItems()
    {
        var items = new Dictionary<int, IReadOnlyList<(int, int)>>();
        string path = packs == null ? null : TablePath.Resolve(packs, "itembreakingredient.xml");   // GetXmlPath("Table", ...)
        XDocument doc = path == null ? null : GameStrings.Parse(packs.Read("Xml", path));
        if (doc?.Root is not { Name.LocalName: "ms2" } root) return items;
        foreach (var e in root.Elements("item"))
        {
            if (!FeatureElements.IsAvailable(packs, e)) continue;
            int id = ItemData.Atoi((string)e.Attribute("ItemID") ?? "0");
            if (id == 0) continue;
            var list = new List<(int, int)>();
            for (int n = 1; ; n++)
            {
                int ing = ItemData.Atoi((string)e.Attribute("IngredientItemID" + n) ?? "0");
                int count = ItemData.Atoi((string)e.Attribute("IngredientCount" + n) ?? "0");
                if (ing == 0 || count == 0) break;
                list.Add((ing, count));                                          // CIngredientContainer::FUN_14026bbf0
            }
            items[id] = list;                                                    // m_mapBreak.SetAt
        }
        return items;
    }
}
