using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2.Ui.Shop;

/// <summary>What a product costs and whether it can be had now, for a window that says so before anything is asked.</summary>
/// <param name="Why">The first reason against it, empty when nothing is.</param>
/// <param name="Lacks">The money is short.</param>
/// <param name="Most">The largest amount one purchase takes: what the shop allows and the money reaches, at least 1.</param>
/// <param name="Allowed">The largest amount without a look at the money.</param>
/// <param name="Price">The price of one.</param>
/// <param name="Currency">The currency as the money boxes count it (<see cref="ShopController.CurrencyOf"/>).</param>
/// <param name="CurrencyItem">The item it is paid with, for currency 2.</param>
/// <param name="Bundle">How many pieces one purchase brings.</param>
/// <param name="Have">What the player has of the currency.</param>
/// <param name="OnlyMoney">The first reason is the money: nothing else was found against it before.</param>
public sealed record ShopOffer(string Why, bool Lacks, int Most, int Allowed, long Price, int Currency, int CurrencyItem, int Bundle, long Have, bool OnlyMoney)
{
    public bool Open => Why.Length == 0;
}

/// <summary>What the player has of one of a shop's currencies.</summary>
/// <param name="Icon">The picture: a shared sprite's name, or an item's picture file.</param>
public readonly record struct ShopPurse(int Currency, int ItemId, string Icon, string Name, long Have);

public sealed partial class ShopController
{
    /// <summary>While the checks are only asked and nobody acted: what they would have said, in place of a notice or a box.</summary>
    List<string> asked;
    /// <summary>The first thing they would have said is that the money is short.</summary>
    bool askedMoney;

    /// <summary>What is said next is that the money is short.</summary>
    void Short() => askedMoney |= asked is { Count: 0 };

    void Notice(string text)
    {
        if (asked != null) asked.Add(text ?? ""); else SystemNotice?.Invoke(text);
    }

    void LacksMerat()
    {
        Short();
        if (asked != null) asked.Add(Common("s_err_lack_merat")); else ShowLackMeratAsk?.Invoke();
    }

    /// <summary>One of our own texts for the shop.</summary>
    string Own(string name)
    {
        string key = "$s_ms2godot_shop_" + name;
        return Host?.Player.Translate?.Invoke(key) ?? key;
    }

    /// <summary>Runs the checks of an action without telling the player: "" when they pass, else the first reason.</summary>
    string WhyNot(Func<bool> check)
    {
        var outer = asked;
        asked = new List<string>();
        askedMoney = false;
        try
        {
            if (check()) return "";
            foreach (string s in asked) if (!string.IsNullOrEmpty(s)) return s;
            return Own("not_now");
        }
        finally { asked = outer; }
    }

    /// <summary>What <paramref name="count"/> of a listed product of the shown tab cost, and the first reason against buying them.
    /// Null for a product that is not listed or is only shown.</summary>
    public ShopOffer OfferOf(int kind, int serial, int count)
    {
        if (Model == null || kind == 2) return null;
        if (kind == 1)
        {
            if (FindMeratItem(serial)?.Product is not { } prem || group != 0) return null;
            int merat = MeratUiCurrency(prem);
            long sale = MeratSalePrice(prem);
            return new(WhyNot(() => MayBuyMerat(prem)), !HasEnoughCurrency(merat, sale, 0), 1, 1, sale, merat, 0, 1, GetCurrencyAmount(merat, sale, 0), askedMoney);
        }
        if (FindCurrentProduct(serial) is not { } p) return null;
        long price = p.Record.Price;
        if (group == 1) return new(WhyNot(() => MayBuyBack(p)), Pc.Mesos < price, 1, 1, price, 1, 0, 1, Pc.Mesos, askedMoney);
        int currency = CurrencyOf(p.Record.Currency), item = p.Record.CurrencyItemId;
        int allowed = price > 0 ? Math.Max(1, MaxBuyCount(p)) : 1, most = Math.Clamp(MaxAffordableCount(p), 1, allowed);
        return new(WhyNot(() => MayBuyCount(p, count)), !HasEnoughCurrency(currency, price * count, item), most, allowed, price, currency, item,
            Math.Max(1, p.Record.Bundle), GetCurrencyAmount(currency, price, item), askedMoney);
    }

    /// <summary>The item a listed row stands for; null when it is not listed any more.</summary>
    public Item ListedItem(int kind, int serial)
    {
        if (Model == null) return null;
        if (kind != 1) return FindCurrentProduct(serial)?.Item;
        return FindMeratItem(serial) is { Product: { } prem } m ? m.Preview ??= Item.Create(Model.Tables.Items, prem.ItemId, prem.Grade) : null;
    }

    /// <summary>The worn item that a listed one is compared with (<see cref="GetTooltip"/>), null when nothing is worn there.</summary>
    public Item WornBeside(Item item) => item == null || Model == null ? null
        : WornEquipment.Of(Wearer?.Invoke(), Model.Tables.Items, Model.Tables.ItemModels)?.InSlotOf(item, Model.Tables.ItemModels, ShiftHeld());

    /// <summary>The price before the sale, 0 without one.</summary>
    public long FullPrice(int kind, int serial)
    {
        if (kind == 1) return FindMeratItem(serial)?.Product is { } prem && prem.Price > MeratSalePrice(prem) ? prem.Price : 0;
        return group == 0 && FindCurrentProduct(serial) is { } p && p.Record.OriginalPrice > p.Record.Price ? p.Record.OriginalPrice : 0;
    }

    /// <summary>What a restock costs now, 0 when nothing.</summary>
    public long RestockPrice => resetPrice;
    /// <summary>The currency a restock is paid with.</summary>
    public ShopPurse RestockPurse => PurseOf(CurrencyOf(info.ResetCurrency), info.ResetCurrencyItem);

    /// <summary>A currency with its picture, its name and what the player has of it.</summary>
    public ShopPurse PurseOf(int currency, int itemId)
    {
        if (Model == null) return default;
        bool red = Model.IsFeatureEnabled(Feature.RedMerat);
        string icon = currency == 2 ? Model.Tables.Items.Get(itemId) is { } d ? ItemIcon.Path(itemId, d.SlotIcon) : "" : CurrencyIcon(currency, itemId, red).Icon;
        string name = currency switch
        {
            2 => Model.Tables.ItemName(itemId) ?? "",
            3 or 10 => "$s_ms2godot_bag_merets",
            0xb => "$s_guild_info_fund_name",
            4 or 5 or 6 or 7 or 0xc or 0xd or 0xe or 0x10 => TokenPocketController.NameKey(currency),
            _ => FormatCurrencyName(Model.Tables, currency),
        };
        name = Host?.Player.Translate?.Invoke(name) ?? name;
        // a token's text is its tooltip: the name in a colour of its own, then what it is for
        if (currency is >= 4 and not (0xb or 0xf)) name = Ms2.Ui.Phone.PhoneMarkup.Plain(name, 0) is [{ Runs: [var first, ..] }, ..] ? first.Text.Trim() : "";
        return new(currency, itemId, icon, name, HaveOf(currency, itemId));
    }

    /// <summary>What the player has of a currency.</summary>
    public long HaveOf(int currency, int itemId) => currency switch
    {
        _ when Model == null => 0,
        1 => Pc.Mesos,
        2 => ItemCount(itemId, 0),
        3 or 10 => MeratTotal(),
        9 => Pc.RedMerat,
        0xb => Math.Max(0, GuildFund()),
        _ => Pc.Tokens.TryGetValue(currency, out long tokens) ? tokens : 0,
    };

    /// <summary>The currencies the listed products and the restock are paid with, the most used one first.</summary>
    public void Purses(List<ShopPurse> into)
    {
        into.Clear();
        if (Model == null) return;
        var uses = new Dictionary<(int Currency, int Item), int>();
        void Use(int currency, int item, int times = 1)
        {
            if (currency == 10)
            {
                // it is paid with either kind
                if (Model.IsFeatureEnabled(Feature.RedMerat)) Use(9, 0, times);
                currency = 3;
            }
            var key = (currency, currency == 2 ? item : 0);
            uses[key] = uses.GetValueOrDefault(key) + times;
        }
        if (group == 1) Use(1, 0);
        else
        {
            foreach (var p in products[0].Values) Use(CurrencyOf(p.Record.Currency), p.Record.CurrencyItemId);
            foreach (var m in meratItems) if (m.Product is { } prem) Use(MeratUiCurrency(prem), 0);
            if (info.ResetEnable && resetPrice > 0) Use(CurrencyOf(info.ResetCurrency), info.ResetCurrencyItem);
        }
        if (uses.Count == 0) Use(1, 0);
        foreach (var (key, _) in uses.OrderByDescending(u => u.Value)) if (key.Currency <= 16) into.Add(PurseOf(key.Currency, key.Item));
    }

    /// <summary>The restock costs more than the player has: the reason, else "".</summary>
    public string WhyNotRestock()
        => Model == null || resetPrice <= 0 || HasEnoughCurrency(CurrencyOf(info.ResetCurrency), resetPrice, info.ResetCurrencyItem) ? ""
            : WhyNot(() => { ShowLackCurrency(info.ResetCurrency, info.ResetCurrencyItem, resetPrice); return false; });

    /// <summary>Whether the client asks once more before this purchase.</summary>
    public bool AsksBeforeBuying(int serial, int count) => group != 1 && FindCurrentProduct(serial) is { } p && AsksToBuy(p, count);

    bool MayBuyCount(Product p, int count)
        => StarShopOpen() && CheckGuildTrophy(p, true) && MayBuy(p, count) && p.Item != null && !SurvivalRefused(p.Item.ItemId) && EnoughFor(p, count);

    /// <summary>The bill box never offers more than the shop has and the money reaches. The check of the money alone
    /// (<see cref="CanPayProduct"/>) looks at 32 bits of the total, so a large one can pass it.</summary>
    bool EnoughFor(Product p, int count)
    {
        if (count <= Math.Max(1, MaxAffordableCount(p))) return true;
        if (count <= MaxBuyCount(p)) ShowLackCurrency(p.Record.Currency, p.Record.CurrencyItemId, (long)p.Record.Price * count);
        else Notice(Own("not_now"));
        return false;
    }

    /// <summary>The shop answered with an error: nothing that was sent before is on its way any more.</summary>
    public Action Refused;

    bool StarShopOpen()
    {
        if (HasStarEvent()) return true;
        ShowSimpleBox(Common("s_shop_no_star_point_event"));
        return false;
    }

    bool MayBuyBack(Product p)
    {
        if (!StarShopOpen() || !CheckGuildTrophy(p, true)) return false;
        if (Pc.Mesos >= p.Record.Price) return true;
        Short();
        Notice(Common(0x34));
        return false;
    }

    bool MayBuyMerat(PremiumProduct prem)
    {
        if (!StarShopOpen()) return false;
        if (MeratBuyLimitReached(prem)) { Notice(Common(0xa17)); return false; }
        if (!CanBuyMerat(prem)) return false;   // CanBuyPremiumProduct(product, 1) before the price check (uishopdialog.cpp:2495)
        int currency = MeratUiCurrency(prem);
        if (HasEnoughCurrency(currency, MeratSalePrice(prem), 0)) return true;
        Short();
        Notice(Common(currency == 9 ? "s_err_lack_redmerat" : "s_err_lack_merat"));
        return false;
    }

    /// <summary>
    /// Buys a chosen amount for a window that has the amount and the question on itself: the checks and the packet of the bill box
    /// (<see cref="ShowPurchaseBill"/>, then its yes), without the box. True when the purchase was sent or waits for the terms of a
    /// building plan.
    /// </summary>
    public bool BuyCount(int serial, int count, int rowIndex)
    {
        if (!shopEnabled || Model == null || count < 1 || FindCurrentProduct(serial) is not { } p) return false;
        if (group == 1)
        {
            if (count != 1 || !MayBuyBack(p) || !RequestRepurchase(serial)) return false;
            EnableShop(false);
            selection.Set(serial, rowIndex, 3);
            return true;
        }
        if (!MayBuyCount(p, count)) return false;
        selection.Set(serial, rowIndex, 4);
        if (NeedsAgreement(p)) { AskUgcAgreement(serial, count); return true; }
        if (!SendPurchase(serial, count)) return false;
        EnableShop(false);
        return true;
    }

    /// <summary>Why an item of the bag cannot be sold here, "" when it can.</summary>
    public string WhyNotSell(Item item) => item == null ? Own("not_now") : WhyNot(() =>
    {
        if (!CanSellItem(item)) return false;
        if (!IsSummonedPet(item.Uid)) return true;
        Notice(Common("s_err_cannot_sell_petitem_summon"));
        return false;
    });
}
