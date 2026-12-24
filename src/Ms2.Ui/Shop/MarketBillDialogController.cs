using Ms2.Avm2;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2.Ui.Shop;

/// <summary>One row of the bill (ASBillData / ASMeratMarketBuyBillData): what the movie lists and what the sums add.</summary>
public sealed class MarketBillRow
{
    public int ItemId;                  // vfunc_1
    public string Name = "";            // itemName
    public List<(string, object)> Icon; // iconData: the item slot object
    public long Price, PrevPrice;       // vfunc_2 / vfunc_3 (salePrice and the one before an option change)
    public int PayType = 0x11;          // vfunc_4 (0x11 = none)
    public int PaybackType = 0x11;      // vfunc_8
    public long Payback, PrevPayback;   // vfunc_6 / vfunc_7 (the star point)
    public long RandomPayback;          // vfunc_9
    public string SelectedOption = "";
    /// <summary>arrOption: the product and its packs; empty without packs (<see cref="MeratPacks.Fill"/>).</summary>
    public readonly List<MarketBillOption> Options = new();
    public bool EnableGift;             // m_b40 (SetEnableGift, asbilldata.cpp:190), IsChecked @0x140eacf60: the row can be given as a gift
    public string StarPointText = "";
    public int SerialId;                // productOID
    public bool Hidden;                 // FUN_140eacf20: not counted in the total text
    public Ms2.Net.Packets.PremiumProduct Premium;
    public Ms2.Net.Packets.MeratProduct MarketProduct;
    /// <summary>The product the market's lists held under the row's key when the bill opened; another one later is a newer page's.</summary>
    public Ms2.Net.Packets.MeratProduct HeldProduct;
    public long SellerId;
    public int Option;
    /// <summary>The basket line the row buys (ASMeratMarketBuyBillData::GetBasketIndex @0x140d60ef0, uimeratmarketdialog.cpp:4277, 4334, an index
    /// there), null for a row that is not from the basket.</summary>
    public MeratBasketEntry BasketLine;
}

/// <summary>TMarketBillDataParam / TMeratMarketBillDataParam (uimarketbilldialog.h): what the dialog shows and the callbacks
/// the buttons call.</summary>
public sealed class MarketBillParam
{
    public int Type = 3;                // m_nType: 1 buy or gift, 3 buy, 4 basket
    public int DialogId;                // m_nDialogId: the opener's (0x4ec1 the market, 0x4ebc the cash shop, 0x4e3b the shop)
    public int Currency = 1;            // m_nCurrency
    public bool Gift;                   // TMarketBillDataParam::m_b2c (FUN_140eab940): gifting allowed (Flash "gift")
    public bool HasUgc;                 // TMeratMarketBillDataParam::m_bGift (SetGift): any UGC row (selects noticeKey)
    public bool Fixed;                  // m_b2d: HasFixedPrice
    public long FixedPrice;             // m_n30
    public int FixedPaybackType;        // m_n38
    public long FixedPayback;           // m_n40
    public int ShopId;                  // m_nShopId
    public int SourceKind;              // m_nSourceKind
    public string Extra = "";           // m_str70: additionalInfoDescText
    public Ms2.Net.Packets.MeratProduct FixedProduct;   // TMeratMarketBillDataParam::m_spE8 (uimeratmarketcommon.cpp:603, 771)
    public Ms2.Net.Packets.MeratProduct RandomSaleProduct, RandomCouponProduct;   // m_spF8 (type 6), m_sp108 (type 7 / 8): the buy click's product (uimeratmarketcommon.cpp:554, :572)
    public string MovieName = "";       // TMeratMarketBillDataParam::m_strMovie (uiadpushlimiteddialog.cpp:471)
    public readonly List<MarketBillRow> Rows = new();
    /// <summary>m_dgBuy(param, price map), m_dgGift(param, price map, name, message), m_dgCancel(param), m_dgTooltip(args, param).</summary>
    public Action<MarketBillParam, IReadOnlyDictionary<int, long>> Buy;
    public Action<MarketBillParam, IReadOnlyDictionary<int, long>, string, string> GiftBuy;
    public Action<MarketBillParam> Cancel;
    /// <summary>TMarketBillDataParam::m_dgTooltip (uimarketbilldialog.cpp:410): builds per-row tooltip for vfunc_49.</summary>
    public Func<object[], MarketBillParam, IDictionary<string, object>> Tooltip;
}

/// <summary>
/// UIMarketBillDialog (client/ms2/uimarketbilldialog.cpp, UI id 0x4f17, type name "MarketBillDialog", movie
/// uimarketbilldialog): the bill of a merat market or star shop purchase. <see cref="Param"/> is SetParam's; on load
/// InitData hands the rows and texts to the movie ("initData"); onClickBuy, onClickGiftOk, onUpdateTotalPrice and onChangeMode
/// are the movie's callbacks. Money is only summed here: the buy callback queues the packets.
/// </summary>
public sealed class MarketBillDialogController : ModalDialogController
{
    public override string Movie => "uimarketbilldialog";
    protected override bool TweenEnabled => true;   // UIMarketBillDialog ctor: SetTweenEnabled(1) (uimarketbilldialog.cpp:283)
    protected override string EntityMethod => "initData";
    public override string TypeName => "MarketBillDialog";
    public override bool KeysWhileTextFocused => true;   // FUN_1422dc3b0(1) in the ctor (uimarketbilldialog.cpp:284)
    public const int UiId = 0x4f17;
    public override int TypeId => UiId;

    /// <summary>GetCommon text by key / id (the strings of the notices and the fee lines).</summary>
    public Func<string, string> Text;
    public Func<int, string> TextId;
    /// <summary>FUN_1418fec00(payType, amount): an amount as the currency's text; GetCurrencyName(payType).</summary>
    public Func<int, long, string> PriceText = (_, a) => a.ToString();
    public Func<int, string> CurrencyName = t => t.ToString();
    /// <summary>The local player's name (MyPC::vfunc_77), for the own-name gift refusal.</summary>
    public Func<string> PlayerName = () => "";
    /// <summary>FindBlockedAction(0x26) with ShowBlockNotice(block, 0x26, 0) (uimarketbilldialog.cpp:369): true when the buy
    /// is blocked (the host shows the box).</summary>
    public Func<bool> BuyBlocked = () => false;

    /// <summary>PaybackManagerClient::FUN_140a8b490 (uimarketbilldialog.cpp:718): populates Param.Extra before initData.</summary>
    public Action<MarketBillParam> ApplyPayback;

    public MarketBillParam Param { get; private set; }
    public int Mode { get; private set; }
    public long Total { get; private set; }
    public readonly Dictionary<int, long> Prices = new(), Paybacks = new(), RandomPaybacks = new();
    public bool Dirty { get; private set; }
    /// <summary>The rows as the movie holds them, and whether "initData" is running (it reports the first choice before the texts are up).</summary>
    readonly List<object> shownRows = new();
    bool building, giftMode;

    string T(string key) => Text != null ? Text(key) ?? key : Model?.Tables.Common(key) ?? key;

    /// <summary>FUN_1406a6140 (the mask a blueprint bill spends its pay type 3 amount over): 7.</summary>
    public const int BlueprintMask = 7;
    /// <summary>m_bBlueprint (uimarketbilldialog.cpp:686): a pay type 3 row's item is a blueprint (CItemData::IsScoreItem).</summary>
    public bool Blueprint { get; private set; }
    /// <summary>The merat wallet kinds (AccountSessionState); unset = the local player's.</summary>
    public Func<long[]> Wallet;
    long[] Pool() => Wallet != null ? Wallet() : Pc.MeratWallet;

    /// <summary>FUN_140eabc00 / FUN_140eabdc0 (uimarketbilldialog.cpp:143, :172) over the pool rows: FUN_140eabae0 gives each row the name of
    /// FUN_1418fe5d0(kind) (common string 0x98a + kind, "" outside 0..3: the row is left out) and its amount in 0x987; one per line.</summary>
    (string Names, string Amounts) PoolTexts(List<(int Kind, long Amount)> rows)
    {
        var names = new System.Text.StringBuilder(); var amounts = new System.Text.StringBuilder();
        foreach (var (kind, money) in rows)
        {
            string name = kind is >= 0 and <= 3 ? TextId?.Invoke(0x98a + kind) ?? "" : "";
            if (name.Length == 0) continue;
            if (names.Length > 0) names.Append('\n');
            names.Append(name);
            if (amounts.Length > 0) amounts.Append('\n');
            amounts.Append(ClientFormat.Format(TextId?.Invoke(0x987) ?? "", Thousands(money)));
        }
        return (names.ToString(), amounts.ToString());
    }

    /// <summary>SetParam: a fixed price is the price map, the total and the payback map.</summary>
    public void SetParam(MarketBillParam p)
    {
        Param = p;
        Total = 0;
        Prices.Clear(); Paybacks.Clear(); RandomPaybacks.Clear();
        Blueprint = false;
        if (p != null && p.Fixed)
        {
            Prices[p.Currency] = p.FixedPrice;
            Total = p.FixedPrice;
            if (p.FixedPaybackType != 0 && p.FixedPaybackType != 0x11 && p.FixedPayback > 0)
                Paybacks[p.FixedPaybackType] = p.FixedPayback;
        }
    }

    /// <summary>GetModeName.</summary>
    public static string ModeName(int mode) => mode switch { 1 => "buyGift", 3 => "buy", 4 => "basket", _ => "" };

    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Param == null) { Close(); return; }
        Mode = Param.Type;
        InitData();
    }

    void Add(Dictionary<int, long> map, int type, long amount)
    {
        if (Param != null && Param.Fixed) return;
        map.TryGetValue(type, out long cur);
        map[type] = Math.Max(cur + amount, 0);
    }

    /// <summary>AddPrice (also the total), AddRandomPayback, AddPayback (not the pay type 0x11).</summary>
    public void AddPrice(int type, long amount)
    {
        if (Param != null && Param.Fixed) return;
        Add(Prices, type, amount);
        Total += amount;
    }
    public void AddRandomPayback(int type, long amount) => Add(RandomPaybacks, type, amount);
    public void AddPayback(int type, long amount) { if (type != 0x11) Add(Paybacks, type, amount); }

    /// <summary>InitData: the rows to the movie, the sums, the notice keys; then the fee texts.</summary>
    void InitData()
    {
        var rows = new List<object>();
        var o = new List<(string, object)>();
        if (Mode == 4)
        {
            foreach (var r in Param.Rows) rows.Add(RowObject(r));
            o.Add(("noticeKey", "$s_marketbill_notice_meratmarket_basket"));
        }
        else
        {
            uint count = 0;
            foreach (var r in Param.Rows)
            {
                rows.Add(RowObject(r));
                AddPrice(r.PayType, r.Price);
                AddRandomPayback(r.PayType, r.RandomPayback);
                AddPayback(r.PaybackType, r.Payback);
                if (r.PayType == 3 && Model?.Tables.Items.Get(r.ItemId) is { IsScoreItem: true }) Blueprint = true;
                if (!r.Hidden) count++;
            }
            o.Add(("totalText", ClientFormat.Format(TextId?.Invoke(0xa40) ?? Model.Tables.Common(0xa40) ?? "", count)));
            string notice = "", noticeGift = "";
            if (Param.DialogId == 0x4ec1) { notice = noticeGift = Param.HasUgc ? "$s_marketbill_notice_meratmarket" : "$s_marketbill_notice_meratmarket_only_premium"; }
            else if (Param.DialogId == 0x4ebc) { notice = "$s_marketbill_notice_cashshop"; noticeGift = "$s_marketbill_notice_cashshop_gift"; }
            o.Add(("noticeKey", notice)); o.Add(("noticeGiftKey", noticeGift));
            o.Add(("gift", Param.Gift));
            ApplyPayback?.Invoke(Param);
            if (Param.Extra.Length > 0) o.Add(("additionalInfoDescText", Param.Extra));
        }
        var dp = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
        foreach (var row in rows) Host.Invoke(dp, "push", row);
        o.Add(("dp", dp));
        o.Add(("mode", ModeName(Param.Type)));
        shownRows.Clear();
        shownRows.AddRange(rows);
        building = true;
        Host.Invoke(Host.Entity, "initData", Host.Obj(o.ToArray()));
        building = false;
        FillTexts();
    }

    /// <summary>ASBillData::GetValue / ASMeratMarketBuyBillData::FUN_1409ac6f0: the row's members.</summary>
    object RowObject(MarketBillRow r)
    {
        var o = new List<(string, object)>
        {
            ("iconData", r.Icon != null ? Host.Obj(r.Icon.ToArray()) : null),
            ("itemName", r.Name),
            ("strSalePrice", PriceText(r.PayType, r.Price)), ("salePrice", r.Price),
            ("strRandomPaybackPrice", r.RandomPayback > 0 ? PriceText(r.PayType, r.RandomPayback) : ""),
            ("randomPaybackPrice", r.RandomPayback),
            ("selectedOption", r.SelectedOption), ("enableGift", r.EnableGift),
            ("strStarPoint", r.StarPointText), ("starPoint", r.Payback),
            ("productOID", r.SerialId),
        };
        if (r.Options.Count > 0)
        {
            o.Add(("useDropDown", true));
            o.Add(("selectedOptionIndex", r.Options.FindIndex(x => x.Id == r.Option)));
            var options = Host.RT.Construct(Host.RT.GetClass("Array"), Array.Empty<object>());
            foreach (var x in r.Options) Host.Invoke(options, "push", OptionObject(x, r.PayType));
            o.Add(("arrOption", options));
        }
        return Host.Obj(o.ToArray());
    }

    /// <summary>ASBillData::AddOptionRow (@0x1409ad420, asbilldata.cpp:596): the struck list price shows with the sale text only.</summary>
    object OptionObject(MarketBillOption x, int payType) => Host.Obj(
        ("label", x.Label), ("saleText", x.SaleText),
        ("strSalePrice", PriceText(payType, x.SalePrice)), ("salePrice", x.SalePrice),
        ("strPrice", x.SaleText.Length > 0 ? AchieveTexts.Group(x.Price) : ""), ("price", x.Price),
        ("strStarPoint", x.StarPointText), ("starPoint", x.Point),
        ("marketSN", x.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>
    /// The choice the movie reports (selectData.curData of its row, asbilldata.cpp GetSelectedOption): price, star points and option of the
    /// row come from our own record of that pack. The movie's row takes them too, since a line it draws again (scrolled, or in gift mode)
    /// starts from the row: the client leaves the first price there, so its gift mode shows another price than it charges.
    /// </summary>
    void TakeChoice(MarketBillRow r, object shown)
    {
        r.PrevPrice = r.Price;
        r.PrevPayback = r.Payback;
        var picked = Host.Get(Host.Get(shown, "selectData"), "curData");
        if (Rt.IsNullish(picked) || Host.Get(picked, "marketSN") is not { } sn || Rt.IsNullish(sn)) return;
        int index = r.Options.FindIndex(x => x.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) == Rt.ToString(sn));
        if (index < 0) return;
        var option = r.Options[index];
        r.Option = option.Id;
        r.Price = option.SalePrice;
        r.SelectedOption = option.Label;
        if (r.PaybackType == 0xf) r.Payback = option.Point;
        Host.Set(shown, "selectedOptionIndex", index);
        Host.Set(shown, "selectedOption", option.Label);
        Host.Set(shown, "strSalePrice", PriceText(r.PayType, r.Price));
        Host.Set(shown, "salePrice", r.Price);
        Host.Set(shown, "strStarPoint", option.StarPointText);
        Host.Set(shown, "starPoint", r.Payback);
    }

    /// <summary>FUN_140ea7900 + FillFeeTexts (@0x140ea7e70) + FillPaybackTexts (@0x140ea8ab0, uimarketbilldialog.cpp:450-655):
    /// fills "m_totalFee" / "m_totalFeeText" and "m_totalPayback" / "m_totalPaybackText", aligns m_totalFeeText.x to m_totalFee.x,
    /// and grows the dialog height by the height gained so Constraints.BOTTOM shifts buttons and notice below the total lines.</summary>
    void FillTexts()
    {
        if (Mode == 4 || Mode == 0) { Dirty = false; return; }
        double grow = 0;
        var fee = Host.Child("m_totalFee");
        var feeText = Host.Child("m_totalFeeText");
        if (fee != null && feeText != null)
        {
            int oldHeight = HeightCeil(fee);
            var names = new System.Text.StringBuilder(); var amounts = new System.Text.StringBuilder(); var totals = new System.Text.StringBuilder();
            int lines = 0;
            void Line(int type, long value)
            {
                if (type == 3)
                {
                    // uimarketbilldialog.cpp:508-520 / :540-549: the pool rows follow without a separator; a blueprint bill splits
                    // (FUN_1406a6140() = 7, value) over the wallet (FUN_140eabdc0), else the pool of the amount (FUN_140eabc00).
                    var (pn, pa) = PoolTexts(Blueprint ? CubeBillDialogController.MaskedRows(Pool(), new[] { (BlueprintMask, value) })
                                                       : CubeBillDialogController.PoolRows(Pool(), value));
                    names.Append(pn); amounts.Append(pa);
                }
                else
                {
                    if (names.Length > 0) names.Append('\n');
                    names.Append(CurrencyName(type));
                    if (amounts.Length > 0) amounts.Append('\n');
                    amounts.Append(PriceText(type, value));
                }
                if (totals.Length > 0) totals.Append('\n');
                totals.Append(PriceText(type, value));
                lines++;
            }
            foreach (var (type, value) in AtlOrder(Prices)) Line(type, value);
            if (totals.Length == 0)
            {
                int cur = Param?.Currency ?? 1;
                names.Append(CurrencyName(cur)); amounts.Append(PriceText(cur, 0)); totals.Append(PriceText(cur, 0));
                lines++;
            }
            string nameText = ClientFormat.Format(TextId?.Invoke(0x998) ?? "", names.ToString());
            string amountText = ClientFormat.Format(TextId?.Invoke(0x999) ?? "", amounts.ToString(), totals.ToString());
            if (lines > 1) nameText += new string('\n', lines - 1);
            var giveNames = new List<string>(); var giveAmounts = new List<string>();
            foreach (var (type, value) in AtlOrder(Paybacks))
            {
                if (value <= 0) continue;
                giveNames.Add(CurrencyName(type)); giveAmounts.Add(PriceText(type, value));
            }
            if (giveAmounts.Count > 0)
            {
                nameText += "\n" + ClientFormat.Format(T("s_bill_givename_total"), string.Join("\n", giveNames));
                amountText += "\n" + ClientFormat.Format(T("s_bill_givepoint_total"), string.Join("\n", giveAmounts));
            }
            Host.Set(feeText, "htmlText", nameText);
            Host.Set(fee, "htmlText", amountText);
            // uimarketbilldialog.cpp:607: spFeeText->SetXFloat(spFee->GetX())
            Host.Set(feeText, "x", Rt.ToNumber(Host.Get(fee, "x")));
            grow = HeightCeil(fee) - oldHeight;
        }
        var payback = Host.Child("m_totalPayback");
        var paybackText = Host.Child("m_totalPaybackText");
        if (payback != null && paybackText != null)
        {
            bool any = RandomPaybacks.Values.Any(v => v != 0);
            Host.Set(payback, "visible", any);
            Host.Set(paybackText, "visible", any);
            if (any)
            {
                int oldPaybackHeight = HeightCeil(payback);
                var pn = new List<string>(); var pa = new List<string>();
                foreach (var (type, value) in AtlOrder(RandomPaybacks))
                {
                    pn.Add(ClientFormat.Format(T("s_meratmarket_random_payback"), CurrencyName(type))); pa.Add(PriceText(type, value));
                }
                Host.Set(paybackText, "htmlText", string.Join("\n", pn));
                Host.Set(payback, "htmlText", string.Join("\n", pa));
                grow = Math.Max(grow, HeightCeil(payback) - oldPaybackHeight);
            }
        }
        // uimarketbilldialog.cpp:482-488: grow dialog root height by fGrow and validateNow (ASDialog::vfunc_24(true))
        if (Host.Entity != null && grow != 0)
        {
            double height = Rt.ToNumber(Host.Get(Host.Entity, "height"));
            Host.Set(Host.Entity, "height", height + grow);
            Host.Invoke(Host.Entity, "validateNow");
        }
        Dirty = false;
    }

    /// <summary>The walk order of a CAtlMap&lt;int, ...&gt; (the client's price and payback maps): 17 bins from bin 0 (key % 17), the newest
    /// entry first within a bin. The sums list the pay types in this order, so pay types under 17 come in ascending key order.</summary>
    public static IEnumerable<KeyValuePair<int, long>> AtlOrder(Dictionary<int, long> map) =>
        map.Select((kv, i) => (kv, i)).OrderBy(t => (uint)t.kv.Key % 17).ThenByDescending(t => t.i).Select(t => t.kv);

    int HeightCeil(object target) => (int)Math.Ceiling(Rt.ToNumber(Host.Get(target, "height")));

    /// <summary>vfunc_49 (@0x140ea8480, uimarketbilldialog.cpp:405-412): forwards tooltip lookup to m_dgTooltip.</summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        if (Host?.Entity == null || Param?.Tooltip == null) return null;
        return Param.Tooltip(args ?? Array.Empty<object>(), Param);
    }

    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onclickbuy":
                ClickBuy();
                return true;
            case "onclickgiftok":
                ClickGiftOk(args != null && args.Length > 0 ? Str(args[0]) : "", args != null && args.Length > 1 ? Str(args[1]) : "");
                return true;
            case "onupdatetotalprice":
                if (args != null && args.Length >= 2) UpdateTotalPrice((int)Rt.ToNumber(args[1]));
                return true;
            case "onchangemode":
                if (args != null && args.Length > 0) ChangeMode(Rt.ToBoolean(args[0]));
                return true;
        }
        return false;
    }

    static string Str(object v) => v == null || v is Undefined ? "" : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "";

    /// <summary>onClickBuy: the basket mode cancels; a blocked buy shows the block box; else m_dgBuy once and close.</summary>
    public void ClickBuy()
    {
        if (IsClosed || CloseAsked || Param == null) return;
        if (Mode == 4) { Cancel(); return; }
        if (BuyBlocked()) return;
        if (AskBuy(out bool close))                 // FUN_140eaad30: a warning box took the buy
        {
            if (close) Close();
            return;
        }
        var p = Param;
        Param = null;
        p.Buy?.Invoke(p, Prices);
        Close();
    }

    /// <summary>FUN_1418ffba0's hooks for the locked package check (the shop's: <see cref="ShopController.UgcHomeState"/> and the package
    /// indoor size); unset = the agreement is asked (never a silent buy).</summary>
    public Func<ShopController.UgcHomeState> UgcHome;
    public Func<ItemData, string> PackageIndoorSize;
    /// <summary>MyPC::HasNoHome (uimarketbilldialog.cpp:1038); unset = the <see cref="UgcHome"/> state's.</summary>
    public Func<bool> HasNoHome;

    bool NoHome() => HasNoHome != null ? HasNoHome() : UgcHome?.Invoke().HasNoHome ?? false;

    /// <summary>A row's item (vfunc_1, 0 skipped) satisfies the test (the loops of HasItemType, HasUgcMapPackage and FUN_140ea9df0).</summary>
    bool AnyItem(Func<ItemData, bool> test)
    {
        if (Param == null) return false;
        foreach (var r in Param.Rows)
            if (r.ItemId != 0 && Model?.Tables.Items.Get(r.ItemId) is { } d && test(d)) return true;
        return false;
    }

    /// <summary>FUN_140eaad30 (@0x140eaad30, uimarketbilldialog.cpp:1025): ask before the buy. A blueprint row (item type 0x16) with feature
    /// 0xec: the yes/no box s_meratmarket_buy_notice_blueprint and the bill stays open (bClose false). Else, with a local player: no home
    /// and a UGCMapPackage row -> the 0x1f box with common string 0x6eb; a home and a row FUN_1418ffba0 refuses (the package does not fit the
    /// plot) -> the same box with 0x6ec; the bill closes as OnClickBuy does with bClose true. The yes of the blueprint box (FUN_140eab6b0 @0x140eab6b0,
    /// :1100) calls m_dgBuy once and also closes the bill (the client leaves it to CMeratMarketMan::FinishPendingPurchases).
    /// DELIBERATE DEVIATION (retail bug, kept as a fix): on the UGC boxes the client leaves bClose true (:1041-1053), so OnClickBuy closes the
    /// bill at once and CloseDialog's vfunc_67 nulls m_spParam (:300-310); the later yes then finds no parameter (:1104-1112) and buys nothing.
    /// We keep the buy: the answer holds the parameter and the sums itself, so the yes of the UGC box buys once.
    /// True when a box was opened; <paramref name="close"/> is OnClickBuy's bClose.</summary>
    bool AskBuy(out bool close)
    {
        close = true;
        if (Feature(0xec) && AnyItem(d => d.Type == 0x16))
        {
            var yesNo = MessageBoxQueue.CreateWithCallback(T("s_meratmarket_buy_notice_blueprint"), 1, BuyAnswer(true));
            ShowBox(yesNo);
            close = false;
            return true;
        }
        if (Host?.Model is not { HasLocalPlayer: true }) return false;                      // GetLocalPlayer() null (:1035)
        int id;
        if (NoHome()) { if (!AnyItem(d => d.FunctionName == "UGCMapPackage")) return false; id = 0x6eb; }
        else { if (!AnyItem(d => d.FunctionName == "UGCMapPackage" && ShopController.NeedsUgcAgreement(d, null, UgcHome, PackageIndoorSize))) return false; id = 0x6ec; }
        var box = MessageBoxQueue.CreateWithCallback(TextId?.Invoke(id) ?? Model?.Tables.Common(id) ?? "", 0x1f, BuyAnswer(false));
        box.SetButtonPreset(2);
        box.SetCheckbox0(TextId?.Invoke(0x9d1) ?? Model?.Tables.Common(0x9d1) ?? "", false);
        box.SetAgreement(false);
        box.SetSize(0x1c0, 400);
        ShowBox(box);
        return true;
    }

    /// <summary>FUN_140eab6b0: the yes (button 0) with the parameter still held calls m_dgBuy once. The UGC boxes outlive the bill (it closed
    /// at once); there the client's yes is a no-op (m_spParam was nulled, see AskBuy), and this port buys anyway: the answer holds the
    /// parameter and the sums itself (deliberate deviation from a retail bug).</summary>
    Func<int, MessageBoxData, bool> BuyAnswer(bool closeBill)
    {
        var p = Param;
        var prices = new Dictionary<int, long>(Prices);
        bool taken = false;
        return (button, _) =>
        {
            if (button == 0 && !taken && p != null && (!closeBill || (!IsClosed && !CloseAsked && Param == p)))
            {
                taken = true;
                if (closeBill) Param = null;
                p.Buy?.Invoke(p, prices);
                if (closeBill) Close();
            }
            return true;
        };
    }

    /// <summary>vfunc_13 (@0x140ea7270, uimarketbilldialog.cpp:331): Tab (DIK 0xf), while the movie is loaded, invokes "onTabKey" and takes the key.</summary>
    public bool TabKey()
    {
        if (IsClosed || CloseAsked || Host?.Entity is not { } e) return false;
        Host.Invoke(e, "onTabKey");
        return true;
    }

    /// <summary>Cancel (the basket's onClickBuy): m_dgCancel once, then the close.</summary>
    public void Cancel()
    {
        if (IsClosed || CloseAsked || Param == null) return;
        var p = Param;
        Param = null;
        p.Cancel?.Invoke(p);
        Close();
    }

    /// <summary>CBuddyManager::FUN_140ae5240 (@0x140ae5240, buddymanager.cpp:234): the name is a buddy entry with the block flag.</summary>
    public Func<string, bool> BlockedBuddy = _ => false;
    /// <summary>CFeatureManager::IsFeatureEnabled; the gift question reads feature 0xec (the blueprint market).</summary>
    public Func<int, bool> FeatureOn;
    /// <summary>ShowMessageBox / ShowYesNoMessageBox: the box goes to the message box queue.</summary>
    public Action<MessageBoxData> ShowBox = d => MessageBoxQueue.Show(d);

    bool Feature(int id) => FeatureOn != null ? FeatureOn(id) : Model?.IsFeatureEnabled(id) ?? false;

    /// <summary>HasItemType (@0x140ea9c30, uimarketbilldialog.cpp:811): a row's item (vfunc_1, 0 skipped) is of the type.</summary>
    public bool HasItemType(int type) => AnyItem(d => d.Type == type);

    /// <summary>FUN_140d73bc0: an OK box of a common string id.</summary>
    void OkBox(int id) => ShowBox(MessageBoxQueue.Create(0, TextId?.Invoke(id) ?? "", null, ""));

    /// <summary>OnClickGiftOk (@0x140eaa1e0, uimarketbilldialog.cpp:886): an empty name is the box 0xa6d; with a local player
    /// (:896-914, none: both checks skipped) the own name is 0xa6e, and outside the cash shop (dialog id 0x4ebc) a name the buddy
    /// list blocks is the box s_cashshop_err_fail_gift_block and the bill stays open. Then the gift question
    /// (<see cref="AskGift"/>) when it applies, else m_dgGift once and the close.</summary>
    public void ClickGiftOk(string name, string message)
    {
        if (IsClosed || CloseAsked || Param == null) return;
        if (name.Length == 0) { OkBox(0xa6d); return; }
        if (Host?.Model is { HasLocalPlayer: true })                               // GetLocalPlayer() (uimarketbilldialog.cpp:896)
        {
            if (string.Equals(name, PlayerName(), StringComparison.OrdinalIgnoreCase)) { OkBox(0xa6e); return; }
            if (Param.DialogId != 0x4ebc && BlockedBuddy(name))                   // uimarketbilldialog.cpp:906-913
            {
                ShowBox(MessageBoxQueue.CreateWithCallback(T("s_cashshop_err_fail_gift_block"), 0, (_, _) => true));
                return;
            }
        }
        if (AskGift(name, message)) return;                                        // bClose = false: the bill stays open
        var p = Param;
        Param = null;
        p.GiftBuy?.Invoke(p, Prices, name, message);
        Close();
    }

    /// <summary>FUN_140eab330 (@0x140eab330, uimarketbilldialog.cpp:1078): a blueprint row (item type 0x16) with feature 0xec asks
    /// s_meratmarket_gift_ask_confirm_blueprint, the merat market (dialog id 0x4ec1) s_meratmarket_gift_ask_confirm, both formatted
    /// with the name (FUN_14028dfa0); the yes/no box keeps the name and the message (AddStringArg). True when the box was opened.
    /// The yes (FUN_140eab7b0 @0x140eab7b0, :1111) calls m_dgGift; the client then leaves the bill to
    /// CMeratMarketMan::FinishPendingPurchases (@0x140d589f0, meratmarketman.cpp:1370), which closes 0x4f17 when the queued
    /// purchases end, so the yes here takes the gift once and closes.</summary>
    bool AskGift(string name, string message)
    {
        string key = HasItemType(0x16) && Feature(0xec) ? "s_meratmarket_gift_ask_confirm_blueprint"
            : Param.DialogId == 0x4ec1 ? "s_meratmarket_gift_ask_confirm" : null;
        if (key == null) return false;
        string text = ClientFormat.Format(T(key), name);
        if (text.Length == 0) return false;
        var box = MessageBoxQueue.CreateWithCallback(text, 1, (button, _) =>
        {
            if (button == 0 && !IsClosed && !CloseAsked && Param is { } p)
            {
                Param = null;
                p.GiftBuy?.Invoke(p, Prices, name, message);
                Close();
            }
            return true;
        });
        box.AddStringArg(name);
        box.AddStringArg(message);
        ShowBox(box);
        return true;
    }

    /// <summary>OnUpdateTotalPrice (@0x140eaa5e0, uimarketbilldialog.cpp:927): a row's option changed; the sums move by
    /// (price - previous) and (payback - previous).</summary>
    public void UpdateTotalPrice(int index)
    {
        if (Param == null || index < 0 || index >= Param.Rows.Count) return;
        var r = Param.Rows[index];
        if (r.Options.Count > 0 && index < shownRows.Count) TakeChoice(r, shownRows[index]);
        if (!giftMode || r.EnableGift)                                             // RebuildSums: the gift page sums the checked rows only
        {
            AddPrice(r.PayType, r.Price - r.PrevPrice);
            AddPayback(r.PaybackType, r.Payback - r.PrevPayback);
        }
        Dirty = true;
        if (!building) FillTexts();
    }

    /// <summary>OnChangeMode (@0x140eaa860, uimarketbilldialog.cpp:956): SetMode(2) when on, else SetMode(1), then RebuildSums
    /// (@0x140eaa8d0, :969): nothing with a fixed price (m_n30 &gt; 0); else the total and the three maps cleared and every row
    /// (in mode 2, the gift, only those that can be gifted: IsChecked @0x140eacf60 reads the byte SetEnableGift writes) adds AddPrice(vfunc_4, vfunc_2), AddPayback(vfunc_8, vfunc_6) and
    /// AddRandomPayback(vfunc_8, vfunc_9).</summary>
    public void ChangeMode(bool on)
    {
        Mode = on ? 2 : 1;
        giftMode = on;
        if (Param == null || Param.FixedPrice > 0) return;
        Total = 0; Prices.Clear(); Paybacks.Clear(); RandomPaybacks.Clear();
        foreach (var r in Param.Rows)
        {
            if (on && !r.EnableGift) continue;
            AddPrice(r.PayType, r.Price); AddPayback(r.PaybackType, r.Payback); AddRandomPayback(r.PaybackType, r.RandomPayback);
        }
        Dirty = true;
        FillTexts();
    }
}
