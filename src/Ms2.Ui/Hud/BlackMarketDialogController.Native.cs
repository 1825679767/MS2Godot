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

    bool Usable => Native != null && !Down && !CloseAsked;

    void StartNative()
    {
        Native.SetUp(new MarketSetup
        {
            LevelCap = LevelCap(), Sockets = FeatureEnabled(0x2e), Mesos = FeatureEnabled(0x15), PriceWords = FeatureEnabled(0xc5),
            OneMesoUnit = FeatureEnabled(0xf4) && Units.Count == 1, MesoHelp = FeatureEnabled(0xf4),
            MinPrice = Book.SellMinPrice(), MaxPrice = Book.SellMaxPrice(),
            PriceTooltip = ClientFormat.Format(Common(0x94a), Grp(Book.SellMinPrice()), Grp(Book.SellMaxPrice())), Fee = register.FeeText(),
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
    }

    // ---- one request at a time

    enum Waits { No, Items, Mesos }
    Waits waiting;
    long waitsSince;
    /// <summary>A server that says nothing for this long will not answer any more.</summary>
    const int AnswerMs = 5000;

    void WaitFor(Waits what)
    {
        if (Native == null) return;
        waiting = what;
        waitsSince = Milliseconds();
        Native.SetWaiting(what != Waits.No);
    }

    void WatchAnswer()
    {
        if (waiting != Waits.No && Milliseconds() - waitsSince > AnswerMs) WaitFor(Waits.No);
    }

    void MesosAnswered(MesoMarketMessage m)
    {
        if (waiting == Waits.Mesos && m is MesoMarketMessage.Result or MesoMarketMessage.BuyResult or MesoMarketMessage.Registered or MesoMarketMessage.OwnRemoved) WaitFor(Waits.No);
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
        waiting = Waits.No;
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
    bool IBlackMarketActions.LayOutItem(long uid) => Usable && curPage == 1 && register.LayOut(uid);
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
        string typedName = "";
        const int SearchAnswerMs = 10000;

        IReadOnlyList<BlackMarketEntry> Found => d.Book.SearchProducts;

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
            if (!Search(q)) return false;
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
            if (cond == null) return;
            // an answer holds ten pages, and the server counts in pages: the eleventh comes after the first
            cond.Page += Batch / PageRows;
            wantedPage = page;
            Ask();
        }

        void ShowAnswer(int first)
        {
            ended = d.Book.LastAnswer < Batch;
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

        BlackMarketSearch keptSearch;
        int keptPage;
        bool keptEnd;
        void KeepFor(bool another) => (keptSearch, keptPage, keptEnd) = another && pending == 0 ? (cond, shownPage, ended) : default;

        /// <summary>The view before this one had found goods: they show again, on the page that it showed.</summary>
        void ShowKept()
        {
            if (d.Native == null || keptSearch == null) return;
            (cond, shownPage, ended, searched) = (keptSearch, Math.Clamp(keptPage, 0, Math.Max(0, (Found.Count - 1) / PageRows)), keptEnd, true);
            keptSearch = null;
            ShowRows();
            ShowNotice();
        }

        bool searched;
        void ShowNotice()
        {
            if (pending != 0) searched = true;
            d.Native.SetNotice(0, pending != 0 ? MarketNotice.Loading : Found.Count > 0 && searched ? MarketNotice.None : searched ? MarketNotice.Empty : MarketNotice.Start);
        }

        /// <summary>The server let a search go without an answer: the player can search again.</summary>
        void WatchSearch()
        {
            if (d.Native == null || pending == 0 || sendPending || d.Milliseconds() - asked < SearchAnswerMs) return;
            pending = 0;
            wantedPage = -1;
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
