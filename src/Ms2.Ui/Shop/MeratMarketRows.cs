using Ms2.Net.Packets;

namespace Ms2.Ui.Shop;

/// <summary>
/// ASMeratMarketProduct::vfunc_1 (@asitemslot.cpp:1987-2125), the member map of one market row of the meret market dialogs. The
/// common members are the product type, the key text (<c>productOID</c>: "P_" and the premium id, "U_" and the design id, "0_0" with
/// neither), the item id and the premium flag; the user-designed branch follows. A design's icon path is the item's here; the
/// windows put the downloaded picture of the look over it. isBlind reads the blind list (BlindList type 3) through the caller's
/// isBlind. STILL-OPEN: the icon of a music note (CUgcItemMusicNote::GetIcon).
/// </summary>
public static class MeratMarketRows
{
    /// <summary>The key text (the row's productOID).</summary>
    public static string Key(MeratKey key) => key.PremiumId != 0 ? "P_" + key.PremiumId : key.UgcId != 0 ? "U_" + key.UgcId : "0_0";

    /// <summary>Unk_MeratProductKey::ParseOid (meratmarketbasketinfo.cpp): parses "P_&lt;id&gt;" or "U_&lt;id&gt;" back into a key.</summary>
    public static MeratKey ParseKey(string oid)
    {
        if (string.IsNullOrEmpty(oid) || oid.Length < 3 || oid[1] != '_') return default;
        if (oid[0] == 'P' && int.TryParse(oid.AsSpan(2), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int pid))
            return new MeratKey(pid, 0);
        if (oid[0] == 'U' && long.TryParse(oid.AsSpan(2), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long uid))
            return new MeratKey(0, uid);
        return default;
    }

    /// <summary>The seller a report names: the name the movie's row handed back. A row built in streamer mode keeps its label after the mode is
    /// off (the movie's updateData passes over the seller), and the user's own label names nobody then: the held product tells.</summary>
    internal static string ReportedSeller(string seller, MeratProduct held) =>
        seller == Ms2.Formats.Options.StreamerMode.NeutralSelfLabel && held?.Ugc?.SellerName is { Length: > 0 } name ? name : seller;

    /// <summary>The name a report gives: the one the row showed, as its maker typed it when the row had to escape it.</summary>
    internal static string ReportedName(string shown, MeratProduct held, UiModel model) =>
        model != null && held?.Ugc != null && shown == RowName(held, model, false) ? RowName(held, model, true) : shown ?? "";

    /// <summary>FUN_140222b90 (@0x140222b90): the packet's gender as the movie's (3 to 2, 1 to 0, 2 to 1, else 3).</summary>
    public static int Gender(int g) => g switch { 3 => 2, 1 => 0, 2 => 1, _ => 3 };

    /// <summary>CMeratMarketProduct::GetName (@0x1406a4770) of a ugc product: a music product (category 400..499) its music
    /// title (m_music.m_str30), else GetUgcItemName of its look over the item's string-table name. What the maker typed is escaped:
    /// for the fields that read markup (rows, basket, bill, notices); <see cref="PlainProductName"/> for the others.</summary>
    public static string ProductName(MeratProduct p, UiModel model)
    {
        if (p?.Ugc is not { } u) return "";
        if (MeratHeldProducts.IsMusicType(u)) return PlayerText.Escape(u.Music?.Text30);
        string name = model.Tables.ItemName(u.ItemId) ?? "";
        return u.Look == null ? name : Items.ItemTooltip.UgcItemName(model.Tables, u.Look, name);
    }

    /// <summary><see cref="ProductName"/> as the maker typed it, for a plain text field, a search box or a packet.</summary>
    public static string PlainProductName(MeratProduct p, UiModel model)
    {
        if (p?.Ugc is not { } u) return "";
        if (MeratHeldProducts.IsMusicType(u)) return u.Music?.Text30 ?? "";
        string name = model.Tables.ItemName(u.ItemId) ?? "";
        return u.Look == null ? name : Items.ItemTooltip.PlainUgcItemName(model.Tables, u.Look, name);
    }

    /// <summary>The name of a row: the tags of a product without one. The own shop's rows are the only ones the movie puts in a plain field
    /// (MeratMarketMyShopItemRenderer).</summary>
    static string RowName(MeratProduct p, UiModel model, bool myShop)
    {
        string name = myShop ? PlainProductName(p, model) : ProductName(p, model);
        return name.Length > 0 ? name : myShop ? p.Ugc.Title ?? "" : PlayerText.Escape(p.Ugc.Title);
    }

    /// <summary>A my-shop product's sale end as text (asitemslot.cpp:2105-2111, uimeratmarketdialog.cpp:6228-6234): "-" without an
    /// end, else FUN_141b70f90 with the common string 0x9dd.</summary>
    public static string Period(long saleEnd, GameTables tables) => saleEnd == 0 ? "-" : Date(saleEnd, tables.Common(0x9dd));

    /// <summary>FUN_141b70f90 (@0x141b70f90, util.cpp:1098): a time in a format of year, month, day, hour, minute and second.</summary>
    static string Date(long time, string format)
    {
        var tm = Ms2.Net.MsTime.LocalTm(time);
        return Ms2.Quest.ClientFormat.Format(format ?? "", tm.Year, tm.Month, tm.Day, tm.Hour, tm.Minute, tm.Second);
    }

    /// <summary>The user-designed row of <paramref name="p"/> (null for a premium product or none).</summary>
    public static Dictionary<string, object> Ugc(MeratProduct p, MeratRowEnv env, bool myShop = false, Func<long, bool> isBlind = null)
    {
        if (p?.Ugc is not { } u) return null;
        var model = env.Model;
        var data = model.Tables.Items.Get(u.ItemId);
        int currency = MoneyKind(1);
        var row = new Dictionary<string, object>
        {
            ["asProductType"] = p.Kind,
            ["productOID"] = Key(p.Key),
            ["itemID"] = u.ItemId.ToString(System.Globalization.CultureInfo.InvariantCulture),   // FUN_141b71990: the id as text
            ["isPremium"] = false,
            ["createtime"] = u.Time78.ToString(System.Globalization.CultureInfo.InvariantCulture),   // FUN_1407194b0 (@0x1407194b0) of +0x78: the number as text
            ["itemGrade"] = MeratProductTooltip.ItemGrade(model.Tables, u.ItemId),
            ["gender"] = Gender(u.Gender),
            ["sn"] = u.Uid.ToString(System.Globalization.CultureInfo.InvariantCulture),   // the ugc's +0x20 (asitemslot.cpp:2062), the listing id OnRemoveItem matches
            ["ugctag"] = data != null ? 1 : 0,
            ["itemName"] = RowName(p, model, myShop),
            ["iconPath"] = data?.IconPath ?? "",
            ["saleState"] = (int)u.State,
            ["seller"] = model.ShownName(u.SellerName),
            ["sellerCharSN"] = u.User?.CharacterId.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "0",
            ["soldOut"] = u.Time88 > 0 && u.Time88 > env.Now,   // CUgcMarketProduct::FUN_1408961a0 (ugcdef.cpp:2154): the time the sale notice sets
            ["saleCount"] = u.Value3c,                          // m_n3c (asitemslot.cpp:2117); the total is m_n44
            ["isBlind"] = isBlind?.Invoke(u.Uid) ?? false,
            ["price"] = "",
            ["salePrice"] = ShopController.FormatCurrencyPrice(model.Tables, model.IsFeatureEnabled(Feature.RedMerat), currency, u.Price),
        };
        if (u.SellKind == 3) row["resaleTooltip"] = "$s_meratmarketreg_tooltip_btn_free_resale";
        if (data != null && model.HasLocalPlayer)
            row["disable"] = !env.WeaponFilter.Passes(model.Player.Gender, model.Player.JobGroup, data);
        if (myShop)
        {
            row["sellCount"] = Ms2.Quest.ClientFormat.Format(model.Tables.Common(0xa27) ?? "", u.SalesCount);
            row["period"] = Period(u.SaleEnd, model.Tables);
        }
        else row["saleCountTotal"] = u.SalesCount;
        return row;
    }

    /// <summary>
    /// ASMeratMarketProduct::vfunc_1 (@0x1409bc8b0, asitemslot.cpp:1987-2129) + FUN_1409bd940 (@0x1409bd940, :2138-2174):
    /// builds a shop/search/bookmark/my-shop row for either a premium product (Kind == 0) or a UGC product (Kind == 1).
    /// </summary>
    public static Dictionary<string, object> Product(MeratProduct p, MeratRowEnv env, bool myShop = false,
        Func<int, int, bool> hasAchieve = null, Func<int, int, string, string> taggedAchieveTitle = null, Func<long, bool> isBlind = null)
    {
        if (p == null || env?.Model == null) return null;
        if (p.Kind == 1) return Ugc(p, env, myShop, isBlind);
        if (p.Premium is not { } m) return null;
        var model = env.Model;
        var data = model.Tables.Items.Get(m.ItemId);
        var row = new Dictionary<string, object>
        {
            ["asProductType"] = p.Kind,
            ["productOID"] = Key(p.Key),
            ["itemID"] = m.ItemId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["isPremium"] = true,
            ["sn"] = m.Id,
            ["itemGrade"] = (int)m.Grade,
            ["saleTag"] = m.SaleTag,
            ["specialBg"] = m.SaleTag == 2,
            ["isBlind"] = 0,
            ["seller"] = "",
            ["sellerCharSN"] = "",
            ["ugctag"] = 0,
            ["soldOut"] = MeratProductRules.IsBuyLimitReached(m),
            ["isPcBang"] = m.PcCafe > 0,
        };
        if (data != null)
        {
            row["iconPath"] = data.IconPath ?? "";
            row["itemName"] = model.Tables.ItemName(m.ItemId) ?? (m.Name ?? "");
            if (model.HasLocalPlayer)
                row["disable"] = !env.WeaponFilter.Passes(model.Player.Gender, model.Player.JobGroup, data);
            row["showRecipe"] = data.MaidId > 0;
            row["showPreview"] = string.Equals(data.FunctionName, "UGCMapPackage", StringComparison.Ordinal);
            if (data.SlotMax > 1) row["itemCount"] = m.Quantity;
        }
        else
        {
            row["iconPath"] = "";
            row["itemName"] = m.Name ?? "";
        }
        if (m.AchievementId != 0 && !(hasAchieve?.Invoke(m.AchievementId, m.AchievementRank) ?? false))
        {
            string fmt = model.Tables.Common(0x308) ?? "";
            row["requireAchieve"] = taggedAchieveTitle?.Invoke(m.AchievementId, m.AchievementRank, fmt) ?? "";
        }
        if (MeratProductRules.StarPointText(model, m.HasPoint, m.Point) is { Length: > 0 } star) row["starPoint"] = star;   // :2049-2051
        // FUN_1409bd940 (asitemslot.cpp:2138-2174): price, salePrice, saleTagText
        long price = m.Price;
        long sale = env.SalePrice(m);
        bool onSale = price > sale;
        SaleTag.Set(row, model.Tables, m.SaleTag, sale, price);
        int payType = MoneyKind(m.Currency);
        row["price"] = onSale ? AchieveTexts.Group(price) : "";
        row["salePrice"] = ShopController.FormatCurrencyPrice(model.Tables, model.IsFeatureEnabled(Feature.RedMerat), payType, sale);
        return row;
    }

    /// <summary>FillBasketRow (@0x1412ef120, uimeratmarketdialog.cpp:1593): product row plus basket index.</summary>
    public static Dictionary<string, object> BasketRow(MeratBasketEntry entry, int index, MeratRowEnv env,
        Func<int, int, bool> hasAchieve = null, Func<int, int, string, string> taggedAchieveTitle = null, Func<long, bool> isBlind = null)
    {
        if (entry?.Product == null) return null;
        var row = Product(entry.Product, env, false, hasAchieve, taggedAchieveTitle, isBlind);
        if (row == null) return null;
        row["index"] = index;
        if (entry.Product is not { Kind: 0, Premium: { } m }) return row;
        // the row's price, sale tag and count are the picked pack's (FUN_1409bd940 @0x1409bd940, asitemslot.cpp:2138: GetPriceOf(m_nIndex))
        var model = env.Model;
        var packs = MeratPacks.Of(m, model.Tables, env.SalePrice);
        row["selectedOption"] = MeratPacks.OptionText(packs, entry.Option, model.Tables);
        if (entry.Option == 0) return row;
        if (MeratPacks.Find(packs, entry.Option) is not { } pack)
        {
            row["price"] = row["salePrice"] = "";   // the pack is not sold any more: not the price of the single piece
            row.Remove("saleTagText");
            return row;
        }
        row.Remove("saleTagText");
        SaleTag.Set(row, model.Tables, m.SaleTag, pack.SalePrice, pack.Price);
        row["price"] = pack.Price > pack.SalePrice ? AchieveTexts.Group(pack.Price) : "";
        row["salePrice"] = ShopController.FormatCurrencyPrice(model.Tables, model.IsFeatureEnabled(Feature.RedMerat), MoneyKind(m.Currency), pack.SalePrice);
        return row;
    }

    /// <summary>BuildSellerRow (@0x1412ef960, uimeratmarketdialog.cpp:1647): one row of the bookmarked sellers list. The movie knows a row by its
    /// charSN: rows without one count as the same seller.</summary>
    public static Dictionary<string, object> SellerRow(MeratBookMark bm, string tooltipCaption, UiModel model, Func<long, string, string> profileImagePath = null)
    {
        if (bm == null) return null;
        string shown = model.ShownName(bm.Name);
        return new Dictionary<string, object>
        {
            ["name"] = shown,
            ["charSN"] = bm.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["tooltip"] = Ms2.Quest.ClientFormat.Format(tooltipCaption ?? "", shown),
            ["imgpath"] = profileImagePath?.Invoke(bm.Id, bm.Url) ?? "",
        };
    }

    /// <summary>FUN_140ebd9d0 (@0x140ebd9d0, uimeratmarketcommon.cpp:999): formats CUgcGetCostTable steps for the
    /// royalty / settlement charge tooltip, highlighting the bracket containing <paramref name="current"/> when <paramref name="select"/> is true.</summary>
    public static string FormatChargeTable(IReadOnlyDictionary<long, int> table, UiModel model, bool select = false, long current = 0)
    {
        if (table == null || table.Count == 0 || model == null) return "";
        var ordered = new List<KeyValuePair<long, int>>(table);
        ordered.Sort((a, b) => a.Key.CompareTo(b.Key));
        var sb = new System.Text.StringBuilder();
        string rowFmt = model.Tables.Common("s_meratmarket_tooltip_table_charge_row") ?? "";
        string maxFmt = model.Tables.Common("s_meratmarket_tooltip_table_charge_row_max") ?? "";
        string selFmt = model.Tables.Common("s_meratmarket_tooltip_table_charge_select") ?? "{0}";
        bool red = model.IsFeatureEnabled(Feature.RedMerat);
        for (int i = 0; i < ordered.Count; i++)
        {
            long step = ordered[i].Key + 1;
            int pct = 100 - ordered[i].Value;
            if (sb.Length > 0) sb.Append('\n');
            if (i == ordered.Count - 1)
            {
                string line = Ms2.Quest.ClientFormat.Format(maxFmt, ShopController.FormatCurrencyPrice(model.Tables, red, 3, step), pct);
                sb.Append(select && step <= current ? Ms2.Quest.ClientFormat.Format(selFmt, line) : line);
            }
            else
            {
                long nextStep = ordered[i + 1].Key;
                string line = Ms2.Quest.ClientFormat.Format(rowFmt, AchieveTexts.Group(step), ShopController.FormatCurrencyPrice(model.Tables, red, 3, nextStep), pct);
                sb.Append(select && current >= step && current < nextStep ? Ms2.Quest.ClientFormat.Format(selFmt, line) : line);
            }
        }
        return sb.ToString();
    }

    /// <summary>FUN_14069c3e0 (meratmarketbasketinfo.cpp:217): the price type's money kind (1 the merets, 2 the red merets).</summary>
    static int MoneyKind(int priceType) => priceType switch { 0 => 1, 1 => 3, 2 => 9, 3 => 0x11, _ => 1 };

    /// <summary>FUN_1418fef90 (uicommon.cpp:956): s_common_merat_large (kind 3) or s_common_redmerat_large (kind 9) of the
    /// grouped amount, else "".</summary>
    public static string MeratLarge(UiModel model, int kind, long amount) => kind switch
    {
        3 => Ms2.Quest.ClientFormat.Format(model.Tables.Common("s_common_merat_large") ?? "", AchieveTexts.Group(amount)),
        9 => Ms2.Quest.ClientFormat.Format(model.Tables.Common("s_common_redmerat_large") ?? "", AchieveTexts.Group(amount)),
        _ => "",
    };

    /// <summary>
    /// The limited row (ASMeratMarketLimitedProduct, asitemslot.cpp) of the premium product <paramref name="p"/>, or null for
    /// a user-designed product. <paramref name="productType"/> is the row's m_nProductType (1 limited, 2 home). vfunc_1
    /// (@0x1409bdea0): asProductType (the base vfunc_1 @0x1409bc2c0), productOID, productUIType 4, the banner's look (type
    /// "banner" and its image) or "normal" with bg{m_n9c}; then vfunc_7, the price (FUN_1409be940), SetRemainAndSoldOut, vfunc_8
    /// and isPcBang (m_n10c above 0). The home row's own vfunc_7 / vfunc_8 replace the limited ones.
    /// </summary>
    public static Dictionary<string, object> Limited(MeratProduct p, MeratBanner banner, MeratRowEnv env, int productType = 1)
    {
        if (p?.Premium is not { } m) return null;
        bool home = productType == 2;
        var row = new Dictionary<string, object>
        {
            ["asProductType"] = productType,
            ["productOID"] = Key(p.Key),
            ["productUIType"] = 4,
        };
        if (banner != null) { row["type"] = "banner"; row["bgPath"] = banner.ImgPath ?? ""; }
        else { row["type"] = "normal"; row["bgPath"] = m.BannerTag > 0 ? "bg" + m.BannerTag.ToString(System.Globalization.CultureInfo.InvariantCulture) : ""; }
        Describe(row, m, env, home);
        Price(row, m, env);
        RemainAndSoldOut(row, m, env.Model);
        if (home) HomeTimes(row, m, env.Now);
        else row["expired"] = !MeratProductRules.IsSelling(m, env.Now);   // vfunc_8 @0x1409bfc20: IsNotSelling
        row["isPcBang"] = m.PcCafe > 0;
        return row;
    }

    /// <summary>
    /// The home row (ASMeratMarketHomeProduct::vfunc_1 @0x1409bfd70): the limited row, productUIType by the product type (6 is
    /// 1, 7 is 2, 8 is 3, else 0), the item fields (FUN_1409c05d0 @0x1409c05d0: sn, itemGrade, iconPath, itemCount when the item
    /// stacks, itemSeason of a gacha item, ugctag false), isPreview (the event period) and, out of preview, the extra button of
    /// m_n158: 0 the shop of the gacha box's coin, 1 the payback's, 2 the label of its address; the global client
    /// knows the payback's only. STILL-OPEN: the job filter's disable
    /// (UIMeratMarketCommon::WeaponType::FUN_140ebb780) is not set.
    /// </summary>
    public static Dictionary<string, object> Home(MeratProduct p, MeratBanner banner, MeratRowEnv env)
    {
        var row = Limited(p, banner, env, 2);
        if (row == null) return null;
        var m = p.Premium;
        row["productUIType"] = m.Type switch { 6 => 1, 7 => 2, 8 => 3, _ => 0 };
        row["sn"] = m.Id;
        row["itemGrade"] = (int)m.Grade;
        if (env.Model.Tables.Items.Get(m.ItemId) is { } data)
        {
            row["iconPath"] = data.IconPath ?? "";
            if (data.SlotMax > 1) row["itemCount"] = m.Quantity;
            if (data.OpenGachaBoxParam0 != 0) row["itemSeason"] = env.Model.Tables.GachaBoxes.SeasonOf(data.OpenGachaBoxParam0);
        }
        row["ugctag"] = false;
        bool preview = MeratProductRules.IsEventPeriod(m, env.Now);
        row["isPreview"] = preview;
        if (preview) return row;
        string button = m.Value158 switch
        {
            not 1 when env.Gms2 => null,
            0 => MeratProductRules.GachaCoinItem(m.ItemId, env.Model) != 0 ? "$s_itemgacha_dialog_coinshop_open" : null,
            1 => env.PaybackButton?.Invoke(),
            2 => !string.IsNullOrEmpty(m.Text160) && env.CanOpenPage?.Invoke(m.Text160) != false ? AddressLabel(env) : null,   // the original shows a button that does nothing
            _ => null,
        };
        if (m.Value158 != 0 || button != null)
        {
            row["extraButtonText"] = button ?? "";
            row["showExtraButton"] = button != null;
        }
        return row;
    }

    /// <summary>The label of an address button; the word "homepage" when the movies' texts have none, where the original shows the key.</summary>
    static string AddressLabel(MeratRowEnv env)
    {
        const string key = "$s_meratmarket_text_changeable_extra_button_label";
        return env.Translate?.Invoke(key) is { Length: > 0 } text && text != key ? key : env.Model.Tables.Common("s_word_homepage") ?? "";
    }

    /// <summary>
    /// ASMeratMarketLimitedProduct::vfunc_2 (@0x1409be1f0, asitemslot.cpp:2241-2257): partial update row for
    /// updateItemData (productOID, price/random sale fields, remain/soldOut, expired/home times, isPcBang) without
    /// bgPath so MeratMarketLimitedItemRenderer.updateData does not invoke updateBannerBg and wipe a normal background.
    /// </summary>
    public static Dictionary<string, object> Update(MeratProduct p, MeratRowEnv env, bool home)
    {
        if (p?.Premium is not { } m) return null;
        var row = new Dictionary<string, object> { ["productOID"] = Key(p.Key) };
        Price(row, m, env);
        RemainAndSoldOut(row, m, env.Model);
        if (home) HomeTimes(row, m, env.Now);
        else row["expired"] = !MeratProductRules.IsSelling(m, env.Now);
        Describe(row, m, env, home);
        row["isPcBang"] = m.PcCafe > 0;
        return row;
    }

    /// <summary>vfunc_7. Limited (@0x1409be500, asitemslot.cpp:2270): the name, and desc: the sale's start and end, how many there
    /// are, how often one can buy it and for which levels. Home (@0x1409c0170, :2577): desc only, the sale's start and end, for a
    /// product that shows them (m_b168) and is not of type 6 nor in its preview.</summary>
    static void Describe(Dictionary<string, object> row, MeratPremiumProduct m, MeratRowEnv env, bool home)
    {
        var tables = env.Model.Tables;
        string Text(string key, params object[] args) => Ms2.Quest.ClientFormat.Format(tables.Common(key) ?? "", args);
        string At(long time) => Date(time, tables.Common("s_meratmarket_limited_date"));
        if (home)
        {
            row["desc"] = "";   // the GMS2 movie shows its own placeholder in a row without one
            if (m.Type == 6 || !m.Flag168 || m.StartDate == 0 || m.EndDate == 0 || MeratProductRules.IsEventPeriod(m, env.Now)) return;
            string period = Text("s_meratmarket_home_desc_period", At(m.StartDate), At(m.EndDate));
            if (period.Length > 0) row["desc"] = period;
            return;
        }
        row["itemName"] = m.Name ?? "";
        string buyLimit = m.BuyLimit == 0 ? ""
            : Text(MeratProductTooltip.BuyLimitKey("s_meratmarket_limited_buylimit", m.BuyLimit, m.BuyLimitReset), m.BuyLimitMax);
        string levels = m.MinLevel == 0 && m.MaxLevel == 0 ? ""
            : MeratProductRules.LevelLimitText(m.MinLevel, m.MaxLevel, "s_meratmarket_limited_buylimit_", Text);
        row["desc"] = Text("s_meratmarket_limited_desc", At(m.StartDate), At(m.EndDate), m.LimitCount, buyLimit, levels);
    }

    /// <summary>ASMeratMarketLimitedProduct::FUN_1409be940 (@0x1409be940, asitemslot.cpp:2298-2311): dispatches type 7
    /// to SetRandomPaybackPrice (@0x1409bef00), type 8 to FUN_1409bf300 (@0x1409bf300), and all other types to
    /// FUN_1409be9b0 (@0x1409be9b0).</summary>
    static void Price(Dictionary<string, object> row, MeratPremiumProduct m, MeratRowEnv env)
    {
        switch (m.Type)
        {
            case 7: SetRandomPaybackPrice(row, m, env); break;
            case 8: SetRandomDiscountPrice(row, m, env); break;
            default: SetRegularPrice(row, m, env); break;
        }
    }

    /// <summary>ASMeratMarketLimitedProduct::FUN_1409be9b0 (@0x1409be9b0, asitemslot.cpp:2314-2352): regular currency
    /// 1 and 2 prices (and the fallback for expired/unpicked type 7 and 8 rows).</summary>
    static void SetRegularPrice(Dictionary<string, object> row, MeratPremiumProduct m, MeratRowEnv env)
    {
        bool free = false;
        int flags = m.Currency;
        if ((flags & 1) != 0)
        {
            long price = m.Price, sale = env.SalePrice(m);
            row["price"] = price > sale ? AchieveTexts.Group(price) : "";
            row["salePrice"] = MeratLarge(env.Model, MoneyKind(1), sale);
            row["priceType"] = 1;
            free = price == 0 && sale == 0;
            row["showFreeText"] = free;
        }
        if (!free && (flags & 2) != 0)
        {
            long price = m.Price, sale = env.SalePrice(m);
            row["price2"] = price > sale ? AchieveTexts.Group(price) : "";
            row["salePrice2"] = MeratLarge(env.Model, MoneyKind(2), sale);
            row["priceType2"] = 2;
        }
    }

    /// <summary>ASMeratMarketLimitedProduct::SetRandomPaybackPrice (@0x1409bef00, asitemslot.cpp:2355-2393): falls back
    /// to FUN_1409be9b0 when IsRandomSaleExpired; otherwise sets randomSaleID, randomExpiredDate, salePrice, empty price
    /// and formatted randomPaybackPrice (s_meratmarket_random_payback of FUN_1418fec90(kind, GetPaybackPrice)).</summary>
    static void SetRandomPaybackPrice(Dictionary<string, object> row, MeratPremiumProduct m, MeratRowEnv env)
    {
        if (MeratProductRules.IsRandomSaleExpired(m, env.Now))
        {
            SetRegularPrice(row, m, env);
            return;
        }
        row["randomSaleID"] = (uint)m.RandomSale;
        row["randomExpiredDate"] = MeratProductRules.RandomSellDayText(env.Model, m);
        int flags = m.Currency;
        bool red = env.Model.IsFeatureEnabled(Feature.RedMerat);
        string paybackFmt = env.Model.Tables.Common("s_meratmarket_random_payback") ?? "";
        long sale = env.SalePrice(m);
        long payback = MeratProductRules.PaybackPrice(m.SalePrice, m.RandomRate);
        if ((flags & 1) != 0)
        {
            int kind = MoneyKind(1);
            string paybackText = ShopController.FormatCurrencyPrice(env.Model.Tables, red, kind, payback);
            row["price"] = "";
            row["salePrice"] = MeratLarge(env.Model, kind, sale);
            row["randomPaybackPrice"] = Ms2.Quest.ClientFormat.Format(paybackFmt, paybackText);
            row["priceType"] = 1;
        }
        if ((flags & 2) != 0)
        {
            int kind = MoneyKind(2);
            string paybackText = ShopController.FormatCurrencyPrice(env.Model.Tables, red, kind, payback);
            row["price2"] = "";
            row["salePrice2"] = MeratLarge(env.Model, kind, sale);
            row["randomPaybackPrice2"] = Ms2.Quest.ClientFormat.Format(paybackFmt, paybackText);
            row["priceType2"] = 2;
        }
    }

    /// <summary>ASMeratMarketLimitedProduct::FUN_1409bf300 (@0x1409bf300, asitemslot.cpp:2396-2434): falls back to
    /// FUN_1409be9b0 when IsRandomSaleExpired; otherwise sets randomSaleID, randomExpiredDate, grouped original price,
    /// discounted salePrice (GetSalePrice -> FUN_1406a61c0) and randomCouponRate (s_meratmarket_random_sale).</summary>
    static void SetRandomDiscountPrice(Dictionary<string, object> row, MeratPremiumProduct m, MeratRowEnv env)
    {
        if (MeratProductRules.IsRandomSaleExpired(m, env.Now))
        {
            SetRegularPrice(row, m, env);
            return;
        }
        row["randomSaleID"] = (uint)m.RandomSale;
        row["randomExpiredDate"] = MeratProductRules.RandomSellDayText(env.Model, m);
        int flags = m.Currency;
        string rateFmt = env.Model.Tables.Common("s_meratmarket_random_sale") ?? "";
        string priceText = AchieveTexts.Group(m.Price);
        long sale = env.SalePrice(m);
        string rateText = Ms2.Quest.ClientFormat.Format(rateFmt, (uint)m.RandomRate);
        if ((flags & 1) != 0)
        {
            int kind = MoneyKind(1);
            row["price"] = priceText;
            row["salePrice"] = MeratLarge(env.Model, kind, sale);
            row["randomCouponRate"] = rateText;
            row["priceType"] = 1;
        }
        if ((flags & 2) != 0)
        {
            int kind = MoneyKind(2);
            row["price2"] = priceText;
            row["salePrice2"] = MeratLarge(env.Model, kind, sale);
            row["randomCouponRate2"] = rateText;
            row["priceType2"] = 2;
        }
    }

    /// <summary>SetRemainAndSoldOut (@0x1409bf780): a home sale (type 6) with a limit shows the remaining count or the sold out
    /// text (a limited set's text is made and dropped); soldOut is the buy limit for types 0..2, else the stock with
    /// soldOutBuyLimit the buy limit.</summary>
    static void RemainAndSoldOut(Dictionary<string, object> row, MeratPremiumProduct m, UiModel model)
    {
        string remain = "";
        bool soldOut = false;
        if (m.Type == 3 && m.LimitCount > 0) soldOut = Math.Max(0, m.LimitCount - m.SoldCount) == 0;
        else if (m.Type == 6 && m.LimitCount > 0)
        {
            int n = Math.Max(0, m.LimitCount - m.HomeSoldCount);
            if (n == 0) { soldOut = true; remain = model.Tables.Common("s_meratmarket_limited_soldout") ?? ""; }
            else remain = Ms2.Quest.ClientFormat.Format(model.Tables.Common("s_meratmarket_limited_remain") ?? "", AchieveTexts.Group(n));   // FUN_140763e10
        }
        if (remain.Length != 0) row["remain"] = remain;
        bool reached = MeratProductRules.IsBuyLimitReached(m);
        if (m.Type is 0 or 1 or 2) row["soldOut"] = reached;
        else { row["soldOut"] = soldOut; row["soldOutBuyLimit"] = reached; }
    }

    /// <summary>The home row's vfunc_8 (@0x1409c0430): a home sale counts down to its next sale start (and flags the first sale
    /// before it starts) or to its end and the next start; any other type is expired off sale and out of its event period.</summary>
    static void HomeTimes(Dictionary<string, object> row, MeratPremiumProduct m, long now)
    {
        if (m.Type == 6)
        {
            if (now < m.Time178)
            {
                row["startNextSaleRemainTime"] = m.Time178 - now;
                if (m.RandomArg1 == 1) row["firstSaleTimeBefore"] = true;
            }
            else
            {
                row["endSaleRemainTime"] = m.RandomSaleEnd - now;
                row["startNextSaleRemainTime"] = m.Time198 - now;
            }
        }
        else row["expired"] = !MeratProductRules.IsSelling(m, now) && !MeratProductRules.IsEventPeriod(m, now);
    }
}

/// <summary>The clock, the tables and the sale price (CDBPremiumProduct::GetSalePrice with the running sale events) a market row
/// reads.</summary>
public sealed class MeratRowEnv
{
    public UiModel Model;
    /// <summary>The rows of the global client.</summary>
    public bool Gms2;
    /// <summary>What greys a row out as not for the player.</summary>
    public MeratWeaponFilter WeaponFilter;
    /// <summary>GetServerTime, unix seconds.</summary>
    public long Now;
    public Func<MeratPremiumProduct, long> SalePrice = MeratProductRules.DefaultSalePrice;
    /// <summary>PaybackManagerClient::GetMenuButton: the payback button's text, null while there is no payback.</summary>
    public Func<string> PaybackButton;
    /// <summary>Whether a product's address opens a page; unset, every address does.</summary>
    public Func<string, bool> CanOpenPage;
    /// <summary>The text of a movie's "$" key (GFxManager::Localize); null or the key itself for one the data has not.</summary>
    public Func<string, string> Translate;
}

/// <summary>MeratMarketShopBannerInfo (FUN_141347c30 @0x141347c30): one banner of the market (AdBannerManagerCli's "merat"
/// banners): m_strName the banner's type name, m_strName2 / m_strName3 its texts, m_nType the banner kind (0xcf limited, 0xd2 the
/// home product, else 0xcc), the image path and the row the banner links to (m_nProduct, m_key).</summary>
public sealed class MeratBanner
{
    public string Name = "", Name2 = "", Name3 = "", ImgPath = "";
    /// <summary>The image url (the banner's m_str40), downloaded through the bounded banner cache.</summary>
    public string Url = "";
    public int Type;
    /// <summary>m_nKind: the link kind of <see cref="Name2"/> (<see cref="LinkKind"/>).</summary>
    public int Kind;
    public int Product = -1;
    public MeratKey Key;

    /// <summary>GetBannerLinkKind (@0x141349e30, unit_141347b10.cpp:535), no case: "link" 1, "product" 2, "changeTab" 3,
    /// "searchByStr" 4, "searchBySN" 5, else 0.</summary>
    public static int LinkKind(string kind)
    {
        static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        if (Is(kind, "link")) return 1;
        if (Is(kind, "product")) return 2;
        if (Is(kind, "changeTab")) return 3;
        if (Is(kind, "searchByStr")) return 4;
        if (Is(kind, "searchBySN")) return 5;
        return 0;
    }
}
