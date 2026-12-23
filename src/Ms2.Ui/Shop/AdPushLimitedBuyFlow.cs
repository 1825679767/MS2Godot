using System;
using System.Collections.Generic;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2.Ui.Shop;

/// <summary>
/// Purchase flow for <see cref="AdPushLimitedDialogController"/> (UIAdPushLimitedDialog::OnClickBuy @0x140e039c0,
/// uiadpushlimiteddialog.cpp:416-487 -> OpenBuyBill @0x140ebf610, uimeratmarketcommon.cpp:752-790 -> FUN_140ebded0
/// @0x140ebded0, uimeratmarketcommon.cpp:543-630 -> CMeratMarketBuy::FUN_140d60a80 @0x140d60a80, meratmarketman.cpp:1834).
/// <para>Paid and non-hidden bundles always open <see cref="MarketBillDialogController"/> (0x4f17) first and never send a
/// buy packet until confirmed; free hidden bundles (Flag108 &amp;&amp; SalePrice == 0) check bag room (FUN_140ebcc20) and
/// queue one zero-price purchase through <see cref="MeratPurchaseQueue"/>. Every refusal sends nothing and leaves local state
/// untouched.</para>
/// </summary>
public sealed class AdPushLimitedBuyFlow
{
    public const int SourceKindAdPush = 1;

    public UiModel Model { get; init; }
    public MeratBuyer Buyer { get; init; } = new();
    public MeratPurchaseQueue Purchases { get; init; }
    /// <summary>CMeratMarketMan::FindAdProduct (@0x140d578d0): resolves an alternate OID from ASClickOutData (:432).</summary>
    public Func<MeratKey, MeratProduct> FindAdProduct;
    /// <summary>Event-adjusted sale price (SaleEvents.SalePrice); null uses <see cref="MeratPremiumProduct.SalePrice"/>.</summary>
    public Func<MeratPremiumProduct, long> SalePrice;
    /// <summary>Opens UIMarketBillDialog (0x4f17).</summary>
    public Action<MarketBillParam> OpenMarketBill;
    /// <summary>True while UIMarketBillDialog is already open (prevents duplicate confirm dialogs on double-click).</summary>
    public Func<bool> IsMarketBillOpen = () => false;

    // Server-authoritative balances (uicommon.cpp:1055-1165, FUN_1418ff110 / FUN_140ebc590).
    public Func<long> BlueBalance = () => 0;
    public Func<long> RedBalance = () => 0;
    public Func<long> MesoBalance = () => 0;

    // Buyer checks (CMeratMarketMan::CanBuyPremiumProduct, meratmarketman.cpp:1745-1762).
    public Func<int> PcBangGrade = () => 0;
    public Func<int, int, bool> HasAchieve = (_, _) => false;
    public Func<int, int, string, string> TaggedAchieveTitle = (_, _, _) => "";
    public Func<bool> IsStarPointEventActive = () => false;

    // Inventory checks (FUN_140ebcc20, uimeratmarketcommon.cpp:426-455).
    public Func<int, int> ItemTab = _ => -1;
    public Func<int, int> EmptySlotCount = _ => 0;
    public Func<int, string> InventoryTabName = _ => "";

    // Notices & dialogs.
    public Action<string> Notice = _ => { };
    public Action<string> ShowMessageBox = _ => { };
    public Action ShowLackMerat;

    /// <summary>FUN_14069c3e0 (meratmarketbasketinfo.cpp:217-232) for valid Meret Market currencies (0 meso, 1 meret, 2 red meret); 0 if invalid.</summary>
    public static int PayTypeOfCurrency(int currency) => currency switch
    {
        0 => 1,
        1 => 3,
        2 => 9,
        _ => 0,
    };

    /// <summary>
    /// UIAdPushLimitedDialog::OnClickBuy (@0x140e039c0, uiadpushlimiteddialog.cpp:416-462): resolves product and price kind,
    /// handles free hidden bundles directly after bag check, or validates and opens UIMarketBillDialog (0x4f17) for confirmation.
    /// </summary>
    public bool OnClickBuy(AdPushEntityLimitedBundle bundle, MeratKey clickedOid = default, int? clickedPriceType = null)
    {
        if (bundle?.Product == null || Purchases == null) return false;
        var item = bundle.Product;
        if (clickedOid.PremiumId != 0 && item.Premium != null && item.Premium.Id != clickedOid.PremiumId)
        {
            item = FindAdProduct?.Invoke(clickedOid);
            if (item == null) return false;
        }
        if (item.Kind != 0 || item.Premium is not { Type: 3 } prem) return false;
        if (Purchases.Running)
        {
            Notice(CommonKey("s_meratmarket_error_buying"));
            return false;
        }

        // GetPriceType (uimeratmarketcommon.cpp:735-748): currency 3 reads clicked priceType (default 1).
        int priceKind = prem.Currency;
        if (priceKind == 3) priceKind = clickedPriceType is 1 or 2 ? clickedPriceType.Value : 1;
        int payType = PayTypeOfCurrency(priceKind);
        if (payType == 0) return false;

        long price = SalePrice != null ? SalePrice(prem) : prem.SalePrice;
        if (price < 0) return false;

        // Branch A: free hidden limited bundle (uiadpushlimiteddialog.cpp:435-456; GetPriceOf(0) == m_nPrice, meratmarketbasketinfo.cpp:1368).
        if (prem.Flag108 && prem.Price == 0 && price == 0)
        {
            if (MeratProductRules.IsSoldOut(prem))
            {
                Notice(Common(0xa17));
                return false;
            }
            var subIds = new List<int>(prem.LimitProducts.Count);
            foreach (var sub in prem.LimitProducts)
                if (sub != null && sub.ItemId != 0) subIds.Add(sub.ItemId);
            if (!HasBagRoom(subIds)) return false;

            var buy = BuildLimitedBuyPacket(item, SourceKindAdPush, payType, 0, 0, HasStarPoint(prem));
            Purchases.Queue(new MeratPurchaseQueue.Pending
            {
                Buy = buy,
                Product = item,
                Name = ProductDisplayName(item),
                PayType = payType,
            }, SourceKindAdPush);
            Purchases.Start(SourceKindAdPush);
            return true;
        }

        // Branch B: open UIMarketBillDialog (0x4f17) for confirmation (uiadpushlimiteddialog.cpp:458-461 -> OpenBuyBill :752-790).
        if (OpenMarketBill == null || IsMarketBillOpen()) return false;
        if (!CanBuyPremium(prem)) return false;
        if (!CanAfford(payType, price)) return false;

        var param = new MarketBillParam
        {
            Type = 3,
            DialogId = AdPushLimitedDialogController.UiId,
            MovieName = "onClickBuy",
            Currency = payType,
            Gift = false,
            HasUgc = false,
            Fixed = true,
            FixedPrice = price,
            SourceKind = SourceKindAdPush,
            ShopId = 0,
            FixedProduct = item,
        };
        if (HasStarPoint(prem))
        {
            param.FixedPaybackType = 0xf;
            param.FixedPayback = prem.Point;
        }

        // OpenBuyBill (uimeratmarketcommon.cpp:773-786) + ASMeratMarketBuyBillData::SetPremiumOption (asbilldata.cpp:447-458).
        foreach (var sub in prem.LimitProducts)
        {
            if (sub == null) continue;
            var icon = new List<(string, object)>();
            if (Model?.Tables != null && sub.ItemId != 0)
            {
                var preview = Item.Create(Model.Tables.Items, sub.ItemId, sub.Grade);
                if (preview != null) ItemSlot.Build(icon, preview, Model.HasLocalPlayer, 0x415, Model, Model.ItemSlotSources);
            }
            string subName = !string.IsNullOrEmpty(sub.Name) ? sub.Name : (Model?.Tables.ItemName(sub.ItemId) ?? "");
            param.Rows.Add(new MarketBillRow
            {
                ItemId = sub.ItemId,
                Name = subName,
                Icon = icon,
                Price = 0,
                PrevPrice = 0,
                PayType = 0x11,
                SelectedOption = FormatSubOption(sub),
                SerialId = sub.Id,
                Option = sub.Id,
                MarketProduct = item,
            });
        }
        param.Buy = (pa, mapPay) => ConfirmFixedPurchase(pa, mapPay);
        param.Tooltip = (args, pa) => MeratProductTooltip.OfBillRow(Model, args, pa, null);
        OpenMarketBill(param);
        return true;
    }

    /// <summary>
    /// FUN_140ebded0 (@0x140ebded0, uimeratmarketcommon.cpp:543-630) fixed-price limited-bundle path:
    /// re-verifies server balances, buyer limits and bag space, then queues one BuyPacket and starts the queue.
    /// </summary>
    public bool ConfirmFixedPurchase(MarketBillParam pa, IReadOnlyDictionary<int, long> mapPay)
    {
        if (pa == null || !pa.Fixed || pa.FixedPrice < 0 || pa.Rows.Count == 0 || Purchases == null) return false;
        if (pa.FixedProduct is not { Kind: 0, Premium: { Type: 3 } prem } item) return false;
        if (Purchases.Running)
        {
            Notice(CommonKey("s_meratmarket_error_buying"));
            return false;
        }

        // FUN_140ebc590 (uimeratmarketcommon.cpp:350-362, :590): every amount in the payment map must be payable.
        bool checkedAny = false;
        if (mapPay != null)
        {
            foreach (var kv in mapPay)
            {
                if (kv.Value < 0) return false;
                if (kv.Value == 0) continue;
                checkedAny = true;
                if (!CanAfford(kv.Key, kv.Value)) return false;
            }
        }
        if (!checkedAny && pa.FixedPrice > 0 && !CanAfford(pa.Currency, pa.FixedPrice)) return false;

        // Re-check product eligibility before committing spend.
        if (!CanBuyPremium(prem)) return false;

        // FUN_140ebcc20 (uimeratmarketcommon.cpp:426-455, :594): bag slots per inventory tab.
        var ids = new List<int>(pa.Rows.Count);
        foreach (var r in pa.Rows)
            if (r != null && r.ItemId != 0) ids.Add(r.ItemId);
        if (!HasBagRoom(ids)) return false;

        var buy = BuildLimitedBuyPacket(item, pa.SourceKind, pa.Currency, pa.ShopId, pa.FixedPrice, HasStarPoint(prem));
        Purchases.Queue(new MeratPurchaseQueue.Pending
        {
            Buy = buy,
            Product = item,
            Name = ProductDisplayName(item),
            PayType = pa.Currency,
        }, pa.SourceKind);
        Purchases.Start(pa.SourceKind);
        return true;
    }

    /// <summary>CMeratMarketBuy::FUN_140d60a80 (@0x140d60a80, meratmarketman.cpp:1834-1857) + FUN_140d60d60 + FUN_140d60ea0.</summary>
    public static MeretMarketBuy BuildLimitedBuyPacket(MeratProduct item, int sourceKind, int payType, int shopId, long price, bool starPoint)
    {
        int premiumId = item.Key.PremiumId != 0 ? item.Key.PremiumId : (item.Premium?.Id ?? 0);
        return new MeretMarketBuy
        {
            Kind = sourceKind,
            PremiumId = premiumId,
            UgcId = item.Key.UgcId,
            Quantity = 1,
            Option = 0,
            BookmarkId = 0,
            Index = 0,
            Total = 1,
            ShopId = shopId,
            Gift = 0,
            Receiver = "",
            Message = "",
            Price = price,
            StarPoint = starPoint,
            PayType = payType,
        };
    }

    bool HasStarPoint(MeratPremiumProduct p) => IsStarPointEventActive() && p.HasPoint && p.Point > 0;

    bool CanBuyPremium(MeratPremiumProduct m)
    {
        long now = Buyer.ServerTime();
        return MeratProductRules.CheckCanBuyPremium(
            Model?.Tables,
            m.JobFlags, m.MinLevel, m.MaxLevel, m.PcCafe,
            m.AchievementId, m.AchievementRank,
            MeratProductRules.IsSoldOut(m), MeratProductRules.IsSelling(m, now), MeratProductRules.IsEventPeriod(m, now),
            Buyer.JobGroup(), Buyer.Level(), Buyer.LevelCap(), PcBangGrade(),
            HasAchieve, TaggedAchieveTitle,
            CommonKey, Common, Notice);
    }

    /// <summary>FUN_1418ff110 (uicommon.cpp:1160): validates server-authoritative wallet balance and notifies on shortage.</summary>
    bool CanAfford(int payType, long price)
    {
        if (price < 0) return false;
        if (price == 0) return true;
        switch (payType)
        {
            case 1:
                if (MesoBalance() >= price) return true;
                Notice(Common(0x34));
                return false;
            case 3:
                if (BlueBalance() >= price) return true;
                if (ShowLackMerat != null) ShowLackMerat();
                else Notice(CommonKey("s_err_lack_merat"));
                return false;
            case 9:
                if (RedBalance() >= price) return true;
                Notice(CommonKey("s_err_lack_redmerat"));
                return false;
            default:
                return false;
        }
    }

    /// <summary>FUN_140ebcc20 (uimeratmarketcommon.cpp:426-455): counts required slots per inventory tab (0..14, and the
    /// extended dialect's instrument and score tabs: <see cref="Ms2.Net.Packets.ItemBook.IsCategory"/>); box 0xa01 if short.</summary>
    bool HasBagRoom(List<int> itemIds)
    {
        var need = new int[Ms2.Net.Packets.ItemBook.Tabs];
        for (int i = 0; i < itemIds.Count; i++)
        {
            int id = itemIds[i];
            if (id == 0) continue;
            int tab = ItemTab(id);
            if (Ms2.Net.Packets.ItemBook.IsCategory(tab)) need[tab]++;
        }
        for (int tab = 0; tab < need.Length; tab++)
        {
            if (need[tab] > 0 && EmptySlotCount(tab) < need[tab])
            {
                ShowMessageBox(Common(0xa01, InventoryTabName(tab), need[tab]));
                return false;
            }
        }
        return true;
    }

    string FormatSubOption(MeratPremiumProduct sub)
    {
        if (Model?.Tables == null || sub.ItemId == 0) return "";
        var data = Model.Tables.Items.Get(sub.ItemId);
        if (data == null || (data.SlotMax <= 1 && sub.DurationDays == 0)) return "";
        bool byDay = sub.DurationDays > 0;
        int bonus = sub.BonusQuantity;
        if (byDay)
            return CommonKey(bonus == 0 ? "s_common_day" : "s_common_day_bonus", sub.DurationDays, bonus);
        return CommonKey(bonus == 0 ? "s_common_count" : "s_common_count_bonus", sub.Quantity, bonus);
    }

    string ProductDisplayName(MeratProduct p) =>
        !string.IsNullOrEmpty(p.Premium?.Name) ? p.Premium.Name : (Model?.Tables.ItemName(p.Premium?.ItemId ?? 0) ?? "");

    string Common(int id, params object[] args)
    {
        string fmt = Model?.Tables.Common(id) ?? "";
        return args.Length == 0 ? fmt : ClientFormat.Format(fmt, args);
    }

    string CommonKey(string key, params object[] args)
    {
        string fmt = Model?.Tables.Common(key) ?? key;
        return args.Length == 0 ? fmt : ClientFormat.Format(fmt, args);
    }
}
