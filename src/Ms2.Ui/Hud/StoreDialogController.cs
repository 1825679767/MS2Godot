using System.Globalization;
using Ms2.Avm2;
using Ms2.Formats.Text;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// The bank window, UIStoreDialog (client/ms2/uistatuseventlistener.cpp, UI id 0x4e47, type name "StoreDialog", movie
/// uistoredialog) with its StoreSlotBag of StoreSlots (storeslot.cpp), named "StoreDialog.%d". The store itself is
/// <see cref="StorageBook"/> (CStore, store.cpp, global DAT_143ab2d80); this controller shows it and keeps the window in
/// step with its events: the bag is rebuilt (FUN_141b110e0) and the "m_expand" text refreshed (UpdateExpandText) from
/// <see cref="Process"/> by the pending bits m_198 (4 = bag, 2 = expand text), as vfunc_15 does.
/// <para>The sends go through <see cref="Sender"/> (CStore's requests and the client's checks before them): RequestLoad
/// when the window opens on a store not ready, RequestSort on close, the meso and expand buttons, and the drops and
/// right-clicks. Nothing changes here before the server answers.</para>
/// <para>STILL-OPEN: vfunc_il13 (m_198 = 6) is mapped to the ready event; the platform dictionary check (vfunc_37) that
/// gates the search is taken as 1; the open / close sounds.</para>
/// </summary>
public class StoreDialogController : UiController, IStoreSlotOwner
{
    public override string Movie => "uistoredialog";
    protected override bool TweenEnabled => true;   // UIStoreDialog ctor: SetTweenEnabled(1) (uistatuseventlistener.cpp:471)
    protected override string EntityMethod => "initData";
    /// <summary>GetTypeName.</summary>
    public override string TypeName => "StoreDialog";
    /// <summary>s_strStoreDialogOpen / s_strStoreDialogClose, m_c8 / m_d0 in the ctor (uistatuseventlistener.cpp:474-475).</summary>
    public const string StoreOpenSound = "store_dialog_open", StoreCloseSound = "store_dialog_close";
    protected override string DialogOpenSound => StoreOpenSound;
    protected override string DialogCloseSound => StoreCloseSound;
    public override bool KeysWhileTextFocused => true;   // m_5c = 1 in the ctor (uistatuseventlistener.cpp:473)

    public const int UiId = 0x4e47;

    /// <summary>UIDialog m_164 = 1: registers in s_openDialogs.</summary>

    public override int ListedType => UiId;

    /// <summary>IsDialogOpen(0x4e47) for the one window the host keeps: the bank is open; the object store window (0x4e78) is another dialog.</summary>
    public static bool IsBankOpen(StoreDialogController open) => open is { IsClosed: false, ListedType: UiId };
    public const string Bag = "StoreDialog";
    /// <summary>The flags StoreSlot::vfunc_8 (@0x14180ab10) builds its ASSlot(2) with.</summary>
    public const int SlotFlags = 0x1c01f;
    /// <summary>m_198 bits: 2 = the expand text, 4 = the bag.</summary>
    public const int PendingText = 2, PendingBag = 4;

    public StorageBook Book;
    /// <summary>CStore's requests with the client's checks (see <see cref="StorageSender"/>); null sends nothing.</summary>
    public StorageSender Sender;
    /// <summary>FUN_140a661e0 of an item id (<see cref="Ms2.Ui.Items.SurvivalItemRule"/>): refused, its notice shown. The count boxes'
    /// answers are asked by <see cref="StorageSender.SurvivalRefused"/>.</summary>
    public Func<int, bool> SurvivalRefused = _ => false;
    /// <summary>The expand price item's number as FUN_14028dee0(0x2a8, DAT_143ab2d80.Value4500(), 6) formats it.</summary>
    public Func<long> ExpandPrice = () => 0;
    /// <summary>FUN_141275260(id, 1, 1): a system notice of a resolved text.</summary>
    public event Action<string> NoticeText;
    /// <summary>The box is shown (FUN_140d73c60).</summary>
    public Action<MessageBoxData> ShowData = d => MessageBoxQueue.Show(d);
    /// <summary>The server time (the item lock's clock).</summary>
    public Func<long> Now = () => 0;
    /// <summary>The keys DIK 0x2a / 0x36: either Shift is down.</summary>
    public Func<bool> ShiftHeld = () => false;
    /// <summary>CInputKeyHandler::IsActionKeyDown(0x49406, 0, 0) (MS2DragSlot::vfunc_19, StoreSlot::SetEnabled(true), storeslot.cpp:162).</summary>
    public Func<int, bool> ActionKeyDown = _ => false;
    /// <summary>ItemPreviewMgr::IsHudOn (ms2dragslot.cpp:53).</summary>
    public Func<bool> IsPreviewHudOn = () => true;
    /// <summary>ItemPreviewMgr::OpenPreview(item, 0) (MS2DragSlot::vfunc_16 @0x140a7bbd0, ms2dragslot.cpp:46-56).</summary>
    public Action<Item> PreviewItem;
    /// <summary>A callback whose client path is not ported: raised by its name, nothing is sent.</summary>
    public event Action<string> Button;
    /// <summary>The dialog closed.</summary>
    public event Action Closed;
    /// <summary>The inventory window (0x4e2d) when it is open, else null.</summary>
    public Func<UiController> OpenInventory = () => null;
    /// <summary>vfunc_66 with the inventory closed: the "openWindowPos" message to the inventory with this id.</summary>
    public event Action<int> InventoryWindowPos;
    /// <summary>FUN_141b109a0 on an expansion.</summary>
    public event Action ExpandEffect;
    /// <summary>UITalkManager::GetTalking() != 0, and SendNpcTalkMode0.</summary>
    public Func<bool> IsTalking;
    public Action EndTalk;
    /// <summary>ShowMessageBox(text, type, 0, "").</summary>
    public Action<string, int> ShowBox = (t, type) => MessageBoxQueue.ShowMessageBox(t, type, null, "");

    int pending;                 // m_198
    bool homeBank;               // m_190
    string searchText = "";      // m_1a0: the search's text form
    object expandText, expandEffect;
    bool closing;

    /// <summary>The pending bits (m_198).</summary>
    public int Pending => pending;

    public static string SlotName(int i) => Bag + "." + i.ToString(CultureInfo.InvariantCulture);

    /// <summary>vfunc_48: the window's UI id (<see cref="UiId"/> for the bank).</summary>
    protected virtual int DialogId => UiId;

    /// <summary>The window drawn without its movie, null when the movie is the window.</summary>
    public IStoreWindow Native { get; set; }
    protected virtual StoreForm NativeForm => StoreForm.Bank;
    protected virtual int NativeRows => StoreWindow.MostRows;

    public override AsObject FindEntity() => Native != null ? Native.Open(Host, NativeForm, NativeRows) : base.FindEntity();

    protected override bool AlignEntity(double stageW, double stageH)
    {
        if (Native == null) return base.AlignEntity(stageW, stageH);
        var (w, h) = Native.CentredSize;
        Host.Set(Host.Entity, "x", (stageW - w) / 2);
        Host.Set(Host.Entity, "y", (stageH - h) / 2);
        return true;
    }

    /// <summary>The slot bag's id (the StoreSlotBag the window binds): <see cref="Bag"/> for the bank.</summary>
    protected virtual string BagId => Bag;

    /// <summary>The name of slot <paramref name="i"/> in this window's bag.</summary>
    public string SlotOf(int i)
    {
        if (slotNamesOf != BagId) { slotNames.Clear(); slotNamesOf = BagId; }
        return slotNames.TryGetValue(i, out var name) ? name : slotNames[i] = BagId + "." + i.ToString(CultureInfo.InvariantCulture);
    }
    // the names are asked for in each frame of a drag or of the pad's focus
    readonly Dictionary<int, string> slotNames = new();
    string slotNamesOf;

    bool ParseSlot(object name, out int index)
    {
        index = -1;
        string bag = BagId;
        return name is string n && n.Length > bag.Length && n[bag.Length] == '.' && n.StartsWith(bag, StringComparison.Ordinal)
            && int.TryParse(n.AsSpan(bag.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out index) && index >= 0;
    }

    protected static string Group(long n) => NumberText.Group(n.ToString(CultureInfo.InvariantCulture));

    /// <summary>The own pc's keys the window holds while it is up. The bank: UIObject::vfunc_47 (@0x14131edb0), move and skill
    /// (which holds the mouse wheel), taken in OnLoadInit (@0x141b0f430, uistatuseventlistener.cpp:598) and given back in the
    /// close (vfunc_67 @0x141b0f0c0, :549).</summary>
    readonly KeyLayerHold keys;
    protected override KeyLayerHold KeyHold => keys;

    /// <summary>The window holds its keys.</summary>
    public bool KeysHeld => keys.Held;

    public StoreDialogController() : this(new KeyLayerHold(KeyLayerHold.MoveAndSkill, UiId)) { }

    /// <summary>A window of the same kind with its own hold.</summary>
    protected StoreDialogController(KeyLayerHold keys)
    {
        this.keys = keys;
        Unloaded += keys.Give;
    }

    // ---- load / events -----------------------------------------------------------------------------------------------

    /// <summary>The meso as the client hands it to the movie: its digits (FUN_140719a00 "%I64d"); the movie groups them.</summary>
    protected string MesoDigits => Book.Meso.ToString(CultureInfo.InvariantCulture);

    /// <summary>The bank's initData(m_188, the bank's meso).</summary>
    protected virtual void InitData()
    {
        if (Native != null) Native.SetMesos(Group(Book.Meso));
        else Host.Invoke("initData", new object[] { Bag, MesoDigits });
    }

    /// <summary>vfunc_67 :541 before the window goes: SendNpcTalkMode0 while a talk is open, then the sort request.</summary>
    protected virtual void OnClosing()
    {
        if (IsTalking?.Invoke() == true) EndTalk?.Invoke();
        Sender?.RequestSort();
    }

    /// <summary>OnLoadComplete: m_198 = 6 and initData (<see cref="InitData"/>); the status and item listeners register.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        keys.Take();
        if (Book == null) return;
        pending = PendingText | PendingBag;
        SeedShown();
        Unsubscribe();   // the window may be loaded again without a close
        Book.ItemAdded += OnItemChanged;
        Book.ItemRemoved += OnItemRemoved;
        Book.ErrorReceived += OnStoreError;
        Book.ItemChanged += OnItemChanged;
        Book.ListLoaded += OnList;
        Book.BecameReady += OnList;
        Book.MesoChanged += OnMeso;
        Book.CloseReceived += OnExpandNotice;     // type 7 (OnClose) is the expand notice; type 0xd (OnExtend) raises no dialog event
        movieSearch = SearchesItems && Native == null ? MovieSearchField.Bind(Host, "m_inputSearch", OnSearchTextChanged) : null;
        InitData();
        if (!Book.Ready) Sender?.RequestLoad();     // OnLoadInit (@0x141b0f430): a store not ready is asked for
    }

    void Unsubscribe()
    {
        if (Book == null) return;
        Book.ItemAdded -= OnItemChanged;
        Book.ItemRemoved -= OnItemRemoved;
        Book.ErrorReceived -= OnStoreError;
        Book.ItemChanged -= OnItemChanged;
        Book.ListLoaded -= OnList;
        Book.BecameReady -= OnList;
        Book.MesoChanged -= OnMeso;
        Book.CloseReceived -= OnExpandNotice;
    }

    /// <summary>vfunc_9 / vfunc_10 (an item added / removed or changed): the slot pushed again and m_198 |= 2.</summary>
    void OnItemChanged(EquipItem e)
    {
        pending |= PendingText;
        PushSlot(SlotOf(e.InventorySlot));
        // OnSwap and OnRemove empty a slot without an event for it: the slots whose item changed since they were last
        // drawn are pushed too. STILL-OPEN: the client's own refresh of those slots (its item events only set m_198 |= 2,
        // @0x141b10950) is not recovered.
        foreach (var slot in shown.Keys.ToList())
        {
            long now = Book.Slot(slot)?.Uid ?? 0;
            if (now == shown[slot]) continue;
            shown[slot] = now;
            PushSlot(SlotOf(slot));
        }
        shown[e.InventorySlot] = Book.Slot(e.InventorySlot)?.Uid ?? 0;
    }

    /// <summary>The slot names pushed again (the movie's slot refresh).</summary>
    public event Action<string> SlotPushed;

    /// <summary>The item uid each drawn slot last showed.</summary>
    readonly Dictionary<int, long> shown = new();

    protected void PushSlot(string name)
    {
        SlotPushed?.Invoke(name);
        if (Host?.Entity != null) Push(name);
    }

    void Push(string name)
    {
        if (Native == null) Host.Push(name);
        else if (ParseSlot(name, out int slot)) Native.SlotChanged(slot);
    }

    /// <summary>The slots as the bag was built: every held item's slot.</summary>
    void SeedShown()
    {
        shown.Clear();
        foreach (var it in Book.All) shown[it.InventorySlot] = it.Uid;
    }

    /// <summary>The list loaded / the store ready (vfunc_il13): m_198 = 6.</summary>
    protected virtual void OnList() { pending = PendingText | PendingBag; destroying.Clear(); SeedShown(); }

    /// <summary>vfunc_oa0_13: Invoke("changeMoney", the meso's digits) (uistatuseventlistener.cpp:839).</summary>
    void OnMeso(long meso)
    {
        if (Host?.Entity == null) return;
        if (Native != null) Native.SetMesos(Group(Book.Meso));
        else Host.Invoke("changeMoney", new object[] { MesoDigits });
    }

    /// <summary>FUN_141b109a0: shown, m_198 = 6 and "m_expandEff" plays. Its PlaySystemSound("system_expandbankSlot")
    /// (uistatuseventlistener.cpp:919) is silent in the client too: neither data set's systemsound.xml has that key.</summary>
    void OnExpandNotice()
    {
        if (Host?.Entity == null) return;
        pending = PendingText | PendingBag;
        if (Native != null) Native.PlayExpandEffect();
        else if ((expandEffect ??= Host.Child("m_expandEff")) != null)
        {
            Host.SetVisible(expandEffect, true);
            Host.Invoke(expandEffect, "gotoAndPlay", 1);
        }
        ExpandEffect?.Invoke();
    }

    /// <summary>
    /// vfunc_15, once per frame: while open and m_198 is set, bit 4 rebuilds the bag (FUN_141b110e0: Invoke("updateBag"))
    /// and bit 2 refreshes the "m_expand" text (UpdateExpandText). Nothing is allocated while no bit is set.
    /// </summary>
    public virtual void Process()
    {
        if (pending == 0 || closing || Host?.Entity == null || Book == null) return;
        if ((pending & PendingBag) != 0)
        {
            pending &= ~PendingBag;
            if (Native != null) Native.SetSlots(Book.Capacity);
            else Host.Invoke("updateBag");
        }
        if ((pending & PendingText) != 0)
        {
            pending &= ~PendingText;
            string count = Book.Count.ToString(CultureInfo.InvariantCulture) + "/" + Book.Capacity.ToString(CultureInfo.InvariantCulture);
            if (Native != null) Native.SetCount(count);
            else if ((expandText ??= Host.Child("m_expand")) != null)
            {
                Host.Set(expandText, "text", count);
                Host.Invoke(expandText, "invalidate");
            }
        }
    }

    /// <summary>vfunc_66 (@0x141b0ef40): the inventory open, the two side by side (FUN_141275c30); closed, the
    /// "openWindowPos" message with this id.</summary>
    public void PlaceBesideInventory()
    {
        if (Host?.Entity == null) return;
        var place = OpenPosition();
        if (OpenInventory() is { } inv) PlaceSideBySide(this, place, inv);
        else InventoryWindowPos?.Invoke(DialogId);
    }

    /// <summary>The inventory that "openWindowPos" opened places itself beside this dialog (UIInventoryDialog::OnMessage,
    /// uiinventorydialog.cpp:813-824, then its vfunc_66 @0x14199c020, :1569-1579: FUN_141275c30 with the asker found by id).
    /// The answer never comes back to this dialog's vfunc_66: an inventory that did not open (the guide refuses it, no bag yet)
    /// leaves this dialog where it is.</summary>
    public void PlaceBesideOpenedInventory()
    {
        if (Host?.Entity == null || OpenInventory() is not { } inv) return;
        PlaceSideBySide(this, OpenPosition(), inv);
    }

    /// <summary>vfunc_67 (@0x141b0f0c0): the listeners dropped and UIDialog's close; m_198 = 0, the search text cleared.
    /// SendNpcTalkMode0 first when a talk is open (:541), then CStore::RequestSort (:543).</summary>
    public override void Close()
    {
        if (closing) return;
        closing = true;
        keys.Give();
        Unsubscribe();
        OnClosing();
        base.Close();
        pending = 0;
        searchText = "";
        homeBank = false;
        expandText = expandEffect = null;
        Closed?.Invoke();
    }

    // ---- the close ask -----------------------------------------------------------------------------------------------

    /// <summary>The close box's tag (vfunc_71, OnMessage :640).</summary>
    public const string AskCloseTag = "askClose";
    /// <summary>The close box's common texts: the bank, and the bank the home called (vfunc_71 :582-584).</summary>
    public const int AskCloseText = 0x2ad, AskCloseHomeBankText = 0x2ae;

    /// <summary>m_190: the bank was opened by the home's bank call.</summary>
    public bool HomeBank => homeBank;

    /// <summary>FUN_141b10ba0 (@0x141b10ba0, uistatuseventlistener.cpp:938-941): m_190 = 1; OnHomeBank calls it after it opens
    /// the bank (scenestategame.cpp:6556-6558). The close (vfunc_67 :548) clears it.</summary>
    public void SetHomeBank() => homeBank = true;

    /// <summary>Whether this window's close asks first: UIStoreDialog overrides vfunc_71; the object store window
    /// (UIObjectStoreDialog, a UIDialog, uiobjectstoredialog.h:13) keeps UIDialog's, which asks nothing.</summary>
    protected virtual bool AsksBeforeClose => true;

    /// <summary>
    /// vfunc_71 (@0x141b0f2b0, uistatuseventlistener.cpp:578-588): when CanUse (@0x141b10af0, :924: no npc talk and the
    /// dialog not closed) a type 1 box of common text 0x2ae (m_190 set) or 0x2ad, tag "askClose", and true; else false.
    /// Its answer (OnMessage @0x141b0f7c0, :636-645): 0 closes the box and the dialog; any other answer closes the box.
    /// </summary>
    public bool AskClose()
    {
        if (!AsksBeforeClose || IsTalking?.Invoke() == true || IsClosed) return false;
        var box = MessageBoxQueue.Create(1, Model?.Tables.Common(homeBank ? AskCloseHomeBankText : AskCloseText) ?? "", null, AskCloseTag);
        box.YesIsFree = true;
        box.Callback = (button, _) => { if (button == 0) Close(); return true; };
        ShowData(box);
        return true;
    }

    /// <summary>UIDialog::vfunc_69 (Esc, uidialog.cpp:637-643): vfunc_67 unless vfunc_71 took it.</summary>
    public override void EscapeClose()
    {
        if (!AskClose()) Close();
    }

    /// <summary>UIDialog::vfunc_70 (the close button, uidialog.cpp:645-651): the same as Esc.</summary>
    public override bool OnCallbackBeforeDialog(string name, object[] args)
    {
        if (string.Equals(name, "onCloseDialog", StringComparison.OrdinalIgnoreCase))
        {
            EscapeClose();
            return true;
        }
        return base.OnCallbackBeforeDialog(name, args);
    }

    // ---- callbacks ---------------------------------------------------------------------------------------------------

    /// <summary>vfunc_28: the search button (OnItemSearch) and the list pick (OnSelected) scroll; the buttons that send
    /// raise <see cref="Button"/>.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onitemsearch" when SearchesItems:
                if (args.Length > 0) Search(Rt.ToString(args[0]));
                return true;
            case "onselected" when SearchesItems:
                if (args.Length > 0) ScrollToItem(JamoSearchText.Of(Rt.ToString(args[0]) ?? ""));
                return true;
            case "onclickdeposit":
                AskMesos(true);
                return true;
            case "onclickwithdraw":
                AskMesos(false);
                return true;
            case "onclickexpandslot":
                AskExpand();
                return true;
            case "onclicksort":
                Sender?.RequestClose();           // vfunc_28 :733, CStore::RequestClose (mode 8)
                return true;
            case "notifyslotuse":
                SlotUse(args);
                return true;
            case "notifyslotshiftclick":
                return SlotShiftClick(args);
        }
        return false;
    }

    /// <summary>The own character id (DAT_143ab2828), the binding check's.</summary>
    public Func<long> SelfId = () => 0;
    /// <summary>DAT_143ab2a30 (storeslot.cpp:454, :480): whether the account still owns a character with that id (true for
    /// self by default; false means the bound owner character was deleted, enabling the destroy_store_item prompt).</summary>
    public Func<long, bool> AccountHasCharacter;
    /// <summary>GetGameRule()->FUN_140a6a0d0() (storeslot.cpp:441): whether account-wide skin sharing is enabled.</summary>
    public Func<bool> SkinShareAllowed = () => false;
    /// <summary>FUN_140d2cfc0 (storeslot.cpp:287): Shift+click on a store slot links the item into chat.</summary>
    public Action<Item> LinkItem;
    /// <summary>An item's material sound (CEffectService::FUN_1411a5110 "ms2sound/sound/item", CItemData::GetMaterialSoundName).</summary>
    public Action<Item> ItemSound;
    /// <summary>HandleDestroyStoreItemButton's sound (uimessagebox.cpp:1406): default UI material sound.</summary>
    public Action DestroySound;
    /// <summary>PlaySystemSound for warning sounds (s_strSystemNoticeErrorWarningBag, storeslot.cpp:269 / invenslot.cpp:1182).</summary>
    public Action<string> WarningSound;
    /// <summary>PCBase::IsDead of the local player (storeslot.cpp:427).</summary>
    public Func<bool> LocalPlayerDead = () => false;
    /// <summary>The bag the withdraw lands in (g_143ab2a90's tabs); null without a live inventory.</summary>
    public Func<InventoryView> InventoryBag = () => null;
    /// <summary>CStringTable::GetInventoryTabName.</summary>
    public Func<int, string> TabName = _ => "";

    /// <summary>StoreSlot::vfunc_15 (@0x141809280, storeslot.cpp:284-290): Shift+click on a store slot links the item into
    /// chat (FUN_140d2cfc0) and pushes the slot again (DragSlot::vfunc_15).</summary>
    bool SlotShiftClick(object[] args)
    {
        if (args.Length < 1 || args[0] == null || args[0] is Undefined) return true;
        string name = Rt.ToString(args[0]);
        if (!ParseSlot(name, out int slot)) { Button?.Invoke("notifySlotShiftClick"); return true; }
        if (Book?.Slot(slot) is { } rec && Model != null && InventoryController.ToItem(rec, Model.Tables.Items) is { } item)
            LinkItem?.Invoke(item);
        RefreshSlot(name);
        return true;
    }

    /// <summary>
    /// StoreSlot::vfunc_26 (@0x141809ea0, storeslot.cpp:414-496): transfer-binding and deleted-character checks before
    /// withdrawing or dragging a stored item. Returns true when a binding error/confirm box handled the slot (caller stops
    /// without sending Withdraw). When the bound owner character is no longer in the account (DAT_143ab2a30), opens box 0x1a
    /// tagged "destroy_store_item" (must-check checkbox 0x9d1) whose confirmed yes sends RequestItemStorage mode 10.
    /// </summary>
    public bool CheckTransferBinding(EquipItem rec)
    {
        if (rec == null || Model == null) return false;
        if (Guide.GuideManager.Current?.IsRestricted(Guide.GuideLimit.ItemDrop) == true)
        { NoticeText?.Invoke(Model.Tables.Common(0x88a) ?? ""); return false; }   // :419-423
        if (!Model.HasLocalPlayer) return false;
        if (LocalPlayerDead())
        { ShowBox(Model.Tables.Common(0x42) ?? "", 0); return false; }           // :427-431
        var item = InventoryController.ToItem(rec, Model.Tables.Items);
        if (item == null) return false;

        string msg = DeletedOwnerText(rec, item, out int refusal);
        if (refusal > 0) ShowBox(Model.Tables.Common(refusal) ?? "", 0);
        if (refusal >= 0) return true;

        if (msg.Length > 0)
        {
            var box = MessageBoxQueue.Create(0x1a, msg, null, DestroyStoreItemBox);
            box.ItemUid = rec.Uid;
            box.SetItemEntry(item, new ItemTooltip(Model, 0).Name(item), 1, rec.Amount, -1, -1, 1, Model.Tables.Items.TextColor);
            box.SetButtonPreset(1);
            box.MustCheck = true;
            box.SetCheckbox0(Model.Tables.Common(0x9d1) ?? "", false);
            ShowData(box);
            return true;
        }
        return false;
    }

    /// <summary>The destroy question's text (:434-482) for an item bound to a character the account no longer has, "" for every other
    /// item. <paramref name="refusal"/>: the Common id of the box that refuses the item, 0 = refused without a box, -1 = not refused.</summary>
    string DeletedOwnerText(EquipItem rec, Item item, out int refusal)
    {
        refusal = -1;
        long self = SelfId();
        Func<long, bool> hasChar = AccountHasCharacter ?? (static _ => true);

        // FUN_1406344b0: transfer binding (kind 1), then socket gem binding (kind 2)
        int bindKind = 0; long ownerId = 0; string ownerName = "";
        if (!ItemBinding.UsableBy(rec, item.Data, self, out int kind, out long owner, out string name)) (bindKind, ownerId, ownerName) = (kind, owner, name);

        if (bindKind != 0)
        {
            bool allow = SkinShareAllowed() && item.Data.HasSkinType;             // :441
            if (allow && ItemBinding.HasAnyGem(rec)) { refusal = 0xed; return ""; }   // :443-447
            if (!allow)
            {
                if (ownerId <= 0) { refusal = 0; return ""; }
                if (hasChar(ownerId))
                {
                    refusal = bindKind == 1 ? 0xfc : bindKind == 2 ? 0xdc : 0;    // :457, :459
                    return "";
                }
                if (bindKind is 1 or 2)
                {
                    string text = ClientFormat.Format(Model.Tables.Common(bindKind == 1 ? 0xda : 0xdd) ?? "", Model.ShownName(ownerName));
                    if (text.Length != 0) return text;
                }
            }
        }

        // Move-disable character binding (FUN_14052a480 / FUN_14052a4f0, :477-482)
        if (rec.BindingId != 0 && rec.BindingId != self && !hasChar(rec.BindingId))
            return ClientFormat.Format(Model.Tables.Common("s_item_err_cannot_drop_if_moveDisable") ?? "", Model.ShownName(rec.BindingName));
        return "";
    }

    /// <summary>The items whose delete request went out and is not answered yet.</summary>
    readonly HashSet<long> destroying = new();

    /// <summary>HandleDestroyStoreItemButton (@0x1419fbd40, uimessagebox.cpp:1382): deletes the stored item (RequestItemStorage
    /// mode 10) and plays the default UI material sound. The client sends for whatever uid the box holds; here nothing is sent
    /// (and nothing sounds) when the window the question came from is gone, the item left the store or is no longer a deleted
    /// character's, or its delete is already on the way.</summary>
    public bool ConfirmDestroyStoreItem(long uid)
    {
        if (Sender == null || Model == null || closing || IsClosed || Host?.Entity == null) return false;
        if (Book?.Find(uid) is not { } rec || InventoryController.ToItem(rec, Model.Tables.Items) is not { } item) return false;
        if (DeletedOwnerText(rec, item, out _).Length == 0 || destroying.Contains(uid) || !Sender.Delete(uid)) return false;
        destroying.Add(uid);
        DestroySound?.Invoke();
        return true;
    }

    void OnItemRemoved(EquipItem e) { destroying.Remove(e.Uid); OnItemChanged(e); }

    /// <summary>The server's error names no item: every open delete may be asked again.</summary>
    void OnStoreError(int code) => destroying.Clear();

    /// <summary>
    /// NotifyDragSlot::SlotUse (notifydragslot.cpp:33) on a store slot: args = slot name, button. The double click (0) runs
    /// vfunc_13 (unless Shift); the right click (1) runs MS2DragSlot::vfunc_16 (@0x140a7bbd0, ms2dragslot.cpp:46-56; StoreSlot
    /// calls SetEnabled(true) at storeslot.cpp:162) when action 0x49406 is held, else vfunc_14 (<see cref="WithdrawSlot"/>).
    /// </summary>
    void SlotUse(object[] args)
    {
        if (args.Length < 1 || args[0] == null) return;
        int button = args.Length == 1 ? 0 : InventoryController.ArgInt(args[1]);
        if (!ParseSlot(Rt.ToString(args[0]), out int slot)) return;
        if (button == 0 && ShiftHeld()) return;
        if (button == 1 && ActionKeyDown(0x49406))
        {
            if (PreviewItem != null && Book?.Slot(slot) is { } rec && Model != null
                && InventoryController.ToItem(rec, Model.Tables.Items) is { } pv && IsPreviewHudOn())
                PreviewItem(pv);
            return;
        }
        if (button == 0 || button == 1) WithdrawSlot(slot);
    }

    /// <summary>
    /// StoreSlot::vfunc_14 (storeslot.cpp:244, @0x141808d90): vfunc_26 transfer-binding check first; then CItem::FUN_14052a580
    /// (bound to another character: box 0xff); with the inventory window open, its tab's slot for one (the whole stack with
    /// Shift) by FUN_140a612b0 (-1: notice 0x44 with the tab name + warningBag sound); a stack that asks no count or Shift sends
    /// the withdraw of the whole stack. A stack that asks a count opens the count box (ShowUseStoreCountInput).
    /// </summary>
    public bool WithdrawSlot(int bankSlot)
    {
        var rec = Book?.Slot(bankSlot);
        if (rec == null || Sender == null || Model == null) return false;
        if (CheckTransferBinding(rec)) return true;
        if (SurvivalRefused(rec.Id)) return false;
        if (!StorageSender.BindingAllows(rec, SelfId()))
        {
            ShowBox(Model.Tables.Common(0xff) ?? "", 0);
            return false;
        }
        if (OpenInventory() == null || InventoryBag() is not { } bag) return true;
        int tab = bag.TabOfItem(rec.Id);
        bool all = ShiftHeld();
        int slot = bag.SlotForIncoming(tab, rec, all ? rec.Amount : 1);
        if (slot == -1)
        {
            NoticeText?.Invoke(ClientFormat.Format(Model.Tables.Common(0x44), TabName(tab)));
            WarningSound?.Invoke(InventoryController.BagWarningSound);
            return false;
        }
        var item = InventoryController.ToItem(rec, Model.Tables.Items);
        if (item != null && ItemTradeRules.AsksCount(item, Now()) && !all)
            ShowUseStoreCountInput(rec.Uid, rec.Amount, (int)item.Data.SlotMax, true, bankSlot);   // m_nIndex (storeslot.cpp:277)
        else if (Sender.Withdraw(rec.Uid, slot, rec.Amount)) PlaySound(rec);              // FUN_140de31f0 with the item's data (storeslot.cpp:273)
        return true;
    }

    public const string UseStoreInBox = "usestorein", UseStoreOutBox = "usestoreout",
        SwapStoreInBox = "swapstorein", SwapStoreOutBox = "swapstoreout-",
        DestroyStoreItemBox = "destroy_store_item";

    /// <summary>ShowSwapStoreCountInput (@0x1414045d0, invenslot.cpp:398), the deposit side: the box of ShowUseStoreCountInput
    /// with the tag swapstorein, carrying the bag item's uid and the store slot dropped on.</summary>
    public void ShowSwapStoreInCountInput(long uid, int count, int max, int slot)
    {
        var box = MessageBoxQueue.Create(5, Model.Tables.Common(0x2ab), null, SwapStoreInBox);
        box.ItemUid = uid;
        box.InventorySlot = slot;
        box.SetInput(1, count.ToString(System.Globalization.CultureInfo.InvariantCulture), InventoryController.DigitCount(max), 0, 0);
        ShowData(box);
    }

    /// <summary>ShowSwapStoreCountInput (@0x1414045d0, invenslot.cpp:398), the withdraw side (bTake != 0): box type 5, common
    /// string 0x2ac, tag "swapstoreout-", carrying the stored item's uid and the target inventory slot dropped on.</summary>
    public void ShowSwapStoreOutCountInput(long uid, int count, int max, int targetInvenSlot)
    {
        var box = MessageBoxQueue.Create(5, Model.Tables.Common(0x2ac), null, SwapStoreOutBox);
        box.ItemUid = uid;
        box.InventorySlot = targetInvenSlot;
        box.SetInput(1, count.ToString(System.Globalization.CultureInfo.InvariantCulture), InventoryController.DigitCount(max), 0, 0);
        ShowData(box);
    }

    /// <summary>HandleSwapStoreInButton's yes (@0x1419fe590): the count checked against the bag item (FUN_141a002b0), then
    /// FUN_140de2dc0(uid, the box's slot, count): the deposit request (its score / summoned-pet refusals are StorageSender.Deposit's).</summary>
    public void SwapStoreIn(long uid, int slot, int count)
    {
        if (Sender == null || Model == null) return;
        if (uid != 0 && !CountValid(InventoryBag?.Invoke()?.FindByUid(uid), count)) return;
        Sender.Deposit(uid, slot, count);
    }

    /// <summary>HandleSwapStoreOutButton's yes (@0x1419fe690, uimessagebox.cpp:1990): validates the count against the stored
    /// item (FUN_141a00250), then sends Withdraw(uid, targetInvenSlot, count) (FUN_140de31f0).</summary>
    public void SwapStoreOut(long uid, int targetInvenSlot, int count)
    {
        if (Sender == null || Model == null) return;
        if (uid != 0 && !CountValid(Book?.Find(uid), count)) return;
        Sender.Withdraw(uid, targetInvenSlot, count);
    }

    /// <summary>IStoreSlotOwner: the stored item at a StoreDialog slot name, null for empty or unknown.</summary>
    public EquipItem StoreSlotItem(string name) => ParseSlot(name, out int slot) ? Book?.Slot(slot) : null;

    /// <summary>IStoreSlotOwner: withdraw (or open swapstoreout- count box) when a store slot is dropped onto inventory slot
    /// <paramref name="targetInvenSlot"/> (InvenSlot::vfunc_18 @0x141407c80, invenslot.cpp:1170-1202).</summary>
    public bool DropToInventory(string source, int targetInvenSlot, InventoryView bag, Action<Item> itemSound)
    {
        var rec = StoreSlotItem(source);
        if (rec == null || Sender == null || Model == null || bag == null) { RefreshSlot(source); return false; }
        if (CheckTransferBinding(rec)) return true;                                  // :1174
        int tab = bag.TabOfItem(rec.Id);
        int free = bag.SlotForIncoming(tab, rec, rec.Amount);                        // :1177
        if (free == -1)
        {
            NoticeText?.Invoke(ClientFormat.Format(Model.Tables.Common(0x44), TabName(tab)));
            WarningSound?.Invoke(InventoryController.BagWarningSound);
            RefreshSlot(source);
            return false;
        }
        if (SurvivalRefused(rec.Id)) return false;
        if (!StorageSender.BindingAllows(rec, SelfId()))                             // :1187
        {
            ShowBox(Model.Tables.Common(0xff) ?? "", 0);
            return false;
        }
        var item = InventoryController.ToItem(rec, Model.Tables.Items);
        if (item != null && ItemTradeRules.AsksCount(item, Now()))                   // :1192-1199
            ShowSwapStoreOutCountInput(rec.Uid, rec.Amount, (int)item.Data.SlotMax, targetInvenSlot);
        else if (!Sender.Withdraw(rec.Uid, targetInvenSlot, rec.Amount)) item = null;   // refused: silent
        if (item != null) itemSound?.Invoke(item);                                   // PlayItemSoundByUid :1201
        RefreshSlot(source);
        return true;
    }

    /// <summary>ShowUseStoreCountInput (@0x1414043e0, invenslot.cpp:379): a count box (type 5; Common 0x2ac out / 0x2ab in;
    /// tag usestoreout / usestorein) with the item uid and the slot; the input (mode 1) starts at the count and takes as many
    /// digits as the slot max has (FUN_1412773a0).</summary>
    public void ShowUseStoreCountInput(long uid, int count, int max, bool take, int slot)
    {
        var box = MessageBoxQueue.Create(5, Model.Tables.Common(take ? 0x2ac : 0x2ab), null, take ? UseStoreOutBox : UseStoreInBox);
        box.ItemUid = uid;
        box.InventorySlot = slot;
        box.SetInput(1, count.ToString(System.Globalization.CultureInfo.InvariantCulture), InventoryController.DigitCount(max), 0, 0);
        ShowData(box);
    }

    /// <summary>IsItemCountValid (@0x141a00180, uimessagebox.cpp:2390): a count of 0 or less or above the stack shows the
    /// notice Common 0xee (1, have). A uid of 0 or no such item passes (FUN_141a00250 / FUN_141a002b0).</summary>
    bool CountValid(EquipItem have, int count)
    {
        if (have == null || count > 0 && count <= have.Amount) return true;
        NoticeText?.Invoke(ClientFormat.Format(Model.Tables.Common(0xee), 1, have.Amount));
        return false;
    }

    /// <summary>HandleUseStoreInButton's yes (@0x1419fe240): the count checked against the bag item (FUN_141a002b0), then
    /// FUN_140de2dc0(uid, slot 0, count): the deposit request (its score / summoned-pet refusals are StorageSender.Deposit's).</summary>
    public void UseStoreIn(long uid, int count)
    {
        if (Sender == null || Model == null) return;
        if (uid != 0 && !CountValid(InventoryBag?.Invoke()?.FindByUid(uid), count)) return;
        Sender.Deposit(uid, 0, count);
    }

    /// <summary>HandleUseStoreOutButton's yes (@0x1419fe310): the count checked against the bank item (FUN_141a00250); the
    /// item gone: nothing; the slot is FUN_140a612b0(tab, item, count), -1 the notice 0x44 with the tab name; then
    /// FUN_140de31f0 (the binding rule, then Withdraw(uid, slot, count)).</summary>
    public void UseStoreOut(long uid, int count)
    {
        if (Sender == null || Model == null || Book == null) return;
        var rec = Book.Find(uid);
        if (uid != 0 && !CountValid(rec, count)) return;
        if (rec == null || InventoryBag?.Invoke() is not { } bag) return;
        int tab = bag.TabOfItem(rec.Id);
        int slot = bag.SlotForIncoming(tab, rec, count);
        if (slot == -1) { NoticeText?.Invoke(ClientFormat.Format(Model.Tables.Common(0x44), TabName(tab))); return; }
        Sender.Withdraw(uid, slot, count);          // FUN_140de31f0 returns silently on a binding mismatch (store.cpp:633): CanMove refuses
    }

    // ---- the meso and expand buttons ---------------------------------------------------------------------------------

    /// <summary>onClickDeposit / onClickWithDraw (vfunc_28 :675): with FUN_141b11490 true (store id 0, the player alive) an
    /// input box (type 7; Common 0x2a9 / 0x2aa; tag "deposit" / "withdraw") of as many characters as the grouped maximum
    /// has; its answer is <see cref="OnMesoAnswer"/>. Refused: the notice Common 0x42.</summary>
    void AskMesos(bool deposit)
    {
        if (Sender == null || Model == null) return;
        if (!Sender.CanStartMeso()) { Sender.Notify?.Invoke(new StorageErrorText(StorageErrorKind.Notice, 0x42, null)); return; }   // FUN_141275260(0x42, 1, 1)
        var box = MessageBoxQueue.Create(7, Model.Tables.Common(deposit ? 0x2a9 : 0x2aa), null, deposit ? "deposit" : "withdraw");
        long max = deposit ? Sender.DepositMax() : Sender.WithdrawMax();
        box.SetInput(1, "", Group(max).Length, 0, 0);
        box.Callback = (button, b) => OnMesoAnswer(button, b.ClickedTag);
        ShowData(box);
    }

    /// <summary>UIStoreDialog::OnMessage (@0x141b0f7c0) for a message box answered yes: the tag "cmd,amount"; an empty
    /// amount does nothing; deposit / withdraw call DepositMesos / WithdrawMesos (_wtoi64: garbage is 0). True closes
    /// the box, false keeps it (the refused amount's notice is shown).</summary>
    public bool OnMesoAnswer(int button, string tag)
    {
        if (button != 0 || Sender == null) return true;
        var parts = (tag ?? "").Split(',', 2);
        if (parts.Length < 2 || parts[1].Length == 0) return true;
        long amount = Atoi64(parts[1]);
        return parts[0] switch
        {
            "deposit" => Sender.DepositMesos(amount),
            "withdraw" => Sender.WithdrawMesos(amount),
            _ => true,
        };
    }

    /// <summary>_wtoi64: leading blanks, a sign and digits; anything else ends it (0 when none).</summary>
    static long Atoi64(string s)
    {
        int i = 0;
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        bool neg = false;
        if (i < s.Length && (s[i] == '-' || s[i] == '+')) neg = s[i++] == '-';
        long v = 0;
        for (; i < s.Length && s[i] >= '0' && s[i] <= '9'; i++) v = unchecked(v * 10 + (s[i] - '0'));
        return neg ? -v : v;
    }

    /// <summary>Slots added per bank safe expansion (UIStoreDialog::vfunc_28 @0x141b0fa40, uistatuseventlistener.cpp:720:
    /// literal 6 passed as the second format argument to Common 0x2a8).</summary>
    public const int ExpandSlotStep = 6;

    /// <summary>onClickExpandSlot (vfunc_28 :716): below the maximum a confirm box (Common 0x2a8 with the price and
    /// <see cref="ExpandSlotStep"/>) whose yes is ExpandSlots; at it the box of Common 0x2b0 with the current maximum.</summary>
    void AskExpand()
    {
        if (Book == null || Sender == null || Model == null) return;
        if (!Book.WithinCapacity)
        {
            var box = MessageBoxQueue.CreateWithCallback(
                Ms2.Quest.ClientFormat.Format(Model.Tables.Common(0x2a8), Group(ExpandPrice()), ExpandSlotStep), 1,
                (button, _) => { if (button == 0) Sender.ExpandSlots(); return true; });
            ShowData(box);
        }
        else ShowBox(Ms2.Quest.ClientFormat.Format(Model.Tables.Common(0x2b0), Book.CurrentCapacity ?? 0), 0);
    }

    // ---- the search --------------------------------------------------------------------------------------------------

    /// <summary>Whether this window has the bank's item search: UIStoreDialog's own (m_1a8); UIObjectStoreDialog has none.</summary>
    protected virtual bool SearchesItems => true;

    /// <summary>m_1a8: the search field, the movie's m_inputSearch or the window drawn natively (which calls
    /// <see cref="OnSearchTextChanged"/> itself).</summary>
    public IItemSearchField SearchField => Native != null ? Native : movieSearch;
    MovieSearchField movieSearch;

    /// <summary>UpdateSearchCandidates (@0x141b10bc0, uistatuseventlistener.cpp:946): the stored items' matching names are the
    /// field's candidates.</summary>
    public void OnSearchTextChanged()
    {
        if (closing || Host?.Entity == null) return;
        ItemSearch.ShowCandidates(SearchField, FindMatchingItemNames);
    }

    /// <summary>FUN_141b11a10: the names of all stored items whose text form holds the search, each once.</summary>
    public List<string> FindMatchingItemNames(string form)
    {
        return Book == null || Model == null ? new List<string>() : nameForms.Matching(form, HeldNames());
    }

    IEnumerable<string> HeldNames()
    {
        foreach (var e in Book.All)
            if (NameOf(e) is { } name) yield return name;
    }

    readonly ItemNameForms nameForms = new();

    string NameOf(EquipItem e) => InventoryController.ToItem(e, Model.Tables.Items) is { } item ? ItemTooltip.FormatName(Model.Tables, item) : null;

    /// <summary>
    /// vfunc_13 (@0x141b10290, uistatuseventlistener.cpp:774-808), Enter (DIK 0x1c) while this dialog is the top one: with the
    /// field focused the search runs; the key is taken either way, unlike the bag's.
    /// </summary>
    public bool EnterKey()
    {
        if (!SearchesItems || closing || Host?.Entity == null || Model == null || Model.TopLayer != Host.Id) return false;
        if (SearchField != null) ItemSearch.Enter(SearchField, Search);
        return true;
    }

    /// <summary>FUN_141b10ed0 (:985), the search button's and Enter's: an empty text as it is, else its text form.</summary>
    public void Search(string text) => ScrollToItem(string.IsNullOrEmpty(text) ? "" : JamoSearchText.Of(text));

    /// <summary>
    /// ScrollToItem: m_1a0 = the text form; the bag's FindSlotIndexByItemName; found, Invoke("moveScroll", index); not found,
    /// the field emptied and the box of no such item (<see cref="ItemSearch.ShowNoItem"/>).
    /// </summary>
    public void ScrollToItem(string form)
    {
        string before = searchText;
        searchText = form ?? "";
        if (Host?.Entity == null) return;
        int index = FindSlotIndexByItemName(searchText, before);
        if (index > -1)
        {
            if (Native != null) Native.ShowFound(index);
            else Host.Invoke("moveScroll", index);
        }
        else ItemSearch.ShowNoItem(Host, SearchField, ShowData);
    }

    /// <summary>StoreSlotBag's search (@0x14180b3e0): the client sets updateIconSearchOn on every held item's slot, nothing else of
    /// it. Here a push builds the whole slot, so only the slots whose mark is another one than <paramref name="before"/>, the
    /// last search, gave them are pushed. The lowest slot whose item has the name is returned (-1 for none, and for an empty
    /// search).</summary>
    public int FindSlotIndexByItemName(string form, string before = "")
    {
        int found = -1;
        if (Book == null || Model == null) return found;
        for (int i = 0; i < Book.SlotCount; i++)
        {
            if (Book.Slot(i) is not { } e) continue;
            string name = NameOf(e);
            bool marked = nameForms.Matches(name, form);
            if (marked != nameForms.Matches(name, before)) PushSlot(SlotOf(i));
            if (found < 0 && marked) found = i;
        }
        return found;
    }

    // ---- the slots (StoreSlot) ---------------------------------------------------------------------------------------

    /// <summary>The status listener: Level (vfunc_oa0_9 @0x141b10780, uistatuseventlistener.cpp:846) and Job (vfunc_oa0_7
    /// @0x141b107e0, :858) re-push every slot of the StoreSlotBag (DragSlotBag::FUN_1422cca90), so the lock / disable marks
    /// follow the new level or job. The object store does the same on its bag (uiobjectstoredialog.cpp:232/242).</summary>
    public override void OnStatus(StatusEvent e)
    {
        if (e is not (StatusEvent.Level or StatusEvent.Job) || closing || Host?.Entity == null || Book == null) return;
        for (int i = 0; i < Book.Capacity; i++) PushSlot(SlotOf(i));
    }

    /// <summary>StoreSlot's UIQuestEventListener slots 1, 2 and 5 (vfunc_o178_1/2/5 @0x14180ad50-adb0, storeslot.cpp:556-571) call
    /// FUN_14180ade0 (:575): a slot whose item a quest uses is refreshed (vfunc_10), so its quest mark follows the quest state.</summary>
    public void OnQuestChanged()
    {
        if (closing || Host?.Entity == null || Book == null || Model == null) return;
        for (int i = 0; i < Book.Capacity; i++)
            if (Book.Slot(i) is { } e && Model.MayBeUsedByQuest(e.Id) && Model.IsItemUsedByQuest(InventoryController.ToItem(e, Model.Tables.Items))) PushSlot(SlotOf(i));
    }

    public override IEnumerable<string> GetBagSlotBindings(string bag)
    {
        if (bag != BagId || Book == null) return Array.Empty<string>();
        return Enumerable.Range(0, Book.Capacity).Select(SlotOf);
    }

    /// <summary>StoreSlot::vfunc_8 @0x14180ab10: none without an item; ASSlot(2) built with flags 0x1c01f and the bool
    /// updateIconSearchOn (<see cref="ItemNameForms.Matches"/>).</summary>
    public override object GetBinding(string name)
    {
        if (!ParseSlot(name, out int i)) return base.GetBinding(name);
        var slot = new List<(string, object)>();
        return BuildSlotMembers(i, slot) ? Host.Obj(slot.ToArray()) : null;
    }

    /// <summary>A slot's members as <see cref="GetBinding"/> hands them out; false without an item.</summary>
    public bool BuildSlotMembers(int i, List<(string, object)> slot)
    {
        var e = Book?.Slot(i);
        if (e == null || Model == null) return false;
        var item = InventoryController.ToItem(e, Model.Tables.Items);
        if (!ItemSlot.Build(slot, item, Model.HasLocalPlayer, SlotFlags, Model, Model.ItemSlotSources)) return false;
        slot.Add(("updateIconSearchOn", searchText.Length > 0 && nameForms.Matches(ItemTooltip.FormatName(Model.Tables, item), searchText)));
        return true;
    }

    /// <summary>StoreSlot::vfunc_0 @0x14180a970: ASTooltip(the local player, 0x80, 2); enablePuton Common 0x754; the preview.</summary>
    public override IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (!ParseSlot(name, out int i)) return base.GetSlotTooltip(name);
        var e = Book?.Slot(i);
        var tip = new ItemTooltip(Model, 0x80) { Localize = k => Host.Player.Translate?.Invoke(k) ?? k };
        if (e == null) return new AsTooltip();
        var item = InventoryController.ToItem(e, Model.Tables.Items);
        if (!tip.Fill(item)) return new AsTooltip();
        tip.SetEnablePuton(Model.Tables.Common(0x754));
        tip.SetEnablePreview(item);
        return tip.Data;
    }

    // ---- IDragSlotOwner ----------------------------------------------------------------------------------------------

    public bool IsDragSlot(string name) => ParseSlot(name, out _);

    public void RefreshSlot(string name)
    {
        if (ParseSlot(name, out _)) Push(name);
    }

    /// <summary>StoreSlot::vfunc_20 (@0x141809ba0, storeslot.cpp:391): the stored item's material sound.</summary>
    public void SlotDragStarted(string name) => PlaySound(StoreSlotItem(name));

    /// <summary>StoreSlot::vfunc_21 (@0x141809d10, storeslot.cpp:402): the sound again while the store still has the item, then
    /// vfunc_10.</summary>
    public void SlotDragDone(string name)
    {
        PlaySound(StoreSlotItem(name));
        RefreshSlot(name);
    }

    void PlaySound(EquipItem rec)
    {
        if (rec != null && ItemSound != null && Model != null && InventoryController.ToItem(rec, Model.Tables.Items) is { } item) ItemSound(item);
    }

    /// <summary>
    /// StoreSlot::vfunc_18 (storeslot.cpp:314). An inventory slot dropped: its item (gone from the bag: the source is
    /// pushed again); a held stack in this slot with a max stack of 1 needs room (AvailableSlot -1: notice 0xf2); an item
    /// the bank refuses: notice 0xf1; a stack the client asks a count of opens the swapstorein count box with the slot dropped on; else the deposit
    /// (the store slot when this one is empty, 0 when it holds an item), without a sound (FUN_140de2dc0 with no item data). A
    /// store slot dropped: onto itself nothing, else the move (mode 2) and the item's sound. The source is pushed again either way: nothing moves until the server answers.
    /// </summary>
    public void SlotDroppedOn(string name, string source, IDragSlotOwner sourceOwner)
    {
        if (ParseSlot(name, out int to) && Sender != null && Book != null)
        {
            if (sourceOwner is IInvenSlotOwner inv && inv.InvenSlotUid(source) is long uid)
            {
                var item = inv.FindItem(uid);
                if (item?.Record != null)
                {
                    int slot = to;
                    bool refused = false;
                    if (Book.Slot(to) != null)
                    {
                        slot = 0;
                        if (item.Data.SlotMax == 1 && Book.AvailableSlot(item.Record, (int)item.Count) == -1)
                        {
                            NoticeText?.Invoke(Model.Tables.Common(0xf2));
                            refused = true;
                        }
                    }
                    if (!refused && !Book.IsStorable(item.Record.Id))
                    {
                        NoticeText?.Invoke(Model.Tables.Common(0xf1));
                        refused = true;
                    }
                    if (!refused && SurvivalRefused(item.Record.Id)) refused = true;   // storeslot.cpp:348
                    if (!refused && !ItemTradeRules.AsksCount(item, Now())) Sender.Deposit(item.Uid, slot, (int)item.Count);
                    else if (!refused) ShowSwapStoreInCountInput(item.Uid, (int)item.Count, (int)item.Data.SlotMax, to);
                }
            }
            else if (sourceOwner == this && ParseSlot(source, out int from) && Sender.MoveSlot(from, to)) PlaySound(Book.Slot(from));   // :368-375
        }
        sourceOwner?.RefreshSlot(source);
    }

    /// <summary>
    /// InvenSlot::vfunc_14 case 3 (invenslot.cpp:923), the right-click with this window at the head of the dialogs: the
    /// target slot is AvailableSlot(item, 1, or the whole stack with Shift); -1: notice 0xf2; an item the bank refuses:
    /// notice 0xf1; a stack that asks a count without Shift opens the count box (ShowUseStoreCountInput, with the bag slot); else the whole
    /// stack is deposited.
    /// </summary>
    public void DepositFromInventory(Item item)
    {
        if (item?.Record == null || Sender == null || Book == null || Model == null) return;
        bool all = ShiftHeld();
        int slot = Book.AvailableSlot(item.Record, all ? (int)item.Count : 1);
        if (slot == -1) { NoticeText?.Invoke(Model.Tables.Common(0xf2)); return; }
        if (!Book.IsStorable(item.Record.Id)) { NoticeText?.Invoke(Model.Tables.Common(0xf1)); return; }
        if (SurvivalRefused(item.Record.Id)) return;
        if (!ItemTradeRules.AsksCount(item, Now()) || all)
        {
            if (Sender.Deposit(item.Uid, slot, (int)item.Count)) ItemSound?.Invoke(item);   // FUN_140de2dc0 with the item's data (invenslot.cpp:945)
        }
        else ShowUseStoreCountInput(item.Uid, (int)item.Count, (int)item.Data.SlotMax, false, item.Record.InventorySlot);
    }

    /// <summary>CStore::Allowed (bank, type 0), for the inventory's use mode.</summary>
    public bool Storable(Item item) => Book?.IsStorable(item.Data.Id) ?? true;

    /// <summary>As3View.AnyMouseOverUi: a drag that ends over any window is not a drop on the world.</summary>
    public Func<bool> CursorOverUi = () => true;

    /// <summary>
    /// StoreSlot::vfunc_17 (@0x141809310, storeslot.cpp:293-311), a stored item dropped on the world: the binding check, whose box
    /// for an item of a deleted character asks to destroy it (<see cref="CheckTransferBinding"/>; only its checked yes sends);
    /// an item bound to another character: box 0xff; else the slot again. Nothing is sent here.
    /// </summary>
    public void SlotDropUnresolved(string name)
    {
        if (!CursorOverUi() && Model != null && StoreSlotItem(name) is { } rec
            && !CheckTransferBinding(rec) && !StorageSender.BindingAllows(rec, SelfId()))
        {
            ShowBox(Model.Tables.Common(0xff) ?? "", 0);
            return;
        }
        RefreshSlot(name);
    }

    /// <summary>
    /// Routes a <see cref="StorageErrorText"/> from CStore::OnError (@0x140de4360, store.cpp:876-923) and the matching
    /// request checks to notice, box, or CUIService::FUN_141add1f0 (<see cref="SmartPushNotices.ShowLackMeratAsk"/> for code 0xf).
    /// </summary>
    public static void DispatchError(StorageErrorText t, Func<int, string> common,
        Action<string, bool> showNotice, Action<string> showBox, Action showLackMeratAsk)
    {
        if (t.Kind == StorageErrorKind.Service)
        {
            showLackMeratAsk?.Invoke();
            return;
        }
        string text = common?.Invoke(t.StringId) ?? "";
        switch (t.Kind)
        {
            case StorageErrorKind.Notice:
                if (t.Number is long n0)
                    // DepositMesos / WithdrawMesos (uistatuseventlistener.cpp:1036, :1045) group the amounts (FUN_1409404f0, FUN_140763e10)
                    text = t.StringId switch
                    {
                        0xee => ClientFormat.Format(text, 1, Group(n0)),
                        0x2b3 => ClientFormat.Format(text, Group(n0)),
                        _ => ClientFormat.Format(text, n0),
                    };
                // CStore::OnError (@0x140de4360, store.cpp:885): case 0xc (0xf1) passes bLog = 0; store.cpp:888-920 pass (1, 1)
                showNotice?.Invoke(text, t.StringId != 0xf1);
                break;
            case StorageErrorKind.Box:
                showBox?.Invoke(text);
                break;
            case StorageErrorKind.BoxWithNumber:
                showBox?.Invoke(ClientFormat.Format(text, t.Number ?? 0));
                break;
        }
    }
}
