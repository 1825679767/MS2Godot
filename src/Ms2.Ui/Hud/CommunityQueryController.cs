using Ms2.Avm2;
using Ms2.Formats.Text;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using ReservedWords = Ms2.Formats.World.ReservedWords;

namespace Ms2.Ui.Hud;

/// <summary>
/// The C++ side of the friend query, UICommunityQueryDialog (client/ms2/uibuddyeventlistener.cpp:1596; UI id 0x4e4e), for its
/// movie uicommunityquerydialog: the name and memo input of the friend dialog's requests. Modes (m_180): 1 ask a friend,
/// 2 block, 3 home block, 4 edit a block memo, 5 edit a home block memo; the popup's 6 remove a friend, 7 unblock, 8 remove a
/// home block ask first in a message box. The sends (SendOp::Buddy 0x30) go through <see cref="Send"/>.
/// The home blocks go to <see cref="HomeBlocks"/> (HomeBlockManager FUN_140a46f00, FUN_140a47c80, RequestRemove); the
/// HomeBlock packet (0x138) closing the dialog on its modes 2, 3 and 5 is <see cref="OnHomeBlockResult"/>.
/// The GMS2 client has no home blocks, so its movie and dialog count the block memo as mode 3 (GMS2 InitData @0x140d10440, OnOk
/// @0x140d10800); this side keeps the KMS numbers and changes that one on the way to and from the movie (<see cref="IsGms2"/>).
/// STILL-OPEN: vfunc_8(1) at the end of InitData is left out.
/// </summary>
public sealed class CommunityQueryController : ModalDialogController, IMessageBoxListener
{
    public const int UiId = 0x4e4e;
    public override int TypeId => UiId;

    public override string Movie => "uicommunityquerydialog";
    protected override bool TweenEnabled => true;   // UICommunityQueryDialog ctor: SetTweenEnabled(1) (uibuddyeventlistener.cpp:1603)
    protected override string EntityMethod => "initData";
    /// <summary>GetTypeName (@0x1418da870).</summary>
    public override string TypeName => "CommunityQueryDialog";
    public override bool KeysWhileTextFocused => true;   // FUN_1422dc3b0(1) in the ctor (uibuddyeventlistener.cpp:1604)

    /// <summary>The drawn window in the movie's place; null while the client's own movie shows the dialog.</summary>
    public ICommunityQueryWindow Native { get; set; }

    public override Ms2.Avm2.AsObject FindEntity() => Native != null ? Native.Open(Host) : base.FindEntity();

    public override bool CoversStage => Native is { CoversStage: true };

    protected override bool AlignEntity(double stageW, double stageH)
    {
        if (Native == null) return base.AlignEntity(stageW, stageH);
        if (CoversStage) { SetPositionInt(0, 0); return true; }
        var (w, h) = Native.CentredSize;
        // higher than the screen, as our interface size can make it: the title bar with the close button stays in reach
        // the original's window always stands on a whole number, a half goes up
        Host.Set(Host.Entity, "x", Math.Floor((stageW - w) / 2 + 0.5));
        Host.Set(Host.Entity, "y", Math.Max(0, Math.Floor((stageH - h) / 2 + 0.5)));
        return true;
    }

    public BuddyBook Book { get; }

    int mode;                // m_180
    string name = "";        // m_188
    long id;                 // m_190: the entry id
    long homeId;             // m_198
    string memo = "";        // m_1a0
    string hiddenMemo;       // the memo initData would have drawn, kept back in streamer mode; an empty box then means it is unchanged

    /// <summary>GetStringCommon.</summary>
    public Func<int, string> Common = _ => "";
    /// <summary>CommonString GetChecker; null skips the checks.</summary>
    public BanTextChecker Checker;
    /// <summary>The local player's name (CheckName's self test, CompareNoCase); null when there is none.</summary>
    public Func<string> SelfName = () => null;
    /// <summary>FUN_140710590: the send.</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>ShowMessageBox.</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>FUN_14151f200: the next message box.</summary>
    public Action NextBox = MessageBoxQueue.Next;

    /// <summary>FUN_141275260(id, 1, 1) and Unk_AkoMessage(id, 1, 1, name): a system notice (also to the chat log).</summary>
    public event Action<string> SystemNotice;
    /// <summary>PlaySystemSound(key, "").</summary>
    public event Action<string> Sound;
    /// <summary>CUIService::OpenDialog(0x4e4e): the dialog opens for a query (OnQuery while closed).</summary>
    public event Action OpenRequested;
    /// <summary>HomeBlockManager: FUN_140a46f00(home id, memo) of the homeBlock box, FUN_140a47c80(id, memo) of a home block's
    /// memo (mode 5) and RequestRemove(id) of the delHomeBlock box.</summary>
    public HomeBlockBook HomeBlocks = new();
    /// <summary>The GMS2 client's dialog: the movie's mode 3 is the block memo and the home block modes open nothing.</summary>
    public Func<bool> IsGms2 = () => false;

    const int BlockMemoMode = 4, Gms2BlockMemoMode = 3;

    public CommunityQueryController(BuddyBook book) => Book = book;

    public int Mode => mode;

    /// <summary>What a box asks about, as it was when it came up. The client reads its members at the yes, and by then an answer of the
    /// server or the window's close may have cleared them: the packet went out for nobody.</summary>
    sealed record About(long Id, long HomeId, string Name, string Memo, int Question);
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<MessageBoxData, About> asked = new();
    MessageBoxData lastBox;
    int question;            // the number of the question the window shows; goes up when it is over
    int awaited;             // the mode of the request the open window waits for, 0 for none

    /// <summary>The box is up or waits behind another one (<see cref="MessageBoxQueue.Contains"/>).</summary>
    public Func<MessageBoxData, bool> BoxWaits = MessageBoxQueue.Contains;

    bool NoMovie => Host?.Entity == null;

    /// <summary>OnLoadComplete (@0x1418da6b0): UIModalDialog's, then InitData.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        InitData();
    }

    /// <summary>vfunc_67 (@0x1418da680): UIModalDialog's close, then ResetQuery.</summary>
    public override void Close()
    {
        base.Close();
        ResetQuery();
    }

    /// <summary>ResetQuery (@0x1418db6d0).</summary>
    void ResetQuery()
    {
        question++;
        awaited = 0;
        name = "";
        memo = "";
        id = 0;
        homeId = 0;
        mode = 0;
    }

    /// <summary>InitData (@0x1418db750, uibuddyeventlistener.cpp:1831-1860): initData(mode, name, text): 0x60a for mode 1
    /// (friend request), the buddy's memo for mode 4, or the home block's memo (HomeBlockManager::FindById) for mode 5.</summary>
    void InitData()
    {
        if (NoMovie) return;
        string text = mode == 1 ? Common(0x60a) : StoredMemo();
        // in streamer mode the player's label and no memo are drawn; OnOk puts the name and an untouched memo back
        hiddenMemo = mode is 4 or 5 && IsStreamerMode ? text : null;
        int shownMode = mode == BlockMemoMode && IsGms2() ? Gms2BlockMemoMode : mode;
        string shownName = ShownName(name, false), shownMemo = hiddenMemo != null ? "" : text;
        if (Native != null) Native.Init(shownMode, shownName, shownMemo); else Host.Invoke(Host.Entity, "initData", shownMode, shownName, shownMemo);
    }

    /// <summary>The memo modes 4 and 5 edit; "" for the others.</summary>
    string StoredMemo() =>
        mode == 4 && id > 0 && Book.FindById(id) is { } b ? b.Memo ?? ""
        : mode == 5 && id > 0 && HomeBlocks?.FindById(id) is { } h ? h.Memo ?? "" : "";

    /// <summary>The open dialog's name and an untouched memo drawn again for the mode; what the user typed stays.</summary>
    public override void OnStreamerModeChanged()
    {
        if (IsClosed || NoMovie) return;
        bool sm = IsStreamerMode;
        if (Native != null)
        {
            if (!Native.NameTyped) Native.Name = ShownName(Model.StreamerNames.Real(Native.Name, false), false);
            if (mode is 4 or 5) ShowMemo(sm, Native.Memo, memo => Native.Memo = memo);
            return;
        }
        if (Host.Child("m_inputID") is AsObject inputId && !Rt.ToBoolean(Host.Get(inputId, "enabled")))
        {
            string real = Model.StreamerNames.Real(Rt.ToString(Host.Get(inputId, "text")), false);
            Host.Set(inputId, "text", ShownName(real, false));
        }
        if (mode is not (4 or 5) || Host.Child("m_inputMemo") is not AsObject inputMemo) return;
        ShowMemo(sm, Rt.ToString(Host.Get(inputMemo, "text")) ?? "", memo => Host.Set(inputMemo, "text", memo));
    }

    void ShowMemo(bool hide, string shown, Action<string> show)
    {
        string stored = StoredMemo();
        if (hide && shown == stored) { hiddenMemo = stored; show(""); }
        else if (!hide && hiddenMemo != null)
        {
            if (shown.Length == 0) show(hiddenMemo);
            hiddenMemo = null;
        }
    }

    /// <summary>The movie's errorName: the name can be typed again.</summary>
    void Refuse()
    {
        if (NoMovie) return;
        if (Native != null) Native.Refuse(); else Host.Invoke(Host.Entity, "errorName");
    }

    /// <summary>A request of the open window: its OK rests until the answer.</summary>
    void Ask(IOutPacket packet, int m)
    {
        Rest(m);
        Send(packet);
    }

    void Rest(int m)
    {
        if (IsClosed || NoMovie) return;
        awaited = m;
        Native?.Asked();
    }

    /// <summary>The texts of the open question with the box that has the keys, for a window that takes the place of this one.</summary>
    public sealed record Draft(string Name, string Memo)
    {
        internal int Focused;            // 1 the name, 2 the text, 0 none
        internal int Anchor, Caret, Awaited;
        internal double Rest;
        internal string Hidden;
    }

    static readonly string[] Boxes = { "", "m_inputID", "m_inputMemo" };

    Avm2.Flash.AsTextField Field(int box)
    {
        if (box == 0 || NoMovie) return null;
        if (Native != null) return Native.Field(box == 1);
        var child = Host.Child(Boxes[box]);
        return child as Avm2.Flash.AsTextField ?? (child == null ? null : Host.Get(child, "textField") as Avm2.Flash.AsTextField);
    }

    string TextOf(int box) => Native != null ? box == 1 ? Native.Name : Native.Memo
        : Host.Child(Boxes[box]) is { } child ? Rt.ToString(Host.Get(child, "text")) ?? "" : "";

    /// <summary>What the open window holds, null while it is closed. To be read before it goes.</summary>
    public Draft Typed
    {
        get
        {
            if (IsClosed || NoMovie) return null;
            var d = new Draft(TextOf(1), TextOf(2)) { Awaited = awaited, Rest = Native?.Rest ?? 0, Hidden = hiddenMemo };
            for (int box = 1; box <= 2; box++)
                if (Field(box) is { } f && Host.Player.Focus == f)
                {
                    d.Caret = f.caretIndex;
                    (d.Focused, d.Anchor) = (box, d.Caret == f.selectionBeginIndex ? f.selectionEndIndex : f.selectionBeginIndex);
                }
            return d;
        }
    }

    /// <summary>Puts it into the window that took the place of the other one. A request that is on its way stays the only one.</summary>
    public void TypeAgain(Draft was)
    {
        if (was == null || IsClosed || NoMovie) return;
        for (int box = 1; box <= 2; box++)
        {
            string text = box == 1 ? was.Name : was.Memo;
            if (Native != null) { if (box == 1) Native.Name = text; else Native.Memo = text; }
            else if (Host.Child(Boxes[box]) is { } child) Host.Set(child, "text", text);
        }
        (hiddenMemo, awaited) = (was.Hidden, was.Awaited);
        Native?.Resume(was.Rest);
        var focused = Field(was.Focused);
        Host.Player.SetFocus(focused, null);
        focused?.setSelection(was.Anchor, was.Caret);
    }

    /// <summary>
    /// OnMessage (@0x1418daa70) from the popup, the community dialog (FUN_1418d6ed0) or the mentoring invite: the result, the
    /// mode, the name, the entry id and the home id. Result 0 with modes 1..8 opens the dialog when it is closed; result 1
    /// with modes 6, 7, 8 asks first in a box (0x5f8 delBuddy, 0x5f9 delBanBuddy, 0x5fa delHomeBlock).
    /// </summary>
    public bool OnQuery(int result, int queryMode, string queryName = "", string entryId = "", string queryHomeId = "")
    {
        if (queryMode is 3 or 5 or 8 && IsGms2()) return true;     // the GMS2 dialog has no home block modes
        string who = queryName ?? "";
        long entry = unchecked((long)ReservedWords.ParseUInt64(entryId ?? "")), home = unchecked((long)ReservedWords.ParseUInt64(queryHomeId ?? ""));
        if (result == 1)
        {
            // the box has its own player: an open question keeps the one it is about
            var about = new About(entry, home, who, "", -1);
            if (queryMode == 6) Box(0x5f8, 1, "delBuddy", about);
            else if (queryMode == 7) Box(0x5f9, 1, "delBanBuddy", about);
            else if (queryMode == 8) Box(0x5fa, 1, "delHomeBlock", about);
            return false;
        }
        if (result != 0) return false;
        if (queryMode is <= 0 or >= 9) return true;
        if (!IsClosed) return false;                               // the open question stays about its player
        (mode, name, id, homeId) = (queryMode, who, entry, home);
        question++;
        OpenRequested?.Invoke();
        return true;
    }

    void Box(int textId, int type, string tag, About about)
    {
        // asked twice, one box: a second one would send the same again
        if (BoxWaits(lastBox) && lastBox.Extra == tag && asked.TryGetValue(lastBox, out var before) && before == about) return;
        lastBox = MessageBoxQueue.Create(type, ClientFormat.Format(Common(textId), ShownName(about.Name, false)), this, tag);
        asked.Add(lastBox, about);
        ShowBox(lastBox);
    }

    About Now => new(id, homeId, name, memo, question);

    void ShowText(string text) => ShowBox(MessageBoxQueue.Create(0, text, null, ""));

    /// <summary>OnMessage from the message box: yes (0) runs the tag's request, any other button the movie's errorName;
    /// then FUN_14151f200. Not handled: it returns 0 (uibuddyeventlistener.cpp:1796).</summary>
    public bool OnMessageBox(MessageBoxController sender, int button, string tag)
    {
        var box = sender?.CurrentBox ?? lastBox;
        if (box != null && asked.TryGetValue(box, out var about))
        {
            asked.Remove(box);                                  // one answer to a box
            bool open = !IsClosed && about.Question == question;
            if (button == 0) Yes(tag ?? "", about, open);
            else if (open) Refuse();
        }
        NextBox();
        return false;
    }

    /// <param name="open">The window still shows the question the box came from.</param>
    void Yes(string tag, About about, bool open)
    {
        switch (tag)
        {
            case "delBuddy": Send(BuddyRequest.Remove(about.Id)); break;
            case "delBanBuddy": Send(BuddyRequest.Unblock(about.Id)); break;
            case "delHomeBlock": HomeBlocks.RequestRemove(about.Id); break;
            case "banBuddy" or "homeBlock":
            {
                if (Checker == null) break;                     // the client checks and sends only inside if (pChecker)
                if (Checker.CheckBuddyMemo(about.Memo, out string message) != 0) { ShowText(message); break; }
                string text = about.Memo.Trim();                // CStringW::Trim trims m_1a0 itself
                if (open) Rest(tag == "banBuddy" ? 2 : 3);
                if (tag == "banBuddy") Send(BuddyRequest.Block(about.Id, about.Name, text));
                else HomeBlocks.RequestAdd(about.HomeId, text);
                break;
            }
        }
    }

    /// <summary>vfunc_28 (@0x1418da8c0): OnOk(mode, name, memo) runs the mode (1 handled); OnCancel closes (answers 0).</summary>
    public override bool OnCallback(string callback, object[] args)
    {
        if (string.Equals(callback, "OnOk", StringComparison.OrdinalIgnoreCase))
        {
            if (args is not { Length: > 0 }) return false;
            if (Native != null && CloseAsked) return true;     // OK or Enter while the window fades out sends nothing
            int m = Rt.ToInt32(args[0]);
            if (IsGms2() && m >= Gms2BlockMemoMode) m = m == Gms2BlockMemoMode ? BlockMemoMode : 0;   // above 3 the GMS2 dialog closes
            name = args.Length > 1 ? Rt.ToString(args[1]) ?? "" : "";
            memo = args.Length > 2 ? Rt.ToString(args[2]) ?? "" : "";
            name = Host?.Model?.StreamerNames.Real(name, false) ?? name;     // the box is also typed in: only a numbered label is one
            if (hiddenMemo != null && memo.Length == 0) memo = hiddenMemo;
            RunMode(m);
            return true;
        }
        if (string.Equals(callback, "OnCancel", StringComparison.OrdinalIgnoreCase)) Close();
        return false;
    }

    /// <summary>vfunc_13 (@0x1418db5b0): Enter (DIK 0x1c) runs onEnterKey, Tab (0xf) onTabKey. True = the key is taken.</summary>
    public bool OnKey(bool enter, bool tabKey)
    {
        if (IsClosed || NoMovie) return false;
        if (Native != null)
        {
            if (enter) Native.Enter(); else if (tabKey) Native.Tab();
            return enter || tabKey;
        }
        if (enter) { Host.Invoke(Host.Entity, "onEnterKey"); return true; }
        if (tabKey) { Host.Invoke(Host.Entity, "onTabKey"); return true; }
        return false;
    }

    /// <summary>The drawn question is open: a letter or a number that no text box took belongs to it and starts nothing in the game.
    /// Not the client's, whose window hotkeys go on behind the question.</summary>
    public bool HoldsLetters => Native != null && !IsClosed && !NoMovie;

    /// <summary>vfunc_79 (@0x1418da6e0): a Buddy packet of protocol 2, 5, 10 or 12 is the answer to the query.</summary>
    public void OnPacket(BuddyMessage m)
    {
        if (m.Protocol is 2 or 5 or 10 or 12) OnBuddyResponse(m);
    }

    /// <summary>vfunc_79 on a HomeBlock packet (0x138): its first int 2, 3 or 5 closes the dialog.</summary>
    public void OnHomeBlockResult(int result)
    {
        // 2 added, 3 taken off the list, 5 the note changed; 6 refuses the request that is out
        if (awaited == (result switch { 2 => 3, 5 => 5, _ => 0 }) && awaited != 0) { Close(); return; }
        if (result != 6 || awaited is not (3 or 5)) return;
        awaited = 0;
        if (!NoMovie) Native?.Answered();
    }

    /// <summary>The packet answers the request the open window waits for. The client takes any of the four for its answer: a note changed
    /// in the list closed the question opened after it, with what was typed in it.</summary>
    bool Answers(BuddyMessage m) => m.Protocol switch
    {
        2 => awaited == 1,
        5 or 12 => awaited == 2,       // a friend who is blocked, a stranger
        10 => awaited == 4,
        _ => false,
    };

    /// <summary>OnBuddyResponse (@0x1418dba00): 0 and 10 close; any other result shows its notice (9 closes first) and runs
    /// errorName. The client's ResetQuery after it is left to the close: the window that stays open is still about its player,
    /// and the client's next OK would go out for nobody.</summary>
    void OnBuddyResponse(BuddyMessage m)
    {
        bool ours = Answers(m);
        if (ours) awaited = 0;
        if (m.Result is 0 or 10) { if (ours) Close(); }
        else
        {
            if (m.Result == 9 && ours) { Close(); ours = false; }
            switch (m.Result)
            {
                case 1: Notice(0x614); break;
                case 2: Notice(0x622, m.Name); break;
                case 3: Notice(0x621, m.Name); break;
                case 4: Notice(0x617, m.Name); break;
                case 5: Notice(0x61c, m.Name); break;
                case 7: Notice(0x61d, m.Name); break;
                case 8: Notice(0x61e, m.Name); break;
                case 6: Notice(0x61b, m.Name); break;
                case 9: case 0xb: Notice(0x602, m.Name); break;
                default: Notice(0x613); break;
            }
            if (ours) Refuse();
        }
        if (IsClosed) ResetQuery();
    }

    void Notice(int textId) => SystemNotice?.Invoke(Common(textId));
    void Notice(int textId, string who) => SystemNotice?.Invoke(ClientFormat.Format(Common(textId), ShownName(who, false)));

    /// <summary>FUN_1418dbcb0: OnOk's mode. The memo is trimmed (m_1a0.Trim(), in place) before each check.</summary>
    void RunMode(int m)
    {
        switch (m)
        {
            case 1:
            {
                if (RejectRequestName(name)) return;
                memo = memo.Trim();
                // uibuddyeventlistener.cpp:1925: the check and the send are inside if (pChecker), so no checker sends nothing
                if (Checker == null) break;
                if (Checker.CheckInviteMessage(memo, out string message) == 0)
                {
                    Ask(BuddyRequest.Invite(name, memo), 1);
                    Sound?.Invoke("PC_InviteSuccess");         // s_strPcInviteSuccess
                }
                else ShowText(message);
                break;
            }
            case 2:
                if (RejectBlockName(name)) return;
                memo = memo.Trim();
                if (MemoPasses(memo)) Box(0x5fb, 1, "banBuddy", Now);
                break;
            case 3:
                if (RejectName(name)) return;
                memo = memo.Trim();
                if (MemoPasses(memo)) Box(0x5fc, 1, "homeBlock", Now);
                break;
            case 4:
                if (RejectName(name)) return;
                memo = memo.Trim();
                if (MemoPasses(memo)) Ask(BuddyRequest.EditMemo(id, name, memo), 4);
                break;
            case 5:
                if (RejectName(name)) return;
                memo = memo.Trim();
                if (!MemoPasses(memo)) break;
                Rest(5);
                HomeBlocks.RequestMemo(id, memo);
                break;
            default:
                Close();
                break;
        }
    }

    /// <summary>FUN_1418d3050: the block memo's check; a failed one shows its box (tag communityBanMemoFail, no listener).</summary>
    bool MemoPasses(string text)
    {
        if (Checker != null && Checker.CheckBuddyMemo(text, out string message) != 0)
        {
            ShowBox(MessageBoxQueue.Create(0, message, null, CommunityController.BanMemoFailTag));
            return false;
        }
        return true;
    }

    /// <summary>FUN_1418dc410: an empty name (0x615) or CheckName(name, true) failing (10 the own name: 0x616, else 0x614)
    /// is rejected with its notice and errorName. Note the empty test reads m_188, not the argument (the same string here).</summary>
    bool RejectName(string text)
    {
        bool rejected = false;
        if (name.Length == 0)
        {
            Notice(0x615);
            rejected = true;
        }
        if (!rejected)
        {
            int r = CheckName(text);
            if (r != 0)
            {
                Notice(r == 10 ? 0x616 : 0x614);
                rejected = true;
            }
        }
        if (rejected) Refuse();
        return rejected;
    }

    /// <summary>CheckName (@0x141276c80) with the self test: 10 for the own name (CompareNoCase), else the character name check
    /// FUN_140225210(name, out, 0), the long form.</summary>
    int CheckName(string text)
    {
        if (SelfName() is { } self && string.Compare(text, self, StringComparison.OrdinalIgnoreCase) == 0) return 10;
        return Checker?.CheckCharacterName(text, out _, false) ?? 0;
    }

    /// <summary>FUN_1418dc540: the name check, then a known entry of the name is rejected by its state (0x619 blocked,
    /// 0x622 our request waits, 0x61a their request, 0x621 a friend).</summary>
    bool RejectRequestName(string text)
    {
        if (RejectName(text)) return true;
        bool rejected = false;
        if (Book.FindByName(text) is { } b)
        {
            int textId = b.Blocked ? 0x619 : b.Waiting ? 0x622 : b.Received ? 0x61a : 0x621;
            Notice(textId, b.Name);
            rejected = true;
        }
        if (rejected) Refuse();
        return rejected;
    }

    /// <summary>FUN_1418dc7f0: the name check, then an entry of the name already blocked is rejected (0x620).</summary>
    bool RejectBlockName(string text)
    {
        if (RejectName(text)) return true;
        bool rejected = false;
        if (Book.FindByName(text) is { Blocked: true } b)
        {
            Notice(0x620, b.Name);
            rejected = true;
        }
        if (rejected) Refuse();
        return rejected;
    }
}
