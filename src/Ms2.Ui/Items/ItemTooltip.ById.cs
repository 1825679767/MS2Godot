namespace Ms2.Ui.Items;

public sealed partial class ItemTooltip
{
    /// <summary>
    /// FUN_1409e1770 (astooltip.cpp:4808): the item tooltip of an item id at a rank, with no item behind it (a quickslot
    /// item that is gone, a shop product, a reward): false when the item has no data. The class, the pet rank (feature
    /// 0x8c, FUN_1409d7560) or pet flag, the cash / skin / PC bang / VIP / wedding flags, the name (SetItemNameById), the
    /// grade (FUN_1409d55a0: the rank, 1 for 0), kind, movie, housing set block (FUN_1409c8df0), icon path
    /// (FUN_1409d5770), the sell price and trade lines of a new item at the rank (FUN_1409d5860), box and package lists, the description,
    /// guide description (FUN_1409d5b70), stat description (FUN_1409d6120), extra description at level 0 (FUN_1409d64a0),
    /// maid row (FUN_1409d6730), piece flag, data period (FUN_1409d6a40 with 0 minutes), UGC market limit
    /// (SetUgcItemLimitRegister by data, @0x1409d8800), gemstone level, super chat preview, break ingredients at the rank
    /// with no sockets (FUN_1409d8650), ChatEmoticonAdd extra comment (FUN_1409d7630), season and pet skin flag; the align is 7 with flag 0x40 or 2, else 5.
    /// </summary>
    public bool FillById(int itemId, int rank)
    {
        var d = Tables.Items.Get(itemId);
        if (d == null) return false;
        Data["tooltip"] = "export_common_tooltip_kindsItem";                        // SetTooltipClass
        if (model.IsFeatureEnabled(0x8c))
        {
            if (d.IsPetItem) { Data["itemPetRank"] = rank; Data["dropShadowDisable"] = 1; }   // FUN_1409d7560
        }
        else Data["itemPet"] = d.IsPetItem;                                       // SetItemPetFlag
        Data["itemCash"] = d.IsCashItem;                                          // SetItemCashFlag
        Data["itemSkin"] = d.HasSkinType;                                         // SetItemSkinFlag
        Data["itemPcBang"] = d.PCBang ? 1 : 0;                                    // SetItemPcBangFlag
        Data["itemVIP"] = d.Vip;                                                  // SetItemVIPFlag
        Data["itemWedding"] = d.Wedding;                                          // SetItemWeddingFlag
        Data["itemName"] = Tables.ItemName(itemId);                               // SetItemNameById: FUN_141811980(1, id)
        Data["itemGrade"] = rank != 0 ? rank : 1;                                 // FUN_1409d55a0
        Data["itemKinds"] = Kinds(d.IconCode);                                    // FUN_1409d5610
        if ((Flags & 0x40) == 0) Data["itemMovie"] = Tables.TooltipMovie(d);       // SetItemMovie(int) (:2855)
        SetHousingSetItem(itemId);                                                // FUN_1409c8df0
        Data["iconPath"] = d.IconPath;                                            // FUN_1409d5770
        var made = Item.CreatePlain(d, rank);
        if (made != null)                                                         // FUN_1409d5860: SetItemSellPrice of a new CItem at the rank
        {
            SetSellPrice(made);
            SetNotExchange(made);
        }
        SetItemBox(itemId);                                                       // FUN_1409d5920
        SetItemFunctionPackage(itemId);                                           // FUN_1409d7900
        Data["itemDescription"] = Tables.ReservedWords.ReplaceValueWords(           // SetItemDescription(int) (:2916)
            Tables.ItemDescription(itemId, "tooltipDescription"), model.ShownSelfName);
        SetGuideDescriptionById(d);                                               // FUN_1409d5b70
        SetStatDescriptionById(d);                                                // FUN_1409d6120
        SetExtraDescription(d, rank, 0, 0);                                       // FUN_1409d64a0
        SetMaidInfo(made);                                                        // FUN_1409d6730
        Data["itemPiece"] = d.IsPieceItem;                                        // SetItemPiece
        SetDataPeriod(d, 0);                                                      // FUN_1409d6a40
        if (UgcMarketItem(d) && !d.EnableRegisterMeratMarket)                     // SetUgcItemLimitRegister(data) (:3347)
            Data["ugcItemLimitRegister"] = Tables.Common(0x9b9);
        SetGemstoneLevel(itemId);                                                 // FUN_1409d43b0
        SetSuperWorldChatPreview(itemId);                                         // FUN_1409d8300
        SetBreakIngredients(itemId, rank, 0);                                     // FUN_1409d8650
        if (d.FunctionName == "ChatEmoticonAdd")                                  // FUN_1409d7630 (@0x1409d7630, astooltip.cpp:3166)
        {
            string extra = ChatEmoticonExtraComment(d);
            if (extra.Length != 0) Data["extraComment"] = extra;
        }
        SetItemSeason(itemId);                                                    // FUN_1409d77b0
        Data["itemPetSkin"] = d.GemSubtype == 0xb;                                // SetItemPetSkin
        Data.SetTooltipAlign((Flags & 0x40) != 0 || (Flags & 2) != 0 ? 7 : 5);
        return true;
    }

    /// <summary>GetItemRank(id): the item's default rank, its data's rank or 1 when that is 0 (or there is no data).</summary>
    public static int ItemRank(ItemDataTable items, int itemId) => items.Get(itemId) is { Rank: not 0 } d ? d.Rank : 1;

    /// <summary>The usual caller form: ASTooltip(local player, flags, 2).FUN_1409e1770(id, rank).GetValue(), null when the
    /// item has no data.</summary>
    public static AsTooltip ById(UiModel model, int flags, int itemId, int rank)
    {
        var tip = new ItemTooltip(model, flags);
        return tip.FillById(itemId, rank) ? tip.Data : null;
    }

    /// <summary>
    /// A gift's tooltip (uivipdialog.cpp:182-192, uipcbangdialog.cpp:203-211): the item with its clamped count beside the worn
    /// one (FUN_1409e13a0, flags 4), then the gift's own use period in minutes when it has one (FUN_1409d6a40). Null without data.
    /// </summary>
    public static AsTooltip Gift(UiModel model, Func<Item, Item> wornFor, int itemId, int rank, int count, long period = 0)
    {
        if (Item.Create(model.Tables.Items, itemId, rank) is not { } item) return null;
        item.SetCountClamped(count);
        var tip = new ItemTooltip(model, 4);
        if (!tip.FillCompare(wornFor?.Invoke(item), item)) return null;
        if (period > 0) tip.SetUsePeriodMinutes(itemId, period);
        return tip.Data;
    }

    /// <summary>FUN_1409d6120 (astooltip.cpp:2984), "statDescription" by id: the string table's mainDescription as a
    /// { type 0, text } row when not empty; else a ChatEmoticonAdd item's <see cref="ChatEmoticonStatText"/> (FUN_1409daff0).</summary>
    void SetStatDescriptionById(ItemData d)
    {
        string main = Tables.ItemDescription(d.Id, "mainDescription");
        if (main.Length != 0) { Data["statDescription"] = new Dictionary<string, object> { ["type"] = 0, ["text"] = main }; return; }
        if (d.FunctionName == "ChatEmoticonAdd")
        {
            string text = ChatEmoticonStatText(d);
            if (text.Length != 0) Data["statDescription"] = new Dictionary<string, object> { ["type"] = 0, ["text"] = text };
        }
    }
}
