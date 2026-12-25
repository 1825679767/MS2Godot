using System.Globalization;
using Ms2.Avm2;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The trade window, UITradeDialogEx (client/ms2/uitradedialogex.cpp, UI id 0x4e83, movie UITradeDialogEx), with its two
/// slot bags of TradeSlots (trademanagerex_2.cpp): "TradeDialogEx_my" (mine) and "TradeDialogEx_target", 5 slots each,
/// named "%s.%d". The trade state lives in <see cref="TradeBook"/> (CTradeManagerEx); this controller is what the manager
/// calls through <see cref="ITradeDialog"/>.
/// </summary>
/// <summary>A trade slot (TradeSlot) as the source of a drop on a bag slot.</summary>
public interface ITradeSlotOwner
{
    /// <summary>InvenSlot::vfunc_18's trade slot branch; false when the name is not a trade slot.</summary>
    bool TradeSlotDroppedOnBag(string source);
}

public sealed class TradeDialogController : UiController, ITradeDialog, IDragSlotOwner, ITradeSlotOwner
{
    public override string Movie => "uitradedialogex";
    protected override bool TweenEnabled => true;   // UITradeDialogEx ctor: SetTweenEnabled(1) (uitradedialogex.cpp:124)
    protected override string EntityMethod => "initData";
    /// <summary>The own pc's move and skill keys (UIObject::vfunc_47, FUN_141901420, uitradedialogex.cpp:163 and :240): OnLoadInit takes them with the
    /// dialog's UI id as the layer, the close (vfunc_67) and the unload give them back.</summary>
    readonly KeyLayerHold keys = new(KeyLayerHold.MoveAndSkill, UiId);
    protected override KeyLayerHold KeyHold => keys;

    public bool KeysHeld => keys.Held;

    public TradeDialogController() { Unloaded += keys.Give; }

    /// <summary>GetTypeName @0x141b271d0.</summary>
    public override string TypeName => "TradeDialogEx";

    public const int UiId = TradeBook.DialogId;

    /// <summary>UIDialog m_164 = 1: registers in s_openDialogs.</summary>

    public override int ListedType => UiId;
    public const int SlotCount = 5;
    /// <summary>The ctor's bag ids: GetTypeName + "_my" / "_target".</summary>
    public const string MyBag = "TradeDialogEx_my", TargetBag = "TradeDialogEx_target";
    /// <summary>The flags TradeSlot::vfunc_8 (@0x14185e1b0) builds its slot with.</summary>
    public const int SlotFlags = 0x1c81f;

    public TradeBook Book;
    /// <summary>PC::vfunc_77 of the local player: its name.</summary>
    public Func<string> MyName = () => "";
    /// <summary>FUN_141028be0(the local player's id (FUN_141656a80), its picture (FUN_1416612e0), 1, ""): its profile image.</summary>
    public Func<string> MyProfile = () => "";
    /// <summary>FUN_141028be0(id, picture, 1, ""): a character's profile image path.</summary>
    public Func<long, string, string> ProfilePath = (_, _) => "";
    /// <summary>DAT_143ab2898: the mesos the player owns. Unset: the player state's.</summary>
    public Func<long> OwnedMeso;
    /// <summary>CEquipment::GetAbilityRate(0x40) of the local player (the host's; 0 without one).</summary>
    public Func<float> FeeReduceRate = () => 0f;
    /// <summary>PC::IsVip of the local player (the host's; false without one).</summary>
    public Func<bool> IsVip = () => false;
    /// <summary>CInputKeyHandler::IsActionKeyDown(0x49406, 0, 0): the preview key is held (MS2DragSlot::vfunc_19).</summary>
    public Func<int, bool> ActionKeyDown = _ => false;
    /// <summary>ItemPreviewMgr::IsHudOn (ms2dragslot.cpp:53).</summary>
    public Func<bool> IsPreviewHudOn = () => true;
    /// <summary>ItemPreviewMgr::OpenPreview(item, 0) (MS2DragSlot::vfunc_16 @0x140a7bbd0, ms2dragslot.cpp:46-56).</summary>
    public Action<Item> PreviewItem;
    /// <summary>GetKeyState(VK_SHIFT) (NotifyDragSlot::SlotUse: a double click with Shift does nothing).</summary>
    public Func<bool> ShiftHeld = () => false;
    /// <summary>ShowMessageBox(text, type, 0, "").</summary>
    public Action<string, int> ShowBox = (t, type) => MessageBoxQueue.ShowMessageBox(t, type, null, "");
    /// <summary>FUN_140d2cfc0: the item linked into the chat input (shift click on a slot).</summary>
    public Action<Item> LinkItem;
    /// <summary>The inventory window (0x4e2d) when it is open (its vfunc_55 is 0), else null.</summary>
    public Func<UiController> OpenInventory = () => null;
    /// <summary>GetLanguage (@0x1406516a0, localepath.cpp:388): active client language id for GetDigitGroupSize (localepath.cpp:406).</summary>
    public Func<int> Language;

    // ---- the trade summary box (this port's own anti-scam feature, see TradeSummary) -----------------------------------

    /// <summary>The summary box shows before the final confirm (the interface option; on by default). Off: the client's
    /// OnConfirm, SendTradeMode13 at once.</summary>
    public Func<bool> SummaryEnabled = () => true;
    /// <summary>The own bag takes all of these items (<see cref="TradeBagRoom"/>).</summary>
    public Func<IEnumerable<Item>, bool> BagTakes = _ => true;
    /// <summary>Shows the summary box (html text) and answers true for its Yes, false for its No or Esc; returns the box,
    /// which <see cref="DropSummaryBox"/> takes when the offer changes or the trade closes while it is up, or null when the
    /// box did not show (no message box layer, or the layer refused it).</summary>
    public Func<string, Action<bool>, object> AskSummary = (text, answer) =>
    {
        var d = MessageBoxQueue.ShowWithCallback(text, 1, (button, _) => { answer(button == 0); return true; });
        return MessageBoxQueue.Current() == d ? d : null;
    };
    /// <summary>Closes a summary box that <see cref="AskSummary"/> showed, unanswered.</summary>
    public Action<object> DropSummaryBox = box =>
    {
        if (box is not MessageBoxData d) return;
        if (MessageBoxQueue.Current() == d) MessageBoxQueue.Layer?.CloseBox();
        else MessageBoxQueue.Remove(d);
    };

    /// <summary>PlaySystemSound(event, ""): "trade_lock", "trade_unlock".</summary>
    public event Action<string> SystemSound;
    /// <summary>TradeSlot::PlayItemSound: the item's material sound (ms2sound/sound/item).</summary>
    public event Action<Item> ItemSound;
    /// <summary>vfunc_66 with the inventory closed: the "openWindowPos" message to the inventory with this id.</summary>
    public event Action<int> InventoryWindowPos;
    /// <summary>vfunc_67 with the inventory open: UIInventoryDialog::FUN_141999e00 (its m_19c = 7).</summary>
    public event Action InventoryTradeClosed;
    /// <summary>A slot path not ported (MS2DragSlot::vfunc_16, the preview): raised by its callback name.</summary>
    public event Action<string> Button;
    /// <summary>The dialog closed (vfunc_67 done).</summary>
    public event Action Closed;

    readonly Item[] mine = new Item[SlotCount], target = new Item[SlotCount];
    long myMeso;          // m_nMyMeso
    long uidTarget;       // m_uidTarget
    long? mySideMeso;     // the mesos of mode 10 for each side (SetSideMeso), for the summary
    long targetSideMeso;
    TradeSummary.Offer targetAtLock;   // the other side's offer when I first locked in this trade
    object summaryBox;    // the summary box up, null when none
    string targetName = "", targetChar = "";
    object myInput, myInputText, targetInput, myFee, targetFee, myMesoText, targetMesoText;
    bool closing;

    /// <summary>The window drawn by the engine; null: the movie's.</summary>
    public ITradeWindow Native { get; set; }

    public override AsObject FindEntity() => Native != null ? Native.Open(Host) : base.FindEntity();
    public override bool CoversStage => Native is { CoversStage: true };
    /// <summary>Enter ends the typing of my mesos in our own window.</summary>
    public bool EnterKey() => !IsClosed && Native?.EndTyping() == true;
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

    long Owned => OwnedMeso?.Invoke() ?? Pc.Mesos;
    long MaxMeso => Model.Tables.TradeMaxMeso;
    long MinMeso => Model.Tables.TradeMinMeso;
    string CommonKey(string key) => Model.Tables.Common(key) ?? "";
    string F(string key, params object[] args) => ClientFormat.Format(CommonKey(key), args);
    static string Group(long n) => NumberText.Group(n.ToString(CultureInfo.InvariantCulture));

    // ---- ITradeDialog ------------------------------------------------------------------------------------------------

    public string Partner => targetName;

    /// <summary>
    /// vfunc_67 (@0x141b27250): the status listener dropped, SendTradeMode7, the manager reset (FUN_14185d7b0), the open
    /// inventory's FUN_141999e00, the slot bags destroyed, vfunc_47(1), UIDialog's close and the inputs dropped.
    /// </summary>
    public override void Close()
    {
        keys.Give();
        if (closing) return;
        closing = true;
        DropSummary(restoreButtons: false);
        Book?.SendClose();
        Book?.Reset();
        if (OpenInventory() != null) InventoryTradeClosed?.Invoke();
        DestroySlotBags();
        base.Close();
        MineLatched = PartnerLatched = false;
        myInput = myInputText = targetInput = myFee = targetFee = myMesoText = targetMesoText = null;
        Closed?.Invoke();
    }

    /// <summary>SetTradeSlotItem @0x141b27de0: no movie, nothing; the side's slot (nonzero side = mine) takes the item and is
    /// pushed again (vfunc_10).</summary>
    public void SetTradeSlotItem(bool isMine, int slot, Item item)
    {
        if (Host?.Entity == null || slot < 0 || slot >= SlotCount) return;
        (isMine ? mine : target)[slot] = item;
        DropSummary();
        if (Native != null) Native.SlotChanged(isMine, slot); else Host.Push(SlotName(isMine, slot));
        if (!isMine && targetAtLock != null) MarkChanged(slot);
    }

    /// <summary>The slot's vfunc_10: drawn again.</summary>
    void PushSlot(bool isMine, int slot)
    {
        if (Native != null) Native.SlotAgain(isMine, slot); else Host.Push(SlotName(isMine, slot));
    }

    // what the partner changed since I locked last, for our own windows: a bit for each slot, then one for the mesos
    int targetChanged;
    void MarkChanged(int slot, bool again = false)
    {
        targetChanged |= 1 << (slot < 0 ? SlotCount : slot);
        Native?.MarkChanged(slot, again);
    }

    // the partner's offer as I saw it when I pressed Lock, until the server answers
    Item[] targetAtPress;
    long targetMesoAtPress;

    /// <summary>The lock is answered: what the partner changed between the press and the answer was not seen when I locked.</summary>
    void MarkChangedSincePress()
    {
        targetChanged = 0;
        if (targetAtPress is not { } was) return;
        targetAtPress = null;
        for (int i = 0; i < SlotCount; i++) if (was[i]?.Uid != target[i]?.Uid || was[i]?.Count != target[i]?.Count) MarkChanged(i);
        if (targetMesoAtPress != targetSideMeso) MarkChanged(-1);
    }

    /// <summary>ClearTradeSlot @0x141b27fa0: the side's slot emptied and pushed again.</summary>
    public void ClearTradeSlot(bool isMine, int slot) => SetTradeSlotItem(isMine, slot, null);

    /// <summary>SetSideMeso @0x141b28130: side 1 my input, else the target's; its text the grouped mesos, vfunc_24(1)
    /// (invalidate), then UpdateFee.</summary>
    public void SetSideMeso(int side, long meso)
    {
        if (Host?.Entity == null) return;
        bool changed = side == 1 ? mySideMeso != meso : targetSideMeso != meso;
        if (side == 1) mySideMeso = meso; else targetSideMeso = meso;
        if (changed) DropSummary();
        if (Native != null)
        {
            Native.SetSideMeso(side == 1, Group(meso));
            if (changed && side != 1 && targetAtLock != null) MarkChanged(-1);
            UpdateFee(meso, side == 1);
            return;
        }
        var input = side == 1 ? myInput : targetInput;
        if (input == null) return;
        Host.Set(input, "text", Group(meso));
        Host.Invoke(input, "invalidate");
        UpdateFee(meso, side == 1);
    }

    /// <summary>The latches the movie shows (its latch / unlatch calls): my side's and the partner's.</summary>
    public bool MineLatched { get; private set; }
    public bool PartnerLatched { get; private set; }

    /// <summary>FUN_141b28290 @0x141b28290: the movie as an ASDialog; "trade_lock" and latch(side), or "trade_unlock" and
    /// unlatch(side).</summary>
    public void SetLatch(bool isMine, bool on)
    {
        if (Host?.Entity == null) return;
        if (isMine) MineLatched = on; else PartnerLatched = on;
        if (isMine && on) targetAtLock ??= targetAtPress is { } seen ? TradeSummary.Offer.Of(seen, targetMesoAtPress) : TargetOffer();
        if (!on) DropSummary();
        SystemSound?.Invoke(on ? "trade_lock" : "trade_unlock");
        if (!on) confirmSent = false;
        ShowLatch(isMine, on);
        if (!isMine || !on) return;
        MarkChangedSincePress();
        // refused or never sent, the number typed is not what is locked
        if (Native != null && mySideMeso is { } laid) ShowSideMeso(true, laid);
    }

    /// <summary>FUN_141b297e0 @0x141b297e0: results 0xd, 0xe, 0x11, 0x12, 0x13 clear my meso input.</summary>
    public void RequestFailed(int code)
    {
        if (Host?.Entity == null) return;
        Native?.AnswerCame();
        if (code is not (0xe or 0xd or 0x11 or 0x12 or 0x13)) return;
        Book?.MesoRefused(mySideMeso ?? 0);
        SetMyMeso(Laid + Owned);
        SetMesoInput(0);
    }

    // ---- load --------------------------------------------------------------------------------------------------------

    /// <summary>OnLoadInit @0x141b27a60: CreateSlotBags (both bags emptied), vfunc_47(0).</summary>
    public void OnLoadInit() => DestroySlotBags();

    void DestroySlotBags()
    {
        Array.Clear(mine);
        Array.Clear(target);
        mySideMeso = null;
        targetSideMeso = 0;
        targetAtLock = null;
        targetAtPress = null;
        targetChanged = 0;
        confirmSent = false;
    }

    /// <summary>OnLoadComplete @0x141b274f0: UIDialog's, then FUN_141b27580 (initData). The status listener is
    /// <see cref="OnStatus"/>.</summary>
    public override void OnLoadComplete()
    {
        closing = false;
        base.OnLoadComplete();
        keys.Take();
        InitData();
    }

    /// <summary>
    /// vfunc_66 (@0x141b273b0) after UIDialog's: the inventory open, the two side by side (FUN_141275c30); closed, the
    /// "openWindowPos" message with this id.
    /// </summary>
    public void PlaceBesideInventory()
    {
        if (Host?.Entity == null) return;
        var place = OpenPosition();
        if (OpenInventory() is { } inv) PlaceSideBySide(this, place, inv);
        else InventoryWindowPos?.Invoke(UiId);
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

    /// <summary>
    /// FUN_141b27580: the partner from the manager; no local player, nothing; initData with myName, targetName, myProfile,
    /// targetProfile, slotCount 5 and the two bag ids, then BindControls.
    /// </summary>
    void InitData()
    {
        if (Host?.Entity == null || Book == null) return;
        uidTarget = Book.Partner;
        targetName = Book.PartnerName;
        targetChar = Book.PartnerKey;
        if (!Model.HasLocalPlayer) return;
        if (Native != null)
        {
            ShowNative();
            BindControls();
            return;
        }
        var data = Host.Obj(
            ("myName", ShownName(MyName(), true)),
            ("targetName", ShownName(targetName, false)),
            ("myProfile", MyProfile() ?? ""),
            ("targetProfile", ProfilePath(uidTarget, targetChar) ?? ""),
            ("slotCount", SlotCount),
            ("mySlotBagId", MyBag),
            ("targetSlotBagId", TargetBag));
        Host.Invoke("initData", data);
        BindControls();
    }

    void ShowNative()
    {
        Native.SetNames(ShownName(MyName(), true), ShownName(targetName, false));
        Native.SetProfiles(MyProfile() ?? "", ProfilePath(uidTarget, targetChar) ?? "");
        for (int i = 0; i < SlotCount; i++) { Native.SlotChanged(true, i); Native.SlotChanged(false, i); }
    }

    /// <summary>What a window that takes the place of the open one in the middle of a trade needs: the load empties the offers.</summary>
    public sealed class Held
    {
        internal Item[] Mine, Target;
        internal string MesoText;
        internal long? MyMeso;
        internal long TargetMeso;
        internal bool MineLatched, PartnerLatched, ConfirmSent;
        internal TradeSummary.Offer AtLock;
        internal Item[] AtPress;
        internal long MesoAtPress;
        internal int Changed;
    }

    public bool AddBegins(long uid) => Native?.AddBegins(uid) != false;

    bool confirmSent;   // the confirm went out, and neither side has unlocked since

    /// <summary>What the open window shows; to be read before it goes. A summary box that is up goes unanswered.</summary>
    public Held TakeShown()
    {
        DropSummary(restoreButtons: false);
        return new Held
        {
            Mine = (Item[])mine.Clone(), Target = (Item[])target.Clone(), MesoText = MesoText(), MyMeso = mySideMeso, TargetMeso = targetSideMeso,
            MineLatched = MineLatched, PartnerLatched = PartnerLatched, ConfirmSent = confirmSent, AtLock = targetAtLock,
            AtPress = targetAtPress, MesoAtPress = targetMesoAtPress, Changed = targetChanged,
        };
    }

    /// <summary>Fills the window that took the open one's place: nothing is sent and no sound is heard.</summary>
    public void ShowAgain(Held was)
    {
        if (Host?.Entity == null || Book == null) return;
        was.Mine.CopyTo(mine, 0);
        was.Target.CopyTo(target, 0);
        (mySideMeso, targetSideMeso, targetAtLock) = (was.MyMeso, was.TargetMeso, was.AtLock);
        (targetAtPress, targetMesoAtPress) = (was.AtPress, was.MesoAtPress);
        for (int i = 0; i < SlotCount; i++) { PushSlot(true, i); PushSlot(false, i); }
        ShowSideMeso(false, was.TargetMeso);
        ShowSideMeso(true, was.MyMeso ?? 0);
        SetMesoText(was.MesoText);
        UpdateFee(NumberText.ParseInt64W(NumberText.NumericText(was.MesoText)), true);
        if (was.MineLatched) ShowLatch(true, true);
        if (was.PartnerLatched) ShowLatch(false, true);
        for (int i = 0; i <= SlotCount; i++) if ((was.Changed & 1 << i) != 0) MarkChanged(i < SlotCount ? i : -1, again: true);
        if (!was.ConfirmSent) return;
        if (Native != null) { Native.ConfirmWaits(); return; }
        foreach (string name in new[] { "m_btnConfirm", "m_btnCancel" }) if (Host.Child(name) is { } b) Host.Set(b, "enabled", false);
    }

    void ShowLatch(bool isMine, bool on)
    {
        if (Native != null) Native.SetLatch(isMine, on); else Host.Invoke(on ? "latch" : "unlatch", isMine ? 1 : 0);
    }

    void ShowSideMeso(bool isMine, long meso)
    {
        if (Native != null) Native.SetSideMeso(isMine, Group(meso));
        else if ((isMine ? myInput : targetInput) is { } input) { Host.Set(input, "text", Group(meso)); Host.Invoke(input, "invalidate"); }
        UpdateFee(meso, isMine);
    }

    /// <summary>What stands in my meso field.</summary>
    string MesoText() => Native != null ? Native.MesoText ?? "" : myInput != null ? Rt.ToString(Host.Get(myInput, "text")) : "";

    void SetMesoText(string text)
    {
        if (Native != null) Native.MesoText = text;
        else if (myInput != null) { Host.Set(myInput, "text", text); Host.Invoke(myInput, "invalidate"); }
    }

    /// <summary>The two drawn names again (the movie's setName, which initData calls too). Not initData: it empties the mesos and
    /// listens to the controls once more in the middle of a trade.</summary>
    public override void OnStreamerModeChanged()
    {
        if (Host?.Entity == null || Book == null || !Model.HasLocalPlayer) return;
        if (Native != null) Native.SetNames(ShownName(MyName(), true), ShownName(targetName, false));
        else Host.Invoke(Host.Entity, "setName", ShownName(MyName(), true), ShownName(targetName, false));
    }

    void Listen(object target, string type, Action<object> a)
    {
        Func<object[], object> f = args => { a(args.Length > 0 ? args[0] : null); return null; };
        Host.Invoke(target, "addEventListener", type, f, false, 0, false);
    }

    /// <summary>
    /// BindControls @0x141b284b0: SetMyMeso(owned); my input's change handler, its text field's maxChars (the grouped
    /// TradeMaxMeso's length) and focus-out listener; the target input; the fee texts at 0; the meso number texts at 0;
    /// feature 0xc5 off: both meso texts hidden and each fee text moved to its meso text's y; m_feeNotice the
    /// s_trade_notice_fee text with TradeFeePercent.
    /// </summary>
    void BindControls()
    {
        SetMyMeso(Laid + Owned);        // nothing is laid in yet, but for a window that takes another's place
        if (Native != null)
        {
            Native.SetMesoMax(Group(MaxMeso).Length);
            foreach (bool side in new[] { true, false }) { SetFeeText(side, 0); SetMesoText(side, 0); }
            Native.SetFeeNotice(F("s_trade_notice_fee", Model.Tables.TradeFeePercent));
            return;
        }
        if ((myInput = Host.Child("m_myInputMeso")) != null)
        {
            Listen(myInput, "change", OnMesoInputChanged);
            if ((myInputText = Host.Get(myInput, "textField")) is AsObject)
            {
                Host.Set(myInputText, "maxChars", (double)Group(MaxMeso).Length);
                Listen(myInputText, "focusOut", _ => OnMesoInputFocusLost());
            }
            else myInputText = null;
        }
        targetInput = Host.Child("m_targetInputMeso");
        myFee = Host.Child("m_myTradeFee");
        targetFee = Host.Child("m_targetTradeFee");
        SetFeeText(true, 0);
        SetFeeText(false, 0);
        myMesoText = Host.Child("m_myMesoNumberString");
        targetMesoText = Host.Child("m_targetMesoNumberString");
        SetMesoText(true, 0);
        SetMesoText(false, 0);
        if (!Model.IsFeatureEnabled(0xc5))
        {
            if (myMesoText != null) Host.SetVisible(myMesoText, false);
            if (myFee != null && myMesoText != null) Host.Set(myFee, "y", Host.Get(myMesoText, "y"));
            if (targetMesoText != null) Host.SetVisible(targetMesoText, false);
            if (targetFee != null && targetMesoText != null) Host.Set(targetFee, "y", Host.Get(targetMesoText, "y"));
        }
        if (Host.Child("m_feeNotice") is { } notice) Host.Set(notice, "htmlText", F("s_trade_notice_fee", Model.Tables.TradeFeePercent));
    }

    // ---- the mesos ---------------------------------------------------------------------------------------------------

    /// <summary>SetMyMeso @0x141b27d90: m_nMyMeso = min(mesos, TradeMaxMeso).</summary>
    void SetMyMeso(long meso)
    {
        myMeso = Math.Min(meso, MaxMeso);
        Native?.SetOwned(Owned);
    }

    /// <summary>The most mesos that can be laid in.</summary>
    public long MostMesos => myMeso;

    /// <summary>vfunc_oa0_11 @0x141b28440 (the meso status): SetMyMeso(the mesos sent last + the owned mesos).</summary>
    public override void OnStatus(StatusEvent e)
    {
        if (e != StatusEvent.Meso || Host?.Entity == null || Book == null) return;
        SetMyMeso(Laid + Owned);
    }

    long Laid => Book?.LastMesoSent ?? 0;

    /// <summary>SetMesoText @0x141b28d10: feature 0xc5 the meso number text (FUN_141275860) in the active language's digit grouping, else "".</summary>
    void SetMesoText(bool isMine, long meso)
    {
        var t = isMine ? myMesoText : targetMesoText;
        if (t == null && Native == null) return;
        int lang = GameTables.NumberLanguageOf(Model?.Tables, Language);
        string text = Model.IsFeatureEnabled(0xc5) ? NumberText.MesoNumberText(meso, CommonKey, lang) : "";
        if (Native != null) Native.SetMesoLine(isMine, text); else Host.Set(t, "htmlText", text);
    }

    /// <summary>SetFeeText @0x141b28e30: s_trade_fee formatted with the (ungrouped) fee.</summary>
    void SetFeeText(bool isMine, long fee)
    {
        string text = F("s_trade_fee", fee);
        if (Native != null) { Native.SetFee(isMine, text); return; }
        var t = isMine ? myFee : targetFee;
        if (t == null) return;
        Host.Set(t, "htmlText", text);
    }

    /// <summary>FUN_14087d150 @0x14087d150: 0 for 0; else mesos * TradeFeePercent / 100, times (1 - rate) in float, not
    /// below 0.</summary>
    public static long TradeFee(long meso, float rate, int percent)
    {
        if (meso == 0) return 0;
        long fee = meso * percent / 100;
        fee = (long)(fee * (1.0f - rate));
        return fee < 0 ? 0 : fee;
    }

    /// <summary>FUN_14087d200 @0x14087d200: 0, or within TradeMinMeso..TradeMaxMeso.</summary>
    public static bool MesoInRange(long meso, long min, long max) => meso == 0 || (meso >= min && meso <= max);

    /// <summary>
    /// UpdateFee @0x141b28f40: the side's fee text needed; for the partner's side the local player's fee reduction and VIP
    /// state (no player, nothing); the fee text s_trade_fee with the grouped fee, s_vip_reduce_fee added for a VIP; then
    /// SetMesoText.
    /// </summary>
    void UpdateFee(long meso, bool isMine)
    {
        var t = isMine ? myFee : targetFee;
        if (t == null && Native == null) return;
        float reduce = 0;
        bool vip = false;
        if (!isMine)
        {
            if (!Model.HasLocalPlayer) return;
            reduce = FeeReduceRate();
            vip = IsVip();
        }
        long fee = TradeFee(meso, reduce, Model.Tables.TradeFeePercent);
        string text = F("s_trade_fee", Group(fee));
        if (vip) text += CommonKey("s_vip_reduce_fee");
        if (Native != null) Native.SetFee(isMine, text); else Host.Set(t, "htmlText", text);
        SetMesoText(isMine, meso);
    }

    /// <summary>OnMesoInputChanged @0x141b291a0: the event target's text to digits (FUN_14083cf10) and parsed; above
    /// m_nMyMeso it is clamped and the text set; then UpdateFee(mine).</summary>
    public void MesoTyped()
    {
        if (Native == null || Host?.Entity == null) return;
        long meso = NumberText.ParseInt64W(NumberText.NumericText(Native.MesoText ?? ""));
        if (myMeso < meso)
        {
            meso = myMeso;
            Native.MesoText = Group(meso);
        }
        UpdateFee(meso, true);
    }

    /// <summary>The same for the movie's field.</summary>
    void OnMesoInputChanged(object evt)
    {
        var input = evt != null ? Host.Get(evt, "target") : null;
        if (input == null) return;
        long meso = NumberText.ParseInt64W(NumberText.NumericText(Rt.ToString(Host.Get(input, "text"))));
        if (myMeso < meso)
        {
            meso = myMeso;
            Host.Set(input, "text", Group(meso));
        }
        UpdateFee(meso, true);
    }

    /// <summary>OnMesoInputFocusLost @0x141b29330: my input's text parsed and clamped to 0..m_nMyMeso; UpdateFee when the
    /// clamp changed it; then ValidateMeso.</summary>
    /// <returns>False when the number was refused.</returns>
    public bool OnMesoInputFocusLost()
    {
        if (myInput == null && Native == null || Host?.Entity == null || closing) return true;
        if (MineLatched && Native != null) return true;     // locked while it was typed: the server takes nothing now
        long parsed = NumberText.ParseInt64W(NumberText.NumericText(MesoText()));
        long meso = parsed;
        if (meso < 0) meso = 0;
        if (meso > myMeso) meso = myMeso;
        if (parsed != meso) UpdateFee(meso, true);
        return ValidateMeso(meso);
    }

    /// <summary>SetMesoInput @0x141b294f0: my input's text the grouped mesos, vfunc_24(1), UpdateFee(mine).</summary>
    void SetMesoInput(long meso)
    {
        if (myInput == null && Native == null) return;
        SetMesoText(Group(meso));
        UpdateFee(meso, true);
    }

    /// <summary>
    /// ValidateMeso @0x141b295a0: out of TradeMinMeso..TradeMaxMeso (FUN_14087d200), the input reset to 0 and the box
    /// s_trade_error_invalid_meso_range (type 0); more than m_nMyMeso, the input reset and the box
    /// s_trade_error_lack_meso_2; then always SendTradeMode10 of the mesos (0 after a reset).
    /// </summary>
    bool ValidateMeso(long meso)
    {
        bool valid = true;
        if (!MesoInRange(meso, MinMeso, MaxMeso))
        {
            SetMesoInput(0);
            meso = 0;
            ShowBox(F("s_trade_error_invalid_meso_range", Group(MinMeso), Group(MaxMeso)), 0);
            valid = false;
        }
        if (myMeso < meso)
        {
            SetMesoInput(0);
            meso = 0;
            ShowBox(CommonKey("s_trade_error_lack_meso_2"), 0);
            valid = false;
        }
        Book?.SendMeso(meso);
        return valid;
    }

    // ---- callbacks ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// vfunc_28 @0x141b27aa0 after UIDialog's and the slot callbacks (FUN_1418fc760): OnClose / OnCancel close; OnLock
    /// parses its text (_atoi64, FUN_1407182f0) and, when ValidateMeso passes, SendTradeMode11; OnConfirm SendTradeMode13.
    /// </summary>
    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "notifyslotuse": return SlotUse(args);
            case "notifyslotshiftclick": return SlotShiftClick(args);
            case "onclose":
            case "oncancel":
                Close();
                return true;
            case "onlock":
                if (args.Length > 0)
                {
                    long meso = NumberText.ParseInt64W(Rt.ToString(args[0]));
                    if (!ValidateMeso(meso)) { Native?.AnswerCame(); return true; }
                    (targetAtPress, targetMesoAtPress) = ((Item[])target.Clone(), targetSideMeso);
                    Book?.SendLock();
                }
                return true;
            case "onconfirm":
                if (SummaryEnabled() || NoRoom) AskConfirm();        // items that would be lost: asked even with the box off
                else SendConfirm();
                return true;
        }
        return false;
    }

    // ---- the trade summary box -----------------------------------------------------------------------------------------

    TradeSummary.Offer MyOffer() => TradeSummary.Offer.Of(mine, mySideMeso ?? Book?.LastMesoSent ?? 0);
    TradeSummary.Offer TargetOffer() => TradeSummary.Offer.Of(target, targetSideMeso);

    /// <summary>The summary box text from the trade state: both offers, the other side's at my first lock, the fee the
    /// window shows on the other side's mesos with its VIP note (UpdateFee's s_vip_reduce_fee).</summary>
    public string SummaryText()
    {
        var get = TargetOffer();
        long fee = TradeFee(get.Meso, FeeReduceRate(), Model.Tables.TradeFeePercent);
        return TradeSummary.Text(MyOffer(), get, targetAtLock, fee, e => Model.Tables.ItemName(e.ItemId),
            rank => Model.Tables.Items.TextColor(rank), IsVip() ? CommonKey("s_vip_reduce_fee") : null, NoRoom);
    }

    /// <summary>The own bag does not take all that the other side offers.</summary>
    bool NoRoom => !BagTakes(target);

    /// <summary>The summary box is up.</summary>
    public bool SummaryShown => summaryBox != null;

    /// <summary>The movie's onConfirm already sent OnConfirm and disabled m_btnConfirm and m_btnCancel: the box shows; its Yes
    /// sends the confirm, its No gives both buttons back and sends nothing, as does a box that fails to show.</summary>
    void AskConfirm()
    {
        DropSummary(restoreButtons: false);
        object box = null;
        bool fits = !NoRoom;
        box = AskSummary(SummaryText(), ok =>
        {
            if (box == null || !ReferenceEquals(summaryBox, box)) return;    // dropped or replaced: a late answer does nothing
            summaryBox = null;
            if (closing || Host?.Entity == null) return;
            if (ok && fits && NoRoom) AskAgain();       // the bag filled up while the box was open
            else if (ok) SendConfirm();
            else RestoreConfirmButtons();
        });
        summaryBox = box;
        // no box to answer: the buttons come back, so the trade is not left with both off; on the next tick, as the movie's
        // onConfirm turns them off after this callback returns
        if (box == null) Host?.Player.Later(() => { if (summaryBox == null && !closing && Host?.Entity != null) RestoreConfirmButtons(); });
    }

    /// <summary>The question once more, on the next tick: the answered box is still the queue's while its answer runs.</summary>
    void AskAgain() => Host.Player.Later(() =>
    {
        if (summaryBox != null || closing || Host?.Entity == null) return;
        if (MineLatched && PartnerLatched) AskConfirm();
        else RestoreConfirmButtons();
    });

    void SendConfirm()
    {
        confirmSent = true;
        Book?.SendConfirm();
    }

    /// <summary>A change to the offers, an unlock or the close takes the box down unanswered (it would show a stale offer);
    /// the buttons come back as after a Cancel, and nothing is sent.</summary>
    void DropSummary(bool restoreButtons = true)
    {
        if (summaryBox is not { } box) return;
        summaryBox = null;
        DropSummaryBox(box);
        if (restoreButtons && Host?.Entity != null) RestoreConfirmButtons();
    }

    /// <summary>The buttons the movie's onConfirm disabled: Cancel back on, Confirm on while both sides are still locked
    /// (the movie's latch turns it on again once both lock).</summary>
    void RestoreConfirmButtons()
    {
        if (Native != null) { Native.AnswerCame(); return; }
        if (Host.Child("m_btnConfirm") is { } confirm) Host.Set(confirm, "enabled", MineLatched && PartnerLatched);
        if (Host.Child("m_btnCancel") is { } cancel) Host.Set(cancel, "enabled", true);
    }

    // ---- the slots (TradeSlot) -----------------------------------------------------------------------------------------

    public static string SlotName(bool isMine, int i) => (isMine ? MyBag : TargetBag) + "." + i.ToString(CultureInfo.InvariantCulture);

    /// <summary>A slot name's side and index; false for another name.</summary>
    static bool ParseSlot(object name, out bool isMine, out int index)
    {
        isMine = false;
        index = -1;
        if (name is not string n) return false;
        foreach (var (bag, side) in new[] { (MyBag, true), (TargetBag, false) })
            if (n.StartsWith(bag + ".", StringComparison.Ordinal) && int.TryParse(n.AsSpan(bag.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int i)
                && i >= 0 && i < SlotCount)
            {
                isMine = side;
                index = i;
                return true;
            }
        return false;
    }

    Item SlotItem(bool isMine, int i) => (isMine ? mine : target)[i];
    /// <summary>The number of the item in a slot, 0 for none.</summary>
    internal long UidIn(bool isMine, int i) => SlotItem(isMine, i)?.Uid ?? 0;
    /// <summary>The confirm is sent without the summary: the player has turned that off, and all that is offered fits into the bag.</summary>
    internal bool ConfirmsUnasked => !SummaryEnabled() && !NoRoom;

    public override IEnumerable<string> GetBagSlotBindings(string bag) =>
        bag == MyBag ? Enumerable.Range(0, SlotCount).Select(i => SlotName(true, i))
        : bag == TargetBag ? Enumerable.Range(0, SlotCount).Select(i => SlotName(false, i))
        : Array.Empty<string>();

    /// <summary>TradeSlot::vfunc_8 @0x14185e1b0: none without an item; ASSlot(2) built with flags 0x1c81f; the partner's
    /// slots DisableDrag.</summary>
    public override object GetBinding(string name)
    {
        if (!ParseSlot(name, out bool isMine, out int i)) return base.GetBinding(name);
        var slot = new List<(string, object)>();
        return BuildSlotMembers(isMine, i, slot) ? Host.Obj(slot.ToArray()) : null;
    }

    /// <summary>A slot's members as <see cref="GetBinding"/> hands them out; false without an item.</summary>
    public bool BuildSlotMembers(bool isMine, int i, List<(string, object)> slot)
    {
        var item = SlotItem(isMine, i);
        if (item == null || Model == null) return false;
        if (!ItemSlot.Build(slot, item, Model.HasLocalPlayer, SlotFlags, Model, Model.ItemSlotSources)) return false;
        if (!isMine) slot.Add(("disableDrag", 1));
        return true;
    }

    /// <summary>The item in one of the two sides' slots by its binding, null for none.</summary>
    public Item TradeSlotItem(string name) => ParseSlot(name, out bool isMine, out int i) ? SlotItem(isMine, i) : null;

    /// <summary>
    /// TradeSlot::vfunc_0 @0x14185df40: ASTooltip(the local player, 0x80 mine / 0x1000 the partner's, 2) filled with the
    /// item (FUN_1409e0d40); enablePuton Common 0x750 for mine, "" for the partner's; enableUseDbClick ""; the preview (the
    /// slot is enabled). An empty object when it gives none.
    /// </summary>
    public override IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (!ParseSlot(name, out bool isMine, out int i)) return base.GetSlotTooltip(name);
        var item = SlotItem(isMine, i);
        var tip = new ItemTooltip(Model, isMine ? 0x80 : 0x1000) { Localize = k => Host.Player.Translate?.Invoke(k) ?? k };
        if (item == null || !tip.Fill(item)) return new AsTooltip();
        tip.SetEnablePuton(isMine ? Model.Tables.Common(0x750) : "");
        tip.SetEnableUseDbClick("");
        tip.SetEnablePreview(item);
        return tip.Data;
    }

    /// <summary>
    /// NotifyDragSlot::SlotUse for a trade slot: button 0 without Shift, DragSlot::vfunc_13 (pushed again); button 1, the
    /// preview key held (MS2DragSlot::vfunc_19, TradeSlot calls SetEnabled(true) at trademanagerex_2.cpp:57) calls
    /// MS2DragSlot::vfunc_16 (@0x140a7bbd0, ms2dragslot.cpp:46-56), else TradeSlot::vfunc_14: on my side the item sound and
    /// SendTradeMode9(uid, index).
    /// </summary>
    bool SlotUse(object[] args)
    {
        if (args.Length < 1 || !ParseSlot(args[0], out bool isMine, out int i)) return false;
        int button = args.Length > 1 ? InventoryController.ArgInt(args[1]) : 0;
        if (button == 0)
        {
            if (!ShiftHeld()) PushSlot(isMine, i);
        }
        else if (button == 1)
        {
            if (ActionKeyDown(0x49406))
            {
                if (PreviewItem != null)
                {
                    if (SlotItem(isMine, i) is { } pv && IsPreviewHudOn()) PreviewItem(pv);
                }
                else Button?.Invoke("notifySlotUse");
            }
            else if (isMine && Native?.RemoveBegins(i) != false)
            {
                var item = mine[i];
                if (item != null) ItemSound?.Invoke(item);
                Book?.SendRemoveItem(item?.Uid ?? 0, i);
            }
        }
        return true;
    }

    /// <summary>NotifyDragSlot::SlotShiftClick, TradeSlot::vfunc_15: the item linked (FUN_140d2cfc0), then pushed again.</summary>
    bool SlotShiftClick(object[] args)
    {
        if (args.Length < 1 || !ParseSlot(args[0], out bool isMine, out int i)) return false;
        if (SlotItem(isMine, i) is { } item) LinkItem?.Invoke(item);
        PushSlot(isMine, i);
        return true;
    }

    // ---- IDragSlotOwner ----------------------------------------------------------------------------------------------

    public bool IsDragSlot(string name) => ParseSlot(name, out _, out _);

    public void RefreshSlot(string name)
    {
        if (ParseSlot(name, out bool isMine, out int i)) PushSlot(isMine, i);
    }

    /// <summary>TradeSlot::vfunc_20 @0x14185e2c0: DragSlot's, then the item sound.</summary>
    public void SlotDragStarted(string name)
    {
        if (ParseSlot(name, out bool isMine, out int i) && SlotItem(isMine, i) is { } item) ItemSound?.Invoke(item);
    }

    /// <summary>
    /// TradeSlot::vfunc_18 @0x14185de60: an inventory slot dropped here; on my side its item (FindItemByUid) goes to
    /// InvenSlot::TryAddToTrade; then the inventory slot's vfunc_10. Another source: its vfunc_10.
    /// </summary>
    public void SlotDroppedOn(string name, string source, IDragSlotOwner sourceOwner)
    {
        if (!ParseSlot(name, out bool isMine, out _)) return;
        if (sourceOwner is InventoryController inv && inv.InvenSlotUid(source) is long uid)
        {
            if (isMine && inv.FindItem(uid) is { } item) inv.TryAddToTrade(item);
            inv.RefreshSlot(source);
            return;
        }
        sourceOwner?.RefreshSlot(source);
    }

    public void SlotDropUnresolved(string name) => RefreshSlot(name);

    /// <summary>
    /// InvenSlot::vfunc_18 (invenslot.cpp:1202), a trade slot dropped on a bag slot: the item's sound by its id
    /// (PlayItemSoundById of TradeSlot::GetItemTemplateId), then TradeSlot::SendRemoveItem (trademanagerex_2.cpp:196: my side
    /// only, SendTradeMode9(uid, index)); then the trade slot's vfunc_10 (pushed again).
    /// </summary>
    public bool TradeSlotDroppedOnBag(string source)
    {
        if (!ParseSlot(source, out bool isMine, out int i)) return false;
        var item = SlotItem(isMine, i);
        if (item != null) ItemSound?.Invoke(item);
        if (isMine && Native?.RemoveBegins(i) != false) Book?.SendRemoveItem(item?.Uid ?? 0, i);
        RefreshSlot(source);
        return true;
    }
}
