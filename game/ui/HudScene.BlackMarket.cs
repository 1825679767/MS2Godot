using Godot;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The black market: UIBlackMarketDialog (0x4e97, movie uiblackmarketdialog) over CBlackMarketMan's lists. Live only: the
/// book is the session's (the BlackMarket packets, 0x98); a black market npc's talk opens the dialog (CNpc::OpenTalkUi), and so does
/// the server's open (mode 9, the cash call item). Its
/// sends go out through the session (BlackMarket 0x5F). The C++ side is kept between opens, as the client keeps the dialog.
/// </summary>
public partial class HudScene
{
    BlackMarketDialogController blackMarket;
    MovieDialog blackMarketMovie;
    bool blackMarketWatched, blackMarketTyped;

    /// <summary>The market without a session, for the window checks: its lists, and no server behind them.</summary>
    static (BlackMarketBook Items, MesoMarketBook Mesos)? offlineMarket;

    bool BlackMarketOpen => blackMarket != null && !blackMarket.IsClosed;

    /// <summary>
    /// The book's UI calls (CBlackMarketMan's notices, boxes, chat lines and sounds) and its dialog (the open dialog, or
    /// none) and lookups (the bag's FindItemByUid, the mesos, the constants). Subscribed once per scene.
    /// </summary>
    void WatchBlackMarket()
    {
        if (blackMarketWatched || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        blackMarketWatched = true;
        var book = live.BlackMarket;
        ConnectMarket(book, live.MesoMarket, uid => live.Inventory?.FindByUid(uid), () => live.ServerTime);
        void Notice(string text, int type, bool log)
        {
            if (string.IsNullOrEmpty(text) || SystemText == null) return;
            SystemText.ShowMessage(text, type, 0);
            if (log) ChatLog.AddSystemLine(text, TalkKind.SystemNotice);
        }
        void Chat(string text, int kind) => ChatLog.AddSystemLine(text, kind);
        void Box(string text) => MessageBoxQueue.ShowMessageBox(text, 0, null, "");
        void Sound(string key) => FieldAudio.Instance?.PlayUi(key);
        void Open(int id) { if (id == 0x4e97) OpenBlackMarket(); }
        book.Notice += Notice;
        book.ChatLine += Chat;
        book.Box += Box;
        book.Sound += Sound;
        book.OpenDialog += Open;
        // a black market npc's talk without a script opens the dialog (CNpc::OpenTalkUi @0x141094200), ResetTalk closes it (CloseTalkUi)
        void TalkOpen(int id) { if (id == BlackMarketDialogController.UiId) OpenBlackMarket(); }
        void TalkClose(int id) { if (id == BlackMarketDialogController.UiId && BlackMarketOpen) blackMarket.Close(); }
        void BagChanged(long uid) => blackMarket?.BagChanged(uid);
        void LocksChanged() => blackMarket?.BagChanged(0);
        live.Items.Changed += BagChanged;
        live.LockBook.BagChanged += LocksChanged;
        live.TalkUiOpen += TalkOpen;
        live.TalkUiClose += TalkClose;
        var meso = live.MesoMarket;
        void LackMerat() => SmartPushNotices.ShowLackMeratAsk();
        void LackToken() => SmartPushNotices.ShowLackMesoMarketTokenAsk();
        meso.Notice += Notice;
        meso.Box += Box;
        meso.LackMeratAsk += LackMerat;
        meso.LackTokenAsk += LackToken;
        unwatchBlackMarket = () =>
        {
            book.Notice -= Notice; book.ChatLine -= Chat; book.Box -= Box; book.Sound -= Sound; book.OpenDialog -= Open;
            live.Items.Changed -= BagChanged;
            live.LockBook.BagChanged -= LocksChanged;
            live.TalkUiOpen -= TalkOpen; live.TalkUiClose -= TalkClose;
            book.Dialog = () => null;
            meso.Notice -= Notice; meso.Box -= Box; meso.LackMeratAsk -= LackMerat; meso.LackTokenAsk -= LackToken;
            blackMarketWatched = false;
        };
    }

    Action unwatchBlackMarket;

    /// <summary>What the two lists look up: texts, items, prices, the bag, the mesos and the open dialog.</summary>
    void ConnectMarket(BlackMarketBook book, MesoMarketBook meso, Func<long, Ms2.Net.Packets.EquipItem> find, Func<long> now)
    {
        var t = hudModel.Tables;
        book.Common = t.Common;
        book.CommonKey = t.Common;
        book.ItemName = t.ItemName;
        book.PropertyProtectionTime = () => t.PropertyProtectionTime;
        book.ItemData = t.Items;
        book.Locale = t.ServerLocale;
        book.SellMinPrice = () => t.BlackMarketSellMinPrice;
        book.SellMaxPrice = () => t.BlackMarketSellMaxPrice;
        book.FindItem = uid => find(uid) is { } e ? InventoryController.ToItem(e, t.Items) : null;
        book.Mesos = () => hudModel.HasLocalPlayer ? hudModel.Player.Mesos : 0;
        book.Dialog = () => BlackMarketOpen ? blackMarket : null;
        meso.Common = t.Common;
        meso.CommonKey = t.Common;
        meso.Mesos = book.Mesos;
        meso.BasePrice = () => t.MesoMarketBasePrice;
        meso.ServerTime = now;
    }

    /// <summary>The window checks' market: these lists over the offline bag, until <paramref name="book"/> is null.</summary>
    void UseOfflineMarket(BlackMarketBook book, MesoMarketBook meso)
    {
        offlineMarket = book != null ? (book, meso) : null;
        blackMarket = null;
        if (book != null) ConnectMarket(book, meso, uid => OfflineInventory().FindByUid(uid), () => DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    }

    /// <summary>UIBlackMarketDialog::vfunc_15 each frame (the pages' ticks); after a typed key, the name candidates (vfunc_74).</summary>
    void BlackMarketTick()
    {
        if (!BlackMarketOpen) { blackMarketTyped = false; return; }
        blackMarket.Process();
        if (!blackMarketTyped) return;
        blackMarketTyped = false;
        blackMarket.UpdateNameCandidates();
    }

    /// <summary>UIBlackMarketDialog's keys: Enter and Tab go to the movie (vfunc_13).</summary>
    bool BlackMarketKeys(InputEventKey k)
    {
        if (!BlackMarketOpen || !ViewShown(blackMarketMovie)) return false;
        // vfunc_74 (uiblackmarketdialog.cpp:203): a typed character or a Backspace (FUN_1418fccc0's edits) marks the candidates.
        // Not a key answer (the key goes on); the update only reads the search box while it has focus.
        if (k.Pressed && (k.Unicode >= 0x20 || k.Keycode == Key.Backspace)) blackMarketTyped = true;
        // UIBlackMarketDialog::vfunc_13 (uiblackmarketdialog.cpp:278): answers only while it is the top dialog of its layer
        if (!DialogGates.IsTop(MovieDialog.Live, blackMarket)) return false;
        if (k.Keycode == Key.Enter) { blackMarket.Key(true); return true; }
        if (k.Keycode == Key.Tab) { blackMarket.Key(false); return true; }
        if (k.Keycode is Key.Up or Key.Down && k.Pressed) return blackMarket.StepName(k.Keycode == Key.Up ? -1 : 1);
        return false;
    }

    /// <summary>CUIService::ToggleDialog(0x4e97): an open window closes (vfunc_67), a closed one opens (the game menu's entry and key row 400021).</summary>
    void ToggleBlackMarket()
    {
        if (BlackMarketOpen) { blackMarket.Close(); return; }
        OpenBlackMarket();
    }

    /// <summary>
    /// Opens the black market (CUIService::ShowDialog(0x4e97) -> vfunc_73, vfunc_65): the can-open test, the movie with the
    /// dialog's C++ side, then SendBlackMarketMode1. The movie is dropped when its close tween ends.
    /// </summary>
    void OpenBlackMarket()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (BlackMarketOpen || live == null && offlineMarket == null) return;
        DropMarketView();
        var t = hudModel.Tables;
        if (blackMarket == null)
        {
            var c = new BlackMarketDialogController(live?.BlackMarket ?? offlineMarket.Value.Items)
            {
                MesoBook = live?.MesoMarket ?? offlineMarket.Value.Mesos,
                Table = t.BlackMarket,
                ContentShutdown = () => live?.ContentShutdown.IsShutdown(7) ?? false,   // uiblackmarketdialog.cpp:154
                IsDead = () => Ms2Godot.Net.LiveSession.Instance?.Me is { Dead: true },   // PCBase::IsDead (:160, :176); the window outlives a session
                LevelCap = () => live?.Factors.LevelCap ?? 99,                       // the search page's maxLevel (CFeatureManager::GetLevelCap)
                BlockNotice = a => live?.Blocks.Blocked(a),                    // ShowBlockNotice(block, a, 0)
                ServerTime = () => live?.GameSession?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                OwnAccountId = () => Ms2Godot.Flow.Session.Chosen?.User?.AccountId ?? 0,
                AccountState = () => live?.AccountState ?? 7,
                Language = ClientLanguageIndex,
                FeatureEnabled = hudModel.IsFeatureEnabled,
                Notice = SystemNoticeText,
                JobName = t.JobGroupName,                                                 // string table 0x4d: "Knight", ... by the code of the group
                RankName = r => t.Common($"s_word_rank_{r:00}"),
                SellEndDay = () => t.BlackMarketSellEndDay,
                SlotItemUid = key => inventory?.FindSlotItem(key)?.Uid ?? 0,      // the drag path's FindBinding(slot)->GetInvenSlot()->GetItemUid()
                CanRegister = item => inventory?.CanRegisterToBlackMarket(item) ?? false,   // InvenSlot::CanRegisterToBlackMarket
                StaysRegistrable = item => inventory?.BlackMarketTakes(item) ?? true,
                Sound = key => FieldAudio.Instance?.PlayUi(key),
                ItemMessage = (item, text) => SystemNoticeText(text),
                LinkItem = ChatLog.LinkItem,              // a row's Shift+click links its item into the chat input
                LinkItemRef = ChatLog.LinkItemRef,
                OpenUrl = WebBrowser.OpenExternal,        // the meso detail button's MesoMarketTokenDetailUrl
                SendNpcTalkEnd = () => live?.EndTalkMode0(),       // vfunc_67's SendNpcTalkMode0 (uiblackmarketdialog.cpp:147): nothing without a talk
                Wearer = () => live?.Me?.ToPcInfo(live.GameSession?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds()),
                ShiftHeld = () => Input.IsKeyPressed(Key.Shift),
                PreviewHudOn = () => itemPreviewHudOn,    // ItemPreviewMgr::IsHudOn of OnClickBuy and OnRightClick
                OpenPreview = item => OpenItemPreview(item, 0),
            };
            c.Unloaded += DropMarketView;
            blackMarket = c;
        }
        blackMarket.Searchable = t.BlackMarketSearchable;   // a collection that failed starts again here
        if (!blackMarket.CanOpen() || GuideRefusesOpen(blackMarket.TypeName)) return;   // vfunc_73 ends in UIDialog::vfunc_73 (uiblackmarketdialog.cpp:166)
        marketFilled = null;
        ShowMarketView();
    }

    /// <summary>Scripted runs: the dialog opened as the server's open answer (mode 0x16) does.</summary>
    public bool OpenBlackMarketScripted() { OpenBlackMarket(); return BlackMarketOpen; }

    /// <summary>
    /// Scripted runs: a click at the centre of the movie object at <paramref name="path"/> (member names; "tab:N" a button
    /// bar's button; "find:NAME" the first visible descendant of that name, depth first).
    /// </summary>
    public bool ClickBlackMarket(params string[] path)
    {
        if (BlackMarketObject(path) is not Ms2.Avm2.Flash.AsDisplayObject o) return false;
        var b = o.GetBounds(null);
        blackMarketMovie.Player.Click(b.X + b.W * 0.5, b.Y + b.H * 0.5);
        return true;
    }

    /// <summary>Scripted runs: the text of the movie object at <paramref name="path"/> (as <see cref="ClickBlackMarket"/>) set
    /// as a player's typing leaves it.</summary>
    public bool SetBlackMarketText(string text, params string[] path)
    {
        if (BlackMarketObject(path) is not { } at) return false;
        blackMarketMovie.Host.Set(at, "text", text);
        return true;
    }

    /// <summary>Scripted runs: the text of the movie object at <paramref name="path"/> (as <see cref="ClickBlackMarket"/>).</summary>
    public string BlackMarketTextScripted(params string[] path) =>
        BlackMarketObject(path) is { } at ? Ms2.Avm2.Rt.ToString(blackMarketMovie.Host.Get(at, "text")) ?? "" : "";

    /// <summary>Scripted runs: the register page's updateTotalPrice as its price and count boxes call it on a change; returns
    /// the total and its number text after.</summary>
    public string BlackMarketTotalPriceScripted(double price, int count)
    {
        if (BlackMarketObject(new[] { "m_registerPage" }) is not { } page) return "no page";
        blackMarketMovie.Host.Invoke(page, "updateTotalPrice", price, count);
        var ctl = blackMarketMovie.Host.Child("m_registerControl", page);
        string Text(string n) => ctl != null && blackMarketMovie.Host.Child(n, ctl) is { } t ? Ms2.Avm2.Rt.ToString(blackMarketMovie.Host.Get(t, "htmlText")) ?? "" : "";
        return $"\"{Text("m_totalprice")}\" / \"{Text("m_totalpriceNumberString")}\"";
    }

    /// <summary>Scripted runs: an item's table name (the text a player types to find it).</summary>
    public string ItemNameScripted(int id) => hudModel.Tables.ItemName(id) ?? "";

    object BlackMarketObject(string[] path)
    {
        if (!BlackMarketOpen || blackMarketMovie is not { } m) return null;
        object at = m.Host.Entity;
        foreach (var step in path)
        {
            if (step.StartsWith("tab:") && int.TryParse(step.AsSpan(4), out int ti)) at = m.Host.Invoke(at, "getButtonAt", ti);
            else if (step.StartsWith("row:") && int.TryParse(step.AsSpan(4), out int ri)) at = m.Host.Invoke(at, "getRendererAt", ri);
            else if (step.StartsWith("find:")) at = FindVisible(at as Ms2.Avm2.Flash.AsDisplayObject, step[5..]);
            else at = m.Host.Child(step, at);
            if (at == null) return null;
        }
        return at;
    }

    static Ms2.Avm2.Flash.AsDisplayObject FindVisible(Ms2.Avm2.Flash.AsDisplayObject o, string name)
    {
        if (o == null || !o.visible) return null;
        if (o.InstanceName == name) return o;
        if (o is Ms2.Avm2.Flash.AsContainer c)
            for (int i = 0; i < c.Children.Count; i++) if (FindVisible(c.Children[i], name) is { } hit) return hit;
        return null;
    }

    /// <summary>Scripted runs: the ids and labels of a search page's list box (m_category or m_lowCategory), in its order.</summary>
    public List<(int Id, string Label)> BlackMarketMenuScripted(string menu)
    {
        var list = new List<(int, string)>();
        if (BlackMarketObject(new[] { "m_searchPage", menu }) is not { } at || blackMarketMovie.Host.Get(at, "dataProvider") is not { } data) return list;
        var h = blackMarketMovie.Host;
        for (int i = 0, n = Ms2.Avm2.Rt.ToInt32(h.Get(data, "length")); i < n; i++)
        {
            var entry = h.Invoke(data, "requestItemAt", i);
            list.Add((Ms2.Avm2.Rt.ToInt32(h.Get(entry, "id")), Ms2.Avm2.Rt.ToString(h.Get(entry, "label")) ?? ""));
        }
        return list;
    }

    /// <summary>Scripted runs: entry <paramref name="index"/> clicked in the open list of a search page's list box (a click on
    /// the box opens it, <see cref="ClickBlackMarket"/>); a list longer than its rows is scrolled to the entry first.</summary>
    public bool ClickBlackMarketMenuEntry(string menu, int index)
    {
        if (BlackMarketObject(new[] { "m_searchPage", menu }) is not { } at) return false;
        var h = blackMarketMovie.Host;
        // the menu puts its open list there (AS3 AnimationDropDownMenu.showDropdown); its own reference to it is protected
        if (h.Get(h.Get(at, "m_dropdownAni"), "m_dummy") is not Ms2.Avm2.Flash.AsContainer { Children.Count: > 0 } holder) return false;
        var open = holder.Children[^1];
        int rows = Ms2.Avm2.Rt.ToInt32(h.Get(open, "rowCount"));
        if (index >= rows) h.Set(open, "scrollPosition", index - rows + 1);
        int first = Ms2.Avm2.Rt.ToInt32(h.Get(open, "scrollPosition"));
        if (h.Invoke(open, "getRendererAt", index - first) is not Ms2.Avm2.Flash.AsDisplayObject row) return false;
        var b = row.GetBounds(null);
        blackMarketMovie.Player.Click(b.X + b.W * 0.5, b.Y + b.H * 0.5);
        return true;
    }

    /// <summary>Scripted runs: the market ids of the search page's rows on screen, top first.</summary>
    public List<long> BlackMarketShownScripted()
    {
        var ids = new List<long>();
        if (BlackMarketObject(new[] { "m_searchPage", "m_itemList" }) is not { } list) return ids;
        var h = blackMarketMovie.Host;
        for (int i = 0, n = Ms2.Avm2.Rt.ToInt32(h.Invoke(list, "getRendererCount")); i < n; i++)
            if (h.Get(h.Invoke(list, "getRendererAt", i), "data") is { } data && h.Get(data, "marketSN") is string sn && sn.Length > 0)
                ids.Add(long.Parse(sn, System.Globalization.CultureInfo.InvariantCulture));
        return ids;
    }

    /// <summary>Scripted runs: whether the button at <paramref name="path"/> (as <see cref="ClickBlackMarket"/>) is on.</summary>
    public bool BlackMarketButtonOn(params string[] path) =>
        BlackMarketObject(path) is { } at && Ms2.Avm2.Rt.ToBoolean(blackMarketMovie.Host.Get(at, "enabled"));

    /// <summary>The scripted live run's black market, while it is up.</summary>
    public BlackMarketDialogController BlackMarketDialog => BlackMarketOpen ? blackMarket : null;
}
