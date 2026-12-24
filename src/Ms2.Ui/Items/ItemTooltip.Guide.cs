namespace Ms2.Ui.Items;

/// <summary>"itemGuideDescription", the guide text of an item (FUN_1409d0a80, astooltip.cpp:2178) and of an item id
/// (FUN_1409d5b70, :2925). Both take their lines from the helpers here.</summary>
public sealed partial class ItemTooltip
{
    /// <summary>The most box contents the guide text lists besides the ones showTooltip 1 always shows (:2241).</summary>
    const int GachaGuideMax = 15;

    /// <summary>ASTooltip m_50 (FUN_1409dbc30, astooltip.cpp:506): the text the shop tooltip appends to the guide
    /// description (the missing achievement requirement); set before filling.</summary>
    public string ShopGuideText;

    /// <summary>
    /// FUN_1409d0a80 (astooltip.cpp:2178), "itemGuideDescription". A designed item (<see cref="UgcOwnText"/>) has no guide
    /// text, a written custom score common 0x9bf, a multi-ride item with feature 0xad its guideDescription and
    /// s_multi_riding_item_desc; these three end with the owned count (<see cref="OwnedCountLine"/>). Every other item has
    /// its guideDescription, then by kind: a gacha box (type 0x1a) its contents (<see cref="GachaGuideLines"/>), a billboard
    /// item the levels it needs, any other the object rights (<see cref="InstallRights"/>) and an install item's housing lines
    /// (<see cref="InstallGuideLines"/>: without a housing row the member is left out) and owned count, or a box item's
    /// expiry notice (<see cref="BoxHasExpiringItem"/>). <see cref="ShopGuideText"/> comes last.
    /// </summary>
    public void SetItemGuideDescription(Item item)
    {
        var d = item.Data;
        string text;
        if (OwnGuideText(item) is { } own) text = OwnedCountLine(item, own);
        else
        {
            text = Tables.ItemDescription(d.Id, "guideDescription");
            if (d.Type == 0x1a) text += GachaGuideLines(d, item.ExpiryTime);
            else if (d.FunctionName == "InstallBillBoard") text += BillboardLevelText();
            else
            {
                text = InstallRights(d.InstallObjCode, text);
                if (d.IsInstallItem)
                {
                    var house = model.Housing?.Invoke() is { InOwnersHouse: true } h ? h : null;    // FUN_140930c50
                    if (!InstallGuideLines(d.Id, house, ref text)) return;
                    if (house == null) text = OwnedCountLine(item, text);
                }
                else if (d.Type == 0x19 && BoxHasExpiringItem(d, item.ExpiryTime))
                    text += "\n" + Common("s_item_end_time_tooltip_expiration_notice");
            }
        }
        Data["itemGuideDescription"] = WithShopGuideText(text);
    }

    /// <summary>
    /// FUN_1409d5b70 (astooltip.cpp:2925), "itemGuideDescription" by id: the string table's guideDescription with an install
    /// object's rights; for an install item (<see cref="InstallGuideLines"/>, always over the own grade and trophies) the
    /// housing level and trophy lines, the member left out when it has no housing row; then <see cref="ShopGuideText"/>. The
    /// client lists no box contents, billboard levels, counts or expiry notice here.
    /// </summary>
    void SetGuideDescriptionById(ItemData d)
    {
        string text = InstallRights(d.InstallObjCode, Tables.ItemDescription(d.Id, "guideDescription"));
        if (d.IsInstallItem && !InstallGuideLines(d.Id, null, ref text)) return;
        Data["itemGuideDescription"] = WithShopGuideText(text);
    }

    string WithShopGuideText(string text) => string.IsNullOrEmpty(ShopGuideText) ? text : AppendLine(text, ShopGuideText);

    static string AppendLine(string text, string line) => string.IsNullOrEmpty(text) ? line : text + "\n" + line;

    /// <summary>The guide text of an item that does not use the table's alone (:2186-2211), null for any other.</summary>
    string OwnGuideText(Item item)
    {
        var d = item.Data;
        if (d.HasCubeTextureMesh || d.IsUgcType) return UgcOwnText(item) == null ? null : "";
        if (IsWrittenCustomScore(item)) return Tables.Common(0x9bf) ?? "";
        if (d.IsMultiRideItem && model.IsFeatureEnabled(0xad))
            return Tables.ItemDescription(d.Id, "guideDescription") + Common("s_multi_riding_item_desc");
        return null;
    }

    /// <summary>
    /// The description of an item with a design of its own (FUN_1409d0710, :2137-2153, and the same test in FUN_1409d0a80): an
    /// item with a cube texture mesh or of type 0x16 whose UGC look is still the template (CUgcItemLook::FUN_1408934f0: uid 1
    /// or state 1) has common 0xf3, one whose look has a local path (GetLocalPath) none (""). Null: the item data's text.
    /// </summary>
    string UgcOwnText(Item item)
    {
        if (!item.Data.HasCubeTextureMesh && !item.Data.IsUgcType) return null;
        if (item.Record is not { HasUgc: true, Ugc: { } look }) return null;
        if (look.Uid == 1 || look.State == 1) return Tables.Common(0xf3) ?? "";
        return UgcProductIcons.LocalPath(look).Length > 0 ? "" : null;
    }

    /// <summary>Common 0x6fd over the stock (FUN_141901f70, with the placed ones while building) and the owned count
    /// (FUN_141901d20), after a line break; the text alone without a local player or when both are 0 (:2215-2226, :2329-2341).</summary>
    string OwnedCountLine(Item item, string text)
    {
        if (!model.HasLocalPlayer) return text;
        long ugc = item.Record?.Ugc?.Uid ?? 0;
        int owned = model.CubeOwnedCount?.Invoke(item.ItemId, item.Uid, ugc) ?? 0;
        int stock = model.CubeStockCount?.Invoke(item.ItemId, item.Uid, ugc) ?? 0;
        return owned > 0 || stock > 0 ? AppendLine(text, Format(Tables.Common(0x6fd), stock, owned)) : text;
    }

    /// <summary>The level (DAT_143ab2964) and adventure level (DAT_143ab2970) a billboard needs, each only when set (:2261-2267);
    /// the strings bring their own line breaks.</summary>
    string BillboardLevelText()
    {
        var (level, adventure) = model.SpammerMinLevels?.Invoke() ?? default;
        return (level > 0 ? CommonF("s_special_item_billboard_tooltip_limit_defence_spamer_level", level) : "")
            + (adventure > 0 ? CommonF("s_special_item_billboard_tooltip_limit_defence_spamer_adventure_level", adventure) : "");
    }

    /// <summary>The objCode rights of the guide description (astooltip.cpp:2932-2938 and :2271-2278): FormatStringId(0xafa)
    /// of the text with HasStateChangePermission, then FormatStringId(0xaf9) of that with IsTriggerControlEnabled.</summary>
    string InstallRights(int objCode, string text)
    {
        var (stateChange, triggerControl) = Tables.ObjectCubeRights(objCode);
        if (stateChange) text = Format(Tables.Common(0xafa), text);
        if (triggerControl) text = Format(Tables.Common(0xaf9), text);
        return text;
    }

    /// <summary>
    /// The install item lines (astooltip.cpp:2939-2972 and :2279-2328), false with no housing row (the client returns before
    /// setting the member): with feature 0xdb, an interiorLevel above 0 and priceCount 1, the level (raised to the
    /// category's interior requireLevel) above the housing grade adds BlockFormat(0x6fa, level); a missing trophy adds
    /// s_construct_require_trophy with GetRequireAchieveText when that is not empty. In an owner's house
    /// (<paramref name="house"/>, the bag item only) the grade is the owner's (DAT_143ab2940) and the trophy is missing when it
    /// is in the set the house sent (DAT_143ab32d8); else the own grade and the own cleared trophies.
    /// </summary>
    bool InstallGuideLines(int itemId, HousingState house, ref string text)
    {
        var h = Tables.Housing?.Get(itemId);
        if (h == null) return false;
        int level = h.InteriorLevel;
        if (model.IsFeatureEnabled(CubeLock.HousingLevelFeature) && level > 0 && h.MoneyType == 1)
        {
            if (Tables.CubeInteriors?.RequireLevel(h.CategoryIndex) is { } require && require > level) level = require;
            if (level > (house?.OwnerGrade ?? model.HousingGrade?.Invoke() ?? 0)) text = AppendLine(text, Format(Tables.Common(0x6fa), level));
        }
        bool missing = house != null ? house.OwnerTrophies.Contains(((int)h.TrophyId, (int)h.TrophyLevel))
            : model.IsAchieveGradeCleared?.Invoke((int)h.TrophyId, (int)h.TrophyLevel) != true;
        if (missing)
        {
            string trophy = model.RequireAchieveText?.Invoke((int)h.TrophyId, (int)h.TrophyLevel) ?? "";
            if (trophy.Length != 0) text = AppendLine(text, CommonF("s_construct_require_trophy", trophy));
        }
        return true;
    }

    /// <summary>A gacha box's lines (:2235-2259): s_gachaitem_acquire, its contents and s_gachaitem_open_desc, with the expiry
    /// notice when one of them expires; "" when the box lists nothing.</summary>
    string GachaGuideLines(ItemData box, long expiry)
    {
        string items = GachaContents(box, expiry, out bool expiring);
        if (items.Length == 0) return "";
        string text = "\n\n" + Common("s_gachaitem_acquire") + "\n" + items + "\n" + Common("s_gachaitem_open_desc");
        return expiring ? text + "\n" + Common("s_item_end_time_tooltip_expiration_notice") : text;
    }

    /// <summary>
    /// FUN_1409dfba0 (astooltip.cpp:4466): the contents of a box (ItemFunction::GetBoxId, GetBoxItems without the hidden rows)
    /// for the player's job group and gender. They are taken in the order of FUN_1409e7a40 (showTooltip 1 first, then the lower
    /// rank), one per name, the showTooltip 1 rows all and the others up to <see cref="GachaGuideMax"/> in all, and listed in the
    /// order of FUN_1409e7930 (the higher rank first, then showTooltip 1), each "- name" in its rank's colour, with
    /// s_item_end_time_tooltip_expiration_prefix when it expires. <paramref name="expiring"/> is set by the rows read, also by
    /// one that is not listed. Our sorts keep the table's order of equal rows, as the client's does for the short lists.
    /// The GMS2 client (@0x1405451a0) marks the items that have a period of their own, whatever the box's.
    /// </summary>
    string GachaContents(ItemData box, long expiry, out bool expiring)
    {
        expiring = false;
        if (box.FunctionName.Length == 0) return "";
        int boxId = BoxId(box, Tables);
        if (boxId <= 0) return "";
        // ItemDropContext without a player: job 0, gender 2
        var (job, gender) = model.HasLocalPlayer ? (model.Player.JobGroup, model.Player.Gender) : (0, 2);
        var drops = new List<ItemDropEntry>();
        Tables.IndividualDrops.GetBoxItems(Tables.Items, boxId, job, gender, true, drops);
        bool follow = FollowsEndDate(box);
        var names = new HashSet<string>();
        var picked = new List<(ItemDropEntry Drop, string Name, bool Expires)>();
        foreach (var drop in drops.OrderByDescending(e => e.Tooltip == 1).ThenBy(e => e.Rank))
        {
            if (Tables.Items.Get(drop.ItemId) is not { } data) continue;
            string name = Tables.ItemName(drop.ItemId);
            if (names.Contains(name)) continue;
            // the box's own period counts here (:4508), the item's in BoxHasExpiringItem
            bool expires = box.Gms2 != null ? data.HasPeriod
                : drop.LifeType != 0 || box.HasPeriod || IsExpiring(follow, expiry, box.ExpirationType, drop.LifeType, data.ExpirationType);
            expiring |= expires;
            if (drop.Tooltip != 1 && picked.Count >= GachaGuideMax) continue;
            names.Add(name);
            picked.Add((drop, name, expires));
        }
        var text = new System.Text.StringBuilder();
        foreach (var (drop, name, expires) in picked.OrderByDescending(e => e.Drop.Rank).ThenByDescending(e => e.Drop.Tooltip == 1))
            text.Append("<FONT color='#").Append(Tables.Items.TextColor(drop.Rank).ToString("x")).Append("'>- ")   // FUN_14183e9c0
                .Append(expires ? CommonF("s_item_end_time_tooltip_expiration_prefix", name) : name).Append("\n</FONT>");
        return text.ToString();
    }

    /// <summary>
    /// FUN_1409e0450 (astooltip.cpp:4562): whether a box item (type 0x19) holds an item that expires, for a local player. The
    /// box is the function's last word, or for an xml function its individualDropBoxId with isFollowEndDate.
    /// The GMS2 client reads no isFollowEndDate.
    /// </summary>
    bool BoxHasExpiringItem(ItemData box, long expiry)
    {
        if (!model.HasLocalPlayer) return false;
        bool words = box.FunctionArgs.Count > 0;
        int boxId = words ? box.FunctionArgInt(box.FunctionArgs.Count - 1, 0) : box.HasFunctionXml ? box.FunctionXmlInt("individualDropBoxId") : 0;
        if (boxId == 0) return false;
        bool follow = !words && box.Gms2 == null && FollowsEndDate(box);
        var drops = new List<ItemDropEntry>();
        if (!Tables.IndividualDrops.GetBoxItems(Tables.Items, boxId, model.Player.JobGroup, model.Player.Gender, true, drops)) return false;
        foreach (var drop in drops)
            if (Tables.Items.Get(drop.ItemId) is { } data
                && (drop.LifeType != 0 || data.HasPeriod || IsExpiring(follow, expiry, box.ExpirationType, drop.LifeType, data.ExpirationType)))
                return true;
        return false;
    }

    static bool FollowsEndDate(ItemData box) => box.HasFunctionXml
        && box.FunctionXmlString("isFollowEndDate") is var v && (v.Equals("true", StringComparison.OrdinalIgnoreCase) || ItemData.Atoi(v) != 0);

    /// <summary>IsExpiring (item.cpp:1645): an item that takes the box's end date (<paramref name="follow"/>) while the box has
    /// one; a drop life of 3 (weekly) or 4 (monthly) from a box of the same kind; or, without a drop life, an item of the box's
    /// expiration type.</summary>
    static bool IsExpiring(bool follow, long expiry, int boxType, int lifeType, int itemType)
    {
        if (follow && expiry > 0) return true;
        if (lifeType != 0) return (lifeType == 3 && boxType == 1) || (lifeType == 4 && boxType == 2);
        return itemType != 0 && itemType == boxType;
    }
}
