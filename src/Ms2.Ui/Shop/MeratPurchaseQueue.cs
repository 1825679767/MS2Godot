using Ms2.Net.Packets;
using Ms2.Quest;

namespace Ms2.Ui.Shop;

/// <summary>
/// The merat market's pending purchases: CMeratMarketMan::QueuePurchase (@0x140d59810, meratmarketman.cpp:1482),
/// StartPendingPurchases (@0x140d58650), OnPendingPurchaseResult (@0x140d58810) and FinishPendingPurchases (@0x140d589f0).
/// The bill dialog queues one <see cref="MeretMarketBuy"/> per row and starts them; each is sent after the answer of the one
/// before (the answer's echoed index is the queue index); after the last one the bill dialog closes and one message box lists
/// the bought and the failed products, in the field scene only (0x620000c). After the last answer the client calls
/// GetShopDialogIfShopBuy (@0x140d59930, meratmarketman.cpp:1497), which only looks the shop dialog up for buy type 4 and
/// drops it (the function is byte-matched): nothing to port.
/// </summary>
public sealed class MeratPurchaseQueue
{
    /// <summary>One queued purchase (CPendingBuyBase: m_nState is the answer's error, 0 = bought).</summary>
    public sealed class Pending
    {
        public MeretMarketBuy Buy;
        public MeratProduct Product; // CPendingBuyBase::m_spItem (meratmarketman.cpp:2633)
        public string Name = "";
        public int Premium;         // vfunc_5: a premium (shop) product
        public int PayType;         // vfunc_3
        public int State;           // m_nState
        public int WireState;       // the refusal's number as the server sent it; 0 when it is State's
        /// <summary>CMeratMarketBuy::GetBasketIndex (@0x140d60ef0, meratmarketman.cpp:1903). The line itself: a line removed while the
        /// answer is out moves the others.</summary>
        public MeratBasketEntry BasketLine;
        /// <summary>m_spItem's m_premium level limits (min, max) when the bought product is a premium one (IsPremium, kind 0);
        /// null for a UGC product. Without it a premium <see cref="Product"/> gives them.</summary>
        public (short Min, short Max)? LevelLimit;
    }

    /// <summary>The level limits of a bill row's premium product (the market's or the shop's), null for a UGC row.</summary>
    public static (short Min, short Max)? LevelLimitOf(MarketBillRow row) =>
        row?.MarketProduct is { Kind: 0, Premium: { } mp } ? (mp.MinLevel, mp.MaxLevel)
        : row?.Premium is { } p ? ((short)p.MinLevel, (short)p.MaxLevel)
        : null;

    /// <summary>The packet is sent (CMeratMarketBuy::vfunc_4); false when nothing could be sent (no game connection).</summary>
    public Func<MeretMarketBuy, bool> Send = _ => true;
    /// <summary>ShowSystemNotice(text, 1, 1).</summary>
    public Action<string> Notice = _ => { };
    /// <summary>GetStringCommon(id) and GetStringCommonByKey(key).</summary>
    public Func<int, string> Text = _ => "";
    public Func<string, string> TextKey = _ => "";
    /// <summary>FUN_1418fec00(payType, amount, false): the amount as text.</summary>
    public Func<int, long, string> PriceText = (_, _) => "";
    /// <summary>Common::Constants PropertyProtectionTime (+0x6aa8), the number of error 0xb6's text.</summary>
    public Func<int> ProtectionTime = () => 0;
    /// <summary>OnSettleSettings' m_n1b8, m_n1bc and m_n1c0 (meratmarketman.cpp:2476-2481): the UGC buy limits' trophy grades
    /// and buy count.</summary>
    public Func<IReadOnlyList<int>> UgcLimits = () => Array.Empty<int>();
    /// <summary>CAchieveData::Find(id)->GetGrade(grade)->m_pCondition->m_nGoal, 0 without the trophy, the grade or its condition.</summary>
    public Func<int, int, long> AchieveGoal = (_, _) => 0;
    /// <summary>GFxSceneService::GetSceneId: the finish box shows only in the field scene.</summary>
    public Func<int> SceneId = () => Ms2.Ui.Hud.QuitFlow.GameSceneId;
    /// <summary>The message box (caption, message, the buy sound) of the finish.</summary>
    public Action<string, string, bool> ShowResult = (_, _, _) => { };
    /// <summary>CloseDialog(0x4f17).</summary>
    public Action CloseBill = () => { };
    /// <summary>CMeratMarketMan::MarkBasketLineBought (@0x140d583d0, meratmarketman.cpp:1281): marks a basket line bought
    /// when a buy of kind 2 (basket) is answered.</summary>
    public Action<MeratBasketEntry> MarkBasketLineBought = _ => { };
    /// <summary>CMeratMarketMan::ClearPendingPurchases' basket pass (@0x140d595b0, meratmarketman.cpp:1457-1477): drops
    /// every basket line marked bought after the queue finishes or cancels.</summary>
    public Action ClearBoughtBasketLines = () => { };
    /// <summary>A purchase was answered (success, the answer): the caller updates the product's counts.</summary>
    public event Action<MeretMarketPacket> Answered;

    readonly List<Pending> pending = new();   // m_pending
    bool running;                             // m_n2a0
    int buyType;                              // m_n2a8
    int sentIndex = -1;                       // the row last sent, whose answer is awaited

    public bool Running => running;
    public int Count => pending.Count;
    public IReadOnlyList<Pending> Items => pending;
    /// <summary>m_b2d8: an answer was error 0x88.</summary>
    public bool SawError88 { get; private set; }

    /// <summary>QueuePurchase: while running nothing is added; the first fixes the buy type, a different one is a notice.</summary>
    public void Queue(Pending buy, int kind)
    {
        if (running) return;
        if (buyType == 0 && pending.Count == 0) buyType = kind;
        if (kind != buyType) { Notice(TextKey("s_meratmarket_error_buying_diff_buytype")); return; }
        buy.Buy.Index = pending.Count;
        pending.Add(buy);
    }

    /// <summary>StartPendingPurchases: running is a notice; nothing queued finishes; another buy type is a notice; else the
    /// first is sent.</summary>
    public void Start(int kind)
    {
        if (running) Notice(TextKey("s_meratmarket_error_buying"));
        else if (pending.Count == 0) Finish(false);
        else if (kind != buyType) Notice(TextKey("s_meratmarket_error_buying_diff_buytype"));
        else
        {
            running = true;
            int total = pending.Count;
            for (int i = 0; i < total; i++) pending[i].Buy.Total = total;
            SendRow(0);
        }
    }

    /// <summary>Sends row i and awaits its answer; a packet that cannot be sent ends the run with the error notice, the rest forgotten.</summary>
    void SendRow(int i)
    {
        sentIndex = i;
        if (Send(pending[i].Buy)) return;
        Notice(TextKey("s_meratmarket_error_buying"));
        Finish(true);
    }

    /// <summary>The 0x6C answer of a buy (modes 0x1e and 0x1f): OnPendingPurchaseResult(success, error, index).</summary>
    public void OnAnswer(MeretMarketPacket p)
    {
        if (p?.Buy == null) return;
        Answered?.Invoke(p);
        if (!running) return;
        int index = p.Buy.Index;
        if (index < 0 || index >= pending.Count) { Finish(true); return; }                     // not a row of this run: it ends
        if (index != sentIndex || p.Buy.PremiumId != pending[index].Buy.PremiumId) return;   // a repeat or a late answer of another row
        pending[index].State = p.Succeeded ? 0 : p.Error;
        pending[index].WireState = p.Succeeded ? 0 : p.WireError;
        // OnPendingPurchaseResult (@0x140d58810, meratmarketman.cpp:1343-1349): buy type 2 (basket) marks the basket line bought. The client
        // marks a refused one too and so drops it; here it stays in the basket, for another try.
        if (buyType == 2 && p.Succeeded && pending[index].BasketLine is { } line) MarkBasketLineBought?.Invoke(line);
        if (index + 1 < pending.Count) SendRow(index + 1);
        else Finish(false);
    }

    /// <summary>The link lost: FinishPendingPurchases(1) for a run in progress. Without a run it does nothing.</summary>
    public void Cancel() { if (running) Finish(true); }

    /// <summary>CMeratMarketMan::OnDialogClosed(0x4e3b) (meratmarketman.cpp:1607-1609), the shop closed: FinishPendingPurchases(1)
    /// only while a run of buy type 4 (the shop's) is going, so a payback or market buy sharing the queue keeps running.</summary>
    public void ShopClosed() { if (running && buyType == 4) Finish(true); }

    /// <summary>CMeratMarketMan::OnDialogClosed(0x4ec1) (@0x140d5a200, meratmarketman.cpp:1602), the market closed (also through
    /// CloseMarketAndClearAds on the field leave): FinishPendingPurchases(1) with no run test, so the bill dialog (0x4f17) closes
    /// and a queue that never started is forgotten too.</summary>
    public void MarketClosed() => Finish(true);

    /// <summary>FinishPendingPurchases: the running flag off, the bill dialog closed; a cancel forgets the queue, else the box.</summary>
    void Finish(bool cancel)
    {
        running = false;
        sentIndex = -1;
        CloseBill();
        if (cancel) { Clear(); return; }
        if (pending.Count == 0) return;
        bool premium = pending[0].Premium != 0;
        string okFormat = Text(premium ? 0x9fc : 0x9f6), failFormat = Text(premium ? 0x9fd : 0x9f7);
        var ok = new System.Text.StringBuilder();
        var fail = new System.Text.StringBuilder();
        int failed = 0;
        SawError88 = false;
        foreach (var b in pending)
        {
            string price = PriceText(b.PayType, b.Buy.Price);
            if (b.State != 0)
            {
                if (b.State == 0x88) SawError88 = true;
                if (fail.Length > 0) fail.Append('\n');
                fail.Append(ClientFormat.Format(failFormat, b.Name, price, ErrorText(b.State, b)));
                failed++;
            }
            else
            {
                if (ok.Length > 0) ok.Append('\n');
                ok.Append(ClientFormat.Format(okFormat, b.Name, price));
            }
        }
        // FinishPendingPurchases (meratmarketman.cpp:1420): the box only in the field scene; the queue is cleared either way
        if (SceneId() != Ms2.Ui.Hud.QuitFlow.GameSceneId) { Clear(); return; }
        string title = Text(0x9f4), caption = Text(premium ? 0x9fb : 0x9f5);
        if (failed == 0) ShowResult(caption, ClientFormat.Format(title, Text(premium ? 0x9fe : 0x9f8), ok.ToString()), true);
        else if (failed == pending.Count) ShowResult(caption, ClientFormat.Format(title, Text(premium ? 0xa00 : 0x9fa), fail.ToString()), false);
        else ShowResult(caption, ClientFormat.Format(title, Text(premium ? 0x9ff : 0x9f9), ok + "\n" + fail), true);
        Clear();
    }

    /// <summary>ClearPendingPurchases (@0x140d595b0, meratmarketman.cpp:1452-1478): drops pending buys and any basket
    /// lines marked bought during the run.</summary>
    void Clear()
    {
        buyType = 0;
        pending.Clear();
        ClearBoughtBasketLines?.Invoke();
    }

    /// <summary>The UGC trophy (21099027 seller, 21099028 buyer) whose grade goal the errors 0xbd / 0xbe show.</summary>
    public const int UgcCharLevelAchieve = 0x141f613, UgcAdLevelAchieve = 0x141f614;

    /// <summary>GetBuyLimitCharLevelGoal (@0x140d564b0) / GetBuyLimitAdLevelGoal (@0x140d565c0, meratmarketman.cpp:918-945):
    /// the goal of the trophy's grade the settle settings name; 0 when no grade is set or the grade has no condition.</summary>
    public long UgcLimitGoal(bool ad)
    {
        var l = UgcLimits();
        int slot = ad ? 1 : 0, grade = l != null && l.Count > slot ? l[slot] : 0;
        return grade == 0 ? 0 : (int)AchieveGoal(ad ? UgcAdLevelAchieve : UgcCharLevelAchieve, grade);   // (int)m_nGoal
    }

    string Key(string key, params object[] args) => ClientFormat.Format(TextKey(key), args);

    /// <summary>GetPurchaseErrorText (@0x140d5a330, meratmarketman.cpp:1630-1715): the text of an error; <paramref name="buy"/>
    /// gives 0xb4 the premium product's own level limits (GetLevelLimitText).</summary>
    public string ErrorText(int error, Pending buy = null) => error switch
    {
        0x88 => Text(0x9e8), 0x89 => Text(0x9e9), 0x90 => Text(0x9ea), 0x92 => Text(0x9eb), 0x94 => Text(0x9ec),
        0x95 => Text(0x9ee), 0x97 => TextKey("s_meratmarket_error_result_buy_change_star_point"), 0x80 => Text(0x9ef),
        0x6a => Text(0x9f0), 0x9d => Text(0x9ed), 0xac => Text(0xa0f),
        0x91 => TextKey("s_meratmarket_error_result_gift_own_product"),
        0x9f => TextKey("s_meratmarket_error_result_buy_sold_out_limitedbundle"),
        0xa1 => TextKey("s_meratmarket_error_result_buy_sold_out_changeable"),
        0xab => TextKey("s_meratmarket_error_result_buy_ing"),
        0xb1 => TextKey("s_meratmarket_error_result_buy_achieve_complete"),
        0xb2 => Text(0x9f0), 0xb3 => Text(0xa6e), 0xa6 => Text(0xa47), 0xa8 or 0xa9 => Text(0xa48),
        0xa4 or 0xa5 => TextKey("s_meratmarket_error_result_gift_cannot"),
        0xb4 => (buy?.LevelLimit ?? (buy?.Product is { Kind: 0, Premium: { } mp } ? (mp.MinLevel, mp.MaxLevel) : null)) is { } lim
            ? MeratProductRules.LevelLimitText(lim.Min, lim.Max, "s_meratmarket_error_buy_limit_", (k, a) => Key(k, a))
            : TextKey("s_meratmarket_error_buy_limit_level"),
        0xb6 => ClientFormat.Format(Text(0x688), ProtectionTime(), ClientFormat.Format(Text(0x5a7))),
        0xb5 => TextKey("s_meratmarket_error_buy_limit_job"),
        0xb7 => TextKey("s_meratmarket_error_buy_not_pcbang"),
        0xb8 => TextKey("s_meratmarket_error_buy_low_pcbang_level"),
        0xbc => TextKey("s_meratmarket_error_buy_shutdown"),
        0x87 => TextKey("s_meratmarket_error_buy_invalid_price_type"),
        0xbd => Key("s_meratmarket_error_ugc_buy_limit_achieve_account_char_level", UgcLimitGoal(false)),
        0xbe => Key("s_meratmarket_error_ugc_buy_limit_achieve_account_ad_level", UgcLimitGoal(true)),
        0xbf => Key("s_meratmarket_error_ugc_buy_limit_product_buy_count", UgcLimits() is { Count: > 2 } l ? l[2] : 0),
        0xc3 => TextKey("s_meratmarket_error_country_limit"),
        0xa2 => TextKey("s_meratmarket_error_random_payback_not_exist"),
        0xa3 => TextKey("s_meratmarket_error_random_coupon_not_exist"),
        0xad => TextKey("s_ban_check_err_all_word"),
        _ => ClientFormat.Format(Text(0x9f2), buy is { WireState: not 0 } b ? b.WireState : error),   // FormatStringId(0x9f2, the code)
    };
}
