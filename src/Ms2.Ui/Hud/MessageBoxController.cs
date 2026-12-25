namespace Ms2.Ui.Hud;

/// <summary>
/// The message box queue (client/ms2/messageboxqueue.cpp): boxes waiting for the message box layer (UI id 0x4e48). A box
/// that a new one replaces goes to the queue's tail, and closing a box shows the newest queued box again.
/// </summary>
public static class MessageBoxQueue
{
    static readonly object Lock = new();
    static readonly LinkedList<MessageBoxData> Queue = new();

    /// <summary>GetMessageBoxLayer @0x14151f890: FindMessageBox(0x4e48), the loaded layer (null without one).</summary>
    public static MessageBoxController Layer { get; set; }

    /// <summary>FUN_14151f150: show <paramref name="data"/> now; the box it replaces goes back to the queue. It comes back as the
    /// player left it (<see cref="MessageBoxData.Left"/>): the client opens it anew, so 7 typed into "how many to drop" is the whole
    /// stack again after a party invite, and the next Enter drops it all.</summary>
    public static void Show(MessageBoxData data)
    {
        lock (Lock)
        {
            var cur = Current();
            var left = Layer?.StateOfShown();
            if (ShowNow(data) == 0 || cur == null) return;
            cur.Left = cur.KeepsTyped ? left : null;
            Queue.AddLast(cur);
        }
    }

    /// <summary>FUN_14151f200: show the newest queued box that is still live; close the layer when none is left.</summary>
    public static void Next()
    {
        lock (Lock)
        {
            if (Queue.Count == 0)
            {
                Layer?.CloseBox();
                return;
            }
            var data = RemoveTail();
            while (data != null)
            {
                if (data.IsLive)
                {
                    if (ShowNow(data) == 0) { data = Queue.Count == 0 ? null : RemoveTail(); continue; }
                    Layer?.PutBack(data);
                    Layer?.StartInputGrace();      // it moved up by itself: what the player presses now was meant for the box before
                    return;
                }
                else if (data.HasTimer)
                {
                    data.InvokeCallback(1, data.MovieBox);     // FUN_141a04a30
                }
                data = Queue.Count == 0 ? null : RemoveTail();
            }
            Layer?.CloseBox();
        }
    }

    static MessageBoxData RemoveTail()
    {
        var d = Queue.Last.Value;
        Queue.RemoveLast();
        return d;
    }

    /// <summary>FUN_14151f460: drop the queue and close every box with <paramref name="result"/>.</summary>
    public static void Clear(int result)
    {
        lock (Lock)
        {
            Queue.Clear();
            if (Layer is { } l && !l.IsIdle) l.CloseAll(result);
        }
    }

    /// <summary>FUN_14151f6e0: no box is shown (true without the layer).</summary>
    public static bool IsIdle => Layer?.IsIdle ?? true;

    /// <summary>Raised when the message box layer shows, returns to idle (also into a close fade) or hides at the fade end, so non-modal banners can hide without polling.</summary>
    public static event Action ShownChanged;

    internal static void NotifyShownChanged() => ShownChanged?.Invoke();

    /// <summary>RemoveFromQueue @0x14151f720.</summary>
    public static void Remove(MessageBoxData data)
    {
        lock (Lock) Queue.Remove(data);
    }

    /// <summary>
    /// Takes one box back: the shown one closes and the newest queued box follows (<see cref="Next"/>), a queued one leaves the
    /// queue, any other box stays. Our own addition: where the client's code means the box it showed itself it calls FUN_14151f200,
    /// which closes whichever box is up, also one of another window.
    /// </summary>
    public static void Withdraw(MessageBoxData data)
    {
        if (data == null) return;
        lock (Lock)
        {
            if (Current() == data) Next();
            else Queue.Remove(data);
        }
    }

    /// <summary>FUN_14151f820: the box shown now.</summary>
    public static MessageBoxData Current() => Layer?.CurrentBox;

    /// <summary><paramref name="data"/> is the box shown now or waits in the queue (our own addition; false for null).</summary>
    public static bool Contains(MessageBoxData data)
    {
        if (data == null) return false;
        lock (Lock) return Current() == data || Queue.Contains(data);
    }

    /// <summary>FUN_14151f8b0 (messageboxqueue.cpp:157): every queued box passes FUN_141a03050 (m_20c, <see cref="MessageBoxData.NoInputBlock"/>).</summary>
    public static bool AllNoInputBlock()
    {
        lock (Lock) return Queue.All(d => d == null || d.NoInputBlock);
    }

    /// <summary>FUN_14151f9c0: every queued box is modaless.</summary>
    public static bool AllModaless()
    {
        lock (Lock) return Queue.All(d => d == null || d.Modaless);
    }

    /// <summary>FUN_14151fad0: ShowMessage on the layer (0 without it).</summary>
    static int ShowNow(MessageBoxData data) => Layer?.ShowMessage(data) ?? 0;

    public static int Count
    {
        get { lock (Lock) return Queue.Count; }
    }

    // ---- the factory (unit_140d73aa0_messageboxfactory.cpp) ----------------------------------------------------------

    /// <summary>CreateMessageBox: a box of <paramref name="type"/> with the text, listener and tag, not shown yet.</summary>
    public static MessageBoxData Create(int type, string text, IMessageBoxListener listener, string tag)
    {
        var d = new MessageBoxData(type) { Listener = listener, Extra = tag ?? "", Msg = text ?? "" };
        return d;
    }

    /// <summary>ShowMessageBoxWithCallback @0x140d74390: a box answered by <paramref name="callback"/>, shown now.</summary>
    public static MessageBoxData ShowWithCallback(string text, int type, Func<int, MessageBoxData, bool> callback)
    {
        var d = CreateWithCallback(text, type, callback);
        Show(d);
        return d;
    }

    /// <summary>CreateMessageBoxWithCallback @0x140d74500: the same, not shown yet.</summary>
    public static MessageBoxData CreateWithCallback(string text, int type, Func<int, MessageBoxData, bool> callback) =>
        new MessageBoxData(type) { Msg = text ?? "", Callback = callback };

    /// <summary>ShowMessageBox(text, type, listener, tag): CreateMessageBox, then FUN_14151f150.</summary>
    public static MessageBoxData ShowMessageBox(string text, int type, IMessageBoxListener listener, string tag)
    {
        var d = Create(type, text, listener, tag);
        Show(d);
        return d;
    }

    /// <summary>FUN_140d73bc0: <see cref="ShowMessageBox"/> of common string <paramref name="id"/> (GetStringCommon).</summary>
    public static MessageBoxData ShowCommon(int id, int type, IMessageBoxListener listener, string tag) =>
        ShowMessageBox(MessageBoxData.Common(id), type, listener, tag);

    // ---- the terms boxes (unit_140d74b20_termsagreementmessagebox.cpp) -----------------------------------------------

    /// <summary>g_143ac2fb8 (Unk_BitSet11): the terms the player agreed to, by bit, for this run (memory only). One set for
    /// the process, so every read and write takes its lock (tests open terms boxes from parallel threads).</summary>
    static readonly HashSet<int> agreedTerms = new();

    /// <summary>g_1439f5a0c: the bit of the terms box shown last.</summary>
    static int termsBit;

    /// <summary>
    /// FUN_140d74640 -> ShowTermsMessageBox @0x140d746e0: a terms box (type 0x1b, "MessageBoxTerms") with the text of
    /// common string <paramref name="textId"/> and the tag "terms": yes / no, the title of common string
    /// <paramref name="titleId"/>, the "I agree" check box (0x9d0, checked), and the bit's "already agreed"; shown now.
    /// </summary>
    public static MessageBoxData ShowTerms(IMessageBoxListener listener, int bit, int titleId, int textId)
    {
        var box = Create(0x1b, MessageBoxData.Common(textId), listener, "terms");
        box.SetButtonPreset(1);
        box.Title = MessageBoxData.Common(titleId);
        box.SetCheckbox0(MessageBoxData.Common(0x9d0), true);
        termsBit = bit;
        box.SetAgreement(IsAgreed(bit));
        Show(box);
        return box;
    }

    /// <summary>
    /// ShowTermsMessageBoxWithCallback @0x140d748b0: the same terms box with the given title and text, answered by
    /// <paramref name="callback"/> instead of a listener; shown now (FUN_140d73c60).
    /// </summary>
    public static MessageBoxData ShowTermsWithCallback(int bit, string title, string text,
        Func<int, MessageBoxData, bool> callback)
    {
        termsBit = bit;
        var box = new MessageBoxData(0x1b) { Msg = text ?? "", Extra = "terms" };
        box.SetButtonPreset(1);
        box.Title = title ?? "";
        box.SetCheckbox0(MessageBoxData.Common(0x9d0), true);
        box.SetAgreement(IsAgreed(bit));
        box.Callback = callback;
        Show(box);
        return box;
    }

    /// <summary>
    /// FUN_140d74b20: the terms box with a second check box (type 0x1c, "MessageBoxTermsCoupon"), checked, labelled
    /// <paramref name="coupon"/> (the caller's s_ugc_edit_terms_coupon_agree with the voucher's name); shown now.
    /// </summary>
    public static MessageBoxData ShowTermsCouponWithCallback(int bit, string title, string coupon, string text,
        Func<int, MessageBoxData, bool> callback)
    {
        termsBit = bit;
        var box = new MessageBoxData(0x1c) { Msg = text ?? "", Extra = "terms" };
        box.SetButtonPreset(1);
        box.Title = title ?? "";
        box.SetCheckbox0(MessageBoxData.Common(0x9d0), true);
        box.SetCheckbox1(coupon ?? "", true);
        box.SetAgreement(IsAgreed(bit));
        box.Callback = callback;
        Show(box);
        return box;
    }

    /// <summary>FUN_140d74e50: mark terms bit <paramref name="bit"/> agreed.</summary>
    public static void Agree(int bit) { lock (agreedTerms) agreedTerms.Add(bit); }

    /// <summary>Whether terms bit <paramref name="bit"/> is agreed (the bit set's FUN_140d750f0).</summary>
    public static bool IsAgreed(int bit) { lock (agreedTerms) return agreedTerms.Contains(bit); }

    /// <summary>
    /// FUN_140d74e80: the answer of a terms box from its click tag (MessageBoxTerms.getExtraData: the tag, then
    /// ",checkbox0:" and the check box's state). A tag that starts with "terms" and has a second part marks the last
    /// box's bit agreed (FUN_140d74e50; not bit 8) whatever was checked; the answer is whether that part says "true".
    /// </summary>
    public static bool TermsAgreed(string tag)
    {
        if (tag == null || !tag.StartsWith("terms", StringComparison.Ordinal)) return false;
        var parts = tag.Split(',');
        if (parts.Length < 2) return false;
        int bit = termsBit;
        if (bit != 8) Agree(bit);
        return parts[1].Contains("true", StringComparison.Ordinal);
    }
}

/// <summary>
/// The C++ side of the message box layer, UIMessageBox (client/ms2/uimessagebox.cpp; UI id 0x4e48), for its movie
/// uimessagebox. The boxes' layout, buttons and keys are the movie's (MessageBoxFactory and the msgbox_* classes); this
/// opens and closes them with the box record's members and answers their OnClick. Of the tag handlers "gameexit",
/// "useBindFuncItem", "useBindEquipItem", "useBindGemEquipItem" and "learn_emotion" are ported; the others are logged.
/// </summary>
public sealed class MessageBoxController : UiController
{
    public override string Movie => "uimessagebox";
    public override bool OpensKeyboard => true;
    public override bool FullViewportOverlay => true;
    protected override string EntityMethod => "closeCurrent";
    protected override bool IsDialog => false;
    public override int LoadLayer => CommonDepth.Dialog;   // m_2c = 25 (uimessagebox.cpp:374)

    /// <summary>
    /// The <see cref="CommonDepth"/> layer the box movie is drawn in now: <see cref="LoadLayer"/> (25) while idle or showing a
    /// modaless box, <see cref="CommonDepth.PopupModal"/> (34) while showing a modal box or requested via
    /// <see cref="DrawOverPopupModal"/>, or <see cref="CommonDepth.Cutscene"/> (33) while requested via
    /// <see cref="DrawOverCutScene"/>. In the client, UIMessageBox loads its shell into layer 25 (m_2c, uimessagebox.cpp:374),
    /// and uimessagebox AS3 MessageBoxBase.popUpByData / Modal.popUp calls PopUpManager.showModal for every modal box
    /// (!(modaless &amp;&amp; showModaless)), reparenting it onto CommonDepth.DEPTH_LAYER_POPUPMODAL (34 = 0x22), which
    /// CUIService::FUN_141adb4c0(0) (uiservice.cpp:1808-1844) never hides in cutscene (0x6200041), beauty shop (0x620001f),
    /// talk (0x6200031), or minigame (0x6200022) sub-scenes.
    /// </summary>
    public int DrawLayer => drawLayer;

    readonly List<object> overCutScene = new();
    readonly List<object> overPopupModal = new();
    bool shownModal;
    /// <summary>The box shown holds the game (its buttons wait for an answer), not a notice beside play.</summary>
    public bool ShownModal => shownModal;

    /// <summary>A cut scene source (<paramref name="source"/>) wants the box drawn in the cut scene layer (<paramref name="on"/>) or
    /// no longer does. The box is drawn there while any source wants it, and in its own layer (<see cref="LoadLayer"/>) when none does.</summary>
    public void DrawOverCutScene(object source, bool on)
    {
        if (on) { if (!overCutScene.Contains(source)) overCutScene.Add(source); }
        else overCutScene.Remove(source);
        UpdateDrawLayer();
    }

    /// <summary>A sub scene that hides <see cref="CommonDepth.Dialog"/> (such as <see cref="SubSceneId.BeautyShop"/>) draws message
    /// boxes in <see cref="CommonDepth.PopupModal"/> (matching AS3 Modal.popUp -> PopUpManager.showModal -> DEPTH_LAYER_POPUPMODAL, 34),
    /// which stays visible while the field's dialog layer is hidden.</summary>
    public void DrawOverPopupModal(object source, bool on)
    {
        if (on) { if (!overPopupModal.Contains(source)) overPopupModal.Add(source); }
        else overPopupModal.Remove(source);
        UpdateDrawLayer();
    }

    void UpdateDrawLayer()
    {
        var value = overCutScene.Count != 0 ? CommonDepth.Cutscene
            : overPopupModal.Count != 0 || shownModal ? CommonDepth.PopupModal
            : LoadLayer;
        if (drawLayer == value) return;
        drawLayer = value;
        DrawLayerChanged?.Invoke(value);
    }

    int drawLayer = CommonDepth.Dialog;

    /// <summary><see cref="DrawLayer"/> changed: the host draws the box movie in the new layer.</summary>
    public event Action<int> DrawLayerChanged;
    public override string TypeName => "MessageBox";
    public override bool KeysWhileTextFocused => true;   // FUN_1422dc3b0(1) in the ctor (uimessagebox.cpp:376)
    /// <summary>The ctor clears m_58 (uimessagebox.cpp:373), so OnLoadComplete leaves the layer hidden until a box opens.</summary>
    public override bool VisibleOnLoad => false;

    internal MessageBoxData data;    // m_data
    int count;              // m_count
    bool closing;           // m_closing

    /// <summary>The box shown now (GetCurrentBox @0x1419f8470).</summary>
    public MessageBoxData CurrentBox => data;

    /// <summary>Milliseconds a box that the player did not open ignores Enter, Space and clicks (0: none, as the client,
    /// whose ShowMessage replaces the shown box with no wait). An addition of this port: a party invite that arrives while
    /// the player confirms a shop box, the box that moves up when one is answered, runs out or is taken back, and the box an
    /// answer opens would else take the click or Enter meant for the box before it (<see cref="Unasked"/>).
    /// A box on screen longer than this is never guarded.</summary>
    public int InputGraceMs = DefaultInputGraceMs;
    public const int DefaultInputGraceMs = 250;
    /// <summary>The clock the grace is measured on, in ms (a test sets its own).</summary>
    public Func<long> NowMs = () => Environment.TickCount64;
    long graceFromMs;       // when the guarded box opened
    bool graceArmed;        // the box shown now came without the player asking for it
    int playerInput;        // > 0 while a key or click runs on the shown box
    long? answeredMs;       // when a box was answered last
    int? secondsLeft;       // what the shown box's countdown said last
    /// <summary>The host's word that the player's own key, click or pad button came in just now (this frame or the one
    /// before), anywhere in the UI: a box that opens then is the player's (a confirm from a dialog's button while an
    /// invite is up) and gets no grace. Null: a box that opens with none up counts as the player's.</summary>
    public Func<bool> PlayerInputNow;

    /// <summary>The shown box opened by itself less than <see cref="InputGraceMs"/> ago: Enter, Space and clicks on it
    /// are dropped (<see cref="ProcessKey"/>, and the host's mouse path).</summary>
    public bool InputGuarded
    {
        get
        {
            if (!graceArmed || data == null || InputGraceMs <= 0) return false;
            if (NowMs() - graceFromMs < InputGraceMs) return true;
            graceArmed = false;
            return false;
        }
    }

    /// <summary>Whether the box that opens now is one the player did not ask for in this moment: it follows an answer (the second
    /// press of a double click or a second Enter comes right behind the first), or nothing the player pressed brought it.</summary>
    bool Unasked(bool tookOver) =>
        playerInput > 0 || answeredMs is { } at && NowMs() - at < InputGraceMs || !(PlayerInputNow?.Invoke() ?? !tookOver);

    /// <summary>The grace of the box just shown starts.</summary>
    internal void StartInputGrace()
    {
        if (data == null) return;
        graceArmed = true;
        graceFromMs = NowMs();
    }

    /// <summary>When set, a box that closes with no box replacing it stays drawn through the movie's close tween
    /// (OpenCloseTween.startCloseAni: 100 ms, alpha to 0 and a small drop) and the layer hides at its OnEndClose. The client
    /// hides the layer in the same call (ResetAfterClose's vfunc_8(0), uimessagebox.cpp:773), so the tween never shows
    /// there: an addition of this port, off by default (the host turns it on from its option). The layer is idle at once
    /// (<see cref="IsIdle"/>), its keys go back at once, and the draw layer stays until the hide.</summary>
    public bool CloseFade;
    /// <summary>When set, the button Enter answers gets " [Enter]" after its label and the one Escape answers " [Esc]"
    /// (<see cref="MessageBoxData.EnterButton"/>, <see cref="MessageBoxData.EscapeButton"/>); a key the box refuses gets no
    /// hint. The buttons keep their size: a hint that would wrap the label onto another line of the button's text field (it
    /// word-wraps, and the next line is cut off) is cut back (a button both keys answer keeps " [Enter]") or left off. An
    /// addition of this port, off by default; a box already open keeps its labels.</summary>
    public bool KeyHints;

    /// <summary>The longest wait for the movie's OnEndClose before <see cref="EndOverdueFade"/> hides the layer anyway.</summary>
    public const int CloseFadeLimitMs = 500;      // the longest close tween (MessageBoxAlphaTween) is 350 ms
    bool fading;            // the closed box's tween runs: the layer is drawn but idle
    long fadeFromMs;
    bool inCloseCall;       // the movie's closeCurrent runs (a box already hidden ends its close at once)
    bool endCloseSeen;
    object fadeClip;        // the box closeCurrent closed for the fading box's id: its own close tween is the one the fade waits for

    /// <summary>The closed box's tween is drawn (<see cref="CloseFade"/>): the host lets the mouse pass the layer by.</summary>
    public bool Fading => fading;
    /// <summary><see cref="Fading"/> changed.</summary>
    public event Action<bool> FadingChanged;

    /// <summary>The host's fallback for a fade whose OnEndClose did not come (<see cref="CloseFadeLimitMs"/>).</summary>
    public void EndOverdueFade()
    {
        if (fading && NowMs() - fadeFromMs >= CloseFadeLimitMs) EndFade(true);
    }

    /// <summary>The layer hides with no box after it: the boxes the movie still closes (MessageBoxFactory.m_closingMsgbox)
    /// end now (endClosingAll pops each one and its modal backdrop off the stage). The movie puts the box clips and the
    /// backdrop on stage canvases, not under the layer's root, so the root's hide alone leaves them drawn and the backdrop
    /// taking the mouse; the client's hide of the whole movie takes them all.</summary>
    void HideLayer()
    {
        if (!HasRoot) return;
        form.EndClosing();
        form.SetVisible(false);
    }

    /// <summary>The fade is over: hidden (<paramref name="hide"/>) or a new box took the layer; the draw layer follows.</summary>
    void EndFade(bool hide)
    {
        if (!fading) return;
        fading = false;
        fadeClip = null;
        if (hide)
        {
            HideLayer();
            shownModal = false;
            UpdateDrawLayer();
        }
        FadingChanged?.Invoke(false);
        if (hide) MessageBoxQueue.NotifyShownChanged();    // the layer hid: listeners that read Fading see it end
    }

    /// <summary>FUN_1419f8270: no box is shown.</summary>
    public bool IsIdle => count == 0;

    /// <summary>PlaySystemSound (the box's sound on open, dialog_close on close); the host has no UI audio.</summary>
    public Action<string> PlaySound = _ => { };

    /// <summary>Feature 0x61 (FillObj's rbmerat member).</summary>
    public bool RbMerat;

    /// <summary>s_143af3ba8 (uimessagebox.cpp:62): opening / closing a "gameexit" box ref-counts UIBannerAdvertisingDialog (0x4eca).</summary>
    public const string GameExitTag = "gameexit";

    /// <summary>The shown box takes no answer while the connection is being taken up again (<see cref="InputBlock.ConnectionHeld"/>):
    /// its request would be dropped, so it waits for the resume. The window's close box still answers.</summary>
    public bool HeldByConnection =>
        data != null && !string.Equals(data.Extra, GameExitTag, StringComparison.Ordinal) && InputBlock.ConnectionHeld();
    /// <summary>s_143af3c20 / s_143af3c80 / s_143af3cf0 (uimessagebox.cpp:908, 963, 1033): plain tags.</summary>
    public const string ForceLoginTag = "forcelogin", UnlockCashTag = "unlockcash", StudyBindPetTag = "studyBindPet";
    /// <summary>s_143af3d98 / s_143af3da0 (uimessagebox.cpp:1165, 1177): two-token "dont ask" checkbox tags.</summary>
    public const string UseFunctionItemAskTag = "use_function_item_ask", CurrencyOverflowAskTag = "currency_overflow_ask";

    /// <summary>UIBannerAdvertisingDialog::FUN_141031260 (AddRefShow, uimessagebox.cpp:747-749) when a "gameexit" box opens.</summary>
    public Action ShowBannerAdvertising;
    /// <summary>UIBannerAdvertisingDialog::FUN_1410312d0 (ReleaseHide, uimessagebox.cpp:775-777) when a "gameexit" box closes.</summary>
    public Action HideBannerAdvertising;

    /// <summary>HandleGameexitButton @0x1419fb480, button 0: SendRequestQuitAndDisconnect, then PostQuitMessage(0).</summary>
    public event Action GameExit;
    /// <summary>HandleForceloginButton @0x1419fb3c0 (uimessagebox.cpp:1215-1220) outside lobby: switch to login scene (0x6200009),
    /// or run UISceneLogin::FUN_141acf470 if already on the login scene.</summary>
    public event Action ForceLoginReturn;
    /// <summary>HandleUnlockcashButton @0x1419fb8e0 (uimessagebox.cpp:1313-1322), button 0: UICashShopDialog::FUN_1410356f0.</summary>
    public Action UnlockCash;
    /// <summary>HandleItemlockConfirmButton @0x1419fd0d0 (uimessagebox.cpp:1658-1665), button 0: CItemLockManager::SendRequestItemLockMode3.</summary>
    public Action ItemLockConfirm;
    /// <summary>HandleBannerCloseButton @0x1419ff7d0 (uimessagebox.cpp:2257-2269), button 0: return local player to idle (state 1).</summary>
    public Action BannerClose;
    /// <summary>HandleRpsGameRequestButton @0x1419ffb20 (uimessagebox.cpp:2304-2330): button (0 accepts, else declines) and arg 0 (requester name).</summary>
    public Action<int, string> AnswerRpsRequest;
    /// <summary>HandleCoupleDanceRequestButton @0x1419fff10 (uimessagebox.cpp:2353-2385): button (0 accepts, else declines), arg 0 (round) and arg 1 (requester id).</summary>
    public Action<int, uint, long> AnswerCoupleDanceRequest;
    /// <summary>FUN_1419fa910 (uimessagebox.cpp:1168-1173): saves CGameOption::GetEtc()->m_nFuncItemAsk = GetServerTime() and SaveCharacterSettings.</summary>
    public Action SaveDontAskFuncItem;
    /// <summary>FUN_1419fa910 (uimessagebox.cpp:1180-1185): saves CGameOption::GetEtc()->m_nCurrencyAsk = GetServerTime() and SaveCharacterSettings.</summary>
    public Action SaveDontAskCurrencyOverflow;
    /// <summary>FUN_1419fc810 (uimessagebox.cpp:1536-1558): opens the type 0x1a "currency_overflow_ask" box when use_function_item has arg 0 != 0
    /// (item uid, arg 1 currency name, arg 2 overflow amount).</summary>
    public Action<long, string, long> OpenCurrencyOverflowAsk;
    /// <summary>MS2InputService::GetPadKind for the input select list (FillInputSelectList); null = no pad.</summary>
    public Func<int> PadKind;
    /// <summary>CFeatureManager::IsFeatureEnabled (uimessagebox.cpp:1196): feature 0xd4 gates "destroy_doll_item".</summary>
    public Func<int, bool> FeatureEnabled;
    /// <summary>HandleDestroyDollItemButton @0x1419fc140 (uimessagebox.cpp:1416-1447): checked yes sends FittingDoll mode 9 and plays default UI material sound.</summary>
    public Action<long> DestroyDollItem;

    /// <summary>HandleUseBindFuncItemButton's yes (uimessagebox.cpp:1868): the box's item uid used again with bConfirmed
    /// (UseItem(item, 1)); false when the inventory no longer has the item. Null: the item is not found.</summary>
    public Func<long, bool> UseBindFuncItem;
    /// <summary>HandleUseBindItemSkillButton's yes (uimessagebox.cpp:1836): the box's item uid and skill id; false when the item,
    /// the skill's level 1 row or the record is missing, else MyPC::vfunc_102's result. Null: no local player (0).</summary>
    public Func<long, uint, bool> UseBindItemSkill;
    /// <summary>HandleLearnEmotionButton's OK: the box's item uid (the local player test, FindItemByUid and
    /// Unk_Inventory::SendEmotion, <see cref="InventoryController.ConfirmLearnEmotion"/>).</summary>
    public Action<long> LearnEmotion;
    /// <summary>HandleSummonBindPetButton past the record test, with the box's item uid and the button
    /// (<see cref="InventoryController.ConfirmSummonBindPet"/>): the handler's result. Null: nothing is used (1).</summary>
    public Func<long, int, bool> SummonBindPet;
    /// <summary>HandleLearnSkillButton's OK: the box's item uid (the local player test, FindItemByUid and the job system's
    /// RequestSkill, <see cref="InventoryController.ConfirmLearnSkill"/>).</summary>
    public Action<long> LearnSkill;
    /// <summary>use_function_item's yes: FindItemByUid of the box's item uid and FUN_140a63880(item, "")
    /// (<see cref="InventoryController.ConfirmUseFunctionItem"/>).</summary>
    public Action<long> UseFunctionItem;
    /// <summary>The guild name box's use (HandleChangeGuildNameButton): the box's item uid and the name; false keeps the box.</summary>
    public Func<long, string, bool> UseGuildNameItem;
    /// <summary>CBanTextChecker::CheckGuildName (CommonString GetChecker): null when the name passes, else its message.</summary>
    public Func<string, string> CheckGuildName;
    /// <summary>ShowSystemNotice(text, 1, 1).</summary>
    public Action<string> SystemNotice;

    /// <summary>HandleUseBindEquipItemButton's yes (uimessagebox.cpp:1885): the box's item uid, arg 0 (the slot) and arg 1 (the
    /// layer) put on again with the binding skip (RequestEquipItem(item, a0, a1, 1)): its result, or null when the inventory
    /// no longer has the item. Null hook: the item is not found.</summary>
    public Func<long, uint, uint, int?> UseBindEquipItem;
    /// <summary>HandleUseBindEquipItemButton's end (uimessagebox.cpp:1899): the box's item uid and nResult (0 for the no, else
    /// the yes's RequestEquipItem), for the auto-equip's pending item (<see cref="AutoEquip.OnBindEquipAnswered"/>).</summary>
    public Action<long, int> BindEquipAnswered;

    /// <summary>HandleUseBindGemEquipItemButton's yes (uimessagebox.cpp:1907): the box's item uid and arg 0 (the gem slot) put
    /// on with the binding skip (EquipGem(item, a0, 1)); false when the inventory no longer has the item.</summary>
    public Func<long, int, bool> UseBindGemEquipItem;

    /// <summary>HandleRemakeOptionScrollBindPetButton past the box's data (uimessagebox.cpp:1809): the button, the box's item uid
    /// and arg 0 (the remake target), answered by <see cref="ItemRemakeScrollDialogController.AnswerBindPet"/>; false keeps
    /// the box. Null: no local player (0).</summary>
    public Func<int, long, long, bool> RemakeOptionScrollBindPet;
    /// <summary>HandleTrainingBindPetButton past the box's data (uimessagebox.cpp:1751): the button and the box's item uid, answered
    /// by <see cref="ItemPetTrainingDialogController.AnswerBindPet"/>; false keeps the box. Null: no local player (0).</summary>
    public Func<int, long, bool> TrainingBindPet;
    /// <summary>HandleComposeBindPetButton @0x1419fd260 past the box's data (uimessagebox.cpp:1689): the button and the box's item
    /// uid, answered by <see cref="PetSystemDialogController.AnswerBindPet{T}"/> on the compose page; false keeps the box. Null: no
    /// local player (0, checked before the button).</summary>
    public Func<int, long, bool> ComposeBindPet;
    /// <summary>HandleEvolutionBindPetButton @0x1419fd4a0 past the box's data (uimessagebox.cpp:1720): the button and the box's
    /// item uid, answered by <see cref="PetSystemDialogController.AnswerBindPet{T}"/> on the evolution page (OnPetEnchant(1)); false
    /// keeps the box. Null: no local player (0, checked before the button).</summary>
    public Func<int, long, bool> EvolutionBindPet;
    /// <summary>HandleStudyBindPetButton @0x1419fd830 past the box's data (uimessagebox.cpp:1778), the exe's answer to
    /// "remakeOptionBindPet": the button and the box's item uid, answered by <see cref="PetSystemDialogController.AnswerBindPet{T}"/>
    /// on the remake option page (FUN_140b95280(1)); false keeps the box. Null: no local player (0, checked before the button).</summary>
    public Func<int, long, bool> RemakeOptionBindPet;

    /// <summary>CPartyManager::SendPartyMode2(answer): HandlePartyinviteButton's answer to the last invite.</summary>
    public Action<int> AnswerPartyInvite;

    /// <summary>s_143af3c38 (uimessagebox.cpp:53): the tag of OnRecommend's home vote box (uicommon.cpp:343).</summary>
    public const string ConfirmCommendTag = "confirmCommend";
    /// <summary>FUN_140710590 of SendRequestCube's RequestCube 0x19 (the home vote).</summary>
    public Action SendHomeVote;

    /// <summary>s_143af3c48 (uimessagebox.cpp:66): the tag of Guild 0x28's guild arena matched box (guildmanager.cpp:2400).</summary>
    public const string GuildArenaJoinTag = "guildArenaJoin";
    /// <summary>CGuildManager::SendPVPMode3: HandleGuildArenaJoinButton's yes (uimessagebox.cpp:1494-1498).</summary>
    public Action SendGuildArenaJoin;

    /// <summary>s_143af3c50 (uimessagebox.cpp:68): the tag of Pvp 11's arena matched box (scenestategame.cpp:5044, DAT_143ae7a08).</summary>
    public const string IndividualArenaJoinTag = "individualArenaJoin";
    /// <summary>CPVPManager::SendCancelRequest: OnConfirmCancelPvpRequest's yes (the arena join).</summary>
    public Action SendCancelPvpRequest;

    /// <summary>CGuildManager::SendGuildMode5(accept): HandleGuildinviteButton's answer to the invite received.</summary>
    public Action<bool> AnswerGuildInvite;

    /// <summary>HandleCoupleEmotionButton @0x1419ff870 (uimessagebox.cpp:2273): the button, the box's emotion (argument 0,
    /// FUN_141a02e90) and the asker's character id (argument 1, FUN_141a02f10); CoupleEmotionInbound.Answer takes them.</summary>
    public Action<int, uint, long> AnswerCoupleEmotion;

    /// <summary>CNetworkService::SendRecallUserReply(accept) (networkservice.cpp:522): HandleRecallconfirmButton's answer, button 0 accepts.</summary>
    public Action<bool> AnswerRecallUser;
    /// <summary>FUN_140710590 of HandleRecallscrollconfirmButton's RecallScroll (<see cref="RecallScrollConfirm.Accept"/>).</summary>
    public Action<Ms2.Net.Packets.RecallScrollAccept> SendRecallScroll;

    /// <summary>HandleRequestTradeExButton @0x1419fbc40 (uimessagebox.cpp:1503): the trade request box's answer, its argument 0
    /// (the requester's id, FUN_141a02f10(0, 0)) and yes (button 0) to FUN_14185b8e0.</summary>
    public Action<long, bool> RequestTradeAnswer;

    /// <summary>HandleTradeInButton @0x1419fe940 (uimessagebox.cpp:2042), the trade count box's yes: the box's item uid and
    /// the count typed (_wtoi of the tag's second token). The handler does the count check (FUN_141a002b0) and the add.</summary>
    public Action<long, int> TradeIn;

    /// <summary>FUN_141a002b0 (uimessagebox.cpp:2390): validates the item count of the sell, sell confirm and drop boxes; when unset, true.</summary>
    public Func<long, int, bool> ItemCountValid;

    /// <summary>HandleDropButton @0x1419fe790 (uimessagebox.cpp:2008), the drop box's yes: the item uid and the count typed (the
    /// plain "drop" tag gives 1). The handler does the count check and the request.</summary>
    public Action<long, int> DropItem;

    /// <summary>HandleDestroyItemButton @0x1419fba50 (uimessagebox.cpp:1352), the destroy box's yes: the box's item uid.</summary>
    public Action<long> DestroyItem;

    /// <summary>HandleDropButton @0x1419fe790 (uimessagebox.cpp:2008): no record, 1; the yes passes the box's item uid and the
    /// count on (the handler checks the count, FUN_141a002b0, and sends SendRequestItemInventoryMode4); 1.</summary>
    bool HandleDropButton(int button, int count)
    {
        if (data == null) return true;
        if (button == 0) DropItem?.Invoke(data.ItemUid, count);
        return true;
    }

    /// <summary>HandleDestroyItemButton @0x1419fba50 (uimessagebox.cpp:1352): no record, 1; the yes passes the box's item uid on
    /// (the handler finds the item and sends SendRequestItemInventoryMode5); 1. The local player check (none: 1) is the host's.</summary>
    bool HandleDestroyItemButton(int button)
    {
        if (data == null) return true;
        if (button == 0) DestroyItem?.Invoke(data.ItemUid);
        return true;
    }

    /// <summary>HandleSellButton @0x1419fe830 (uimessagebox.cpp:2024), the sell quantity box's yes (after closing the box):
    /// the item uid and count to pass to SellItem (:670).</summary>
    public Action<long, int> SellItem;

    /// <summary>HandleSellConfirmButton @0x1419fea00 (uimessagebox.cpp:2070), the sell confirmation box's yes: the item uid
    /// and count to pass to RequestSellItem.</summary>
    public Action<long, int> SellConfirm;

    /// <summary>A tag this port has no handler for (HandlePlainTag / FUN_1419fa910's other tags).</summary>
    public event Action<int, string> UnportedTag;

    bool HasRoot => Host?.Entity != null;     // m_30

    /// <summary>The engine's own window, null for the movie alone. A box it does not take is drawn by the movie.</summary>
    public IMessageBoxForm Native;
    readonly MessageBoxMovieForm movie;
    IMessageBoxForm form;      // the one that draws the shown box, or the last one

    public MessageBoxController() => form = movie = new MessageBoxMovieForm(() => Host);

    /// <summary>The engine's window draws the shown box, or the one that closes.</summary>
    public bool DrawnNative => form != movie;

    /// <summary>Another form takes over: what the last one still draws goes.</summary>
    void TakeForm(IMessageBoxForm next)
    {
        if (next == form) return;
        form.EndClosing();
        form.SetVisible(false);
        form = next;
    }

    IMessageBoxForm FormFor(MessageBoxData box) => Native?.Takes(box) == true ? Native : movie;

    /// <summary>The engine's window is given up: the movie draws from now on. A box that waits for its answer opens again there, unless
    /// the window goes with the whole layer.</summary>
    public void DropNative(bool openAgain = true)
    {
        Native = null;
        if (DrawnNative) Redraw(movie, openAgain);
    }

    /// <summary>What decides which form draws a box was changed (an option of the player): the box that is up changes over at once.</summary>
    public void ChooseForm()
    {
        if (data != null && HasRoot && FormFor(data) is var next && next != form) Redraw(next, true);
    }

    /// <summary>The shown box goes from its form to another as it is: what was typed, checked and chosen in it, and the seconds it has
    /// left. It is the same box, so there is no answer, no sound and no change of the keys.</summary>
    void Redraw(IMessageBoxForm next, bool openAgain)
    {
        var state = StateOfShown();
        if (state != null)
        {
            endCloseSeen = false;
            inCloseCall = true;
            try { form.Close(data.Id, 1); }      // without an answer; its line gives the keys back
            finally { inCloseCall = false; }
        }
        TakeForm(next);
        if (state is not { } kept || !openAgain) return;
        // the countdown goes on from the second it showed; the box itself keeps its times
        var box = data;
        var (seconds, armed) = (box.Timer.Sec, box.Timer.Armed);
        if (secondsLeft is { } left) (box.Timer.Sec, box.Timer.Armed) = (left, -1);
        form.Open(box, FieldsOf(box), KeyHints);
        (box.Timer.Sec, box.Timer.Armed) = (seconds, armed);
        if (data != box) return;        // its time was up as it opened
        form.SetVisible(true);
        form.Restore(form.Current, kept);
    }

    /// <summary>What the player did in the shown box so far, null without one.</summary>
    internal BoxState? StateOfShown() => data != null && HasRoot && form.Current is { } shown ? form.StateOf(shown) : null;

    /// <summary>The box that came back from the queue takes what stood in it when another one took its place.</summary>
    internal void PutBack(MessageBoxData box)
    {
        var left = box.Left;
        box.Left = null;
        if (left is { } state && data == box && form.Current is { } shown) form.Restore(shown, state);
    }

    Dictionary<string, object> FieldsOf(MessageBoxData box) =>
        box.FillObj(MessageBoxQueue.AllModaless(), RbMerat, Host.Model, k => Host?.Player?.Translate?.Invoke(k) ?? k, PadKind?.Invoke() ?? 0);

    /// <summary>ShowMessage @0x1419f7ff0.</summary>
    public int ShowMessage(MessageBoxData box)
    {
        if (!HasRoot) return 0;
        if (IsSameBox(box)) return 0;
        closing = false;
        bool tookOver = !IsIdle;
        if (tookOver) CloseCurrent(0, replacing: true);
        Open(box, tookOver);
        return 1;
    }

    /// <summary>FUN_1419f8120: the current box closes (with 1 while CloseAll runs).</summary>
    public void CloseBox()
    {
        CloseCurrent(closing ? 1 : 0);
    }

    /// <summary>CloseAll @0x1419f8170.</summary>
    public void CloseAll(int result)
    {
        if (HasRoot)
        {
            closing = true;
            form.CloseAll(result);
        }
        KeyInput.MoveAndAttack(true, TypeId);      // FUN_1419f88e0(1) (uimessagebox.cpp:597), with or without the movie
    }

    /// <summary>ShowIfIdle @0x1419f81f0: replaces the shown box (the name is the decomp's; it returns when idle).</summary>
    public void ShowIfIdle(MessageBoxData box)
    {
        if (IsIdle) return;
        CloseCurrent(0, replacing: true);
        Open(box, true);
    }

    /// <summary>UpdateErrorMessage @0x1419f82b0.</summary>
    public void UpdateErrorMessage(string text)
    {
        if (HasRoot) form.SetError(text);
    }

    /// <summary>UpdateMessage @0x1419f8370.</summary>
    public void UpdateMessage(string text)
    {
        if (!HasRoot) return;
        if (data != null) data.Msg = text;
        form.SetMessage(text);
    }

    /// <summary>IsSameBox @0x1419f84c0: the same non-empty tag, or the same callback.</summary>
    bool IsSameBox(MessageBoxData box)
    {
        if (box == null || data == null) return false;
        if (box.Extra.Length > 0 && data.Extra.Length > 0 && data.Extra == box.Extra) return true;
        return box.Callback != null && data.Callback != null && box.Callback == data.Callback;
    }

    /// <summary>FUN_1419f8ec0: the layer comes to the front, the box's sound plays, "gameexit" ref-counts the banner
    /// advertising dialog (uimessagebox.cpp:745-750), FillObj goes to the movie's open, and the layer shows.</summary>
    void Open(MessageBoxData box, bool tookOver)
    {
        count = 1;
        data = box;
        graceArmed = false;
        secondsLeft = null;
        if (Unasked(tookOver)) StartInputGrace();
        EndFade(false);       // a box that opens in the fade takes the layer as it is (drawn)
        if (box.Sound.Length > 0) PlaySound(box.Sound);
        if (data == null) return;
        if (string.Equals(data.Extra, GameExitTag, StringComparison.Ordinal))
            ShowBannerAdvertising?.Invoke();
        bool allModaless = MessageBoxQueue.AllModaless();
        shownModal = !(data.Modaless && allModaless);
        UpdateDrawLayer();
        var obj = FieldsOf(data);
        TakeForm(FormFor(data));
        form.Open(data, obj, KeyHints);
        SetShown(true);
        if (graceArmed) StartInputGrace();     // from when the box stands there: a slow open would use the time up, and the presses made in it come after it
    }

    /// <summary>UI id 0x4e48, vfunc_48: the layer this box takes in s_keyInput.</summary>
    public const int TypeId = 0x4e48;

    /// <summary>vfunc_8 (@0x1419f73d0): vfunc_47(visible == 0), then the root's visibility.</summary>
    void SetShown(bool visible, bool replacing = false)
    {
        KeyBlock(!visible);
        if (visible || replacing) form.SetVisible(visible);
        else HideLayer();
        MessageBoxQueue.NotifyShownChanged();
    }

    /// <summary>vfunc_47 (@0x1419f7f00, uimessagebox.cpp:549): <paramref name="release"/> is its bBlock (1 gives the layers back).
    /// With a box (m_data): the move channel unless every queued box and this one have m_20c (FUN_14151f8b0, FUN_141a03050), the
    /// attack channel unless every queued box and this one are modaless (FUN_14151f9c0, IsModaless); without one, both
    /// (FUN_141901470). The client asks the same question at the give back, so a queue that changed since the take (a blocking box
    /// dropped while a free one shows) leaves the layer held for good. Ours gives back whatever is held: nothing shows then.</summary>
    void KeyBlock(bool release)
    {
        if (release || data == null) { KeyInput.MoveAndAttack(release, TypeId); return; }
        if (!MessageBoxQueue.AllNoInputBlock() || !data.NoInputBlock) KeyInput.Move(false, TypeId);
        if (!MessageBoxQueue.AllModaless() || !data.Modaless) KeyInput.Attack(false, TypeId);
    }

    protected internal override void GiveKeys() { if (!IsIdle) KeyInput.MoveAndAttack(true, TypeId); }

    /// <summary>ResetAfterClose @0x1419f9110: hides, releases the banner advertising ref for "gameexit" (uimessagebox.cpp:773-778), and resets.</summary>
    void ResetAfterClose(bool tweening = false, object clip = null, bool replacing = false)
    {
        bool fade = false;
        if (!IsIdle)
        {
            fade = tweening && CloseFade && HasRoot && !replacing;
            if (fade) KeyBlock(true);      // vfunc_8(0)'s key part now; the hide waits for the movie's OnEndClose
            else SetShown(false, replacing);
            PlaySound("dialog_close");
        }
        if (data != null && string.Equals(data.Extra, GameExitTag, StringComparison.Ordinal))
            HideBannerAdvertising?.Invoke();
        data?.ReleaseItems(Host?.Model);     // the record's last reference goes with m_data (~CMsgBoxDataItem's DestroyItemInfoSlot)
        data = null;
        count = 0;
        closing = false;
        if (fade)
        {
            fading = true;
            fadeClip = clip;
            fadeFromMs = NowMs();
            FadingChanged?.Invoke(true);
            MessageBoxQueue.NotifyShownChanged();    // idle now: a banner the box hid comes back over the tween
            return;
        }
        shownModal = false;
        UpdateDrawLayer();
        MessageBoxQueue.NotifyShownChanged();
    }

    /// <summary>FUN_1419f9250 (@0x1419f9250, uimessagebox.cpp:787-801): the movie closes the current box
    /// (closeCurrent(id, result)), saves a modaless box's position (SaveModalessPosition), then the layer resets.
    /// A box that closes with no box replacing it (<paramref name="replacing"/> false) and no <see cref="CloseFade"/> closes
    /// in the movie at once (closeCurrent(id, 1) takes its close tween out): the client's hide of the movie hides that tween,
    /// and the box clip is not under the layer's root here. A replaced box starts its tween and the movie's open of the new box
    /// ends it at once (MessageBoxFactory.open runs endClosingAll), as in the client; the layer stays shown.</summary>
    void CloseCurrent(int result, bool replacing = false)
    {
        bool tweening = false;
        object clip = null;
        if (HasRoot && data != null)
        {
            data.ReArm();                                  // FUN_141a03470: the countdown's seconds left keep running
            endCloseSeen = false;
            inCloseCall = true;
            object ret;
            int movieResult = result == 0 && !CloseFade && !replacing ? 1 : result;
            try { ret = form.Close(data.Id, movieResult); }
            finally { inCloseCall = false; }
            tweening = movieResult == 0 && ret != null && !endCloseSeen;
            clip = ret;
            if (data.Modaless && ret != null)
            {
                var (x, y) = form.PlaceOf(ret);
                MessageBoxData.SaveModalessPosition((float)x, (float)y, (float)Host.Player.StageW, (float)Host.Player.StageH);
            }
        }
        ResetAfterClose(tweening, clip, replacing);
    }

    /// <summary>vfunc_28 @0x1419f7980: OnClick(button, sID, tag, box); OnTopMostLayer is the layer order (one layer here).
    /// OnChangeTime and OnPopupTimerComplete are the timed boxes' countdown (CMsgBoxData); onHyperLinkClick
    /// (uimessagebox.cpp:535-543) opens the box's link in the external browser. OnPopupTimerComplete's UIMsg 2002 (the extra text) goes to a listener that implements
    /// IMessageBoxTimerListener; a group tag's UIMsg 0x7d1 goes to an IMessageBoxGroupListener (HandleTag).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (string.Equals(name, "OnClick", StringComparison.OrdinalIgnoreCase))
        {
            if (args.Length >= 3)
            {
                int button = (int)Avm2.Rt.ToNumber(args[0]);
                uint id = (uint)Avm2.Rt.ToNumber(args[1]);
                string tag = Avm2.Rt.ToString(args[2]) ?? "";
                object extra = args.Length > 3 ? args[3] : null;
                if (data != null) data.ClickedTag = tag;
                OnClick(button, id, tag, extra);
            }
            return true;
        }
        if (string.Equals(name, "OnChangeTime", StringComparison.OrdinalIgnoreCase))
        {
            if (data != null && args.Length >= 1)
            {
                secondsLeft = (int)Avm2.Rt.ToNumber(args[0]);
                data.OnChangeTime(HasRoot, secondsLeft.Value, form.SetMessage);
            }
            return true;
        }
        if (string.Equals(name, "onHyperLinkClick", StringComparison.OrdinalIgnoreCase))
        {
            // no box: 0; else m_data->GetLinkUrl() to FUN_1418fe1c0 (the external browser) when not empty
            if (data == null) return false;
            if (data.LinkUrl.Length > 0) Host?.Model?.OpenExternalWeb?.Invoke(data.LinkUrl);
            return true;
        }
        if (string.Equals(name, "OnTopMostLayer", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(name, "OnEndClose", StringComparison.OrdinalIgnoreCase))
        {
            // the closed box's tween is over (OpenCloseTween.onCloseComplete); the client takes no action on it here, as
            // its layer is already hidden. With CloseFade the layer hides now. The call names no box, so one from a box closed
            // earlier comes while the fading box is still drawn. Every close tween of the movie (OpenCloseTween 100 ms,
            // MessageBoxAlphaTween 350 ms) ends at alpha 0 and its onComplete makes the call, so a call while the
            // fading box's alpha is above 0 is not its own and is let go (CloseFadeLimitMs still ends the fade).
            if (inCloseCall) endCloseSeen = true;
            else if (!(fading && fadeClip != null && form.AlphaOf(fadeClip) > 0)) EndFade(true);
            return true;
        }
        if (string.Equals(name, "OnPopupTimerComplete", StringComparison.OrdinalIgnoreCase))
        {
            if (data == null) return false;
            data.OnPopupTimerComplete(HasRoot);
            if (data.Listener is IMessageBoxTimerListener tl) tl.OnTimerComplete(this, data.Extra);
            return false;
        }
        return false;
    }

    /// <summary>FUN_1419f9410: a callback box calls its delegate; any other goes to its listener and the tag handlers, and
    /// closes when a handler used it or the listener did not.</summary>
    public void OnClick(int button, uint id, string tag, object extra)
    {
        playerInput++;
        if (!closing) answeredMs = NowMs();
        try { Click(button, id, tag, extra); }
        finally { playerInput--; }
    }

    void Click(int button, uint id, string tag, object extra)
    {
        if (data == null || data.Id != id)
        {
            MessageBoxQueue.Next();
            return;
        }
        bool close = closing;
        var box = data;
        box.Answered = true;
        SyncCheckboxes(box, extra);
        if (box.HasCallback)
        {
            if (box.InvokeCallback(button, extra))
            {
                if (box == data) MessageBoxQueue.Next();
                else MessageBoxQueue.Remove(box);
            }
        }
        else
        {
            bool handled = true;
            if (data.Listener is { } l) handled = l.OnMessageBox(this, button, tag);
            bool consumed = HandleTag(button, tag, extra);
            if (tag == "rankArenaJoin" && !handled && !closing) return;
            if (consumed || !handled) close = true;
        }
        if (close && !MessageBoxQueue.IsIdle)
        {
            var next = MessageBoxQueue.Current();
            if (next != null)
            {
                if (next.Id == id) MessageBoxQueue.Next();
                else MessageBoxQueue.Remove(box);
            }
        }
    }

    /// <summary>FUN_1419f97a0: the tag handlers; true when the box is used up (a type 0 box always is). A tag no handler
    /// takes goes to the box's listener as UIMsg 0x7d1 once for each of "groupEdit", "groupList" and "groupExit" it holds
    /// (uimessagebox.cpp:872-890), with the button and the box's movie object, when the listener takes that message
    /// (<see cref="IMessageBoxGroupListener"/>).</summary>
    bool HandleTag(int button, string tag, object extra)
    {
        if (data == null) return true;
        if (tag.Length == 0) return !IsIdle;
        var box = data;
        if (HandlePlainTag(button, tag)) return true;
        if (HandleArgTag(button, tag)) return true;
        if (box.Listener is IMessageBoxGroupListener g)
            foreach (var group in GroupTags)
                if (tag.Contains(group, StringComparison.Ordinal)) g.OnGroupMessage(this, group, button, extra);
        return box.Type == 0;
    }

    static readonly string[] GroupTags = { "groupEdit", "groupList", "groupExit" };   // s_143af3c00, s_143af3c08, s_143af3c10

    /// <summary>ASObj::GetDropdownMenu(member) then ASDropdownMenu::GetSelectedLabel (@0x1422dfe00, asdropdownmenu.cpp:191):
    /// the chosen row, "" for none; null when the box has no such list.</summary>
    public string DropdownLabel(object movieBox, string member) => form.Choice(movieBox, member);

    /// <summary>HandlePlainTag @0x1419f9ba0 (uimessagebox.cpp:899-1089): every plain tag of the retail client. Tags not
    /// handled here (and carrying no "," token) raise <see cref="UnportedTag"/> unless the box has a listener (whose tags,
    /// such as "expelMember:name" / "changeChief:name", OnClick already delivered). "studyBindPet" (s_143af3cf0, :1033-1036)
    /// explicitly does nothing and returns false in the exe.</summary>
    internal bool HandlePlainTag(int button, string tag)
    {
        if (tag == ForceLoginTag)                                           // s_143af3c20 (uimessagebox.cpp:908)
            return HandleForceloginButton();
        if (tag == "gameexit")
            return HandleGameexitButton(button);
        if (tag == UnlockCashTag)                                           // s_143af3c80 (uimessagebox.cpp:963)
            return HandleUnlockcashButton(button);
        if (tag == ItemLockDialogController.ConfirmTag)                     // s_143af3cb8 (uimessagebox.cpp:998)
            return HandleItemlockConfirmButton(button);
        if (tag == StudyBindPetTag)                                         // s_143af3cf0 (uimessagebox.cpp:1033-1036): exe does nothing
            return false;
        if (tag == MicrogameManager.BannerCloseTag)                         // s_143af3d30 (uimessagebox.cpp:1072)
            return HandleBannerCloseButton(button);
        if (tag == MicrogameManager.RpsRequestTag)                          // s_143af3d38 (uimessagebox.cpp:1077)
            return HandleRpsGameRequestButton(button);
        if (tag == MicrogameManager.DanceRequestTag)                        // s_143af3d40 (uimessagebox.cpp:1082)
            return HandleCoupleDanceRequestButton(button);
        if (tag == "useBindFuncItem")
            return HandleUseBindFuncItemButton(button);
        if (tag == "useBindEquipItem")
            return HandleUseBindEquipItemButton(button);
        if (tag == Ms2.Ui.Skills.ItemSkillBind.Tag)                        // s_143af3d08 (uimessagebox.cpp:1048-1052)
            return HandleUseBindItemSkillButton(button);
        if (tag == CharNameChange.ConfirmTag)          // s_143af3ca8 (:988)
            return HandleConfirmChangeCharNameButton(button);
        if (tag == "useBindGemEquipItem")
            return HandleUseBindGemEquipItemButton(button);
        if (tag == ItemRemakeScrollDialogController.BindPetTag)              // s_143af3d00 (uimessagebox.cpp:1042-1046)
            return HandleRemakeOptionScrollBindPetButton(button);
        if (tag == ItemPetTrainingDialogController.BindPetTag)             // s_143af3ce8 (uimessagebox.cpp:1028-1032)
            return HandleTrainingBindPetButton(button);
        if (tag == PetComposePage.BindPetTag)                              // s_143af3cd8 (uimessagebox.cpp:1018-1022)
            return data == null || (ComposeBindPet?.Invoke(button, data.ItemUid) ?? false);
        if (tag == PetEvolutionPage.BindPetTag)                            // s_143af3ce0 (uimessagebox.cpp:1023-1027)
            return data == null || (EvolutionBindPet?.Invoke(button, data.ItemUid) ?? false);
        if (tag == PetRemakeOptionPage.BindPetTag)                         // s_143af3cf8 (uimessagebox.cpp:1037-1041)
            return data == null || (RemakeOptionBindPet?.Invoke(button, data.ItemUid) ?? false);
        if (tag == InventoryController.LearnSkillTag)                      // s_143af3c88 (uimessagebox.cpp:968-972)
            return HandleLearnSkillButton(button);
        if (tag == InventoryController.LearnEmotionTag)                    // s_143af3ca0 (uimessagebox.cpp:983-987)
            return HandleLearnEmotionButton(button);
        if (tag == PetItemUse.BindBoxTag)                                  // s_143af3cd0 (uimessagebox.cpp:1013-1016)
            return HandleSummonBindPetButton(button);
        if (tag == InventoryController.UseFunctionItemTag)                 // s_143af3c90 (uimessagebox.cpp:973-977)
            return HandleUseFunctionItemButton(button);
        if (tag.StartsWith(PartyInviteBox.Tag, StringComparison.Ordinal))   // strTag.Find("partyinvite") == 0
            return HandlePartyinviteButton(button);
        if (tag == RecallUserBox.Tag)
            return HandleRecallconfirmButton(button);
        if (tag == GuildInviteBox.Tag)
            return HandleGuildinviteButton(button);
        if (tag == "requestTradeEx")
            return HandleRequestTradeExButton(button);
        if (tag == GuildArenaJoinTag)                                      // s_143af3c48 (uimessagebox.cpp:935)
            return HandleGuildArenaJoinButton(button);
        if (tag == IndividualArenaJoinTag)                                 // s_143af3c50 (uimessagebox.cpp:938-942)
            return OnConfirmCancelPvpRequest(button);
        if (tag == ConfirmCommendTag)                                      // s_143af3c38 (uimessagebox.cpp:923-927)
            return HandleConfirmCommendButton(button);
        if (tag == RecallScrollNotifyController.ConfirmTag)
            return HandleRecallscrollconfirmButton(button);
        if (tag == CoupleEmotionInviteBox.Tag)                             // s_143af3d28 (uimessagebox.cpp:1067-1071)
            return HandleCoupleEmotionButton(button);
        if (tag == "sell")
            return HandleSellButton(button, 1);
        if (tag == "drop")
            return HandleDropButton(button, 1);
        if (tag == "destroy_item")
            return HandleDestroyItemButton(button);
        if (tag == LoginRefusalBox.MaintenanceExitTag)
            return HandleMaintenanceExitButton(button);
        if (tag == LoginRefusalBox.AlreadyReconnectTag)
            return HandleAlreadyReconnectButton(button);
        if (tag == LoginRefusalBox.ExternalBlockTag || tag == LoginRefusalBox.AutoExternalBlockTag)
            return HandleExternalBlockButton(button);
        if (tag == FieldRenameQuit.Tag)                                    // DAT_143ae79f0 (uimessagebox.cpp:903)
            return HandleStartbypassButton(button);
        if (tag.IndexOf(',') < 0 && data?.Listener == null) UnportedTag?.Invoke(button, tag);
        return false;
    }

    /// <summary>FUN_1419fa910 @0x1419fa910 (uimessagebox.cpp:1092-1203): a tag of exactly two tokens split by ","
    /// (FUN_14028cb70(tag, tokens, L",", 2)); false otherwise. All 16 two-token tags of the retail client are handled.</summary>
    internal bool HandleArgTag(int button, string tag)
    {
        var tokens = tag.Split(',');
        if (tokens.Length != 2) return false;
        if (tokens[0] == "tradein") return HandleTradeInButton(button, MessageBoxData.WToI(tokens[1]));
        if (tokens[0] == "usestorein") return HandleUseStoreButton(false, button, MessageBoxData.WToI(tokens[1]));
        if (tokens[0] == "usestoreout") return HandleUseStoreButton(true, button, MessageBoxData.WToI(tokens[1]));
        if (tokens[0] == "swapstorein") return HandleSwapStoreInButton(button, MessageBoxData.WToI(tokens[1]));
        if (tokens[0] == StoreDialogController.SwapStoreOutBox) return HandleSwapStoreOutButton(button, MessageBoxData.WToI(tokens[1]));
        if (tokens[0] == StoreDialogController.DestroyStoreItemBox) return HandleDestroyStoreItemButton(button, tokens[1]);
        if (tokens[0] == "drop") return HandleDropButton(button, MessageBoxData.WToI(tokens[1]));
        if (tokens[0] == "sell") return HandleSellButton(button, MessageBoxData.WToI(tokens[1]));
        if (tokens[0] == "sellconfirm") return HandleSellConfirmButton(button, MessageBoxData.WToI(tokens[1]));
        if (tokens[0] == InvalidNameRename.Tag) return HandleChangeInvalidCharNameButton(button, tokens[1]);
        if (tokens[0] == InventoryController.ChangeGuildNameTag) return HandleChangeGuildNameButton(button, tokens[1]);
        if (tokens[0] == CharNameChange.Tag) return HandleChangeCharNameButton(button, tokens[1]);
        if (tokens[0] == InventoryController.OpenMassiveTag) return HandleOpenMassiveButton(button, tokens[1]);
        if (tokens[0] == UseFunctionItemAskTag)                              // s_143af3d98 (uimessagebox.cpp:1165-1176)
        {
            if (ParseBoolToken(tokens[1]) && button == 0) SaveDontAskFuncItem?.Invoke();
            return HandleUseFunctionItemButton(button);
        }
        if (tokens[0] == CurrencyOverflowAskTag)                             // s_143af3da0 (uimessagebox.cpp:1177-1188)
        {
            if (ParseBoolToken(tokens[1]) && button == 0) SaveDontAskCurrencyOverflow?.Invoke();
            return HandleCurrencyOverflowAskButton(button);
        }
        if (tokens[0] == FittingDollDialogController.DestroyDollItemTag)     // s_143af3db0 (uimessagebox.cpp:1194-1200)
        {
            if (!(FeatureEnabled?.Invoke(0xd4) ?? false)) return false;
            return HandleDestroyDollItemButton(button, tokens[1]);
        }
        if (data?.Listener == null) UnportedTag?.Invoke(button, tag);
        return false;
    }

    static bool ParseBoolToken(string token) =>
        token.Equals("true", StringComparison.OrdinalIgnoreCase) || token == "1";

    /// <summary>HandlePartyinviteButton @0x1419fb930 (uimessagebox.cpp:1326): button 0 accepts (1); any other declines (9),
    /// 12 when the box's countdown pressed the button (GetTimer().m_nButton), 21 while CloseAll closes the boxes.</summary>
    bool HandlePartyinviteButton(int button)
    {
        int result = button == 0 ? Ms2.Net.Packets.PartyInviteAnswer.Accept : Ms2.Net.Packets.PartyInviteAnswer.Decline;
        if (result == Ms2.Net.Packets.PartyInviteAnswer.Decline)
        {
            if (closing) result = Ms2.Net.Packets.PartyInviteAnswer.Busy;
            else if (data != null && data.Timer.Button != 0) result = Ms2.Net.Packets.PartyInviteAnswer.TimedOut;
        }
        AnswerPartyInvite?.Invoke(result);
        return true;
    }

    /// <summary>UIMessageBox::HandleRecallconfirmButton @0x1419fc640 (uimessagebox.cpp:1470): SendRecallUserReply(button == 0).</summary>
    bool HandleRecallconfirmButton(int button)
    {
        AnswerRecallUser?.Invoke(button == 0);
        return true;
    }

    /// <summary>UIMessageBox::HandleGuildArenaJoinButton @0x1419fc710 (uimessagebox.cpp:1494-1499): yes sends CGuildManager::SendPVPMode3.</summary>
    bool HandleGuildArenaJoinButton(int button)
    {
        if (button == 0) SendGuildArenaJoin?.Invoke();
        return true;
    }

    /// <summary>UIMessageBox::OnConfirmCancelPvpRequest @0x1419fcde0 (uimessagebox.cpp:1615): the yes sends CPVPManager::SendCancelRequest
    /// (the arena join); always used up.</summary>
    bool OnConfirmCancelPvpRequest(int button)
    {
        if (button == 0) SendCancelPvpRequest?.Invoke();
        return true;
    }

    /// <summary>HandleGuildinviteButton @0x1419fba00 (uimessagebox.cpp:1342): button 0 accepts, any other (the countdown's
    /// too) declines; 1.</summary>
    bool HandleGuildinviteButton(int button)
    {
        AnswerGuildInvite?.Invoke(button == 0);
        return true;
    }

    /// <summary>HandleRecallscrollconfirmButton @0x1419fcf60 (uimessagebox.cpp:1641): no box, 1; button 0 sends RecallScroll with
    /// the box's slot, name and field; 1.</summary>
    bool HandleRecallscrollconfirmButton(int button)
    {
        if (data == null) return true;
        if (button == 0) SendRecallScroll?.Invoke(RecallScrollConfirm.Accept(data));
        return true;
    }

    /// <summary>UIMessageBox::SendRequestCube @0x1419fc690 (uimessagebox.cpp:1479): the box closes (FUN_14151f200); button 0 sends
    /// RequestCube 0x19 (the home vote); 1 either way.</summary>
    bool HandleConfirmCommendButton(int button)
    {
        MessageBoxQueue.Next();
        if (button == 0) SendHomeVote?.Invoke();
        return true;
    }

    /// <summary>HandleCoupleEmotionButton @0x1419ff870: without the box's data 1; else its emotion and asker to the answer; 1.</summary>
    bool HandleCoupleEmotionButton(int button)
    {
        if (data == null) return true;
        AnswerCoupleEmotion?.Invoke(button, data.ArgUInt(0, 0), data.ArgLong(1, 0));
        return true;
    }

    /// <summary>HandleRequestTradeExButton @0x1419fbc40: the answer (yes on button 0) with argument 0; 1.</summary>
    bool HandleRequestTradeExButton(int button)
    {
        long id = data?.ArgLong(0, 0) ?? 0;
        RequestTradeAnswer?.Invoke(id, button == 0);
        return true;
    }

    /// <summary>HandleUseStoreInButton @0x1419fe240 / HandleUseStoreOutButton @0x1419fe310 (uimessagebox.cpp:1928, :1944): no
    /// record, 1; the yes passes the item uid and the typed count on; 1.</summary>
    bool HandleUseStoreButton(bool take, int button, int count)
    {
        if (data == null) return true;
        if (button == 0) (take ? UseStoreOut : UseStoreIn)?.Invoke(data.ItemUid, count);
        return true;
    }

    /// <summary>HandleSwapStoreInButton @0x1419fe590 (uimessagebox.cpp:1974): no record, 1; the yes passes the box's item uid,
    /// its slot (FUN_141a02c60) and the typed count on; 1.</summary>
    bool HandleSwapStoreInButton(int button, int count)
    {
        if (data == null) return true;
        if (button == 0) SwapStoreIn?.Invoke(data.ItemUid, data.InventorySlot, count);
        return true;
    }

    /// <summary>HandleSwapStoreOutButton @0x1419fe690 (uimessagebox.cpp:1990): no record, 1; the yes passes the box's item uid,
    /// its target inventory slot (FUN_141a02c60) and the typed count on; 1.</summary>
    bool HandleSwapStoreOutButton(int button, int count)
    {
        if (data == null) return true;
        if (button == 0) SwapStoreOut?.Invoke(data.ItemUid, data.InventorySlot, count);
        return true;
    }

    /// <summary>HandleDestroyStoreItemButton @0x1419fbd40 (uimessagebox.cpp:1382): requires checked checkbox token ("true"/"1")
    /// and button 0; deletes the stored item via RequestItemStorage mode 10.</summary>
    bool HandleDestroyStoreItemButton(int button, string checkedToken)
    {
        if (data == null) return true;
        if (ParseBoolToken(checkedToken) && button == 0) DestroyStoreItem?.Invoke(data.ItemUid);
        return true;
    }

    /// <summary>HandleDestroyDollItemButton @0x1419fc140 (uimessagebox.cpp:1416-1447): requires checked checkbox token ("true"/"1")
    /// and button 0; deletes the worn doll item via FittingDoll mode 9 (host checks local player and plot ownership).</summary>
    bool HandleDestroyDollItemButton(int button, string checkedToken)
    {
        if (data == null) return true;
        if (ParseBoolToken(checkedToken) && button == 0) DestroyDollItem?.Invoke(data.ItemUid);
        return true;
    }

    /// <summary>The swapstorein / swapstoreout- count boxes' yes: the item uid, the slot and the count typed.</summary>
    public Action<long, int, int> SwapStoreIn, SwapStoreOut;

    /// <summary>The destroy_store_item box's checked yes: the stored item uid to delete (mode 10).</summary>
    public Action<long> DestroyStoreItem;

    /// <summary>The store count boxes' yes (usestorein / usestoreout): the box's item uid and the count typed.</summary>
    public Action<long, int> UseStoreIn, UseStoreOut;

    /// <summary>HandleTradeInButton @0x1419fe940: no record, 1; the yes passes the item uid and count on; 1.</summary>
    bool HandleTradeInButton(int button, int count)
    {
        if (data == null) return true;
        if (button == 0) TradeIn?.Invoke(data.ItemUid, count);
        return true;
    }

    /// <summary>HandleSellButton @0x1419fe830 (uimessagebox.cpp:2024): no record, 1; on button 0, validates count
    /// (FUN_141a002b0), closes this box (FUN_14151f200) so a follow-up sellconfirm box replaces cleanly, then invokes
    /// <see cref="SellItem"/>; 1.</summary>
    bool HandleSellButton(int button, int count)
    {
        if (data == null) return true;
        if (button == 0)
        {
            long uid = data.ItemUid;
            if (ItemCountValid != null && !ItemCountValid(uid, count)) return true;
            MessageBoxQueue.Next();
            SellItem?.Invoke(uid, count);
        }
        return true;
    }

    /// <summary>HandleSellConfirmButton @0x1419fea00 (uimessagebox.cpp:2070): no record, 1; on button 0, validates count
    /// (FUN_141a002b0), then invokes <see cref="SellConfirm"/> (RequestSellItem); 1.</summary>
    bool HandleSellConfirmButton(int button, int count)
    {
        if (data == null) return true;
        if (button == 0)
        {
            long uid = data.ItemUid;
            if (ItemCountValid != null && !ItemCountValid(uid, count)) return true;
            SellConfirm?.Invoke(uid, count);
        }
        return true;
    }

    /// <summary>HandleMaintenanceExitButton @0x1419fc7d0 (uimessagebox.cpp:1513-1522): button 0 sends RequestQuit and closes the
    /// socket (SendRequestQuitAndDisconnect), restores the display mode (FUN_1416a0e70) and ends the process (PostQuitMessage(0)); 1.</summary>
    bool HandleMaintenanceExitButton(int button)
    {
        if (button == 0) MaintenanceExit?.Invoke();
        return true;
    }
    /// <summary>The maintenanceExit tag's OK (<see cref="HandleMaintenanceExitButton"/>).</summary>
    public event Action MaintenanceExit;

    /// <summary>HandleAlreadyReconnectButton @0x1419fcc70 (uimessagebox.cpp:1572-1577): button 0 connects to the configured server
    /// again (CNetworkService::ConnectToConfiguredServer, networkservice.cpp:458-463), whose RequestLogin sends the login again; 1.</summary>
    bool HandleAlreadyReconnectButton(int button)
    {
        if (button == 0) AlreadyReconnect?.Invoke();
        return true;
    }
    /// <summary>The alreadyReconnect tag's OK: the login again.</summary>
    public event Action AlreadyReconnect;

    /// <summary>GFxSceneService::GetSceneId of the scene shown now (the host's; null reads as no scene, 0).</summary>
    public Func<int> SceneId;

    /// <summary>HandleStartbypassButton @0x1419fb500 (uimessagebox.cpp:1241-1262), the field rename's quit box: the OK in the
    /// login scene shows the 0x20f / 0xd28 box (<see cref="FieldRenameQuit"/>: no BypassKey is kept here) and returns 0; else 1.</summary>
    bool HandleStartbypassButton(int button)
    {
        if (button != 0 || (SceneId?.Invoke() ?? 0) != QuitFlow.LoginSceneId) return true;
        MessageBoxQueue.ShowMessageBox(FieldRenameQuit.NoBypassKeyText(MessageBoxData.Common), 0, null, "");
        return false;
    }

    /// <summary>HandleChangeInvalidCharNameButton @0x1419fecc0 (uimessagebox.cpp:2119-2156), the rename box's buttons
    /// (<see cref="InvalidNameRename.Answer"/>): no record, 1; a name to fix keeps the box with the error under its input
    /// (0); the request (<see cref="RenameInvalidName"/>) or the cancel (<see cref="RenameInvalidNameCancelled"/>), 1.</summary>
    bool HandleChangeInvalidCharNameButton(int button, string name)
    {
        if (data == null) return true;
        var (todo, error) = InvalidNameRename.Answer(button, name, CharacterNameError, MessageBoxData.Common);
        switch (todo)
        {
            case InvalidNameRename.Action.ShowError: UpdateErrorMessage(error); return false;
            case InvalidNameRename.Action.Send: RenameInvalidName?.Invoke(data.ArgLong(0, 0), name); return true;
            default: RenameInvalidNameCancelled?.Invoke(); return true;
        }
    }
    /// <summary>FUN_141276a30, the character name check: its message, null when the name passes (no checker: passes).</summary>
    public Func<string, string> CharacterNameError;
    /// <summary>The rename box's request: the character (argument 0) and the name (SendCharacterManagementMode5).</summary>
    public event Action<long, string> RenameInvalidName;
    /// <summary>The rename box's cancel: FUN_1418f20d0, the character list's input on.</summary>
    public event Action RenameInvalidNameCancelled;

    /// <summary>HandleExternalBlockButton @0x1419fccb0 (uimessagebox.cpp:1581-1611): button 0 reads argument 0 (FUN_141a00450) and
    /// opens its page: 0 the certify page, then the quit as <see cref="HandleMaintenanceExitButton"/>; 1 the identification page; 1.</summary>
    bool HandleExternalBlockButton(int button)
    {
        if (button != 0) return true;
        int type = data?.ArgInt(0, -1) ?? -1;
        if (type == 0) ExternalBlock?.Invoke("http://maplestory2.nexon.com/Auth/Certify", true);
        else if (type == 1) ExternalBlock?.Invoke("http://maplestory2.nexon.com/auth/identification", false);
        return true;
    }
    /// <summary>The externalBlock tags' OK: the page to open, and whether the client quits after it.</summary>
    public event Action<string, bool> ExternalBlock;

    /// <summary>HandleForceloginButton @0x1419fb3c0 (uimessagebox.cpp:1206-1222): in character select (0x620000d), quits
    /// the game and returns false; otherwise returns to the login scene (or runs UISceneLogin::FUN_141acf470 if already there)
    /// and returns true.</summary>
    bool HandleForceloginButton()
    {
        if ((SceneId?.Invoke() ?? 0) == QuitFlow.LobbySceneId)
        {
            GameExit?.Invoke();
            return false;
        }
        ForceLoginReturn?.Invoke();
        return true;
    }

    /// <summary>HandleUnlockcashButton @0x1419fb8e0 (uimessagebox.cpp:1313-1322): button 0 invokes <see cref="UnlockCash"/>; 1.</summary>
    bool HandleUnlockcashButton(int button)
    {
        if (button == 0) UnlockCash?.Invoke();
        return true;
    }

    /// <summary>HandleItemlockConfirmButton @0x1419fd0d0 (uimessagebox.cpp:1658-1665): no record, 1; button 0 sends
    /// CItemLockManager::SendRequestItemLockMode3; 1.</summary>
    bool HandleItemlockConfirmButton(int button)
    {
        if (data == null) return true;
        if (button == 0) ItemLockConfirm?.Invoke();
        return true;
    }

    /// <summary>HandleBannerCloseButton @0x1419ff7d0 (uimessagebox.cpp:2257-2269): button 0 puts the local player back into
    /// idle state (vfunc_59(1, 0, 0, 0)); 1.</summary>
    bool HandleBannerCloseButton(int button)
    {
        if (button == 0) BannerClose?.Invoke();
        return true;
    }

    /// <summary>HandleRpsGameRequestButton @0x1419ffb20 (uimessagebox.cpp:2304-2330): no record, 1; passes button and
    /// requester name (arg 0) to <see cref="AnswerRpsRequest"/>; 1.</summary>
    bool HandleRpsGameRequestButton(int button)
    {
        if (data == null) return true;
        AnswerRpsRequest?.Invoke(button, data.ArgString(0, ""));
        return true;
    }

    /// <summary>HandleCoupleDanceRequestButton @0x1419fff10 (uimessagebox.cpp:2353-2385): no record, 1; passes button,
    /// round (arg 0) and requester id (arg 1) to <see cref="AnswerCoupleDanceRequest"/>; 1.</summary>
    bool HandleCoupleDanceRequestButton(int button)
    {
        if (data == null) return true;
        AnswerCoupleDanceRequest?.Invoke(button, data.ArgUInt(0, 0), data.ArgLong(1, 0));
        return true;
    }

    /// <summary>HandleCurrencyOverflowAskButton @0x1419ffe20 (uimessagebox.cpp:2334-2349): no record, 1; button 0 uses
    /// the box's item via <see cref="UseFunctionItem"/>; 1.</summary>
    bool HandleCurrencyOverflowAskButton(int button)
    {
        if (data == null) return true;
        if (button == 0) UseFunctionItem?.Invoke(data.ItemUid);
        return true;
    }

    /// <summary>HandleGameexitButton @0x1419fb480.</summary>
    bool HandleGameexitButton(int button)
    {
        if (button == 0)
        {
            GameExit?.Invoke();
            return false;
        }
        return true;
    }

    /// <summary>UIMessageBox::FUN_1419fc810 @0x1419fc810 (uimessagebox.cpp:1527-1568), "use_function_item": no record, 1;
    /// on button 0, when arg 0 != 0 opens the currency overflow confirmation box (type 0x1a, string 0x2a7, tag
    /// "currency_overflow_ask"); otherwise uses the box's item (<see cref="UseFunctionItem"/>); 1.</summary>
    bool HandleUseFunctionItemButton(int button)
    {
        if (data == null) return true;
        if (button == 0)
        {
            if (data.ArgInt(0, 0) != 0)
                OpenCurrencyOverflowAsk?.Invoke(data.ItemUid, data.ArgString(1, ""), data.ArgLong(2, 0));
            else
                UseFunctionItem?.Invoke(data.ItemUid);
        }
        return true;
    }

    /// <summary>UIMessageBox::HandleLearnSkillButton @0x1419fb7b0 (uimessagebox.cpp:1294-1309): no box data, 1; the OK (button
    /// 0) sends the skill book item's learn (<see cref="LearnSkill"/>, which tests the local player); 1 either way.</summary>
    bool HandleLearnSkillButton(int button)
    {
        if (data == null) return true;
        if (button == 0) LearnSkill?.Invoke(data.ItemUid);
        return true;
    }

    /// <summary>UIMessageBox::HandleLearnEmotionButton @0x1419fc550 (uimessagebox.cpp:1451-1466): the OK (button 0) closes the
    /// box (FUN_14151f200) and sends the emotion item's learn (<see cref="LearnEmotion"/>); 1 either way.</summary>
    bool HandleLearnEmotionButton(int button)
    {
        if (data == null) return true;
        if (button == 0) LearnEmotion?.Invoke(data.ItemUid);
        return true;
    }

    /// <summary>HandleChangeGuildNameButton @0x1419feeb0 (uimessagebox.cpp:2159): no record, 1. The yes: an empty name
    /// shows common string 0xd as the box's error (UpdateErrorMessage) and keeps it; a name CheckGuildName refuses goes to
    /// the system notice and keeps it; else the item of the box's uid is used with the name (0 without the item).</summary>
    internal bool HandleChangeGuildNameButton(int button, string name)
    {
        if (data == null) return true;
        if (button != 0) return true;
        if (string.IsNullOrEmpty(name)) { UpdateErrorMessage(MessageBoxData.Common(0xd) ?? ""); return false; }
        if (CheckGuildName?.Invoke(name) is { } message) { SystemNotice?.Invoke(message); return false; }
        return UseGuildNameItem?.Invoke(data.ItemUid, name) ?? false;
    }

    /// <summary>HandleOpenMassiveButton @0x1419ff130 (uimessagebox.cpp:2193): no record, 1; the yes (button 0) runs the item's checks
    /// again and uses it with the typed text; a refusal keeps the box (0); another button, 1.</summary>
    internal bool HandleOpenMassiveButton(int button, string text)
    {
        if (data == null) return true;
        if (button != 0) return true;
        return UseOpenMassive?.Invoke(data.ItemUid, text) ?? false;
    }
    /// <summary>The massive portal box's use: the item uid and the typed text; false keeps the box.</summary>
    public Func<long, string, bool> UseOpenMassive;

    /// <summary>HandleChangeCharNameButton @0x1419feae0 (uimessagebox.cpp:2086): no record, 1; see <see cref="CharNameChange.Answer"/>.
    /// The check goes as SendOp CheckCharName with the name and the box's item uid.</summary>
    internal bool HandleChangeCharNameButton(int button, string name)
    {
        if (data == null) return true;
        var (act, error) = CharNameChange.Answer(button, name, CharacterNameError, MessageBoxData.Common);
        if (act == CharNameChange.Action.ShowError) { UpdateErrorMessage(error); return false; }
        if (act == CharNameChange.Action.Send) CheckCharName?.Invoke(name, data.ItemUid);
        return true;
    }
    /// <summary>The name change box's check request (SendOp CheckCharName): the name and the item uid.</summary>
    public Action<string, long> CheckCharName;

    /// <summary>HandleConfirmChangeCharNameButton @0x1419fce20 (uimessagebox.cpp:1624): no record, 1; the yes uses the item of
    /// argument 0 (when the inventory has it) with the name of argument 1 (FUN_140a63880); 1.</summary>
    bool HandleConfirmChangeCharNameButton(int button)
    {
        if (data == null) return true;
        if (button == 0) UseCharNameItem?.Invoke(data.ArgLong(0, 0), data.ArgString(1, ""));
        return true;
    }
    /// <summary>The confirm's use: the item uid and the name. Null: nothing is used.</summary>
    public Action<long, string> UseCharNameItem;

    /// <summary>UIMessageBox::HandleSummonBindPetButton @0x1419fd130 (uimessagebox.cpp:1669-1686): no record, 1; no local
    /// player, 0; the yes (button 0) finds the item (0 without it) and uses it confirmed; 1 (<see cref="SummonBindPet"/>).</summary>
    bool HandleSummonBindPetButton(int button)
    {
        if (data == null) return true;
        return SummonBindPet?.Invoke(data.ItemUid, button) ?? true;
    }

    /// <summary>HandleUseBindFuncItemButton @0x1419fde80: no record, 1; the yes finds the item (0 without it) and uses it
    /// confirmed; 1.</summary>
    bool HandleUseBindFuncItemButton(int button)
    {
        if (data == null) return true;
        if (button == 0 && !(UseBindFuncItem?.Invoke(data.ItemUid) ?? false)) return false;
        return true;
    }

    /// <summary>HandleUseBindItemSkillButton @0x1419fdbe0 (uimessagebox.cpp:1836): no record, 1; the yes finds the item and
    /// casts the box's skill from it (<see cref="UseBindItemSkill"/>), its result (0 with no item, level row or record); 1.</summary>
    bool HandleUseBindItemSkillButton(int button)
    {
        if (data == null) return true;
        if (button == 0 && !(UseBindItemSkill?.Invoke(data.ItemUid, data.ArgUInt(0, 0)) ?? false)) return false;
        return true;
    }

    /// <summary>HandleUseBindEquipItemButton @0x1419fdf80 (uimessagebox.cpp:1885): no record, 1; the yes finds the item (0
    /// without it) and puts it on with FUN_141a02e90(0, 0) and FUN_141a02e90(1, 0), nResult its RequestEquipItem; then, for
    /// the no too, the feature 0xe8 pending item test with nResult (<see cref="BindEquipAnswered"/>); 1.</summary>
    bool HandleUseBindEquipItemButton(int button)
    {
        if (data == null) return true;
        long uid = data.ItemUid;
        int result = 0;
        if (button == 0)
        {
            if (UseBindEquipItem?.Invoke(uid, data.ArgUInt(0, 0), data.ArgUInt(1, 0)) is not { } r) return false;
            result = r;
        }
        BindEquipAnswered?.Invoke(uid, result);
        return true;
    }

    /// <summary>HandleUseBindGemEquipItemButton @0x1419fe110 (uimessagebox.cpp:1907): no record, 1; the yes finds the item (0
    /// without it) and puts the gem on with FUN_141a02e50(0, 0), the slot, and the binding skip (EquipGem(item, slot, 1)); 1.</summary>
    bool HandleUseBindGemEquipItemButton(int button)
    {
        if (data == null) return true;
        if (button == 0 && !(UseBindGemEquipItem?.Invoke(data.ItemUid, data.ArgInt(0, 0)) ?? false)) return false;
        return true;
    }

    /// <summary>HandleRemakeOptionScrollBindPetButton @0x1419fda70 (uimessagebox.cpp:1809): no record, 1; the rest goes to
    /// <see cref="RemakeOptionScrollBindPet"/>.</summary>
    bool HandleRemakeOptionScrollBindPetButton(int button)
    {
        if (data == null) return true;
        return RemakeOptionScrollBindPet?.Invoke(button, data.ItemUid, data.ArgLong(0, 0)) ?? false;
    }

    bool HandleTrainingBindPetButton(int button)
    {
        if (data == null) return true;
        return TrainingBindPet?.Invoke(button, data.ItemUid) ?? false;
    }

    /// <summary>The shown box of the form that draws it, null when none.</summary>
    public object MovieBox() => HasRoot ? form.Current : null;

    /// <summary>The movie puts a box on its popup canvas (PopUpManager.showModal); its entity stays empty.</summary>
    public override Avm2.Flash.AsDisplayObject ShownPart => MovieBox() as Avm2.Flash.AsDisplayObject;

    /// <summary>GetInputText @0x141a04da0: the typed text of the box the callback got; "" without an input.</summary>
    public string InputText(MessageBoxData box) => box?.MovieBox is { } shown ? form.InputText(shown) ?? "" : "";

    /// <summary>The typed text of a box's input, for a scripted run (what a player's keys leave in it); false without the input.</summary>
    public bool SetInputText(MessageBoxData box, string text)
    {
        // the box is only handed to a callback (InvokeCallback), so take the current one
        if (box == null || MovieBox() is not { } shown || form.InputText(shown) == null) return false;
        form.SetInputText(shown, text);
        return true;
    }

    /// <summary>IsCheckbox0Checked @0x141a04aa0 / IsCheckbox1Checked @0x141a04c20: whether the check box is checked.</summary>
    public bool CheckboxChecked(MessageBoxData box, int n) => box?.MovieBox is { } shown && form.Checked(shown, n) == true;

    /// <summary>Takes the check boxes of the shown box into <see cref="MessageBoxData"/> before a click callback runs, so readers of
    /// <see cref="MessageBoxData.Check0Selected"/> and <see cref="MessageBoxData.Check1Selected"/> see the user's choice rather
    /// than the initial open value.</summary>
    void SyncCheckboxes(MessageBoxData box, object shown)
    {
        if (box == null || !HasRoot || shown == null) return;
        if (form.Checked(shown, 0) is { } first) box.Check0Selected = first;
        if (form.Checked(shown, 1) is { } second) box.Check1Selected = second;
    }

    /// <summary>
    /// UIMessageBox::vfunc_13 (@0x1419f7560, uimessagebox.cpp:435-480) action-key mapping
    /// (CInputKeyHandler::IsEnterPressed @0x14116d890, IsEscapePressed @0x14116d840, IsActionKeyPressed @0x14116dd30):
    /// action 0x49408 (Confirm) maps to "enter"; action 0x493e2 (Interact, Space in DefaultKey.xml) maps to "enter" when
    /// the shown box has a default button (<see cref="MessageBoxData.HasDefaultButton"/>, @0x141a030b0) and no text field
    /// is focused; action 0x49409 (Cancel) maps to "escape"; movement actions 0x30d41..0x30d44 map to "up"/"down"/"left"/"right"
    /// when no text field is focused. Returns null when the action does not apply.
    /// </summary>
    public string ActionKeyName(long action, bool textFieldFocused = false)
    {
        if (IsIdle || data == null) return null;
        bool focused = textFieldFocused || InputBlock.TextFieldFocused();
        return action switch
        {
            KeyTable.ConfirmAction => "enter",
            KeyTable.InteractAction => !focused && data.HasDefaultButton ? "enter" : null,
            KeyTable.CancelAction => "escape",
            KeyTable.MoveUpAction => !focused ? "up" : null,
            KeyTable.MoveLeftAction => !focused ? "left" : null,
            KeyTable.MoveDownAction => !focused ? "down" : null,
            KeyTable.MoveRightAction => !focused ? "right" : null,
            _ => null,
        };
    }

    /// <summary>Runs <see cref="ProcessKey"/> for a key-table action id (<see cref="ActionKeyName"/>); true when handled.</summary>
    public bool ProcessAction(long action, bool textFieldFocused = false)
    {
        var key = ActionKeyName(action, textFieldFocused);
        return key != null && ProcessKey(key);
    }

    /// <summary>vfunc_13 @0x1419f7560: a shown box's keys go to the movie's onProcessKey. <paramref name="key"/> is
    /// "enter", "escape", "up", "left", "down", "right" or "tab"; true when the key is used.</summary>
    public bool ProcessKey(string key)
    {
        if (IsIdle) return false;
        if (data == null || !HasRoot)
        {
            CloseAll(0);
            if (data == null || !HasRoot) return false;
        }
        if (key == "enter" && InputGuarded) return true;   // the grace of a box that took over: the key is used, the box keeps it
        string method = key switch
        {
            "enter" => data.EnterAllowed ? "onEnterKey" : null,
            "escape" => data.NoEscape ? null : "onEscapeKey",
            "up" => "onUpKey",
            "left" => "onLeftKey",
            "down" => "onDownKey",
            "right" => "onRightKey",
            "tab" => "onTabKey",
            _ => "",
        };
        if (method == "") return false;
        if (method == null) return true;
        playerInput++;
        try { form.Key(method); }
        finally { playerInput--; }
        return true;
    }
}
