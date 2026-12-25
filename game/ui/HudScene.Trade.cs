using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;

namespace Ms2Godot.Ui;

/// <summary>
/// The trade: CTradeManagerEx (the session's <see cref="TradeBook"/>, the Trade packets 0x82 and sends 0x49) and its dialog
/// UITradeDialogEx (0x4e83, movie uitradedialogex) with its C++ side as <see cref="TradeDialogController"/>. Live only: with
/// no session there is no partner, so nothing opens. The item material sounds (TradeSlot::PlayItemSound, PlayItemSoundByUid)
/// play. The start closes the npc shop, the Meret market and the bank (<see cref="CloseForTrade"/>). STILL-OPEN: the item event
/// dispatcher's listeners (UIItemEventDispatcher vfunc_17/18) are logged.
/// </summary>
public partial class HudScene
{
    TradeDialogController trade;        // from open until the close
    MovieDialog tradeMovie;             // the movie, from open until OnEndClose
    bool tradesWatched;
    Action unwatchTrades;

    bool TradeOpen => trade != null && !trade.IsClosed && !trade.CloseRuns;

    /// <summary>
    /// The book's UI calls (CTradeManagerEx's handlers): ShowSystemNotice (bLog as a chat line of kind 0x14), the chat lines
    /// (kind 0x12), the sounds, the dialog open and close. Subscribed once per scene.
    /// </summary>
    void WatchTrades()
    {
        if (tradesWatched || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        tradesWatched = true;
        var book = live.Trades;
        book.ItemData = hudModel.Tables.Items;
        book.ShownName = name => hudModel.ShownName(name);
        book.Common = id => hudModel.Tables.Common(id) ?? "";
        book.CommonKey = key => hudModel.Tables.Common(key) ?? "";
        book.ItemName = id => hudModel.Tables.ItemName(id) ?? "";
        book.RequestDuration = () => hudModel.Tables.TradeRequestDuration;
        book.Dialog = () => TradeOpen ? trade : null;
        book.CanOpenDialog = () => !GuideRefusesOpen("TradeDialogEx");   // UIPopUpMenu::SendTradeRequest (uipartydialog.cpp:3261)
        void Notice(string text, int type, bool log)
        {
            if (string.IsNullOrEmpty(text) || SystemText == null) return;
            SystemText.ShowMessage(text, type, 0);
            if (log) ChatLog.AddSystemLine(text, TalkKind.SystemNotice);
        }
        void Chat(string text, int kind) { if (!string.IsNullOrEmpty(text)) ChatLog.AddSystemLine(text, kind); }
        void Sound(string key) => FieldAudio.Instance?.PlayUi(key);
        void Open(int id) { if (id == TradeBook.DialogId) OpenTrade(); }
        void Close(int id)
        {
            if (id == TradeBook.DialogId) { if (TradeOpen) trade.Close(); }
            else CloseForTrade(id);
        }
        // the event's listeners draw the bag's slot of the item again
        void Item(Ms2.Ui.Items.Item item, bool added) { if (item != null) inventory?.RefreshItemSlot(item.Uid); }
        void TradeReq(string requester) => TabOutAlertHost.Notify(Ms2.Formats.Options.TabOutAlertEvent.TradeRequest, requester);
        book.Notice += Notice;
        book.ChatLine += Chat;
        book.Sound += Sound;
        book.OpenDialog += Open;
        book.CloseDialog += Close;
        book.ItemEvent += Item;
        book.TradeRequested += TradeReq;
        unwatchTrades = () =>
        {
            book.Notice -= Notice; book.ChatLine -= Chat; book.Sound -= Sound; book.OpenDialog -= Open;
            book.CloseDialog -= Close; book.ItemEvent -= Item; book.TradeRequested -= TradeReq;
            book.Dialog = () => null;
            tradesWatched = false;
        };
    }

    /// <summary>The windows a starting trade closes before its own opens (CTradeManagerEx::OnTradeStarted @0x14185cd10,
    /// trademanagerex_1.cpp:533-535): UIShopDialog, UIMeratMarketDialog, UIStoreDialog.</summary>
    void CloseForTrade(int id)
    {
        switch (id)
        {
            case ShopController.UiId:
                PhoneShop?.ShutBag?.Invoke();        // the bag inside a phone's shop has no window of its own: the trade opens one that has
                if (ShopOpen) shop.RequestClose();
                break;
            case MeratMarketDialogController.UiId: MeratMarketDialog?.Close(); break;
            case StoreDialogController.UiId: if (BankOpen) store.Close(); break;
            default: GD.PushWarning($"trade: dialog 0x{id:x} is not known"); break;
        }
    }

    /// <summary>The book the inventory and the popup menu use: the session's, null offline.</summary>
    static TradeBook Trades => Ms2Godot.Net.LiveSession.Instance?.Trades ?? offlineTrades;
    static TradeBook offlineTrades;     // a display check's own

    /// <summary>
    /// OpenDialog(0x4e83) from OnTradeStarted: the movie runs its own ActionScript with UITradeDialogEx's C++ side. vfunc_66
    /// places it beside the open inventory, or opens the inventory beside it ("openWindowPos").
    /// </summary>
    void OpenTrade()
    {
        if (TradeOpen || Trades is not { } book) return;
        DropTradeView();        // a trade that starts while the last one's window still shrinks gets its own at once
        var live = Ms2Godot.Net.LiveSession.Instance;
        var me = live?.Me;
        var c = new TradeDialogController
        {
            Book = book,
            MyName = () => hudModel.HasLocalPlayer ? hudModel.Player.Name : "",
            MyProfile = () => me?.User is { } u ? Ms2Godot.Net.ProfileImageService.Images.Path(u.CharacterId, u.Picture, true) : "",
            // FUN_141028be0(id, picture, 1): the default image for a picture not downloaded yet
            ProfilePath = (id, picture) => Ms2Godot.Net.ProfileImageService.Images.Path(id, picture, true),
            ActionKeyDown = ActionKeyDown,
            IsPreviewHudOn = () => itemPreviewHudOn,
            PreviewItem = item => OpenItemPreview(item, 0),
            ShiftHeld = () => Input.IsKeyPressed(Key.Shift),
            LinkItem = ChatLog.LinkItem,
            OpenInventory = () => inventory != null && !inventory.IsClosed ? inventory : null,
            Language = ClientLanguageIndex,
            SummaryEnabled = () => Settings.TradeSummary,
            BagTakes = offered => TradeBagRoom.Takes(live?.Inventory, id => live?.Items?.MaxStackOf?.Invoke(id) ?? 1u, offered),
            FeeReduceRate = () => live?.OwnAbilityRate(0x40) ?? 0,            // CEquipment::GetAbilityRate(0x40) in UpdateFee
            IsVip = () => live != null && live.Me.PremiumTime > live.ServerTime,        // PC::IsVip (pc.cpp:2209)
        };
        TradeLocksHeard = 0;
        c.SystemSound += key =>
        {
            if (key == "trade_lock") TradeLocksHeard++;
            FieldAudio.Instance?.PlayUi(key);
        };
        c.ItemSound += item => PlayItemSound(item?.Data);
        c.InventoryWindowPos += id =>
        {
            // the inventory's "openWindowPos": it opens beside the asking dialog
            if (inventory == null || inventory.IsClosed) OpenInventory();
            trade?.PlaceBesideOpenedInventory();
        };
        c.InventoryTradeClosed += () => inventory?.AddFlags();
        c.Button += name => GD.Print($"trade: {name} is not ported");
        c.Unloaded += () => { if (trade == c) DropTradeView(); };
        trade = c;
        var t = System.Diagnostics.Stopwatch.StartNew();
        tradeMovie = NewTradeView(c);
        GD.Print($"trade: load={tradeMovie.Loaded} in {t.ElapsedMilliseconds} ms with {book.PartnerName}");
        uiRoot.AddChild(tradeMovie);
        ShowTradeBag();
    }

    void DropTradeView()
    {
        var m = tradeMovie;
        tradeMovie = null;
        m?.Host.Unload(); m?.QueueFree();
    }

    // ---- scripted live runs (MS2_LIVE_TRADE) ---------------------------------------------------------------------------

    /// <summary>Scripted runs: the trade dialog is open.</summary>
    public bool TradeDialogShown => TradeOpen;

    /// <summary>Scripted runs: both sides latched in the open dialog.</summary>
    public bool TradeBothLatched => TradeOpen && trade.MineLatched && trade.PartnerLatched;

    /// <summary>Scripted runs: my side latched in the open dialog.</summary>
    public bool TradeMineLatched => TradeOpen && trade.MineLatched;

    /// <summary>Scripted runs: the latch sounds heard since the dialog opened (mine and the partner's lock).</summary>
    public int TradeLocksHeard { get; private set; }

    /// <summary>Scripted runs: the popup menu's Trade on a field user (SendTradeRequest).</summary>
    public void TradeAsk(long characterId) => Trades?.RequestTrade(characterId);

    /// <summary>
    /// Scripted runs: the inventory opened on the tab of the <paramref name="n"/>th held item that may be traded (counting
    /// the tabs in order; one the inventory's CanTradeItem refuses is logged and skipped),
    /// and that item right-clicked (InvenSlot's use: with the trade dialog at the head, TryAddToTrade); a count box that
    /// follows is answered by the caller. 0 when there is no such item, else its uid.
    /// </summary>
    public long TradeRightClickItem(int n, int itemId = 0)
    {
        var view = Ms2Godot.Net.LiveSession.Instance?.Inventory;
        if (view == null) return 0;
        if (inventory == null || inventory.IsClosed) OpenInventory();
        if (inventory?.Host == null) { GD.Print("live: trade: no inventory movie"); return 0; }
        for (int t = 0; t < inventory.Tabs.Count; t++)
        {
            var cells = view.Cells(inventory.Tabs[t].Tab);
            for (int i = 0; i < cells.Count; i++)
            {
                if (cells[i].Empty || (itemId != 0 && cells[i].ItemId != itemId)) continue;
                if (inventory.FindItem(cells[i].Uid) is { } held && inventory.TradeLimitNotice(held) is { } why)
                {
                    GD.Print($"live: trade: item {cells[i].ItemId} (tab {inventory.Tabs[t].Tab} slot {i}) may not be traded, skipped ({why})");
                    continue;
                }
                if (n-- > 0) continue;
                inventory.ShowTab(inventory.Tabs[t].Tab);
                GD.Print($"live: trade: right-click item {cells[i].ItemId} x{cells[i].Amount} (tab {inventory.Tabs[t].Tab} slot {i})");
                inventory.OnCallback("notifySlotUse", new object[] { Ms2.Ui.Hud.InventoryController.SlotName(i), 1 });
                return cells[i].Uid;
            }
        }
        GD.Print($"live: trade: no held item {n} in tabs {string.Join(",", inventory.Tabs.Select(x => $"{x.Tab}:{view.Used(x.Tab)}"))}");
        return 0;
    }

    /// <summary>Scripted runs: my side's trade slot <paramref name="slot"/> right-clicked (TradeSlot's use: SendTradeMode9).</summary>
    public void TradeRemoveMine(int slot) => TradeCallback("notifySlotUse", TradeDialogController.SlotName(true, slot), 1);

    /// <summary>Scripted runs: the item ids and counts on both sides of the trade table.</summary>
    public string TradeTableText()
    {
        var items = Trades?.Items.AllItems;
        return items == null ? "" : string.Join(", ", items.Select(i => $"{i.ItemId} x{i.Count}"));
    }

    /// <summary>Scripted runs: every held item as "id xcount", over the tabs in order, and the mesos the HUD shows.</summary>
    public string BagText()
    {
        var view = Ms2Godot.Net.LiveSession.Instance?.Inventory;
        if (view == null) return "";
        var held = new List<string>();
        for (int t = 0; t < Ms2.Net.Packets.ItemBook.Tabs; t++)
            foreach (var c in view.Cells(t))
                if (!c.Empty) held.Add($"{c.ItemId} x{c.Amount} (tab {t})");
        return $"mesos {(hudModel.HasLocalPlayer ? hudModel.Player.Mesos : -1)}; items {string.Join(", ", held)}";
    }

    /// <summary>Scripted runs: the partner's side latched in the open dialog.</summary>
    public bool TradePartnerLatched => TradeOpen && trade.PartnerLatched;

    /// <summary>Scripted runs: a click on Confirm, as the mouse makes it (its CLICK listener onConfirm sends
    /// OnConfirm and turns both buttons off; the button's ButtonDelayTimer drops a click within 500 ms of the last). A
    /// button turned off (an unlock since the last check) takes no mouse click: false, nothing dispatched.</summary>
    public bool TradeClickConfirm()
    {
        if (TradeOpen && trade.Native is TradeState own)
        {
            if (!own.CanConfirm) return false;
            own.PickConfirm();
            return true;
        }
        if (!TradeOpen || trade.Host is not { } host || host.Child("m_btnConfirm") is not { } button) return false;
        if (!Ms2.Avm2.Rt.ToBoolean(host.Get(button, "enabled"))) return false;
        host.Invoke(button, "dispatchEvent", host.RT.Construct(host.RT.GetClass("flash.events.MouseEvent"), new object[] { "click" }));
        return true;
    }

    /// <summary>Scripted runs: the trade summary box is up.</summary>
    public bool TradeSummaryShown => TradeOpen && trade.SummaryShown;

    /// <summary>Scripted runs: the movie's Confirm and Cancel buttons are on.</summary>
    public (bool Confirm, bool Cancel) TradeButtonsOn()
    {
        if (TradeOpen && trade.Native is TradeState own) return (own.CanConfirm, own.CanCancel);
        if (!TradeOpen || trade.Host is not { } host) return (false, false);
        bool On(string name) => host.Child(name) is { } b && Ms2.Avm2.Rt.ToBoolean(host.Get(b, "enabled"));
        return (On("m_btnConfirm"), On("m_btnCancel"));
    }

    /// <summary>Scripted runs: a callback of the trade movie (OnLock with the mesos text, OnConfirm, OnClose).</summary>
    public void TradeCallback(string name, params object[] args)
    {
        if (TradeOpen) trade.OnCallback(name, args);
    }
}

