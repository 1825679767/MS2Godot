using System;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The quiz event dialogs. The QuizEvent packet (CSceneStateGame::OnQuizEvent, scenestategame.cpp:4379) feeds the quiz card 0x4ee1
/// (UIQuizDialog); HomeAction kind 10 (FUN_140dff600, unit_140dfef30_ugcoxevent.cpp:244) drives the UGC OX quiz event: the fee list
/// opens the create form 0x4f47 (sub 0), the created, promote and confirm packets (subs 4, 1, 2, 5) the quiz buttons 0x4f7d, the
/// create confirmation and the move confirmation, the stage packets (0xd-0xf) the welcome 0x4f48 and host 0x4f44 views, and the
/// host state (0xc) the host's submit and finish buttons and the answer pad 0x4f45. Each controller is made once and its movie
/// loaded per open (the client keeps the dialog objects; the host's round is set before the host dialog opens).
/// The quiz buttons open on entering the own house while the event is enabled (<see cref="OpenOxQuizOnEntry"/>); the leave
/// warning of the event field is the system menu's (SystemMenuController.ShowLeaveWarning). Host quick-slot commands
/// (<c>FUN_140dffeb0</c>: camera, next, answer, remove_wall, resurrect) and messenger join-event move-home confirmation
/// (<c>FUN_140dff3a0</c> / <c>FUN_140dff8d0</c>) run through <see cref="UgcOxHostCommands"/>.
/// </summary>
public partial class HudScene
{
    QuizDialogController quizDialog;
    MovieDialog quizDialogMovie;
    QuizOxWelcomeDialogController quizWelcome;
    MovieDialog quizWelcomeMovie;
    QuizHostDialogController quizHost;
    MovieDialog quizHostMovie;
    QuizOxSelectDialogController quizSelect;
    MovieDialog quizSelectMovie;
    QuizOxCreateDialogController quizCreate;
    MovieDialog quizCreateMovie;
    OxQuizDialogController oxQuiz;
    MovieDialog oxQuizMovie;
    bool ugcOxHost;          // s_bHost
    bool oxQuizEnable;       // UIOxQuizDialog::s_bEnable
    readonly UgcOxHostCommands ugcOxCommands = new();
    Action unwatchQuiz;

    /// <summary>The quiz dialogs while they are open, for checks.</summary>
    public QuizDialogController QuizCard => quizDialog is { IsClosed: false } && quizDialogMovie != null ? quizDialog : null;
    public QuizOxWelcomeDialogController QuizWelcome => quizWelcome is { IsClosed: false } && quizWelcomeMovie != null ? quizWelcome : null;
    public QuizHostDialogController QuizHost => quizHost is { IsClosed: false } && quizHostMovie != null ? quizHost : null;
    public QuizOxSelectDialogController QuizSelect => quizSelect is { IsClosed: false } && quizSelectMovie != null ? quizSelect : null;
    public QuizOxCreateDialogController QuizCreate => quizCreate is { IsClosed: false } && quizCreateMovie != null ? quizCreate : null;
    public OxQuizDialogController OxQuiz => oxQuiz is { IsClosed: false } && oxQuizMovie != null ? oxQuiz : null;

    void WatchQuiz()
    {
        UnwatchQuiz();
        if (Net.LiveSession.Instance is not { } live) return;
        Action<QuizEventMessage> onQuiz = m => EnsureQuizCard().OnQuizPacket(m);
        Action<HomeActionMessage> onOx = m => OnUgcOx(live, m);
        live.QuizEventReceived += onQuiz;
        live.UgcOxReceived += onOx;
        if (ChatLog != null) ChatLog.JoinUgcEvent = RequestUgcOxMoveHome;
        unwatchQuiz = () =>
        {
            live.QuizEventReceived -= onQuiz;
            live.UgcOxReceived -= onOx;
            if (ChatLog != null && ChatLog.JoinUgcEvent == RequestUgcOxMoveHome) ChatLog.JoinUgcEvent = null;
            FreeMovie(ref quizDialogMovie);
            FreeMovie(ref quizWelcomeMovie);
            FreeMovie(ref quizHostMovie);
            FreeMovie(ref quizSelectMovie);
            FreeMovie(ref quizCreateMovie);
            FreeMovie(ref oxQuizMovie);
            quizDialog = null; quizWelcome = null; quizHost = null; quizSelect = null; quizCreate = null; oxQuiz = null;
            ugcOxHost = false;
            oxQuizEnable = false;
            ugcOxCommands.ResetCamera();
        };
    }

    void UnwatchQuiz()
    {
        unwatchQuiz?.Invoke();
        unwatchQuiz = null;
    }

    /// <summary>vfunc_72 of the quiz card each frame. The OX quiz buttons' RefreshCoolTime is not per frame: the cube mode switch
    /// (FUN_140ef4330, uiugccubepalettedialog.cpp:2496, :2507) calls it (<see cref="TickCubePalette"/>).</summary>
    void QuizTick()
    {
        if (quizDialogMovie != null) quizDialog?.Update();
    }

    static void CloseQuizDialog(UiController c, MovieDialog movie)
    {
        if (c != null && movie != null && !c.IsClosed) c.Close();
    }

    string QuizCommon(string key) => hudModel.Tables?.Common(key) ?? "";

    /// <summary>CMsgBoxData(0x27) with the text, preset 1 and the title; shown by FUN_140d73c60.</summary>
    static MessageBoxData UgcOxBox(string text, string title, Func<int, MessageBoxData, bool> callback)
    {
        var box = MessageBoxQueue.CreateWithCallback(text, 0x27, callback);
        box.SetButtonPreset(1);
        box.Title = title;
        return box;
    }

    QuizDialogController EnsureQuizCard()
    {
        if (quizDialog != null) return quizDialog;
        string lang = (assets.Language ?? "").ToUpperInvariant();
        int region = lang switch { "KR" => 0, "JP" => 1, "CN" => 3, _ => 2 };   // as the notices: assumed from the language
        var c = new QuizDialogController
        {
            TickMs = () => (long)Time.GetTicksMsec(),
            Sound = key => FieldAudio.Instance?.PlayUi(key),
            LocalizedText = t => ServerStringGroup.LocalizedText(t, lang, region),
        };
        c.IsOpen = () => quizDialogMovie != null;
        c.Open = () => OpenMovie(c, ref quizDialogMovie);
        c.Unloaded += () => FreeMovie(ref quizDialogMovie);
        return quizDialog = c;
    }

    QuizOxWelcomeDialogController EnsureQuizWelcome()
    {
        if (quizWelcome != null) return quizWelcome;
        var c = new QuizOxWelcomeDialogController { Send = SendUgcOx };
        c.Unloaded += () => FreeMovie(ref quizWelcomeMovie);
        return quizWelcome = c;
    }

    QuizHostDialogController EnsureQuizHost()
    {
        if (quizHost != null) return quizHost;
        var c = new QuizHostDialogController
        {
            Send = SendUgcOx,
            ChatNotice = text => ChatLog.AddSystemLine(text, QuizHostDialogController.FinishFailChatKind),
            ConfirmBox = (text, answer) =>
            {
                var box = MessageBoxQueue.CreateWithCallback(text, 1, (button, _) => { answer(button); return true; });
                box.SetButtonPreset(1);
                MessageBoxQueue.Show(box);
            },
        };
        c.Unloaded += () => FreeMovie(ref quizHostMovie);
        return quizHost = c;
    }

    QuizOxSelectDialogController EnsureQuizSelect()
    {
        if (quizSelect != null) return quizSelect;
        var c = new QuizOxSelectDialogController { Send = SendUgcOx };
        c.Unloaded += () => FreeMovie(ref quizSelectMovie);
        return quizSelect = c;
    }

    QuizOxCreateDialogController EnsureQuizCreate()
    {
        if (quizCreate != null) return quizCreate;
        var c = new QuizOxCreateDialogController { Send = SendUgcOx };
        c.Unloaded += () => FreeMovie(ref quizCreateMovie);
        return quizCreate = c;
    }

    OxQuizDialogController EnsureOxQuiz()
    {
        if (oxQuiz != null) return oxQuiz;
        var c = new OxQuizDialogController
        {
            Send = SendUgcOx,
            SystemNotice = SystemNoticeText,
            TickMs = () => (long)Time.GetTicksMsec(),
            // the content shutdown 0x3d (FUN_140dff2b0, unit_140dfef30_ugcoxevent.cpp:198)
            CreateShutdown = () => Net.LiveSession.Instance?.ContentShutdown.IsShutdown(0x3d) == true,
            // FUN_1418fd280 and FUN_1418fd2f0 (uicommon.cpp:353, :373): the own house, and the field's map type 3
            CoolTimeActive = () => InOwnHouse() && Net.LiveSession.Instance?.FieldId is int id && HomeOptionHost.FieldIsHome(assets.Packs, id),
        };
        c.Unloaded += () => FreeMovie(ref oxQuizMovie);
        return oxQuiz = c;
    }

    /// <summary>FUN_1418fd280 (uicommon.cpp:353): the cube map's owner is the own account (no owner: false).</summary>
    static bool InOwnHouse() => Net.LiveSession.Instance is { } live && live.CubeMap is { } map && map.Owner != 0 && map.Owner == live.OwnAccountId;

    /// <summary>
    /// The game scene's open list (CUIService::FUN_141ad9e50, uiservice.cpp:758-759): in the own house (FUN_1418fd280) the quiz
    /// buttons 0x4f7d open by OpenDialog (FUN_141924680: not without the local player), whose UIOxQuizDialog::vfunc_65
    /// (uioxquizdialog.cpp:51) refuses the open while s_bEnable is off.
    /// </summary>
    void OpenOxQuizOnEntry()
    {
        if (!oxQuizEnable || !hudModel.HasLocalPlayer || !InOwnHouse() || OxQuiz != null) return;
        QuizOpen(EnsureOxQuiz(), ref oxQuizMovie);
    }

    void SendUgcOx(UgcOxRequest p)
    {
        if (Net.LiveSession.Instance is { } live) live.SendUgcOx(p);
        else GD.Print($"ugc ox: offline, not sent: {p}");
    }

    /// <summary>OpenDialog: loads the movie unless the dialog is already open.</summary>
    void QuizOpen(UiController c, ref MovieDialog movie)
    {
        if (movie == null || c.IsClosed) OpenMovie(c, ref movie);
    }

    /// <summary>FUN_140dff600: the sub type picks the handler (the stage subs 0xd-0xf are <see cref="OnUgcOxStage"/>).</summary>
    void OnUgcOx(Net.LiveSession live, HomeActionMessage m)
    {
        switch (m)
        {
            case UgcOxFees f: OnUgcOxFees(f); break;
            case UgcOxCreated c: OnUgcOxCreated(c); break;
            case UgcOxPromote p: EnsureOxQuiz().UpdatePromoteState(p.State); break;
            case UgcOxCreateConfirm c: OnUgcOxCreateConfirm(c.Rules); break;
            case UgcOxMove mv: OnUgcOxMove(live, mv); break;
            case UgcOxHostState h: OnUgcOxHostState(h); break;
        }
        if (Net.LiveSession.LiveCheck) GD.Print($"live: ugc ox {m}");
    }

    /// <summary>Sub 0 @0x140e00250: the fee list opens the create form (a content shutdown refuses it with the notice).</summary>
    void OnUgcOxFees(UgcOxFees f)
    {
        var c = EnsureQuizCreate();
        QuizOpen(c, ref quizCreateMovie);
        c.SetFees(f.Fees);
    }

    /// <summary>Sub 4 @0x140e003b0: the quiz buttons enabled and opened, the create form closed, the created notice.</summary>
    void OnUgcOxCreated(UgcOxCreated c)
    {
        oxQuizEnable = true;
        var ox = EnsureOxQuiz();
        QuizOpen(ox, ref oxQuizMovie);
        CloseQuizDialog(quizCreate, quizCreateMovie);
        // unit_140dfef30_ugcoxevent.cpp:484 (@0x140e003b0): ShowSystemNotice(strMsg, 3, 1)
        SystemNoticeText(UgcOxTexts.Created(QuizCommon(UgcOxTexts.CreateCompleteKey), c.Fee), SystemTextController.Info);
        ox.UpdatePromoteState(c.State);
    }

    /// <summary>Sub 2 @0x140dfef30: the create confirmation; OK sends sub 3, disables and closes the quiz buttons (FUN_140dff210).</summary>
    void OnUgcOxCreateConfirm(UgcOxRules r)
    {
        if (!hudModel.HasLocalPlayer) return;
        MessageBoxQueue.Show(UgcOxBox(UgcOxTexts.Rules(QuizCommon(UgcOxTexts.RuleKey), r), QuizCommon(UgcOxTexts.CreateConfirmKey), (button, _) =>
        {
            if (button != 0) return true;
            SendUgcOx(new UgcOxRequest(UgcOxRequest.SubCreateConfirmed));
            oxQuizEnable = false;
            CloseQuizDialog(oxQuiz, oxQuizMovie);
            return true;
        }));
    }

    /// <summary>Sub 5 @0x140e00690: the host moves to the event map at once; the others get the rules and the move confirmation
    /// (FUN_140dff700: OK checks the meso balance against the fee, then moves).</summary>
    void OnUgcOxMove(Net.LiveSession live, UgcOxMove m)
    {
        if (m.HostAccount == live.OwnAccountId)
        {
            if (hudModel.HasLocalPlayer) live.SendRequestMoveFieldMode0(m.MapId, m.PortalId);
            return;
        }
        var box = UgcOxBox(UgcOxTexts.Rules(QuizCommon(UgcOxTexts.RuleKey), m.Rules), QuizCommon(UgcOxTexts.MoveConfirmKey), (button, data) =>
        {
            if (!hudModel.HasLocalPlayer) return true;
            if (button != 0) return true;
            long fee = data.ArgLong(2, 0);
            if (hudModel.Player.Mesos < fee)
            {
                SystemNoticeText(QuizCommon(UgcOxTexts.EntryFeeLackKey));
                return true;
            }
            live.SendRequestMoveFieldMode0(data.ArgInt(0, 0), data.ArgInt(1, 0));
            return true;
        });
        box.Append((uint)m.MapId);
        box.Append((uint)m.PortalId);
        box.Append(m.Rules.Fee);
        MessageBoxQueue.Show(box);
    }

    /// <summary>Subs 0xd-0xf @0x140e00b40: the prize dialog opened and set (<see cref="OnUgcOxStage"/>), the host dialog's round, the
    /// entrants' massive event stage, then the host's or the entrants' view.</summary>
    void OnUgcOxStageViews(Net.LiveSession live, UgcOxStage s)
    {
        EnsureQuizHost().SetRound(s.Round);
        ugcOxHost = s.HostAccount == live.OwnAccountId;
        if (!ugcOxHost) massiveEvent?.SetStage(s.Round, 10, 1, 0);
        byte type = s.Sub;
        if (type == 0xf)
        {
            // unit_140dfef30_ugcoxevent.cpp:563-569: when host and key table is not locked, apply the host quick slots
            if (ugcOxHost && hudModel?.ServerKeys?.Locked != true)
                playerInfo?.ApplyItemListToQuickSlots(QuizHostDialogController.HostQuickSlotItems);
            return;
        }
        if (ugcOxHost) UgcOxHostView(type, s.Step);
        else UgcOxEntrantView(type, s.Step);
    }

    /// <summary>FUN_140e00d90 @0x140e00d90.</summary>
    void UgcOxHostView(byte type, int step)
    {
        if (type == 0xd)
        {
            QuizOpenPrize();
            if (step == 10)
            {
                var w = EnsureQuizWelcome();
                QuizOpen(w, ref quizWelcomeMovie);
                w.SetHost(true);
                CloseQuizDialog(quizHost, quizHostMovie);
            }
            else if (step == 0xb) UgcOxHostInput();
            else UgcOxHostClose();
        }
        else if (type == 0xe)
        {
            if (step == 0xb) UgcOxHostInput();
            else UgcOxHostClose();
        }
    }

    /// <summary>The host's question input (unit_140dfef30_ugcoxevent.cpp:594, 611): apply host key table (FUN_140e00fd0), close welcome, open host dialog.</summary>
    void UgcOxHostInput()
    {
        playerInfo?.ApplyItemListToQuickSlots(QuizHostDialogController.HostQuickSlotItems);
        CloseQuizDialog(quizWelcome, quizWelcomeMovie);
        QuizOpen(EnsureQuizHost(), ref quizHostMovie);
    }

    /// <summary>The host's views for the other steps (unit_140dfef30_ugcoxevent.cpp:604, 621): close both dialogs and release host key table (SendKeyTableMode7).</summary>
    void UgcOxHostClose()
    {
        CloseQuizDialog(quizWelcome, quizWelcomeMovie);
        CloseQuizDialog(quizHost, quizHostMovie);
        ugcOxCommands.ResetCamera();
        playerInfo?.ReleaseSkillSet();
    }

    /// <summary>CKeyTable::FUN_14142bb10 (keytable.cpp:991-996) -> FUN_140dffeb0 (unit_140dfef30_ugcoxevent.cpp:382-445):
    /// executes a UGCMapOX host quick-slot item when the bound key is pressed and the item is not in the bag.</summary>
    bool TryExecuteUgcOxQuickSlotKey(int dik)
    {
        if (hudModel?.Keys is not { } keys || playerInfo == null || hudModel.Tables == null) return false;
        castSlotItemId ??= i => playerInfo?.ShownEntry(i).ItemId ?? 0;
        int itemId = keys.GetQuickSlotItemIdByKey(dik, castSlotItemId);
        if (itemId == 0 || hudModel.Tables.Items.Get(itemId) is not { IsUgcMapOX: true } data) return false;
        castSlotItemUid ??= i => playerInfo?.SlotItemUid(i) ?? 0;
        long itemUid = keys.GetQuickSlotItemUidByKey(dik, castSlotItemUid);
        if (Net.LiveSession.Instance is { } live
            && ((itemUid != 0 && live.Items.Get(itemUid) != null) || live.ItemCount(itemId, 0) > 0))
            return false;
        return ExecuteUgcOxSlotItem(data);
    }

    /// <summary>Executes a UGCMapOX quick-slot item's command args through <see cref="UgcOxHostCommands"/>.</summary>
    bool ExecuteUgcOxSlotItem(Ms2.Ui.Items.ItemData data) =>
        ugcOxCommands.TryExecuteQuickSlotItem(
            data,
            SendUgcOx,
            () => (field ?? FindField(this))?.Triggers?.ClearCameraSteps(),
            (id, on) => (field ?? FindField(this))?.Triggers?.QueueCameraStep(id, on));

    /// <summary>UIMessenger::vfunc_45 "joinUGCEvent" (uimessenger.cpp:4771-4790) -> FUN_1418fd330 -> FUN_140dff3a0 / FUN_140dff8d0.</summary>
    public void RequestUgcOxMoveHome(long accountId, long charId, UgcOxRules rules)
    {
        var state = BuildHomeVisitState();
        UgcOxHostCommands.TryRequestMoveHome(
            state,
            accountId,
            charId,
            rules,
            code => hudModel.Tables.Common(code),
            QuizCommon,
            msg => SystemText?.ShowMessage(msg, SystemTextController.Warning, 0),
            () => hudModel.HasLocalPlayer,
            acc =>
            {
                if (hudModel.HasLocalPlayer && Net.LiveSession.Instance is { } l)
                    l.PortalAction.SendMode2(0, 0, 0, acc, "");
            });
    }

    /// <summary>FUN_140e00f00 @0x140e00f00.</summary>
    void UgcOxEntrantView(byte type, int step)
    {
        if (type == 0xd)
        {
            QuizOpenPrize();
            if (step == 10)
            {
                var w = EnsureQuizWelcome();
                QuizOpen(w, ref quizWelcomeMovie);
                w.SetHost(false);
            }
            else if (step == 0xb) UgcOxHostClose();
        }
        else if (type == 0xe) UgcOxHostClose();
    }

    void QuizOpenPrize()
    {
        if (prizeMoney != null && PrizeMoneyDialog == null) OpenMovie(prizeMoney, ref prizeMoneyMovie);
    }

    /// <summary>Sub 0xc @0x140e010c0: the host dialog's submit (mode 1 enables it and clears the input) and finish buttons (more than
    /// one entrant), and the answer pad open in mode 3.</summary>
    void OnUgcOxHostState(UgcOxHostState h)
    {
        if (quizHost != null)
        {
            if (h.Mode == 1)
            {
                quizHost.EnableSubmit(true);
                quizHost.ClearInput();
            }
            else quizHost.EnableSubmit(false);
            quizHost.EnableFinish(h.Count > 1);
        }
        if (h.Mode == 3) QuizOpen(EnsureQuizSelect(), ref quizSelectMovie);
        else CloseQuizDialog(quizSelect, quizSelectMovie);
    }
}
