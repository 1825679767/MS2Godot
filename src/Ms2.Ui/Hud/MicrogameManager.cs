using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>A message box the micro game manager asks the scene to show (type 1, button preset 1).</summary>
/// <param name="Tag">The box's extra tag ("rpsGameRequest", "rpsGameWaiting", "coupleDanceRequest", "coupleDanceWaiting").</param>
/// <param name="Text">The body text.</param>
/// <param name="Name">The partner's name, the box's string argument (requests).</param>
/// <param name="Value">The event id, the box's first argument (the couple dance requests).</param>
/// <param name="Target">The partner's id, the box's last argument.</param>
/// <param name="Seconds">The box's timer (SetTimer), 0 for none.</param>
/// <param name="CancelLabelId">The label string id of the waiting boxes' button (0x476), 0 for none.</param>
public sealed record MicrogameBox(string Tag, string Text, string Name, int Value, long Target, int Seconds, int CancelLabelId)
{
    /// <summary>
    /// The box, not shown yet; <paramref name="answered"/> gets the button and <paramref name="cancelLabel"/> is the text of
    /// <see cref="CancelLabelId"/>. None of these boxes is answered by Enter (FUN_141a024a0(0)): the requests and the waiting boxes
    /// (microgamemanagercli.cpp:231, 252, 501, 521), the banner listeners' close question (uibannereventlistener.cpp:176, 268) and the
    /// event windows' own (uirpseventdialog.cpp:246, uicoupledanceeventdialog.cpp:274).
    /// </summary>
    /// <remarks>A waiting box (microgamemanagercli.cpp:246-254, :515-523) is type 0 with the cancel as its only button
    /// (SetButtonLabelIds(0x476, 0, 0)), so Esc cancels too; one whose time ran out answers <see cref="TimedOut"/> (its results return at
    /// GetTimer().m_nButton != 0, uibannereventlistener.cpp:216). The others are type 1 (yes / no). Only the two request boxes let the player
    /// walk on (FUN_141a02460(1), :230, :500), and none is modaless.</remarks>
    public MessageBoxData Create(Action<int> answered, string cancelLabel)
    {
        bool waiting = CancelLabelId != 0;
        var box = MessageBoxQueue.CreateWithCallback(Text, waiting ? 0 : 1, (button, d) =>
        {
            answered(waiting && d.Timer.Button != 0 ? TimedOut : button);
            return true;
        });
        box.Extra = Tag;
        if (waiting) box.SetButtonLabels(cancelLabel, "", "");
        if (Seconds > 0) box.SetTimer(Seconds, 1, MessageBoxData.Common(0x2b8));
        box.NoInputBlock = Tag is MicrogameManager.RpsRequestTag or MicrogameManager.DanceRequestTag;
        box.EnterAllowed = false;
        return box;
    }

    /// <summary>The answer of a waiting box whose time ran out: no cancel goes out, the server ends the request (else
    /// <see cref="MicrogameManager.Tick"/>).</summary>
    public const int TimedOut = -1;
}

/// <summary>
/// The micro game manager of the client (microgamemanagercli.cpp: OnMicrogamePacket @0x140b73cc0 with the rock paper scissors switch
/// FUN_140b73d60 @0x140b73d60 and the couple dance switch FUN_140b751b0 @0x140b751b0), the two banner listeners
/// (UIBannerEventListenerRpsGame::vfunc_1 @0x140bac2f0, UIBannerEventListenerCoupleDance::vfunc_1 @0x140bac880), the waiting box results
/// (OnRpsWaitingBoxResult @0x140bac700, OnCoupleDanceWaitingBoxResult @0x140bacda0) and the request box buttons
/// (UIMessageBox::HandleRpsGameRequestButton @0x1419ffb20, HandleCoupleDanceRequestButton @0x1419fff10). The local player's micro game
/// state (MyPC state ids 0x3b banner, 0x3c rock paper scissors, 0x45 couple dance, 1 idle) is kept here with its partner and sub state.
/// The scene supplies the boxes, notices and the player's checks.
/// The own rock paper scissors state (StateMicroGameRps, <see cref="MicroGameRpsState"/>) and couple dance state
/// (StateMicroGameCoupleDance, <see cref="MicroGameCoupleDanceState"/>) follow <see cref="StateChanged"/>.
/// </summary>
public sealed class MicrogameManager
{
    /// <summary>The player state ids (PCBase::GetCurStateId).</summary>
    public const int StateIdle = 1, StateBanner = 0x3b, StateRps = 0x3c, StateDance = 0x45;
    /// <summary>The state's sub states (0x97 banner, 0x99 waiting, 0x9a round reset, 0xa9 dance waiting).</summary>
    public const int SubBanner = 0x97, SubRpsWaiting = 0x99, SubRpsReset = 0x9a, SubDanceWaiting = 0xa9;
    public const string RpsRequestTag = "rpsGameRequest", RpsWaitingTag = "rpsGameWaiting",
        DanceRequestTag = "coupleDanceRequest", DanceWaitingTag = "coupleDanceWaiting", BannerCloseTag = "bannerClose";
    /// <summary>The banner ids the banner state carries (1 rock paper scissors, 2 couple dance).</summary>
    public const int BannerRps = 1, BannerDance = 2;
    /// <summary>The RPS string ids (the notices and the box texts) and the waiting boxes' button label.</summary>
    public const int WaitingLabelId = 0x476;

    /// <summary>SendOp::Microgame.</summary>
    public Action<MicrogameSend> Send = _ => { };
    /// <summary>FUN_141275260(id, 1, 1) / FUN_1412752d0(key, 1): the system notice with the text.</summary>
    public Action<string> Notice = _ => { };
    /// <summary>The common string of an id (GetStringCommon) and of a key (GetStringCommonByKey); "{0}" style formats are filled by <see cref="Format"/>.</summary>
    public Func<int, string> StringId = _ => "";
    public Func<string, string> StringKey = _ => "";
    /// <summary>FormatStringId / the key format: the text with the name filled in.</summary>
    public Func<string, string, string> Format = (text, name) => text;
    /// <summary>The name of a player in the field (its character id, WorldService::FUN_141bd1530), "" when unknown.</summary>
    public Func<long, string> NameOf = _ => "";
    /// <summary>A player with that character id is in the field (FUN_141bd1530 finds it): most subs do nothing without it.</summary>
    public Func<long, bool> InField = _ => true;
    /// <summary>The block check (the buddy list's block of that player).</summary>
    public Func<long, bool> IsBlocked = _ => false;
    /// <summary>In the cube mode / in sub scene 0x620001f: requests are refused.</summary>
    public Func<bool> RequestsRefused = () => false;
    /// <summary>The own player is the target (the banner's own entity).</summary>
    public Func<long, bool> IsSelf = _ => false;
    /// <summary>FUN_140b883c0 / IsWithinMicroGameDistance / FUN_140b884e0 / FUN_140b887b0 of the banner listeners (true = passes).</summary>
    public Func<bool> RpsCheckA = () => true, WithinDistance = () => true, PositionOk = () => true, StateOk = () => true;
    /// <summary>Target-specific IsWithinMicroGameDistance (@0x140b88470) override taking the target character id; null falls back to <see cref="WithinDistance"/>.</summary>
    public Func<long, bool> TargetWithinDistance;
    /// <summary>The banner's running couple dance event (CoupleDanceContext) exists.</summary>
    public Func<bool> DanceEventRunning = () => true;
    /// <summary>The couple dance context's event id, 0 with none.</summary>
    public Func<int> DanceEventId = () => 0;
    /// <summary>The clock of <see cref="Tick"/>, in ms.</summary>
    public Func<long> Clock = () => Environment.TickCount64;
    /// <summary>How long after the box's time a server that never answers holds the player in the waiting sub state.</summary>
    public const int NoAnswerMs = 5000;
    /// <summary>The box's timer (m_boxSeconds, the constant MicroGameRequestDuration); 0 sends none.</summary>
    public int BoxSeconds;
    /// <summary>Shows a box; closes the open box with the tag.</summary>
    public Action<MicrogameBox> ShowBox = _ => { };
    public Action<string> CloseBox = _ => { };
    /// <summary>Sub 0x12: the couple dance event window 0x4f71 closes when it is open (vfunc_67).</summary>
    public Action CloseEventDialog = () => { };

    /// <summary>The state's events for the dialogs.</summary>
    public event Action RpsRoundReset;
    public event Action<RpsCardPlayed> RpsCardPlay;
    public event Action<IReadOnlyList<(int ItemId, ushort Grade)>> RpsRewardList;
    public event Action<DanceStartMessage> DanceStarted;
    public event Action<DanceAnswerMessage> DanceAnswered;
    /// <summary>The player state, partner or banner changed.</summary>
    public event Action StateChanged;

    /// <summary>Whether the own PC is in the state after <see cref="StateChanged"/> entered it. The original asks the PC itself
    /// (GetCurStateId), so a state the PC refused (dead, a mount without it, the partner's PC not there) is none; here the manager
    /// goes back to idle.</summary>
    public Func<int, bool> PlayerIs = _ => true;

    /// <summary>GetCurStateId of the local player.</summary>
    public int State { get; private set; } = StateIdle;
    public long Partner { get; private set; }
    public int SubState { get; private set; }
    public int BannerId { get; private set; }
    /// <summary>The couple dance stage fallback when no own PC state machine is attached (see <see cref="MicroGameCoupleDanceState.Stage"/>).</summary>
    public int DanceRound { get; private set; }

    long waitEnds;     // 0 = nothing awaited
    bool waitIsOurs;   // the own request (its end sends the cancel), not an accepted one

    MicrogameBox request, waiting;
    /// <summary>The request box is open.</summary>
    public bool RequestBoxOpen => request != null;
    public bool WaitingBoxOpen => waiting != null;

    /// <summary>Back to the idle state (vfunc_59(1, 0, 0, 0)). The state exits close no message box (StateMicroGameRps::vfunc_5
    /// @0x140b86810 and the dance's vfunc_5 only drop their data): the request and waiting boxes close in their own packet cases
    /// and the buttons answer whatever the state is, so a hit or an event end leaves an open request box answerable.</summary>
    public void ToIdle()
    {
        waitEnds = 0;
        State = StateIdle;
        Partner = 0;
        SubState = 0;
        BannerId = 0;
        StateChanged?.Invoke();
    }

    /// <summary>GameEventRpsCli::vfunc_6 (@0x140ce5990, gameeventcli.cpp:1009-1019): when the RPS event ends, leave
    /// StateMicroGameRps (0x3c) or StateBanner (0x3b) with banner id 1 to StateIdle.</summary>
    public void OnRpsEventEnded()
    {
        if (State == StateRps || (State == StateBanner && BannerId == BannerRps))
            ToIdle();
    }

    /// <summary>GameEventCoupleDanceCli::vfunc_6 (@0x140ce5ca0, gameeventcli.cpp:1056-1066): when the Couple Dance event ends,
    /// leave StateMicroGameCoupleDance (0x45) or StateBanner (0x3b) with banner id 2 to StateIdle.</summary>
    public void OnDanceEventEnded()
    {
        if (State == StateDance || (State == StateBanner && BannerId == BannerDance))
            ToIdle();
    }

    void Enter(int state, long partner, int sub)
    {
        State = state;
        Partner = partner;
        SubState = sub;
        BannerId = 0;
        waitIsOurs = false;
        AwaitAnswer();
        StateChanged?.Invoke();
        LeaveRefused(state);
    }

    void EnterBanner(int id)
    {
        State = StateBanner;
        BannerId = id;
        SubState = SubBanner;
        Partner = 0;
        waitEnds = 0;
        StateChanged?.Invoke();
        LeaveRefused(StateBanner);
    }

    void AwaitAnswer() => waitEnds = BoxSeconds > 0 ? Clock() + BoxSeconds * 1000L + NoAnswerMs : 0;

    /// <summary>
    /// Ours: the end of a wait nobody answers. The waiting box's time out sends nothing (@0x140bac700, @0x140bacda0) and the waiting sub
    /// state takes no move (vfunc_8), so the original stands until the server ends the request; without that packet the player could only be
    /// freed by a hit or the partner's leave. <see cref="NoAnswerMs"/> after the box's time the player goes back to idle, the own request with
    /// the cancel the box's button sends. The partner's client ends its side by its own check (the partner is in no micro game state).
    /// </summary>
    public void Tick()
    {
        if (waitEnds == 0 || Clock() < waitEnds) return;
        waitEnds = 0;
        if (State is not (StateRps or StateDance)) return;
        CloseWaiting();
        if (waitIsOurs) Send(State == StateRps ? new RpsCancelWaiting(Partner) : new DanceCancelWaiting(DanceEventId(), Partner));
        ToIdle();
    }

    void LeaveRefused(int state)
    {
        if (State == state && !PlayerIs(state)) ToIdle();
    }

    void CloseWaiting()
    {
        if (waiting == null) return;
        var tag = waiting.Tag;
        waiting = null;
        CloseBox(tag);
    }

    void CloseRequest()
    {
        if (request == null) return;
        var tag = request.Tag;
        request = null;
        CloseBox(tag);
    }

    /// <summary>OnMicrogamePacket @0x140b73cc0.</summary>
    public void OnPacket(MicrogameMessage m)
    {
        switch (m)
        {
            case RpsBannerMessage: EnterBanner(BannerRps); break;
            case RpsRequestReceived r: OnRpsRequest(r.Target); break;
            case RpsRequestSentMessage s:
                if (!InField(s.Target)) break;
                Enter(StateRps, s.Target, SubRpsWaiting);
                waitIsOurs = true;
                waiting = new MicrogameBox(RpsWaitingTag, StringId(0xd0d), "", 0, s.Target, BoxSeconds, WaitingLabelId);
                ShowBox(waiting);
                break;
            case RpsAcceptedMessage a:
                if (!InField(a.Target)) break;
                CloseWaiting();
                if (State == StateRps && Partner == a.Target && SubState == SubRpsWaiting)
                {
                    AwaitAnswer();
                    Notice(StringId(0xd10));
                }
                break;
            case RpsDeclinedMessage d:
                if (!InField(d.Target)) break;
                CloseWaiting();
                if (State != StateRps || Partner != d.Target) break;
                ToIdle();
                Notice(Format(StringId(0xd0f), NameOf(d.Target)));
                break;
            case RpsResetMessage:
                if (State != StateRps) break;
                SubState = SubRpsReset;
                waitEnds = 0;
                StateChanged?.Invoke();
                RpsRoundReset?.Invoke();
                break;
            case RpsRequestStaleMessage st:
                if (!InField(st.Target)) break;
                if (request is { Tag: RpsRequestTag } && request.Name == NameOf(st.Target))
                {
                    CloseRequest();
                    Notice(StringId(0xd04));
                }
                break;
            case RpsFailedMessage f:
                Notice(Format(StringId(f.Why switch { 0 => 0xd0a, 1 => 0xd07, 2 => 0xd0b, 3 => 0xd06, _ => 0xd11 }), NameOf(f.Actor)));
                CloseWaiting();
                CloseRequest();
                if (State == StateRps && Partner == f.Actor) ToIdle();
                break;
            case RpsCardPlayed c:
                if (State == StateRps) RpsCardPlay?.Invoke(c);
                break;
            case RpsRewardList l:
                RpsRewardList?.Invoke(l.Items);
                break;
            case DanceBannerMessage: EnterBanner(BannerDance); break;
            case DanceRequestReceived r: OnDanceRequest(r.Value, r.Target); break;
            case DanceRequestSentMessage s:
                if (!InField(s.Target)) break;
                Enter(StateDance, s.Target, SubDanceWaiting);
                waitIsOurs = true;
                waiting = new MicrogameBox(DanceWaitingTag, StringKey("s_microgame_couple_dance_waiting"), "", s.Value, s.Target, BoxSeconds, WaitingLabelId);
                ShowBox(waiting);
                break;
            case DanceAcceptedMessage a:
                // The client closes the rock paper scissors waiting box here (s_strRpsWaiting), a slip: the dance waiting box is the
                // one open, and the start (0x12) closes it anyway.
                CloseWaiting();
                if (!InField(a.Target)) break;
                if (State == StateDance && Partner == a.Target && SubState == SubDanceWaiting)
                {
                    AwaitAnswer();
                    Notice(StringKey("s_microgame_couple_dance_response_accept"));
                }
                break;
            case DanceDeclinedMessage d:
                if (!InField(d.Target)) break;
                CloseWaiting();
                if (State != StateDance || Partner != d.Target) break;
                ToIdle();
                Notice(Format(StringKey("s_microgame_couple_dance_response_decline"), NameOf(d.Target)));
                break;
            case DanceCancelledMessage c:
                if (request is { Tag: DanceRequestTag } && request.Value == c.Value && request.Target == c.Target)
                {
                    CloseRequest();
                    Notice(StringKey("s_microgame_couple_dance_request_cancel"));
                }
                break;
            case DanceStartMessage st:
                if (State != StateDance) break;
                CloseEventDialog();
                if (!DanceEventRunning()) break;
                CloseWaiting();
                waitEnds = 0;
                DanceRound = 0;
                DanceStarted?.Invoke(st);
                break;
            case DanceAnswerMessage an:
                if (State != StateDance) break;
                DanceRound = an.Time + 1;
                DanceAnswered?.Invoke(an);
                break;
            case DanceFailedMessage f:
                Notice(Format(StringKey(f.Why switch
                {
                    0 => "s_microgame_couple_dance_request_failed_peer_wrong_state",
                    1 => "s_microgame_couple_dance_request_failed_blocked_in_this_field",
                    2 => "s_microgame_couple_dance_accept_failed_peer_wrong_state",
                    3 => "s_microgame_couple_dance_banner_failed_blocked_in_this_field",
                    _ => "s_microgame_couple_dance_failed",
                }), NameOf(f.Actor)));
                CloseWaiting();
                CloseRequest();
                if (State == StateDance && Partner == f.Actor) ToIdle();
                break;
        }
    }

    /// <summary>FUN_140b73d60 sub 1: a request received. Nothing without the requester in the field; then the checks in order, each
    /// refusing (sub 6), the block check with its notice.</summary>
    void OnRpsRequest(long target)
    {
        if (!InField(target)) return;
        bool blocked = false;
        if (State != StateBanner || BannerId != BannerRps || request != null || (blocked = IsBlocked(target)) || RequestsRefused())
        {
            if (blocked) Notice(StringId(0xd09));
            Send(new RpsRefuse(target));
            return;
        }
        Send(new RpsRequestAccepted(target));
        string name = NameOf(target);
        request = new MicrogameBox(RpsRequestTag, Format(StringId(0xd0e), name), name, 0, target, BoxSeconds, 0);
        ShowBox(request);
    }

    /// <summary>FUN_140b751b0 sub 0xe: a request received, the same order as sub 1 with the couple dance texts (refusal sub 0x14).</summary>
    void OnDanceRequest(int value, long target)
    {
        if (!InField(target)) return;
        bool blocked = false;
        if (State != StateBanner || BannerId != BannerDance || request != null || (blocked = IsBlocked(target)) || RequestsRefused())
        {
            if (blocked) Notice(StringKey("s_microgame_couple_dance_response_failed_blocked_user"));
            Send(new DanceRefuse(value, target));
            return;
        }
        Send(new DanceRequestAccepted(value, target));
        string name = NameOf(target);
        request = new MicrogameBox(DanceRequestTag, Format(StringKey("s_microgame_couple_dance_request_recv"), name), name, value, target, BoxSeconds, 0);
        ShowBox(request);
    }

    /// <summary>HandleRpsGameRequestButton / HandleCoupleDanceRequestButton (uimessagebox.cpp:2305, :2353): the request box's button
    /// (0 accepts, another declines). A requester who left the field gets no answer and changes no state (:2312, :2362).</summary>
    public void RequestBoxResult(int button)
    {
        var box = request;
        if (box == null) return;
        request = null;
        if (!InField(box.Target)) return;
        if (box.Tag == RpsRequestTag)
        {
            if (button == 0)
            {
                Send(new RpsAccept(box.Target));
                Enter(StateRps, box.Target, SubRpsWaiting);
            }
            else Send(new RpsDecline(box.Target));
        }
        else if (box.Tag == DanceRequestTag)
        {
            if (button == 0)
            {
                Send(new DanceAccept(box.Value, box.Target));
                Enter(StateDance, box.Target, SubDanceWaiting);
            }
            else Send(new DanceDecline(box.Value, box.Target));
        }
    }

    /// <summary>OnRpsWaitingBoxResult @0x140bac700 / OnCoupleDanceWaitingBoxResult @0x140bacda0: only button 0 (the cancel) in the matching
    /// state with a partner sends the cancel, then the player goes back to the idle state.</summary>
    public bool WaitingBoxResult(int button)
    {
        var box = waiting;
        waiting = null;
        if (button != 0 || box == null) return true;
        if (box.Tag == RpsWaitingTag)
        {
            if (State != StateRps || Partner == 0) return true;
            Send(new RpsCancelWaiting(Partner));
            ToIdle();
        }
        else if (box.Tag == DanceWaitingTag)
        {
            if (State != StateDance || Partner == 0) return true;
            Send(new DanceCancelWaiting(DanceEventId(), Partner));
            ToIdle();
        }
        return true;
    }

    /// <summary>The scene closed a box of ours (the player's Esc, a timeout): it is not tracked any more.</summary>
    public void BoxEnded(string tag)
    {
        if (request?.Tag == tag) request = null;
        if (waiting?.Tag == tag) waiting = null;
    }

    /// <summary>UIBannerEventListenerRpsGame::vfunc_1 @0x140bac2f0 after the banner's target is known: the checks in order, then sub 1.</summary>
    public bool RpsChallenge(long target)
    {
        if (IsSelf(target))
        {
            ShowBox(new MicrogameBox(BannerCloseTag, StringId(0xd0c), "", 0, 0, 0, 0));
            return false;
        }
        if (IsBlocked(target)) { Notice(StringId(0xd08)); return false; }
        if (!RpsCheckA()) { Notice(StringId(0xd00)); return false; }
        if (!(TargetWithinDistance?.Invoke(target) ?? WithinDistance())) { Notice(StringId(0xd01)); return false; }
        if (!PositionOk()) { Notice(StringId(0xd02)); return false; }
        if (!StateOk()) { Notice(StringId(0xd03)); return false; }
        Send(new RpsChallenge(target));
        return true;
    }

    /// <summary>UIBannerEventListenerCoupleDance::vfunc_1 @0x140bac880: the own banner, the running event, then the same checks with the
    /// couple dance texts, then sub 0xe.</summary>
    public bool DanceChallenge(long target)
    {
        if (IsSelf(target))
        {
            ShowBox(new MicrogameBox(BannerCloseTag, StringKey("s_microgame_couple_dance_close"), "", 0, 0, 0, 0));
            return false;
        }
        if (!DanceEventRunning()) { Notice(StringKey("s_microgame_couple_dance_end_event")); return false; }
        if (IsBlocked(target)) { Notice(StringKey("s_microgame_couple_dance_request_failed_blocked_user")); return false; }
        if (!(TargetWithinDistance?.Invoke(target) ?? WithinDistance())) { Notice(StringKey("s_microgame_couple_dance_request_failed_wrong_distance")); return false; }
        if (!PositionOk()) { Notice(StringKey("s_microgame_couple_dance_request_failed_wrong_position")); return false; }
        if (!StateOk()) { Notice(StringKey("s_microgame_couple_dance_request_failed_wrong_state")); return false; }
        Send(new DanceChallenge(DanceEventId(), target));
        return true;
    }
}
