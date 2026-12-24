using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIVIPGoodsShopDialog (client/ms2/uivipgoodsshopdialog.cpp, @0x140fb9ac0-0x140fc07a0, UI id 0x4f1d, movie
/// uivipgoodsshopdialog, type name "VIPGoodsShopDialog"): lists VIP membership packages from <see cref="VipTable"/>,
/// requests remaining limited-goods counts on load (PremiumClub mode 3), opens <see cref="MarketBillDialogController"/>
/// on onClickBuyGoods after checking VIPServicePeriodLimitDay, sends PremiumClub mode 4 on bill confirmation, and
/// shows the bought confirmation box on mode 4.
/// </summary>
public sealed class VipGoodsShopDialogController : UiController
{
    public const int UiId = 0x4f1d;
    public const int BonusSlotIconType = 0x415; // CreateItemInfoSlot(bindId, item, 0, 0x415, 0) (uivipgoodsshopdialog.cpp:374)

    public override string Movie => "uivipgoodsshopdialog";
    protected override bool TweenEnabled => true;   // UIVIPGoodsShopDialog ctor: SetTweenEnabled(1) (uivipgoodsshopdialog.cpp:127)
    protected override string EntityMethod => "alignment";
    /// <summary>GetTypeName (@0x140fb9c30, uivipgoodsshopdialog.cpp:137).</summary>
    public override string TypeName => "VIPGoodsShopDialog";

    readonly VipState state;
    readonly List<string> bindIds = new();
    bool subscribed;
    bool ready; // m_bReady (uivipgoodsshopdialog.cpp:126, :156, :165, :290)
    int visibleGoodsCount;
    ulong lastTickMs;

    public VipGoodsShopDialogController(VipState state)
    {
        this.state = state;
        Unloaded += OnUnloaded;
    }

    public VipState State => state;
    bool Loaded => Host?.Entity != null && !IsClosed;

    /// <summary>Sends outbound PremiumClub requests (modes 3 and 4).</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>Local player's VIP expiration time (Unix seconds).</summary>
    public Func<long> VipEndTime = () => 0;
    /// <summary>Current server time (Unix seconds).</summary>
    public Func<long> ServerTime = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    /// <summary>Client::Constants VIPServicePeriodLimitDay (+0x6f40, uivipgoodsshopdialog.cpp:422); 0 = no cap.</summary>
    public Func<int> VipPeriodLimitDays = () => 0;
    /// <summary>Formats a currency price (FUN_1418fec00 / FUN_1418fef90, vipgoods.cpp:73).</summary>
    public Func<int, long, bool, string> FormatPrice = (payType, amount, _) => amount.ToString();
    /// <summary>Opens UIMarketBillDialog (0x4f17) with the VIP package bill (uivipgoodsshopdialog.cpp:514-519).</summary>
    public Action<MarketBillParam> OpenMarketBill = _ => { };
    /// <summary>Shows a plain message box (ShowMessageBox, e.g. s_vip_dialog_goods_buy_limit).</summary>
    public Action<string> ShowBox = _ => { };
    /// <summary>Shows the purchased VIP goods confirmation box (mode 4, uivipgoodsshopdialog.cpp:292-304).</summary>
    public Action<string, string> ShowPurchasedBox = (_, _) => { };
    /// <summary>Optional balance override; when null, checks Model.Player via CurrencyWallet (FUN_1418ff110).</summary>
    public Func<int, long, bool> CanAfford;
    /// <summary>CUIService::ShowLackMeratAsk (@0x141add210, uicommon.cpp:1086) for Meret/BlueMeret shortfall.</summary>
    public Action ShowLackMeratAsk = () => { };
    /// <summary>ShowSystemNotice (uicommon.cpp:1103) for RedMeret/Meso shortfall.</summary>
    public Action<string> SystemNotice = _ => { };
    /// <summary>MyPC::FUN_14152e2f0 (uivipgoodsshopdialog.cpp:222, :580): returns the worn item to compare against a bonus item.</summary>
    public Func<Item, Item> WornFor = _ => null;
    /// <summary>Active bound bonus-item slot names registered in <see cref="UiModel.ItemSlots"/>.</summary>
    public IReadOnlyList<string> BindIds => bindIds;
    /// <summary>m_bReady: true after RefreshGoodsList until Close/Unload (uivipgoodsshopdialog.cpp:156, :290).</summary>
    public bool Ready => ready;

    /// <summary>OnLoadComplete (@0x140fb9e10, uivipgoodsshopdialog.cpp:176): sends PremiumClub mode 3.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        Subscribe();
        Send(PremiumClubRequest.LoadGoods());
        if (state.GoodsReady) RefreshGoodsList();
    }

    void Subscribe()
    {
        if (subscribed) return;
        subscribed = true;
        state.GoodsListChanged += OnGoodsListChanged;
        state.GoodsPurchased += OnGoodsPurchased;
    }

    void OnUnloaded()
    {
        if (subscribed)
        {
            subscribed = false;
            state.GoodsListChanged -= OnGoodsListChanged;
            state.GoodsPurchased -= OnGoodsPurchased;
        }
        ready = false;
        ReleaseBindIds();
    }

    /// <summary>vfunc_67 (@0x140fb9cb0, uivipgoodsshopdialog.cpp:151-158): releases bonus item slots and clears m_bReady immediately on close.</summary>
    public override void Close()
    {
        ReleaseBindIds();
        ready = false;
        base.Close();
    }

    void ReleaseBindIds()
    {
        if (Host?.Model is { } m)
            foreach (var id in bindIds) m.UnregisterItemSlot(id);
        bindIds.Clear();
    }

    void OnGoodsListChanged()
    {
        if (Loaded) RefreshGoodsList();
    }

    void OnGoodsPurchased(int goodsId)
    {
        if (!Loaded) return;
        var goods = Model?.Tables.Vip.GetGoods(goodsId);
        if (goods == null) return;
        string name = Model.Tables.Vip.GoodsName(goodsId);
        string priceText = PriceTextOf(goods, shortForm: false);
        string itemMsg = ClientFormat.Format(Model.Tables.Common(0x9f6) ?? "", name, priceText);
        string fullMsg = ClientFormat.Format(Model.Tables.Common(0x9f4) ?? "", Model.Tables.Common(0x9f8) ?? "", itemMsg);
        string title = Model.Tables.Common(0x9f5) ?? "";
        ShowPurchasedBox(title, fullMsg);
    }

    /// <summary>vfunc_72 (@0x140fb9d50, uivipgoodsshopdialog.cpp:161): checks once per second if visible goods changed.</summary>
    public void Tick(ulong nowMs)
    {
        if (!Loaded || !ready || !state.GoodsReady) return;
        if (nowMs - lastTickMs < 1000) return;
        lastTickMs = nowMs;
        if (VisibleGoods(ServerTime()).Count != visibleGoodsCount)
            RefreshGoodsList();
    }

    /// <summary>vfunc_28 (@0x140fb9e90, uivipgoodsshopdialog.cpp:188): onClickBuyGoods(goodsId).</summary>
    public override bool OnCallback(string method, object[] args)
    {
        if (base.OnCallback(method, args)) return true;
        if (method.Equals("onClickBuyGoods", StringComparison.OrdinalIgnoreCase))
        {
            if (args.Length > 0)
            {
                int goodsId = (int)Rt.ToNumber(args[0]);
                OnClickBuyGoods(goodsId);
            }
            return true;
        }
        return false;
    }

    /// <summary>vfunc_49 (@0x140fb9f70, uivipgoodsshopdialog.cpp:206): bonusItem, effectIcon, buyLimit tooltips.</summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        if (Model is not { HasLocalPlayer: true }) return null;
        string type = args.Length > 0 ? Rt.ToString(args[0]) : "";
        if (type == "bonusItem" && args.Length > 2)
        {
            int goodsId = (int)Rt.ToNumber(args[1]);
            int idx = (int)Rt.ToNumber(args[2]) - 1;
            var g = Model.Tables.Vip.GetGoods(goodsId);
            return BuildBonusItemTooltip(g, idx);
        }
        if (type == "effectIcon")
        {
            return BuildEffectTooltip();
        }
        if (type == "buyLimit" && args.Length > 1)
        {
            int goodsId = (int)Rt.ToNumber(args[1]);
            var g = Model.Tables.Vip.GetGoods(goodsId);
            if (g == null || !g.HasBuyLimit || state.RemainingOf(goodsId) != 0) return null;
            string key = g.BuyLimitResetType switch
            {
                1 => "s_vip_dialog_goods_sales_tooltip_day_limit",
                2 => "s_vip_dialog_goods_sales_tooltip_week_limit",
                3 => "s_vip_dialog_goods_sales_tooltip_month_limit",
                _ => null,
            };
            if (key == null) return null;
            var tip = AsTooltip.Text(Model.Tables.Common(key) ?? "");
            if (tip != null) tip["align"] = 5;
            return tip;
        }
        return null;
    }

    IDictionary<string, object> BuildEffectTooltip()
    {
        var effects = Model?.Tables.Vip.BenefitEffects;
        if (effects == null || effects.Count == 0) return null;
        var e = effects[0];
        var level = Model.Tables.Additional.GetLevel((uint)e.EffectId, (ushort)e.EffectLevel);
        return level == null ? null : BuffTooltip.Build(Model.Tables, level, 3, 0);
    }

    /// <summary>uivipgoodsshopdialog.cpp:219-229, :576-586: bonus item tooltip with clamped count, worn compare (FUN_1409e13a0),
    /// and bonus period override (FUN_1409d6a40) when BonusItemPeriods[idx] > 0.</summary>
    IDictionary<string, object> BuildBonusItemTooltip(VipGoods g, int idx)
    {
        if (g == null || Model == null || idx < 0 || idx >= g.BonusItemIds.Count) return null;
        var item = Item.Create(Model.Tables.Items, g.BonusItemIds[idx], g.BonusItemRanks[idx]);
        if (item == null) return null;
        item.SetCountClamped(Math.Max(1, g.BonusItemCounts[idx]));
        var worn = WornFor?.Invoke(item);
        var tip = new ItemTooltip(Model, 4) { Localize = k => Host?.Player?.Translate?.Invoke(k) ?? k };
        if (!tip.FillCompare(worn, item)) return null;
        if (idx < g.BonusItemPeriods.Count && g.BonusItemPeriods[idx] > 0)
            tip.SetUsePeriodMinutes(item.ItemId, g.BonusItemPeriods[idx]);
        return tip.Data;
    }

    /// <summary>BuildBillTooltip (@0x140fbce80, uivipgoodsshopdialog.cpp:544-589): MarketBillDialog m_dgTooltip callback.
    /// Row 0 returns the VIP benefit effect tooltip; rows 1..N return the corresponding bonus item tooltip with compare and period.</summary>
    public IDictionary<string, object> BuildBillTooltip(object[] args, VipGoods g)
    {
        if (Model is not { HasLocalPlayer: true } || !Loaded || g == null || args == null || args.Length < 2) return null;
        if (Rt.IsNullish(args[0])) return null;
        int index = (int)Rt.ToNumber(args[1]);
        if (index == 0) return BuildEffectTooltip();
        return index > 0 ? BuildBonusItemTooltip(g, index - 1) : null;
    }

    /// <summary>FUN_140fbb940 (@0x140fbb940, uivipgoodsshopdialog.cpp:389): filters active, unexhausted VIP goods sorted by DisplayOrder desc.</summary>
    public List<VipGoods> VisibleGoods(long now)
    {
        var result = new List<VipGoods>();
        if (Model?.Tables.Vip == null) return result;
        foreach (var g in Model.Tables.Vip.Goods)
        {
            if (g.HasSalesPeriod && g.SalesEndDate < now) continue;
            if (g.HasBuyLimit && state.RemainingOf(g.Id) == 0) continue;
            result.Add(g);
        }
        result.Sort((a, b) => b.DisplayOrder.CompareTo(a.DisplayOrder));
        return result;
    }

    /// <summary>RefreshGoodsList (@0x140fbaca0, uivipgoodsshopdialog.cpp:309).</summary>
    public void RefreshGoodsList()
    {
        if (!Loaded) return;
        if (Host.Child("m_goodsList") is not { } list) return;
        ReleaseBindIds();
        Host.Invoke(list, "resetRenderer");
        var dp = Host.Get(list, "dataProvider");
        if (!Rt.IsNullish(dp)) Host.Invoke(dp, "cleanUp");
        Host.Set(list, "scrollPosition", 0);

        long now = ServerTime();
        var goods = VisibleGoods(now);
        visibleGoodsCount = goods.Count;
        var rows = new List<object>(goods.Count);
        foreach (var g in goods)
        {
            int disableType = (g.HasSalesPeriod && g.SalesStartDate > now) ? 1 : 0;
            int remaining = g.HasBuyLimit ? state.RemainingOf(g.Id) : 0;
            var obj = Host.Obj(
                ("id", (uint)g.Id),
                ("label", Model.Tables.Vip.GoodsName(g.Id)),
                ("disableType", disableType),
                ("originalPrice", g.SalePrice == g.Price ? 0.0 : (double)g.Price),
                ("salePriceText", PriceTextOf(g, shortForm: true)),
                ("salePrice", (double)g.SalePrice),
                ("saleTag", g.SaleTag));
            if (g.HasSalesPeriod)
                Host.Set(obj, "salesDuration", SalesPeriodText(g));
            if (g.HasBuyLimit && remaining > 0)
            {
                string key = g.BuyLimitResetType switch
                {
                    0 => "s_vip_dialog_goods_sales_limit",
                    1 => "s_vip_dialog_goods_sales_day_limit",
                    2 => "s_vip_dialog_goods_sales_week_limit",
                    3 => "s_vip_dialog_goods_sales_month_limit",
                    _ => "",
                };
                if (key.Length > 0)
                    Host.Set(obj, "buyLimit", ClientFormat.Format(Model.Tables.Common(key) ?? "", remaining));
            }
            for (int j = 0; j < g.BonusItemIds.Count; j++)
            {
                int itemId = g.BonusItemIds[j];
                if (Model.Tables.Items.Get(itemId) == null) continue;
                var item = Item.Create(Model.Tables.Items, itemId, g.BonusItemRanks[j]);
                if (item == null) continue;
                item.Count = (uint)Math.Max(1, g.BonusItemCounts[j]);
                string bindId = $"{TypeName}_{bindIds.Count + 1}";
                Model.ItemSlots[bindId] = new ItemInfoSlot(bindId, item, 0, BonusSlotIconType, 0);
                bindIds.Add(bindId);
                Host.Set(obj, $"bonusItemBindID{j + 1}", bindId);
                Host.Set(obj, $"bonusItemName{j + 1}", Model.Tables.ItemName(itemId) ?? "");
            }
            if (!Rt.IsNullish(dp)) Host.Invoke(dp, "push", obj);
            else rows.Add(obj);
        }
        if (Rt.IsNullish(dp))
        {
            var fresh = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
            foreach (var r in rows) Host.Invoke(fresh, "push", r);
            Host.Set(list, "dataProvider", fresh);
        }
        Host.Invoke(list, "invalidate");
        Host.Invoke(list, "validateNow");
        Host.Invoke("initCurPage");
        ready = true;
    }

    /// <summary>OnClickBuyGoods (@0x140fbbae0, uivipgoodsshopdialog.cpp:413).</summary>
    public void OnClickBuyGoods(int goodsId)
    {
        var g = Model?.Tables.Vip.GetGoods(goodsId);
        if (g == null) return;
        long now = ServerTime();
        long end = VipEndTime();
        int limitDays = VipPeriodLimitDays();
        if (end > now && limitDays > 0)
        {
            long window = limitDays * 86400L;
            if (end - now > window)
            {
                var until = Ms2.Net.MsTime.LocalTm(end - window);   // CMsTime: the server's zone (uivipgoodsshopdialog.cpp:425-431)
                string timeText = ClientFormat.Format(
                    Model.Tables.Common("s_vip_dialog_goods_buy_limit_time_string") ?? "",
                    until.Year, until.Month, until.Day, until.Hour, until.Minute);
                string msg = ClientFormat.Format(
                    Model.Tables.Common("s_vip_dialog_goods_buy_limit") ?? "", limitDays, timeText);
                ShowBox(msg);
                return;
            }
        }
        OpenBillDialog(g);
    }

    /// <summary>OpenBillDialog (@0x140fbbe40, uivipgoodsshopdialog.cpp:454).</summary>
    void OpenBillDialog(VipGoods g)
    {
        int payType = g.PayType;
        bool buySent = false;
        var param = new MarketBillParam
        {
            Type = 3,
            DialogId = UiId,
            MovieName = TypeName,
            Currency = payType,
            Gift = false,
            Buy = (p, pay) =>
            {
                if (buySent) return;
                if (!CheckPayment(pay)) return;
                buySent = true;
                Send(PremiumClubRequest.PurchaseGoods(g.Id));
            },
            Tooltip = (args, _) => BuildBillTooltip(args, g), // uivipgoodsshopdialog.cpp:471
        };

        string effectIcon = "";
        var effects = Model.Tables.Vip.BenefitEffects;
        if (effects.Count > 0)
        {
            var level = Model.Tables.Additional.GetLevel((uint)effects[0].EffectId, (ushort)effects[0].EffectLevel);
            effectIcon = level?.Icon ?? "";
        }
        param.Rows.Add(new MarketBillRow
        {
            ItemId = g.Id,
            Name = Model.Tables.Vip.GoodsName(g.Id),
            Icon = new List<(string, object)> { ("iconPath", effectIcon) },
            Price = g.SalePrice,
            PayType = payType,
            EnableGift = false,
        });

        for (int i = 0; i < g.BonusItemIds.Count; i++)
        {
            int itemId = g.BonusItemIds[i];
            var data = Model.Tables.Items.Get(itemId);
            if (data == null) continue;
            string extra = g.BonusItemPeriods[i] > 0
                ? BuffTooltip.FormatTimeSpan(Model.Tables, g.BonusItemPeriods[i] * 60L, true, true, false, false)
                : ClientFormat.Format(Model.Tables.Common("s_common_count") ?? "{0}", g.BonusItemCounts[i]);
            param.Rows.Add(new MarketBillRow
            {
                ItemId = itemId,
                Name = Model.Tables.ItemName(itemId) ?? "",
                Icon = new List<(string, object)>
                {
                    ("iconPath", data.IconPath ?? ""),
                    ("itemGrade", g.BonusItemRanks[i]),
                    ("itemCount", g.BonusItemCounts[i]),
                },
                Price = 0,
                PayType = payType,
                EnableGift = false,
                Hidden = true,
                SelectedOption = extra,
            });
        }
        OpenMarketBill(param);
    }

    /// <summary>
    /// FUN_140ebc590 (@0x140ebc590, uimeratmarketcommon.cpp:350) -> FUN_1418ff110 (@0x1418ff110, uicommon.cpp:1160):
    /// checks every non-zero currency entry against the player's server wallet and posts ShowLackCurrencyMessage on shortfall.
    /// </summary>
    bool CheckPayment(IReadOnlyDictionary<int, long> pay)
    {
        if (pay == null) return true;
        foreach (var (payType, amount) in pay)
        {
            if (amount <= 0) continue;
            if (CanAfford != null)
            {
                if (!CanAfford(payType, amount)) return false;
                continue;
            }
            if (Model == null || !Model.HasLocalPlayer) return false;
            if (CurrencyWallet.Amount(Model.Player, payType, amount, () => 0, () => 0) < amount)
            {
                ShowLackCurrency(payType);
                return false;
            }
        }
        return true;
    }

    void ShowLackCurrency(int payType)
    {
        // ShowLackCurrencyMessage (@0x1418ff710, uicommon.cpp:1068) with nOpt = 1 for currencies 3 and 10 (FUN_1418ff110).
        switch (payType)
        {
            case 3:
            case 10:
                ShowLackMeratAsk();
                break;
            case 9:
                SystemNotice(Model?.Tables.Common("s_err_lack_redmerat") ?? "");
                break;
            case 1:
                SystemNotice(Model?.Tables.Common(0x34) ?? "");
                break;
        }
    }

    string PriceTextOf(VipGoods g, bool shortForm)
    {
        if (g.SalePrice == 0) return Model.Tables.Common("s_vip_dialog_goods_free") ?? "";
        return FormatPrice(g.PayType, g.SalePrice, shortForm);
    }

    /// <summary>VipGoods' period text (commonfiles/vipgoods.cpp:102): both ends as FormatMonthDayHourMinute (@0x140b8ec90,
    /// "s_common_month_date_hour_min") of the server's local time.</summary>
    internal string SalesPeriodText(VipGoods g)
    {
        string Date(long time)
        {
            var d = Ms2.Net.MsTime.LocalTm(time);
            return ClientFormat.Format(Model.Tables.Common("s_common_month_date_hour_min") ?? "", d.Month, d.Day, d.Hour, d.Minute);
        }
        return ClientFormat.Format(Model.Tables.Common("s_vip_dialog_goods_sales_duration") ?? "{0} ~ {1}", Date(g.SalesStartDate), Date(g.SalesEndDate));
    }
}
