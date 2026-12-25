using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>The black market's side of a window the engine draws (<see cref="IBlackMarketWindow"/>). The pages keep their rules and
/// their packets; only what the movie holds itself is here: which page of the goods shows, which rows, and what stands over them.</summary>
public sealed partial class BlackMarketDialogController : IBlackMarketActions
{
    /// <summary>The window that is drawn, null while the movie shows.</summary>
    public IBlackMarketWindow Native { get; set; }

    public override AsObject FindEntity() => Native != null ? Native.Open(Host) : base.FindEntity();
    public override bool CoversStage => Native is { CoversStage: true };
    public override bool EscapeKey() => !IsClosed && Native?.StepBack() == true || base.EscapeKey();

    protected override bool AlignEntity(double stageW, double stageH)
    {
        if (Native == null) return base.AlignEntity(stageW, stageH);
        if (CoversStage) { SetPositionInt(0, 0); return true; }
        var (w, h) = Native.CentredSize;
        Host.Set(Host.Entity, "x", (stageW - w) / 2);
        Host.Set(Host.Entity, "y", (stageH - h) / 2);
        return true;
    }

    bool bagMoved;
    /// <summary>An item of the bag came, went or changed (0: any of them).</summary>
    public void BagChanged(long uid) { if (register.LaidOut is { } sale && (uid == 0 || uid == sale.Uid)) bagMoved = true; }

    bool Usable => Native != null && !Down && !CloseAsked;

    void StartNative()
    {
        Native.SetUp(new MarketSetup
        {
            LevelCap = LevelCap(), Sockets = FeatureEnabled(0x2e), Mesos = FeatureEnabled(0x15), PriceWords = FeatureEnabled(0xc5),
            OneMesoUnit = FeatureEnabled(0xf4) && Units.Count == 1, MesoHelp = FeatureEnabled(0xf4),
            MinPrice = Book.SellMinPrice(), MaxPrice = Book.SellMaxPrice(),
            PriceTooltip = ClientFormat.Format(Common(0x94a), Grp(Book.SellMinPrice()), Grp(Book.SellMaxPrice())),
            PriceIcon = IconHtml(BuyPayType), ProfitIcon = IconHtml(ProfitCurrency),
            SearchUnits = Units.Select(u => KeyFormat("s_mesoMarket_sellMesoText", NumberWord(u))).ToList(),
            SaleUnits = FeatureEnabled(0xf4) && Units.Count == 1 ? new List<string> { Grp(Units[0]) } : Units.Select(u => KeyFormat("s_mesoMarket_sellMeso_dropdownItem", NumberWord(u))).ToList(),
        });
        search.OnInit();
        register.OnInit();
        mesoSearch.OnInit();
        mesoRegister.OnInit();
        mesoSingle.OnInit();
        Native.SetPage(firstPage);
        ChangeTab(firstPage);
        firstPage = 0;
        GoOnWaiting();
    }

    // ---- one request at a time

    enum Waits { No, Items, Mesos }
    Waits waiting;
    /// <summary>The server owes an answer to a purchase, a sale or a listing taken back.</summary>
    public bool AnswerAwaited => waiting != Waits.No;

    // The server answers in the order it is asked in. An answer that is long in coming may still come, and a purchase made again
    // before it does buys twice: so the own list is asked for, and once that is here an answer that is still missing never comes.
    long waitsSince, probedAt;
    int order, waitOrder, probeOrder;        // the requests in their order; probeOrder 0: the own list was not asked for
    /// <summary>After this long without an answer the server is asked whether one still comes.</summary>
    const int AnswerMs = 5000;

    void WaitFor(Waits what)
    {
        waiting = what;
        waitsSince = Milliseconds();
        waitOrder = ++order;
        Native?.SetWaiting(what != Waits.No);
    }

    void WatchAnswer()
    {
        if (Native == null) return;
        long now = Milliseconds();
        if (!(waiting != Waits.No && now - waitsSince > AnswerMs || search.AnswerLate(now))) return;
        if (probeOrder != 0 && now - probedAt <= AnswerMs) return;
        Probe();
        Book.SendOwnList();
    }

    /// <summary>The answer to what was asked for is here.</summary>
    void Answered() { if (Down) waiting = Waits.No; else Lock(true); }

    void DropWait()
    {
        waiting = Waits.No;
        probeOrder = 0;
        search.DropRequest();
        register.DropRequest();
    }

    /// <summary>The original does not wait for the answers of the meso pages.</summary>
    void WaitForMesos() { if (Native != null) WaitFor(Waits.Mesos); }

    void Probe()
    {
        if (probeOrder == 0) probeOrder = ++order;
        probedAt = Milliseconds();
    }

    /// <summary>The own list came.</summary>
    void OwnListCame()
    {
        if (probeOrder == 0) return;
        int before = probeOrder;
        probeOrder = 0;
        if (waiting != Waits.No && waitOrder < before)
        {
            search.DropRequest();
            register.DropRequest();
            Answered();
        }
        if (!Down) search.NoAnswer(before);
    }

    void MesosAnswered(MesoMarketMessage m)
    {
        if (waiting == Waits.Mesos && m is MesoMarketMessage.Result or MesoMarketMessage.BuyResult or MesoMarketMessage.Registered or MesoMarketMessage.OwnRemoved) WaitFor(Waits.No);
    }

    // ---- the open question

    MessageBoxData question;
    /// <summary>Takes a box off the screen, answered or not.</summary>
    public Action<MessageBoxData> CloseBox = MessageBoxQueue.Withdraw;

    void Ask(MessageBoxData box) { question = box; ShowBox(box); }

    /// <summary>The market closes: nothing is bought or sold any more by a question that is left over.</summary>
    void DropQuestion()
    {
        if (question is { } q) CloseBox(q);
        question = null;
    }

    // ---- the window shows in another form

    int firstPage;
    /// <summary>The goods found stay for the view that comes.</summary>
    bool KeepsSearch;

    /// <summary>The window's view goes, another one comes; the market itself stays open. A drawn window begins on the page the old
    /// one showed.</summary>
    public void BeforeReplaced()
    {
        firstPage = Math.Max(0, curPage);
        KeepsSearch = true;
        search.Shutdown();
        KeepsSearch = false;
        register.Shutdown();
        mesoSearch.Shutdown();
        mesoRegister.Shutdown();
        mesoSingle.Shutdown();
    }

    /// <summary>A view that comes while an answer is out waits for it as the one before did.</summary>
    void GoOnWaiting()
    {
        if (Native != null) Native.SetWaiting(waiting != Waits.No);
        else if (waiting == Waits.Items) LockRoot(false);
    }

    // ---- what the player does

    void IBlackMarketActions.ShowPage(int page) { if (Usable) ChangeTab(page); }
    IReadOnlyList<MarketChoice> IBlackMarketActions.KindsIn(int category) => Usable ? search.KindsIn(category) : Array.Empty<MarketChoice>();
    MarketOptions IBlackMarketActions.OptionsOf(int category) => Usable ? search.OptionsOf(category) : null;
    IReadOnlyList<string> IBlackMarketActions.NamesWith(string text) => Usable ? search.NamesWith(text) : Array.Empty<string>();
    bool IBlackMarketActions.Search(MarketQuery query) => Usable && curPage == 0 && search.SearchAnew(query);
    bool IBlackMarketActions.SortBy(string column, bool up) => Usable && curPage == 0 && search.SortBy(column, up);
    void IBlackMarketActions.TurnPage(bool on) { if (Usable && curPage == 0) search.TurnPage(on); }
    void IBlackMarketActions.Buy(long id, int shownState) { if (Usable && curPage == 0 && !Locked) search.ClickBuy(id, StateName(shownState)); }
    void IBlackMarketActions.TakeBack(long id) { if (Usable && curPage == 1 && !Locked) register.OnClickCancelSell(id); }
    void IBlackMarketActions.PriceTyped(long total) { if (Usable) register.PriceTyped(total); }
    void IBlackMarketActions.Register(long uid, long price, int count) { if (Usable && curPage == 1 && !Locked) register.OnClickRegister(uid, price, count); }
    void IBlackMarketActions.LayOut(string slotBinding) { if (Usable && curPage == 1) register.LayOut(SlotItemUid(slotBinding)); }
    bool IBlackMarketActions.LayOutItem(long uid) => Usable && register.LayOut(uid);
    void IBlackMarketActions.ClearSale() { if (Usable) register.ClearSale(); }
    void IBlackMarketActions.SearchMesos(int from, int to) { if (Usable && curPage is 2 or 4) (curPage == 4 ? mesoSingle : mesoSearch).SearchUnits(from, to); }
    void IBlackMarketActions.PickMesos(long id) { if (Usable && curPage >= 2 && !Locked) OnCallback("OnClickListItem", new object[] { ((ulong)id).ToString(System.Globalization.CultureInfo.InvariantCulture) }); }
    void IBlackMarketActions.MesoSaleChanged() { if (Usable) mesoRegister.OnBuyMeratChanged(); }
    void IBlackMarketActions.RegisterMesos() { if (Usable && curPage == 3 && !Locked) mesoRegister.OnRegisterButtonClick(); }
    void IBlackMarketActions.MesoHelp() { if (Usable) OnDetailButtonClick(); }

    /// <summary>The item of a listing, or the one of the bag that is laid out.</summary>
    public Item ItemOf(long id, bool laidOut) => laidOut ? Book.FindItem(id) : PageProduct(id)?.Item;

    /// <summary>The worn item that the tooltip of <paramref name="item"/> compares it with.</summary>
    public Item WornBeside(Item item) => item == null || Model == null ? null
        : WornEquipment.Of(Wearer?.Invoke(), Model.Tables.Items, Model.Tables.ItemModels)?.ForCompare(item, Model.Tables.ItemModels, ShiftHeld());

    static List<MarketChoice> Choices(List<BlackMarketTable.Tab> tabs) => tabs.ConvertAll(static t => new MarketChoice(t.Name, t.Id));

    List<MarketMesos> MesosOf(List<MesoMarketRow> rows) => rows.ConvertAll(MesosOf);

    sealed partial class MesoSearchPage
    {
        /// <summary>The page's number among the dialog's.</summary>
        int Index => single ? 4 : 2;
        bool Current => d.curPage == Index;

        public void SearchUnits(int from, int to)
        {
            var units = d.Units;
            if (single) { OnSearchButtonClick(); return; }
            if ((uint)from < (uint)units.Count && (uint)to < (uint)units.Count) SearchBetween(units[from], units[to]);
        }
    }

    sealed partial class SearchPage
    {
        /// <summary>The rows of a page, and the goods of one answer of the server (the movie's own numbers).</summary>
        const int PageRows = 7, Batch = 70;

        int shownPage, wantedPage = -1;
        bool ended;             // the server has no more goods for this search
        long asked;
        int askedOrder;
        string typedName = "";
        const int SearchAnswerMs = 10000;
        /// <summary>The search whose goods show, with the page it was last asked for; null before the first answer.</summary>
        BlackMarketSearch held;

        IReadOnlyList<BlackMarketEntry> Found => held != null ? d.Book.SearchProducts : Array.Empty<BlackMarketEntry>();

        public List<MarketChoice> KindsIn(int category) => Choices(SubTabs(category));

        public List<string> NamesWith(string text)
        {
            var names = new List<string>();
            namesAwaited = false;
            typedName = text;
            if (!autoCompleteName || text.Length == 0) return names;
            matches.Clear();
            namesAwaited = d.Searchable.Pending;
            d.Searchable.Match(text, matches);
            foreach (var m in matches) names.Add(m.Name);
            matches.Clear();
            return names;
        }

        /// <summary>The names of the goods were still being read when the player typed: they are offered now.</summary>
        void OfferAwaitedNames() { if (namesAwaited && !d.Searchable.Pending) d.Native.SetNames(NamesWith(typedName)); }

        public bool SearchAnew(MarketQuery q)
        {
            if (pending > 0) return false;
            if (!Search(q)) { cond = held?.Copy(); return false; }
            wantedPage = 0;
            return true;
        }

        /// <summary>The original takes a click on a column only when nothing was asked in the last second; here it waits that second out.</summary>
        public bool SortBy(string column, bool up)
        {
            if (pending != 0 || cond == null) return false;
            cond.Page = 1;
            cond.Sort = SortCode(column, up);
            wantedPage = 0;
            Ask();
            return true;
        }

        bool CanGoOn => (shownPage + 1) * PageRows < Found.Count || !ended && Found.Count > 0;

        /// <summary>A page of the goods the client holds shows at once; past them the server is asked for the next ones.</summary>
        public void TurnPage(bool on)
        {
            if (pending != 0 || (on ? !CanGoOn : shownPage == 0)) return;
            int page = shownPage + (on ? 1 : -1);
            if (page * PageRows < Found.Count) { shownPage = page; ShowRows(); return; }
            // an answer holds ten pages, and the server counts in pages: the eleventh comes after the first
            cond.Page += Batch / PageRows;
            wantedPage = page;
            Ask();
        }

        void ShowAnswer(int first)
        {
            if (first == 0) shownPage = 0;
            else if (wantedPage * PageRows < Found.Count && wantedPage >= 0) shownPage = wantedPage;
            wantedPage = -1;
            ShowRows();
            ShowNotice();
        }

        void ShowRows()
        {
            var rows = new List<MarketGoods>(PageRows);
            for (int i = shownPage * PageRows; i < Found.Count && rows.Count < PageRows; i++)
            {
                Found[i].Row = i;
                if (d.GoodsOf(Found[i], false) is { } g) rows.Add(g);
            }
            d.Native.SetGoods(rows, shownPage + 1, shownPage > 0, CanGoOn);
        }

        sealed record Kept(BlackMarketSearch Held, int Page, bool Ended, BlackMarketSearch Asked, int Pending, bool SendPending, int Wanted, long At, int Order);
        Kept kept;
        void KeepFor(bool another) => kept = another ? new(held, shownPage, ended, cond, pending, sendPending, wantedPage, asked, askedOrder) : null;

        /// <summary>The view before this one had found goods: they show again, on the page that it showed. A search that is still out
        /// goes on.</summary>
        void ShowKept()
        {
            var k = kept;
            kept = null;
            if (d.Native == null || k == null) return;
            (held, ended) = (k.Held, k.Ended);
            shownPage = Math.Clamp(k.Page, 0, Math.Max(0, (Found.Count - 1) / PageRows));
            (cond, pending, sendPending, wantedPage, asked, askedOrder) = (k.Asked, k.Pending, k.SendPending, k.Wanted, k.At, k.Order);
            if (held == null && pending == 0) { cond = null; return; }
            ShowRows();
            ShowNotice();
        }

        void ShowNotice() =>
            d.Native.SetNotice(0, pending != 0 ? MarketNotice.Loading : Found.Count > 0 ? MarketNotice.None : held != null ? MarketNotice.Empty : MarketNotice.Start);

        public bool AnswerLate(long now) => pending != 0 && !sendPending && now - asked >= SearchAnswerMs;

        /// <summary>The server let a search go without an answer (what was asked for later than <paramref name="before"/> may still
        /// have one): the player can search again.</summary>
        public void NoAnswer(int before) { if (d.Native != null && pending != 0 && !sendPending && askedOrder < before) Refused(); }

        /// <summary>The goods of the search before stay, and so does what turns their pages and sorts them.</summary>
        void Refused()
        {
            pending = 0;
            sendPending = false;
            wantedPage = -1;
            cond = held?.Copy();
            d.Book.KeepSearch();
            d.Native.SearchRefused();
            ShowNotice();
        }
    }

    sealed partial class RegisterPage
    {
        readonly List<BlackMarketEntry> shownOwn = new();

        /// <summary>The item laid out to be sold.</summary>
        public MarketSale LaidOut { get; private set; }

        void ShowOwn()
        {
            var rows = new List<MarketGoods>(shownOwn.Count);
            foreach (var e in shownOwn)
                if (d.GoodsOf(e, true) is { } g) { rows.Add(g); e.Row = rows.Count; }
            d.Native.SetOwnGoods(rows);
            d.Native.SetNotice(1, rows.Count > 0 ? MarketNotice.None : MarketNotice.Own);
        }

        /// <summary>The bag is another one: what lies on the counter is what the bag holds of it now, or nothing.</summary>
        public void CheckLaidOut()
        {
            if (LaidOut == null) return;
            if (d.Book.FindItem(LaidOut.Uid) is { } item && d.StaysRegistrable(item)) LayOut(item);
            else ClearSale();
        }

        public bool LayOut(long uid)
        {
            if (Registrable(uid) is not { } item) return false;
            LayOut(item);
            return true;
        }

        public void LayOut(Item item)
        {
            var slot = new List<(string, object)>();
            ItemSlot.Build(slot, item, true, 0x4415, d.Model, d.Model.ItemSlotSources);
            string known = IsSame(item.ItemId, item.Rarity) && regPrice != 0 ? Grp(regPrice) : "";
            LaidOut = new MarketSale(item.Uid, d.ColoredName(item), (int)Math.Min(item.Count, int.MaxValue), known, Grp(d.Book.SellMaxPrice()), slot);
            d.Native.SetText(MarketText.Fee, FeeText());     // a fee sale may have begun or ended since
            d.Native.SetSale(LaidOut);
            SelectItem(item);
        }

        public void ClearSale()
        {
            LaidOut = null;
            ResetItem();
            d.Native.SetSale(null);
        }

        public void PriceTyped(long total)
        {
            if (!d.FeatureEnabled(0xc5)) return;
            string digits = total.ToString(System.Globalization.CultureInfo.InvariantCulture);
            d.Native.SetText(MarketText.PriceWords, d.KeyFormat("s_blackmarket_totalprice_numberstring", d.MesoNumberString(digits)));
        }
    }
}
