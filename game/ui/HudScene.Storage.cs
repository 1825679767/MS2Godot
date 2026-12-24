using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Quest;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The bank: CStore (the session's <see cref="StorageBook"/>, the StorageInventory packets 0x22) and its dialog
/// UIStoreDialog (0x4e47, movie uistoredialog) with its C++ side as <see cref="StoreDialogController"/>. Live only: the
/// server opens it (CStore::OnBegin / OnReset), and a bank npc's talk does (CNpc::OpenTalkUi, <see cref="NpcTalkUi.OpenStore"/>).
/// </summary>
public partial class HudScene
{
    StoreDialogController store;        // from open until the close
    MovieDialog storeMovie;             // the movie, from open until the unload
    bool storageWatched;
    Action unwatchStorage;            // WatchStorage's handlers, removed as the HUD leaves the tree
    StorageSender storageSender;        // CStore's requests with the client's checks, once per session

    /// <summary>The bank or the object store window is open.</summary>
    bool StoreOpen => store != null && !store.IsClosed;
    /// <summary>The bank window (0x4e47) is open.</summary>
    bool BankOpen => StoreDialogController.IsBankOpen(store);

    /// <summary>Subscribes once per scene: the open request and the error texts of CStore::OnError.</summary>
    void WatchStorage()
    {
        if (storageWatched || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        storageWatched = true;
        var book = live.Storage;
        book.MaxExtended = () => hudModel.Tables.StoreExpandMaxSlotCount;
        book.MaxStackOf = live.Items.MaxStackOf;
        // a bank npc's talk without a script (CNpc::OpenTalkUi / CloseTalkUi of 0x4e47)
        Action<int> talkOpen = id =>
        {
            if (id == StoreDialogController.UiId) NpcTalkUi.OpenStore(book, () => storageSender.RequestLoad(), OpenStore);
        };
        Action<int> talkClose = id =>
        {
            if (id == StoreDialogController.UiId && BankOpen) store.Close();
        };
        Action<int> error = code => ShowStorageText(StorageBook.ErrorText(code, book.CurrentCapacity ?? 0));
        book.OpenRequested += OpenStore;
        live.TalkUiOpen += talkOpen;
        live.TalkUiClose += talkClose;
        live.ObjectStoreRequested += OpenObjectStore;
        book.ErrorReceived += error;
        unwatchStorage = () =>       // the session and its book outlive this HUD
        {
            book.OpenRequested -= OpenStore;
            live.TalkUiOpen -= talkOpen;
            live.TalkUiClose -= talkClose;
            live.ObjectStoreRequested -= OpenObjectStore;
            book.ErrorReceived -= error;
            storageWatched = false;
        };
        storageSender = new StorageSender(book)
        {
            Send = live.SendStorage,
            Notify = ShowStorageText,
            InventoryMeso = () => hudModel.HasLocalPlayer ? hudModel.Player.Mesos : 0,
            FindInventoryItem = uid => live.Inventory?.FindByUid(uid),
            PlayerAlive = () => live.Me is { Dead: false },
            CanMove = it => StorageSender.BindingAllows(it, live.CharacterId),
            IsScoreItem = id => hudModel.Tables.Items.Get(id)?.IsScoreItem ?? false,
            PlayingScoreUid = PlayingScoreUid,
            SummonUid = () => live.Me?.Pet?.Uid ?? 0,
            IsPetItem = id => hudModel.Tables.Items.Get(id)?.IsPetItem ?? false,
            SurvivalRefused = SurvivalItemRefused,
            BindNotice = score => SystemNoticeText(hudModel.Tables.Common(score ? "s_item_err_binditem_by_playing_score" : "s_item_err_binditem_by_summon_pet") ?? ""),
            DepositMax = () => hudModel.Tables.StoreDepositMax,
            WithdrawMax = () => hudModel.Tables.StoreWithdrawMax,
        };
        storageSender.ServiceRequested += () => SmartPushNotices.ShowLackMeratAsk();   // CUIService::FUN_141add1f0 = ShowLackMeratAsk (uiservice.cpp:1101)
    }

    /// <summary>CStore::OnError's texts (and the checks of the sends that share them).</summary>
    void ShowStorageText(StorageErrorText t)
    {
        StoreDialogController.DispatchError(t,
            id => hudModel.Tables.Common(id) ?? "",
            (msg, log) => SystemNoticeText(msg, SystemTextController.Warning, log),
            msg => MessageBoxQueue.ShowMessageBox(msg, 0, null, ""),
            () => SmartPushNotices.ShowLackMeratAsk());
    }

    /// <summary>Enter with the bank as the top dialog (<see cref="StoreDialogController.EnterKey"/>). The key walk asks the dialogs
    /// before the chat's window, as for the cube palette (<see cref="CubePaletteEnterKey"/>).</summary>
    bool StoreEnterKey(InputEvent e) =>
        e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Enter } && !UiFocus.IsTyping && StoreOpen
        && ViewShown(storeMovie) && !AnyChatInputActive() && store.EnterKey();

    /// <summary>UIStoreDialog::vfunc_15 once per frame.</summary>
    void StoreTick()
    {
        if (StoreOpen) store.Process();
    }

    /// <summary>OpenDialog(0x4e47); vfunc_66 places it beside the open inventory, or opens the inventory beside it. An open object store
    /// window is closed first, as <see cref="OpenObjectStore"/> does with the bank.</summary>
    void OpenStore()
    {
        if (BankOpen || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        if (StoreOpen) store.Close();
        ShowStoreWindow(new StoreDialogController { Book = live.Storage, SurvivalRefused = SurvivalItemRefused }, live);
    }

    /// <summary>
    /// CFunctionCubeObject::OpenObjectStore (@0x141228100) for a bank cube the server's use reply opened: the store reset
    /// to the cube's bank and the object store window (0x4e78) over it. An open bank or object store window is closed first:
    /// both show the one store.
    /// </summary>
    public void OpenObjectStore(FunctionCubes.Cube cube)
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live || cube == null) return;
        WatchStorage();
        if (StoreOpen) store.Close();
        var c = ObjectStoreDialogController.For(cube, live.Storage, hudModel.Tables);
        c.SendClose = live.SendFunctionCube;
        ShowStoreWindow(c, live);
    }

    /// <summary>The bank or object store window of a session.</summary>
    void ShowStoreWindow(StoreDialogController c, Ms2Godot.Net.LiveSession live)
    {
        c.Sender = storageSender;
        c.Now = () => live.GameSession?.ServerTime ?? 0;
        c.IsTalking = () => live.IsTalking();
        c.EndTalk = live.EndTalk;
        c.SelfId = () => live.CharacterId;
        c.AccountHasCharacter = live.AccountHasCharacter;
        c.SkinShareAllowed = () => live.TransferItemBound.Bound;   // FUN_140a6a0d0 (storeslot.cpp:441)
        c.LocalPlayerDead = () => live.Me is { Dead: true };
        c.InventoryBag = () => live.Inventory;
        ShowStoreWindow(c);
    }

    /// <summary>The window itself, with the hooks that need no session: its movie, placed beside the inventory.</summary>
    void ShowStoreWindow(StoreDialogController c)
    {
        CloseStoreView();
        c.ShiftHeld = () => Input.IsKeyPressed(Key.Shift);
        c.ActionKeyDown = ActionKeyDown;
        c.IsPreviewHudOn = () => itemPreviewHudOn;
        c.CursorOverUi = () => As3View.AnyMouseOverUi(GetViewport());
        c.PreviewItem = item => OpenItemPreview(item, 0);
        c.ExpandPrice = () => hudModel.Tables.StoreExpandPrice1Row;
        c.OpenInventory = () => inventory != null && !inventory.IsClosed ? inventory : null;
        c.LinkItem = ChatLog.LinkItem;
        c.DestroySound = PlayDestroySound;
        c.ItemSound = item => PlayItemSound(item?.Data);
        c.WarningSound = key => FieldAudio.Instance?.PlayUi(key);
        c.TabName = tab => inventory?.Tabs.FirstOrDefault(t => t.Tab == tab).Name is { } n ? hudModel.Tables.Common("s_inventory_tab_" + n) ?? "" : "";
        c.InventoryWindowPos += _ =>
        {
            if (inventory == null || inventory.IsClosed) OpenInventory();
            store?.PlaceBesideOpenedInventory();
        };
        c.NoticeText += SystemNoticeText;
        c.Button += name => GD.Print($"storage: {name} is not ported");
        c.Unloaded += CloseStoreView;
        store = c;
        OpenStoreView(c);
    }

    void OpenStoreView(StoreDialogController c)
    {
        CloseStoreView();
        storeMovie = NewStoreView(c, () => OpenStoreView(c));
        GD.Print($"storage: {c.TypeName} load={storeMovie.Loaded}");
        uiRoot.AddChild(storeMovie);
        c.PlaceBesideInventory();
    }

    void CloseStoreView()
    {
        storeMovie?.Host.Unload(); storeMovie?.QueueFree(); storeMovie = null;
    }
}
