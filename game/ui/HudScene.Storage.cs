using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Quest;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The bank: CStore (the session's <see cref="StorageBook"/>, the StorageInventory packets 0x22) and its dialog
/// UIStoreDialog (0x4e47, movie uistoredialog) with its C++ side as <see cref="StoreDialogController"/>. Live only: the
/// server opens it (CStore::OnBegin / OnReset), and a bank npc's talk does (CNpc::OpenTalkUi, <see cref="NpcTalkUi.OpenStore"/>). STILL-OPEN: the sends (item 2) and the service error of code 0xf.
/// </summary>
public partial class HudScene
{
    StoreDialogController store;        // from open until the close
    MovieDialog storeMovie;             // the movie, from open until the unload
    bool storageWatched;
    Action unwatchStorage;            // WatchStorage's handlers, removed as the HUD leaves the tree
    StorageSender storageSender;        // CStore's requests with the client's checks, once per session

    bool StoreOpen => store != null && !store.IsClosed;

    /// <summary>Subscribes once per scene: the open request and the error texts of CStore::OnError.</summary>
    void WatchStorage()
    {
        if (storageWatched || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        storageWatched = true;
        var book = live.Storage;
        book.MaxExtended = hudModel.Tables.StoreExpandMaxSlotCount;
        book.MaxStackOf = live.Items.MaxStackOf;
        // a bank npc's talk without a script (CNpc::OpenTalkUi / CloseTalkUi of 0x4e47)
        Action<int> talkOpen = id =>
        {
            if (id == StoreDialogController.UiId) NpcTalkUi.OpenStore(book, () => storageSender.RequestLoad(), OpenStore);
        };
        Action<int> talkClose = id =>
        {
            if (id == StoreDialogController.UiId && StoreOpen) store.Close();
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
            BindNotice = score => SystemNoticeText(hudModel.Tables.Common(score ? "s_item_err_binditem_by_playing_score" : "s_item_err_binditem_by_summon_pet") ?? ""),
            DepositMax = hudModel.Tables.StoreDepositMax,
            WithdrawMax = hudModel.Tables.StoreWithdrawMax,
        };
        storageSender.ServiceRequested += () => GD.Print("storage: the service purchase dialog is not ported");   // once per sender, not per window open
    }

    /// <summary>CStore::OnError's texts (and the checks of the sends that share them).</summary>
    void ShowStorageText(StorageErrorText t)
    {
        string text = hudModel.Tables.Common(t.StringId) ?? "";
        switch (t.Kind)
        {
            case StorageErrorKind.Notice:
                if (t.Number is long n0)
                    text = t.StringId == 0xee ? ClientFormat.Format(text, 1, n0) : ClientFormat.Format(text, n0);   // 0xee: (kind 1, the number)
                // CStore::OnError (@0x140de4360, store.cpp:885): case 0xc (0xf1) passes bLog = 0; store.cpp:888-920 & uistatuseventlistener.cpp:1026-1074 pass (1, 1)
                SystemNoticeText(text, SystemTextController.Warning, t.StringId != 0xf1);
                break;
            case StorageErrorKind.Box:
                MessageBoxQueue.ShowMessageBox(text, 0, null, "");
                break;
            case StorageErrorKind.BoxWithNumber:
                MessageBoxQueue.ShowMessageBox(ClientFormat.Format(text, t.Number ?? 0), 0, null, "");
                break;
            default:
                GD.Print("storage: the service error is not ported");
                break;
        }
    }

    /// <summary>UIStoreDialog::vfunc_15 once per frame.</summary>
    void StoreTick()
    {
        if (StoreOpen) store.Process();
    }

    /// <summary>OpenDialog(0x4e47); vfunc_66 places it beside the open inventory, or opens the inventory beside it.</summary>
    void OpenStore()
    {
        if (StoreOpen || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        ShowStoreWindow(new StoreDialogController { Book = live.Storage }, live);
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

    /// <summary>The bank or object store window: its hooks and its movie, placed beside the inventory.</summary>
    void ShowStoreWindow(StoreDialogController c, Ms2Godot.Net.LiveSession live)
    {
        if (storeMovie != null) { storeMovie.Host.Unload(); storeMovie.QueueFree(); storeMovie = null; }
        c.Sender = storageSender;
        c.Now = () => live.GameSession?.ServerTime ?? 0;
        c.ShiftHeld = () => Input.IsKeyPressed(Key.Shift);
        c.ActionKeyDown = ActionKeyDown;
        c.IsPreviewHudOn = () => itemPreviewHudOn;
        c.PreviewItem = item => OpenItemPreview(item, 0);
        c.ExpandPrice = () => hudModel.Tables.StoreExpandPrice1Row;
        c.OpenInventory = () => inventory != null && !inventory.IsClosed ? inventory : null;
        c.IsTalking = () => live.IsTalking();
        c.EndTalk = live.EndTalk;
        c.SelfId = () => live.CharacterId;
        c.AccountHasCharacter = live.AccountHasCharacter;
        c.SkinShareAllowed = () => live.TransferItemBound.Bound;   // FUN_140a6a0d0 (storeslot.cpp:441)
        c.LocalPlayerDead = () => live.Me is { Dead: true };
        c.LinkItem = ChatLog.LinkItem;
        c.DestroySound = PlayDestroySound;
        c.WarningSound = key => FieldAudio.Instance?.PlayUi(key);
        c.InventoryBag = () => live.Inventory;
        c.TabName = tab => inventory?.Tabs.FirstOrDefault(t => t.Tab == tab).Name is { } n ? hudModel.Tables.Common("s_inventory_tab_" + n) ?? "" : "";
        c.InventoryWindowPos += _ =>
        {
            if (inventory == null || inventory.IsClosed) OpenInventory();
            store?.PlaceBesideInventory();
        };
        c.NoticeText += SystemNoticeText;
        c.Button += name => GD.Print($"storage: {name} is not ported");
        c.Unloaded += () =>
        {
            storeMovie?.Host.Unload(); storeMovie?.QueueFree(); storeMovie = null;
        };
        store = c;
        storeMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        GD.Print($"storage: {c.TypeName} load={storeMovie.Loaded}");
        uiRoot.AddChild(storeMovie);
        c.PlaceBesideInventory();
    }
}
