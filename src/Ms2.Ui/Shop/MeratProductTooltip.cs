using System.Globalization;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Shop;

/// <summary>
/// The item tooltip of a merat market product (uimeratmarketcommon.cpp): the market, the blueprint market, the register
/// window's resale slot and the rows of their purchase bills all go through SetProductTooltip. It compares the product with the
/// worn item and puts the seller's lines, the buy limit and the missing trophy on the product's side.
/// </summary>
public static class MeratProductTooltip
{
    const int Flags = 4;   // FUN_140ec2ab0

    /// <summary>GetItemGrade (@0x1406a5390, meratmarketbasketinfo.cpp:2429): a score item 2, a design item its design row's
    /// grade, anything else 1.</summary>
    public static int ItemGrade(GameTables tables, int itemId)
    {
        if (tables.Items.Get(itemId) is not { } data) return 1;
        return data.IsScoreItem ? 2 : tables.UgcDesigns.Get(itemId)?.ItemGrade ?? 1;
    }

    /// <summary>CreateProductItem (@0x140ebc070, uimeratmarketcommon.cpp:254): a UGC product's item (the score item of the
    /// constants for music, category 400..499) at the item's grade (m_n1f8 = GetItemGrade, ugcdef.cpp:2091), with the score
    /// copied in (SetFromScoreInfo, itemsocketsystemutil.cpp:1816) and, when the item has a UGC block, the look and (a type 0x16
    /// item) the blueprint; a premium product's item at its grade; null for an unknown item.</summary>
    public static Item CreateItem(UiModel model, MeratProduct p)
    {
        if (model == null || p == null) return null;
        var items = model.Tables.Items;
        if (p.Kind == 0) return p.Premium is { } pm ? CreateItem(items.Get(pm.ItemId), pm.Grade) : null;
        if (p.Kind != 1 || p.Ugc is not { } u) return null;
        bool music = MeratHeldProducts.IsMusicType(u);
        var data = items.Get(music ? model.MusicScoreItemId : u.ItemId);
        if (data == null) return null;
        var item = CreateItem(data, ItemGrade(model.Tables, u.ItemId));
        var rec = item.Record ??= NewRecord(item);
        item.MadeFromId = true;
        if (music && u.Music is { } m)
        {
            rec.HasMusic = true;
            rec.MusicDuration = m.Length; rec.MusicCategory = m.Instrument;      // m_n18 = info.m_n20, m_n1c = info.m_n24
            rec.MusicTitle = m.Text30 ?? ""; rec.MusicWriter = m.Text28 ?? "";   // m_str28 = info.m_str30, m_str20 = info.m_str28
            rec.MusicOwnerId = m.AuthorId;                                       // m_note.m_n08
            rec.MusicState = 1;                                                  // m_n38 = 1
        }
        if (data.HasCubeTextureMesh || data.IsUgcType)
        {
            rec.HasUgc = true;
            rec.Ugc = u.Look;
            if (data.IsUgcType && u.Blueprint is { } b)                          // CItem::FUN_140526010: GetType() == 0x16
                rec.Blueprint = new UgcBlueprint
                {
                    Uid = b.Uid, Length = b.Length, Width = b.Width, Height = b.Height, CreationTime = b.CreationTime, Type = b.Type,
                    AccountId = b.AccountId, CharacterId = b.CharacterId, CharacterName = b.Name ?? "",
                };
        }
        return item;
    }

    /// <summary>CreateItem (@0x140ebc360): CItem::FUN_14052b130 (item.cpp:2607), which gives a score all its plays.</summary>
    static Item CreateItem(ItemData data, int grade)
    {
        if (data == null) return null;
        var item = Item.Create(data, grade);
        if (!data.IsScoreItem) return item;
        item.Record = NewRecord(item);
        item.MadeFromId = true;
        item.Record.RemainUses = data.MusicPlayCount;
        item.Record.HasMusic = data.CustomNote;
        return item;
    }

    static EquipItem NewRecord(Item item) => new() { Id = item.ItemId, Rarity = item.Rarity, Amount = 1 };

    /// <summary>A product under the mouse: a limited package's list, any other product's item with the buy caption
    /// (UIMeratMarketDialog::vfunc_49 passes <paramref name="plain"/> on the held tab only).</summary>
    public static AsTooltip Of(UiModel model, MeratProduct p, Func<string, string> localize, bool plain = false)
    {
        if (model == null || p == null) return null;
        if (p is { Kind: 0, Premium: { Type: 3 } bundle }) return Bundle(model, bundle);
        return Build(model, p, CreateItem(model, p), localize, plain, caption: true);
    }

    /// <summary>GetBillTooltip (uimeratmarketcommon.cpp:636): a purchase bill's row (the movie passes the row object and its
    /// index): a limited package's list, or one of its items (<see cref="MarketBillRow.Option"/>) alone; any other product as
    /// under the mouse, without the buy caption.</summary>
    public static AsTooltip OfBillRow(UiModel model, object[] args, MarketBillParam param, Func<string, string> localize)
    {
        if (model == null || BillRow(args, param)?.MarketProduct is not { } p) return null;
        if (p is not { Kind: 0, Premium: { Type: 3 } bundle }) return Build(model, p, CreateItem(model, p), localize, plain: false, caption: false);
        int option = param.Rows[(int)Rt.ToNumber(args[1])].Option;
        if (option == 0) return Bundle(model, bundle);
        var sub = bundle.LimitProducts?.Find(s => s != null && s.Id == option);
        return sub == null ? null : Build(model, p, CreateItem(model.Tables.Items.Get(sub.ItemId), sub.Grade), localize, plain: true, caption: false);
    }

    /// <summary>TMarketBillDataParam::GetBill for a bill tooltip's arguments: the row of the index behind a row object.</summary>
    internal static MarketBillRow BillRow(object[] args, MarketBillParam param)
    {
        if (args == null || args.Length < 2 || Rt.IsNullish(args[0]) || param == null) return null;
        double index = Rt.ToNumber(args[1]);
        return index >= 0 && index < param.Rows.Count ? param.Rows[(int)index] : null;
    }

    static AsTooltip Bundle(UiModel model, MeratPremiumProduct bundle)
    {
        var tip = new ItemTooltip(model, Flags);
        return tip.FillLimitedBundle(bundle, false) ? tip.Data : null;
    }

    /// <summary>SetProductTooltip (uimeratmarketcommon.cpp:193-250).</summary>
    static AsTooltip Build(UiModel model, MeratProduct p, Item item, Func<string, string> localize, bool plain, bool caption)
    {
        if (item?.Data == null || !model.HasLocalPlayer) return null;
        AsTooltip data;
        if (plain)
        {
            var tip = Owned(model, model.LocalPlayer?.Invoke(), null, localize, Flags);
            if (!tip.Fill(item)) return null;
            data = tip.Data;
        }
        else
        {
            string guide = null;
            if (p is { Kind: 0, Premium: { } premium } && LacksAchieve(model, premium)
                && model.RequireAchieveText?.Invoke(premium.AchievementId, premium.AchievementRank) is { Length: > 0 } trophy)
                guide = ClientFormat.Format(model.Tables.Common("s_shop_tooltip_require_achieve") ?? "", trophy);
            data = Compared(model, item, localize, Flags, caption, guide);
        }
        if (data == null) return null;
        var side = data.TryGetValue("rhsTooltip", out var rhs) && rhs is IDictionary<string, object> r ? r : data;
        if (p is { Kind: 1, Ugc: { } u }) side["marketDesc"] = MarketDesc(model, u);
        else if (p.Premium is { } limited && MeratProductRules.HasLimit(limited) && BuyLimitText(model.Tables, limited) is { Length: > 0 } limit)
        {
            if (!side.TryGetValue("textBgArr", out var list) || list is not List<object> texts) side["textBgArr"] = texts = new List<object>();
            texts.Add(limit);                                                    // FUN_1409c6ef0
        }
        return data;
    }

    /// <summary>FUN_141349210 (unit_141347b10.cpp:395-457): an item beside the worn one, an exchange scroll beside its result;
    /// <paramref name="caption"/> adds the right click's buy line, <paramref name="guide"/> goes under the item's own guide
    /// text (the scroll's form has none).</summary>
    public static AsTooltip Compared(UiModel model, Item item, Func<string, string> localize, int flags, bool caption, string guide = null)
    {
        if (item?.Data == null || !model.HasLocalPlayer) return null;
        var record = model.LocalPlayer?.Invoke();
        var equipment = WornEquipment.Of(record, model.Tables.Items, model.Tables.ItemModels);
        var tip = Owned(model, record, equipment, localize, flags);
        tip.ShopGuideText = guide;
        var worn = equipment?.InSlotOf(item, model.Tables.ItemModels, model.CompareOtherHand?.Invoke() == true);
        return FillCompared(tip, model.Tables, worn, item, flags, flags, caption) ? tip.Data : null;
    }

    /// <summary>The body of FUN_141349210 on a tooltip that has its owner: <paramref name="preview"/> is the shop list's
    /// SetEnablePreview of the item's side, which an exchange scroll's form does not show.</summary>
    internal static bool FillCompared(ItemTooltip tip, GameTables tables, Item worn, Item item, int lhsFlags, int rhsFlags, bool caption, bool preview = false)
    {
        // GMS2: a skill book beside the skill it teaches (unit_141347b10.cpp:403), without a preview line
        if (tip.FillSkillBook(item, caption ? tables.Common(0x758) ?? "" : null)) return true;
        if (string.Equals(item.Data.FunctionName, "ItemExchangeScroll", StringComparison.Ordinal))
        {
            if (tables.ExchangeScroll(item.ItemId) is not { } info) return false;
            var result = Item.Create(tables.Items, info.Exchange.Id, info.Exchange.Rank);
            if (result == null) return false;
            tip.ShopGuideText = null;
            if (!tip.FillCompare(result, item, 0x800, 0x80)) return false;
            tip.SetEnableUseDbClickBoth("", "");
            tip.SetItemEquipBoth(tables.Common("s_word_compose_result") ?? "", "");
            preview = false;
        }
        else if (!tip.FillCompare(worn, item, lhsFlags, rhsFlags)) return false;
        if (caption) tip.SetEnablePutonBoth("", tables.Common(0x758));
        if (preview) tip.SetEnablePreviewBoth(null, item);
        return true;
    }

    static ItemTooltip Owned(UiModel model, PcInfo record, WornEquipment equipment, Func<string, string> localize, int flags)
    {
        equipment ??= WornEquipment.Of(record, model.Tables.Items, model.Tables.ItemModels);
        return new ItemTooltip(model, flags)
        {
            Owner = record != null ? (record.CharacterId, record.Name) : null,
            Localize = key => localize?.Invoke(key) ?? key,
            OwnerWearsUid = uid => equipment?.Wears(uid) == true,
            OwnerEquipment = equipment,
            OwnerGender = record?.Gender ?? 2,
            ShiftHeld = () => model.CompareOtherHand?.Invoke() == true,
        };
    }

    /// <summary>FUN_140ec04b0: the product asks for a trophy grade that is not reached, or was reached longer ago than the
    /// product allows.</summary>
    static bool LacksAchieve(UiModel model, MeratPremiumProduct p)
    {
        if (p.AchievementId == 0) return false;
        var (time, now) = model.AchieveTime?.Invoke(p.AchievementId, p.AchievementRank) ?? default;
        return time == 0 || (p.Value100 > 0 && now > time + p.Value100);
    }

    /// <summary>ASTooltip::FUN_1409ddc40 (@0x1409ddc40, astooltip.cpp:4141): the seller's lines of a player's product.</summary>
    static Dictionary<string, object> MarketDesc(UiModel model, MeratUgcProduct u)
    {
        var tables = model.Tables;
        return new Dictionary<string, object>
        {
            ["seller"] = PlayerText.Escape(model.ShownName(u.Seller)),
            ["desc"] = u.Description ?? "",                                          // the only plain text of the block
            ["tag"] = PlayerText.Escape(MeratMarketRegisterDialogController.TagsHead(u.Title)),
            ["sellcount"] = ClientFormat.Format(tables.Common(0x9dc), u.SalesCount),
            ["selldate"] = MeratMarketRows.Period(u.SaleEnd, tables),
            ["sellprice"] = NumberText.Group(u.Price.ToString(CultureInfo.InvariantCulture)) + "<img src = 'export_common_icon_merat' vspace = '-4'>< / img>",
        };
    }

    /// <summary>SetBuyLimitTextFromProduct (@0x1409de020) with FUN_1409e3050's key: how often an account or a character can buy
    /// the product, for ever or per day, week or month.</summary>
    static string BuyLimitText(GameTables tables, MeratPremiumProduct p)
        => ClientFormat.Format(tables.Common(BuyLimitKey("s_tooltip_buylimit", p.BuyLimit, p.BuyLimitReset)) ?? "", p.BuyLimitMax);

    /// <summary>FUN_1409e3050 (@0x1409e3050, astooltip.cpp:5048): a purchase limit's text key, "prefix_reset_scope".</summary>
    internal static string BuyLimitKey(string prefix, int scope, int reset) => prefix
        + reset switch { 0 => "_noreset", 1 => "_day", 2 => "_week", 3 => "_month", _ => "_" }
        + scope switch { 1 => "_account", 2 => "_character", _ => "_" };
}
