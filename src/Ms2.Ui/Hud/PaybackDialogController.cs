using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;

namespace Ms2.Ui.Hud;

/// <summary>
/// The merat payback window, UIPaybackDialog (client/ms2/uipaybackdialog.cpp, 0x140e6ec50-0x140e70a90; UI id 0x4f93, movie
/// uipaybackdialog, type name "PaybackDialog") over <see cref="PaybackManager"/>: one setEntity row per payback level (level, the merat
/// of the level, its percent, the player's level, the red flag), the merat line (setPaybackMerat) and the period line (setPeriod).
/// The window closes when the payback is not available, when the status packet says so, and on the 0x10b packet (the daily reset)
/// inside the reset window. The movie's "OnBuy" builds a <see cref="MarketBillParam"/> (TMeratMarketBillDataParam, SourceKind 1,
/// Gift false, slot flags 0x1c03f) for the first product on sale and opens the market bill dialog 0x4f17 (uipaybackdialog.cpp:141-200).
/// </summary>
public sealed class PaybackDialogController : UiController
{
    public const int UiId = 0x4f93;
    /// <summary>The market bill dialog OnBuy opens (FindMarketBillDialog(0x4f17)).</summary>
    public const int BillUiId = 0x4f17;
    /// <summary>spParam->SetSourceKind(1) (uipaybackdialog.cpp:169).</summary>
    public const int BillSourceKind = 1;
    /// <summary>spSlot->FUN_1409c3860(spItem, pPlayer, 0x1c03f) (uipaybackdialog.cpp:179).</summary>
    public const int BillSlotFlags = 0x1c03f;

    public override string Movie => "uipaybackdialog";
    protected override bool TweenEnabled => true;   // UIPaybackDialog ctor: SetTweenEnabled(1) (uipaybackdialog.cpp:93)
    protected override string EntityMethod => "setEntity";
    /// <summary>GetTypeName (@0x140e6ee70).</summary>
    public override string TypeName => "PaybackDialog";

    readonly PaybackManager payback;

    public PaybackDialogController(PaybackManager payback)
    {
        this.payback = payback;
        payback.StatusChanged += OnPaybackChanged;
        payback.CloseDialog += OnCloseRequested;
        Unloaded += () =>
        {
            payback.StatusChanged -= OnPaybackChanged;      // vfunc_67: the status listener goes (FUN_141b0cd90)
            payback.CloseDialog -= OnCloseRequested;
        };
    }

    /// <summary>The movie is loaded (m_30).</summary>
    bool Loaded => Host?.Entity != null;

    /// <summary>The local player exists (WorldService::GetLocalPlayer).</summary>
    public Func<bool> HasLocalPlayer = () => true;
    /// <summary>FUN_140d73bc0(id, 0, 0, ""): a box of a common string.</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>FUN_141275260(id, 1, 1): a system notice of a common string.</summary>
    public Action<string> Notice = _ => { };
    /// <summary>Optional custom override for OnBuy; when null, <see cref="BuildBill"/> constructs the 0x4f17 bill and invokes <see cref="OpenMarketBill"/>.</summary>
    public Func<MeratProduct, bool> OpenBill;
    /// <summary>CUIService::OpenDialog(0x4f17) after SetParam (uipaybackdialog.cpp:193-194).</summary>
    public Action<MarketBillParam> OpenMarketBill;
    /// <summary>FUN_140ebc590: whether the local player holds at least amount of ui currency (1 meso, 3 merat, 9 red merat).</summary>
    public Func<int, long, bool> HasEnoughCurrency = (_, _) => false;
    /// <summary>FUN_140ebcc20: inventory tab of an item (-1 unknown) and empty slot count in that tab.</summary>
    public Func<int, int> ItemTab = _ => -1;
    public Func<int, int> EmptySlotCount = _ => int.MaxValue;
    public Func<int, string> InventoryTabName = _ => "";
    /// <summary>CDBPremiumProduct::GetSalePrice with running sale events.</summary>
    public Func<MeratPremiumProduct, long> SalePrice = p => p.SalePrice;
    /// <summary>CMeratMarketMan's purchase queue (QueuePurchase / StartPendingPurchases, uimeratmarketcommon.cpp:620-645): the one
    /// the shop and the merat markets use, so a run of one buy type at a time.</summary>
    public MeratPurchaseQueue Purchases { get; set; } = new();

    /// <summary>
    /// OnLoadComplete (@0x140e6ef20): UIDialog's; without the local player nothing more; a payback that is not available closes the
    /// window (vfunc_67); else the status listener is added and the rows, the merat line and the period line fill.
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (!HasLocalPlayer()) return;
        if (!payback.IsAvailable()) { Close(); return; }
        FillEntities();
        FillMerat();
        FillPeriod();
    }

    /// <summary>vfunc_28 (@0x140e6efe0): "OnBuy".</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (base.OnCallback(name, args)) return true;
        if (!name.Equals("OnBuy", StringComparison.OrdinalIgnoreCase)) return false;
        if (payback.IsResetWindow())
        {
            Close();                                           // CloseDialog(0x4f93)
            ShowBox(MessageBoxQueue.Create(0, Model.Tables.Common(0xd4f) ?? "", null, ""));
            return true;
        }
        if (!HasLocalPlayer()) return false;
        var product = payback.FirstSellingProduct();
        if (product == null)
        {
            Notice(Model.Tables.Common(0xa0f) ?? "");
            return false;
        }
        if (OpenBill != null) return OpenBill(product);
        if (OpenMarketBill == null) return false;
        var param = BuildBill(product);
        if (param == null) return false;
        OpenMarketBill(param);
        return true;
    }

    /// <summary>
    /// Builds the TMeratMarketBillDataParam (uipaybackdialog.cpp:161-194) for <paramref name="product"/> and attaches the
    /// FUN_140ebded0 buy callback (uimeratmarketcommon.cpp:543-648). Nothing is sent until the bill dialog invokes Buy;
    /// cancel or any failed currency / bag-room / availability check sends nothing.
    /// </summary>
    public MarketBillParam BuildBill(MeratProduct product)
    {
        if (product is not { Kind: 0, Premium: { } prem }) return null;
        var item = Item.Create(Model.Tables.Items, prem.ItemId, prem.Grade);
        if (item == null) return null;
        int currency = MeratProductRules.PayTypeOfCurrency(MeratProductRules.PayCurrency(prem.Currency));   // uipaybackdialog.cpp:166-167
        long price = SalePrice(prem);
        string name = prem.Type == 3 && !string.IsNullOrEmpty(prem.Name) ? prem.Name : Model.Tables.ItemName(prem.ItemId) ?? "";
        var icon = new List<(string, object)>();
        ItemSlot.Build(icon, item, Model.HasLocalPlayer, BillSlotFlags, Model, Model.ItemSlotSources);
        var row = new MarketBillRow
        {
            ItemId = prem.ItemId,
            Name = name,
            Icon = icon,
            Price = price,
            PrevPrice = price,
            PayType = currency,
            EnableGift = false,
            SerialId = prem.Id,
            Option = 0,
            MarketProduct = product,
        };
        var param = new MarketBillParam
        {
            Type = 1,                                          // a TMeratMarketBillDataParam's own type; SetGift(false) keeps it buy only
            DialogId = UiId,
            Currency = currency,
            Gift = false,
            ShopId = 0,
            SourceKind = BillSourceKind,
        };
        param.Rows.Add(row);
        param.Buy = (pa, prices) => ConfirmBuy(item, row, pa, prices);
        param.Tooltip = (args, pa) => MeratProductTooltip.OfBillRow(Model, args, pa, Host?.Player?.Translate);
        return param;
    }

    /// <summary>FUN_140ebded0 (@0x140ebded0, uimeratmarketcommon.cpp:543-648) for the payback bill row: the payment map payable
    /// (FUN_140ebc590, a lack notice) and the bag room (FUN_140ebcc20, message 0xa01), :590-595; then the buy
    /// (CMeratMarketBuy::FUN_140d604c0, <see cref="MeratProductRules.BuildBuyPacket"/>) is queued and the run started (:620-645).
    /// The product was the first one on sale when OnBuy built the bill (GetFirstSellingProduct); this callback checks nothing more.</summary>
    void ConfirmBuy(Item item, MarketBillRow row, MarketBillParam pa, IReadOnlyDictionary<int, long> prices)
    {
        if (pa == null || pa.Rows.Count == 0 || row.MarketProduct == null) return;
        if (prices != null && prices.Count > 0)
        {
            foreach (var (payType, amount) in prices)
            {
                if (amount <= 0 || HasEnoughCurrency(payType, amount)) continue;
                Notice(Model.Tables.Common(LackCurrencyKey(payType)) ?? "");
                return;
            }
        }
        else if (row.Price > 0 && !HasEnoughCurrency(row.PayType, row.Price))
        {
            Notice(Model.Tables.Common(LackCurrencyKey(row.PayType)) ?? "");
            return;
        }
        int tab = ItemTab(item.Data.Id);
        if (Ms2.Net.Packets.ItemBook.IsCategory(tab) && EmptySlotCount(tab) < 1)
        {
            ShowBox(MessageBoxQueue.Create(0, ClientFormat.Format(Model.Tables.Common(0xa01) ?? "", InventoryTabName(tab), 1), null, ""));
            return;
        }
        var buy = MeratProductRules.BuildBuyPacket(row, pa.SourceKind, pa.ShopId, false, "", "");
        Purchases.Queue(new MeratPurchaseQueue.Pending { Buy = buy, Name = row.Name, PayType = row.PayType, LevelLimit = MeratPurchaseQueue.LevelLimitOf(row) }, pa.SourceKind);
        Purchases.Start(pa.SourceKind);
    }

    static string LackCurrencyKey(int payType) => payType switch
    {
        9 => "s_err_lack_redmerat",
        1 => "s_err_lack_meso",
        _ => "s_err_lack_merat",
    };

    /// <summary>OnPaybackPacket (@0x140e6f7c0), the 0x10b handler: an open window (FUN_141924630) closes on the daily reset inside the reset window.</summary>
    public void OnDailyReset()
    {
        if (IsClosed) return;
        if (!payback.IsResetWindow()) return;
        Close();
    }

    void OnCloseRequested() => Close();

    /// <summary>OnPaybackChanged (@0x140e6f820): a loaded window that is open fills the rows and the merat line again.</summary>
    void OnPaybackChanged(int oldLevel, uint oldMerat)
    {
        if (IsClosed || !Loaded) return;
        FillEntities();
        FillMerat();
    }

    /// <summary>FUN_140e6f8c0: one setEntity row per level.</summary>
    void FillEntities()
    {
        if (!Loaded) return;
        int index = 0;
        var table = payback.Table;
        foreach (var e in table.Levels)
        {
            var row = Host.Obj(
                ("index", index++),
                ("level", (double)e.Level),
                ("merat", NumberText.MesoText(table.LevelMerat(e, payback.Merat).ToString())),
                ("percent", ((int)MathF.Round(table.LevelPercent(e), MidpointRounding.AwayFromZero)).ToString()),
                ("targetLevel", (double)(uint)payback.Level),
                ("isRed", table.IsLocaleEnabled));
            Host.Invoke("setEntity", row);
        }
    }

    /// <summary>FUN_140e6fba0: "setPaybackMerat" with the merat up to the player's level and the total.</summary>
    void FillMerat()
    {
        if (!Loaded) return;
        var table = payback.Table;
        string total = AchieveTexts.Group(table.MeratTotal(payback.Merat));
        string current = AchieveTexts.Group(table.MeratUpTo((uint)payback.Level, payback.Merat));
        string key = table.IsLocaleEnabled ? "s_payback_dialog_merat_text_red_merat" : "s_payback_dialog_maret";
        Host.Invoke(Host.Entity, "setPaybackMerat", ClientFormat.Format(Model.Tables.Common(key) ?? "", current, total));
    }

    /// <summary>FUN_140e6fdf0: "setPeriod" with <see cref="PaybackManager.PeriodText"/>.</summary>
    void FillPeriod()
    {
        if (!Loaded) return;
        Host.Invoke(Host.Entity, "setPeriod", payback.PeriodText());
    }
}
