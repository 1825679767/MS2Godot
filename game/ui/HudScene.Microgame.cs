using System;
using System.Collections.Generic;
using Godot;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The micro games (rock paper scissors and the couple dance): the Microgame packets (RecvOp 0x114, OnMicrogamePacket
/// @0x140b73cc0) drive <see cref="MicrogameManager"/>, whose message boxes (request, waiting, banner close) and notices the scene
/// shows, and the pick dialogs 0x4f60 (UIMicroGameRps), 0x4f70 (UIMicroGameCoupleDance), the stage text 0x4f72
/// (UIMicroGameCoupleDanceMessage) and the event window 0x4f71 (UICoupleDanceEventDialog). Each controller is made once; its movie
/// loads when the dialog is shown (the client keeps the dialog objects and loads them with the scene).
/// The banner over the local player follows the own PC's StateBanner (<see cref="Player.BannerChanged"/> into <see cref="Net.LiveBanners.SetOwn"/>), and a click on any
/// player's banner comes back as UIBanner's listeners (UIBannerEventListenerRpsGame::vfunc_1 @0x140bac2f0,
/// UIBannerEventListenerCoupleDance::vfunc_1 @0x140bac880) with that player's character id.
/// The arcade mode of the dance buttons (PlayArcade mode 7) is shown by <see cref="OnPlayArcade"/>; its pick goes out as PlayArcade
/// (<see cref="PlayArcadeDanceRequest"/>).
/// The own rock paper scissors state (StateMicroGameRps 0x3c, <see cref="Player.Rps"/>) follows the manager: its enter and leave,
/// the round reset, the card (PlayCard) and the random chat line (FUN_140b877c0); the state's result, partner notice and exit come
/// back here (<see cref="WireRpsPlayer"/>).
/// The own couple dance state (StateMicroGameCoupleDance 0x45, <see cref="Player.Dance"/>) follows the manager: its enter
/// and leave, stage intro/picker/answer/end/finish transitions and emotions, and the stage message dialog 0x4f72.
/// The game menu's coupledance entry opens the event window (FUN_14193d320 @0x14193d320, uigamemenudialog.cpp:2147: no event shows the
/// s_microgame_couple_dance_event_invalid_event notice, else ToggleDialog(0x4f71), whose close of an open window asks first, vfunc_71);
/// the menu's count is the completed steps (FUN_140bfe180), refreshed at each recount.
/// <para>
/// The rock paper scissors emoticons hang on those states (statemicrogame.cpp). PlayCard (@0x140b87310) runs only at sub state 0x9a.
/// It hides 0x4f60, keeps the card, the mode and the card's action name, and goes to 0x9b, where the PC plays that emotion. Once
/// that animation ends (vfunc_3), FUN_140b87e00 shows the result. FUN_140b87ad0 shows each card on its own PC: the local player's,
/// and the partner's, whose card comes from the partner's state sync (StateSyncObjectMicroGameRps: card, mode and action,
/// state.cpp:2196); a PC not in state 0x3c gives -1 and shows nothing. Each PC's emoticon entity takes kind 3, the movie
/// FUN_140b8b470 names (0 Emo_rpsgame_rock, 1 _paper, 2 _scissors), and opens at the head anchor, 90 up plus the PC offset
/// (UIEmoticon::Entity vfunc_6). Both stay until the state exits (vfunc_5 → FUN_140b87cc0 closes them).
/// </para>
/// </summary>
public partial class HudScene
{
    MicrogameManager microgame;
    MicroGameRpsController microRps;
    MovieDialog microRpsMovie;
    MicroGameCoupleDanceController microDance;
    MovieDialog microDanceMovie;
    MicroGameCoupleDanceMessageController microDanceMessage;
    MovieDialog microDanceMessageMovie;
    CoupleDanceEventDialogController coupleDanceEvent;
    MovieDialog coupleDanceEventMovie;
    Action unwatchMicrogame;
    readonly Dictionary<string, MessageBoxData> microgameBoxes = new();

    /// <summary>The micro game dialogs while they are loaded, for checks.</summary>
    public MicrogameManager Microgame => microgame;
    public MicroGameRpsController MicroRps => microRpsMovie != null ? microRps : null;
    public MicroGameCoupleDanceController MicroDance => microDanceMovie != null ? microDance : null;
    public MicroGameCoupleDanceMessageController MicroDanceMessage => microDanceMessageMovie != null ? microDanceMessage : null;
    public CoupleDanceEventDialogController CoupleDanceEvent => coupleDanceEventMovie != null ? coupleDanceEvent : null;

    string MicroText(string key) => hudModel.Tables?.Common(key) ?? "";

    void WatchMicrogame()
    {
        UnwatchMicrogame();
        if (Net.LiveSession.Instance is not { } live) return;
        var m = microgame = new MicrogameManager
        {
            Send = live.SendMicrogame,
            Notice = SystemNoticeText,
            StringId = id => hudModel.Tables?.Common(id) ?? "",
            StringKey = MicroText,
            Format = (text, name) => ClientFormat.Format(text, hudModel.ShownName(name)),
            NameOf = id => live.FieldPcNameOfCharacter(id) ?? "",
            InField = id => live.FieldPcNameOfCharacter(id) != null,
            IsBlocked = id => live.FieldPcNameOfCharacter(id) is { } n && live.Buddies.FindByName(n) is { Blocked: true },
            IsSelf = id => live.OwnFieldCharacterId == id,
            DanceEventRunning = () => live.CoupleDanceValue.Get() != null,
            DanceEventId = () => live.CoupleDanceValue.Get()?.EventId ?? 0,
            RpsCheckA = live.RpsTicket,
            TargetWithinDistance = live.IsWithinMicroGameDistanceOf,
            RequestsRefused = () => player != null && IsInstanceValid(player) && (player.Craft.CubeMode1 || MovieLayerHost.Layers.CurrentSubScene == Ms2.Ui.SubSceneId.BeautyShop),
            StateOk = MicroGameStateOk,
            PositionOk = MicroGamePlaceOk,
            PlayerIs = MicroGameEntered,
            BoxSeconds = assets?.Packs != null ? Ms2.Ui.FeatureElements.Constants(assets.Packs).Int("MicroGameRequestDuration", 20) : 20,
            ShowBox = ShowMicrogameBox,
            CloseBox = CloseMicrogameBox,
            CloseEventDialog = () => { if (coupleDanceEventMovie != null) coupleDanceEvent?.Close(); },
        };
        Action<MicrogameMessage> on = m.OnPacket;
        live.MicrogameReceived += on;
        // ResetRound @0x140b876a0 (the state's round, then 0x4f60 popped up) and PlayCard @0x140b87310 (0x4f60 hidden once the
        // sub and the ranges pass); without the own PC the dialog alone
        Action reset = () =>
        {
            RpsReady(live)?.Rps.ResetRound();
            var c = EnsureMicroRps(); c.PopUp(); OpenMicroRps();
        };
        Action<RpsCardPlayed> card = c =>
        {
            if (RpsReady(live) is not { } me || !me.Rps.Active) { microRps?.Hide(); return; }
            if (me.Rps.Sub != MicroGameRpsState.SubRound || c.Mode > 3 || c.Card > 2 || c.Pick > 2) return;
            microRps?.Hide();
            me.Rps.PlayCard(c.Mode, c.Card, c.Pick, live.RpsGame());
        };
        // the own PC's states follow the manager's (vfunc_59(0x3c/0x45/0x3b, ...) and vfunc_59(1));
        // RPS and Dance sync before Banner so accepting a request transitions 0x3b -> 0x3c/0x45 directly without bouncing through Idle (1).
        Action state = () => { SyncRpsState(live); SyncDanceState(live); SyncBannerState(live); };
        Action<DanceStartMessage> start = st =>
        {
            if (DanceReady(live) is { } me && me.Dance.Active)
            {
                me.StartDance(st.Stages);
                return;
            }
            var c = EnsureMicroDance();
            if (st.Stages.Count > 0) c.SetPrevious(st.Stages[0]);
            c.Show(0, MicroGameCoupleDanceController.MicroGameSeconds);
            OpenMicroDance();
        };
        Action<DanceAnswerMessage> answer = an =>
        {
            if (DanceReady(live) is { } me && me.Dance.Active)
            {
                me.AnswerDance(an.Time, an.Flag, an.A, an.B);
                return;
            }
            microDance?.Hide();
        };
        // sub 10 (microgamemanagercli.cpp:375-388): FUN_141abf6e0 of the reward notify 0x4e5d per item
        Action<IReadOnlyList<(int ItemId, ushort Grade)>> rewards = items =>
        {
            foreach (var (itemId, grade) in items) EnsureRewardNotify()?.ShowItemReward(itemId, grade);
        };
        // GameEventCoupleDanceCli::OnStart: the event window follows the step values (0x834 / 0x835) through the user value listeners.
        Action<GameEventVariable> steps = _ => OnCoupleDanceSteps();
        m.RpsRoundReset += reset;
        m.RpsCardPlay += card;
        m.RpsRewardList += rewards;
        m.StateChanged += state;
        m.DanceStarted += start;
        m.DanceAnswered += answer;
        Net.LiveBanners.Clicked = (type, characterId) =>
        {
            if (type == MicrogameManager.BannerRps) m.RpsChallenge(characterId);
            else if (type == MicrogameManager.BannerDance) m.DanceChallenge(characterId);
        };
        // GameEventCoupleDanceCli::vfunc_6 (@0x140ce5ca0, gameeventcli.cpp:1043-1067): event end closes 0x4f71 and leaves 0x45 or 0x3b(2)
        Action danceEventChanged = () =>
        {
            if (live.CoupleDanceValue.Get() != null) return;
            if (coupleDanceEventMovie != null) coupleDanceEvent?.Close();
            m.OnDanceEventEnded();
        };
        live.CoupleDanceValue.Changed += danceEventChanged;
        live.UserValues.RegisterListener(CoupleDanceEventDialogController.CountersValueType, steps);
        live.UserValues.RegisterListener(CoupleDanceEventDialogController.StepsValueType, steps);
        unwatchMicrogame = () =>
        {
            live.MicrogameReceived -= on;
            live.CoupleDanceValue.Changed -= danceEventChanged;
            live.UserValues.UnregisterListener(CoupleDanceEventDialogController.CountersValueType, steps);
            live.UserValues.UnregisterListener(CoupleDanceEventDialogController.StepsValueType, steps);
            m.RpsRoundReset -= reset;
            m.RpsCardPlay -= card;
            m.RpsRewardList -= rewards;
            m.StateChanged -= state;
            m.DanceStarted -= start;
            m.DanceAnswered -= answer;
            Net.LiveBanners.Clicked = null;
            foreach (var b in microgameBoxes.Values) MessageBoxQueue.Remove(b);
            microgameBoxes.Clear();
            if (microRps != null) microRps.Hide();
            if (microDance != null && microDance.Mode == 0) microDance.Hide();
            if (player != null && IsInstanceValid(player))
            {
                if (player.Banner.Active) player.LeaveBanner();
                if (player.Rps.Active) player.LeaveRps();
                if (player.Dance.Active) player.LeaveDance();
            }
            Net.LiveBanners.SetOwn(0);
            FreeMovie(ref microRpsMovie);
            FreeMovie(ref microDanceMovie);
            FreeMovie(ref microDanceMessageMovie);
            FreeMovie(ref coupleDanceEventMovie);
            microRps = null; microDance = null; microDanceMessage = null; coupleDanceEvent = null;
            microgame = null;
        };
    }

    void UnwatchMicrogame()
    {
        unwatchMicrogame?.Invoke();
        unwatchMicrogame = null;
    }

    /// <summary>The per frame part: the hide checks and the dialog's place (UIMicroGameRps::vfunc_15 / UIMicroGameCoupleDance::ShouldHide: the player left the
    /// micro game state; both hides do nothing once hidden) and the event window's banner button.</summary>
    void MicrogameTick()
    {
        if (microgame == null) return;
        microgame.Tick();
        if (microRps != null && microgame.State != MicrogameManager.StateRps) microRps.Hide();
        else microRps?.Process();
        if (microDance != null && microDance.Mode == 0 && microgame.State != MicrogameManager.StateDance) microDance.Hide();
        else microDance?.Process();
        if (coupleDanceEventMovie != null) coupleDanceEvent?.RefreshBannerButton();
    }

    /// <summary>UICoupleDanceEventDialog::FUN_140bfe1a0, the step values' listener: the open window refreshes its rewards, a closed one
    /// recounts its completed steps.</summary>
    void OnCoupleDanceSteps() => EnsureCoupleDanceEvent().OnUserValueChanged();

    /// <summary>The micro game's message box (type 1, preset 1; the client's request, waiting and banner boxes): its button goes back
    /// to the manager.</summary>
    void ShowMicrogameBox(MicrogameBox b)
    {
        var box = b.Create(button =>
        {
            microgameBoxes.Remove(b.Tag);
            switch (b.Tag)
            {
                case MicrogameManager.RpsRequestTag:
                case MicrogameManager.DanceRequestTag: microgame?.RequestBoxResult(button); break;
                case MicrogameManager.RpsWaitingTag:
                case MicrogameManager.DanceWaitingTag: microgame?.WaitingBoxResult(button); break;
                case MicrogameManager.BannerCloseTag: if (button == 0) microgame?.ToIdle(); break;
            }
        }, b.CancelLabelId != 0 ? hudModel.Tables?.Common(b.CancelLabelId) : "");
        if (microgameBoxes.TryGetValue(b.Tag, out var old)) MessageBoxQueue.Remove(old);
        microgameBoxes[b.Tag] = box;
        MessageBoxQueue.Show(box);
    }

    void CloseMicrogameBox(string tag)
    {
        if (!microgameBoxes.Remove(tag, out var box)) return;
        if (MessageBoxQueue.Current() == box) MessageBoxQueue.Layer?.CloseBox();
        else MessageBoxQueue.Remove(box);
    }

    MicroGameRpsController EnsureMicroRps()
    {
        if (microRps != null) return microRps;
        var c = new MicroGameRpsController
        {
            Send = p => Net.LiveSession.Instance?.SendMicrogame(p),
            RandChat = RpsRandomChat,
            OffsetX = ActionTooltip?.OffsetX ?? ActionTooltipController.DefaultOffsetX,
            OffsetY = ActionTooltip?.OffsetY ?? ActionTooltipController.DefaultOffsetY,
            UnloadMovie = () => FreeMovie(ref microRpsMovie),
        };
        c.Unloaded += () => FreeMovie(ref microRpsMovie);
        return microRps = c;
    }

    void OpenMicroRps() { if (microRpsMovie == null) OpenMovie(microRps, ref microRpsMovie); }

    Player bannerPlayer;
    Player rpsPlayer;
    Player dancePlayer;

    /// <summary>The own PC with its StateBanner (0x3b) hooks, set the first time a PC is seen; null without one.</summary>
    Player BannerReady(Net.LiveSession live)
    {
        if (CoupleReady(live) == null) return null;
        if (bannerPlayer != player) WireBannerPlayer(player);
        return player;
    }

    void WireBannerPlayer(Player me)
    {
        bannerPlayer = me;
        me.BannerChanged += Net.LiveBanners.SetOwn;
        me.BannerLeft += BannerClosed;
    }

    /// <summary>Syncs StateBanner (0x3b, statebannerdata.cpp) on the own PC so UserSync broadcasts 0x3b and banner id to field partners.</summary>
    void SyncBannerState(Net.LiveSession live)
    {
        if (microgame == null || BannerReady(live) is not { } me) return;
        bool inBanner = microgame.State == MicrogameManager.StateBanner;
        if (inBanner)
        {
            if (!me.Banner.Active || me.Banner.BannerId != microgame.BannerId || me.Banner.Sub != microgame.SubState)
                me.EnterBanner(microgame.BannerId, microgame.SubState);
        }
        else if (me.Banner.Active)
        {
            me.LeaveBanner();
        }
    }

    void BannerClosed()
    {
        if (microgame?.State == MicrogameManager.StateBanner) microgame.ToIdle();
    }

    /// <summary>The own PC with its couple dance hooks, set the first time a PC is seen; null without one.</summary>
    Player DanceReady(Net.LiveSession live)
    {
        if (CoupleReady(live) == null) return null;
        if (dancePlayer != player) WireDancePlayer(player);
        return player;
    }

    void WireDancePlayer(Player me)
    {
        dancePlayer = me;
        me.DanceEvent = () => Net.LiveSession.Instance?.CoupleDanceValue.Get();
        me.DanceUi += OnDanceUi;
        me.DanceLeft += DanceClosed;
    }

    void SyncDanceState(Net.LiveSession live)
    {
        if (microgame == null || DanceReady(live) is not { } me) return;
        bool inDance = microgame.State == MicrogameManager.StateDance;
        if (inDance && !me.Dance.Active)
        {
            if (live.FieldObjectOfCharacter(microgame.Partner) is { } partner) me.EnterDance(partner, microgame.SubState);
        }
        else if (!inDance && me.Dance.Active) me.LeaveDance();
    }

    void OnDanceUi(DanceStepUi ui)
    {
        switch (ui.Kind)
        {
            case DanceUiKind.ShowMessage:
                OpenMicroDanceMessage().ShowMessage(MicroText(ui.MessageKey), ui.DurationMs);
                break;
            case DanceUiKind.ShowStageMessage:
                OpenMicroDanceMessage().ShowStageMessage(ui.StageNumber, MicroText(ui.MessageKey), ui.DurationMs);
                break;
            case DanceUiKind.ShowPicker:
            {
                var c = EnsureMicroDance();
                c.SetPrevious(ui.PreviousDance);
                c.Show(0, 0);
                OpenMicroDance();
                break;
            }
            case DanceUiKind.HidePickerAndShowMessage:
                microDance?.Hide();
                OpenMicroDanceMessage().ShowMessage(MicroText(ui.MessageKey), ui.DurationMs);
                break;
            case DanceUiKind.OpenEventDialog:
                if (coupleDanceEventMovie == null) OpenCoupleDanceEvent();
                break;
        }
    }

    void DanceClosed()
    {
        if (microDance != null && microDance.Mode == 0) microDance.Hide();
        if (microgame?.State == MicrogameManager.StateDance) microgame.ToIdle();
    }

    /// <summary>The own PC with its rock paper scissors hooks, set the first time a PC is seen; null without one.</summary>
    Player RpsReady(Net.LiveSession live)
    {
        if (CoupleReady(live) == null) return null;    // the player found, its partner lookup set (FindPCById)
        if (rpsPlayer != player) WireRpsPlayer(player);
        return player;
    }

    /// <summary>The state's reads (FUN_140b883c0's ticket, CGameRule::GetRps's game data) and what it hands back: the partner's
    /// notice 0xd05, the result (FUN_140b87e00) and the exit (FUN_140b87cc0).</summary>
    void WireRpsPlayer(Player me)
    {
        rpsPlayer = me;
        me.RpsHasTicket = () => Net.LiveSession.Instance?.RpsTicket() == true;
        me.RpsGame = () => Net.LiveSession.Instance?.RpsGame();
        me.RpsPartnerLeft += () => SystemNoticeText(hudModel.Tables?.Common(MicroGameRpsState.NoticePartnerLeft) ?? "");
        me.RpsResult += o => RpsShowResult(me, o);
        me.RpsLeft += RpsClosed;
    }

    /// <summary>The manager's state on the own PC: entering 0x3c with the partner's object id and the sub (vfunc_59), leaving it
    /// to idle. The state's own leave comes back through <see cref="RpsClosed"/>.</summary>
    void SyncRpsState(Net.LiveSession live)
    {
        if (microgame == null || RpsReady(live) is not { } me) return;
        bool inRps = microgame.State == MicrogameManager.StateRps;
        if (inRps && !me.Rps.Active)
        {
            if (live.FieldObjectOfCharacter(microgame.Partner) is { } partner) me.EnterRps(partner, microgame.SubState);
        }
        else if (!inRps && me.Rps.Active) me.LeaveRps();
    }

    /// <summary>
    /// FUN_140b87e00's shown part: FUN_140b87ad0 (@0x140b87ad0) gives each PC's emoticon kind 3 with its card's movie (the own card,
    /// the partner's synced one; -1 shows nothing), then the line goes to chat 0x17 (GetStringByKey) and the result's notice.
    /// </summary>
    void RpsShowResult(Player me, RpsOutcome o)
    {
        if (Net.LiveSession.Instance is not { } live) return;
        int partner = me.Rps.Partner;
        if (World.NpcEmoticons.Live is { } emo)
        {
            if (MicroGameRpsState.MovieOf(o.Card) is { Length: > 0 } own) emo.ShowPcMicrogame(live.SelfObjectId, own);
            if (MicroGameRpsState.MovieOf(live.RpsCardOf(partner)) is { Length: > 0 } theirs) emo.ShowPcMicrogame(partner, theirs);
        }
        if (o.MessageKey != null) live.SendChat(new UserChatRequest(MicroGameRpsState.ChatKind, MicroText(o.MessageKey), "", 0));
        if (o.NoticeId != 0) SystemNoticeText(hudModel.Tables?.Common(o.NoticeId) ?? "");
        if (Net.LiveSession.LiveCheck) GD.Print($"rps: result card {o.Card} partner card {live.RpsCardOf(partner)} line {o.MessageKey} notice 0x{o.NoticeId:x}");
    }

    /// <summary>vfunc_5's FUN_140b87cc0 (@0x140b87cc0): both PCs' emoticons stopped; the manager's state follows to idle.</summary>
    void RpsClosed(int partner)
    {
        if (World.NpcEmoticons.Live is { } emo && Net.LiveSession.Instance is { } live)
        {
            emo.ClosePcMicrogame(live.SelfObjectId);
            emo.ClosePcMicrogame(partner);
        }
        if (microgame?.State == MicrogameManager.StateRps) microgame.ToIdle();
    }

    /// <summary>UIMicroGameRps's onRandChat, FUN_140b877c0 (@0x140b877c0) of the own PC's state: a random play line to chat 0x17.</summary>
    void RpsRandomChat()
    {
        if (Net.LiveSession.Instance is not { } live || player == null || !IsInstanceValid(player) || !player.Rps.Active) return;
        if (MicroGameRpsState.RandomPlayMessage(live.RpsGame(), player.RpsRandom) is { } key)
            live.SendChat(new UserChatRequest(MicroGameRpsState.ChatKind, MicroText(key), "", 0));
    }

    MicroGameCoupleDanceController EnsureMicroDance()
    {
        if (microDance != null) return microDance;
        var c = new MicroGameCoupleDanceController
        {
            Send = p => Net.LiveSession.Instance?.SendMicrogame(p),
            PlayArcade = code => Net.LiveSession.Instance?.SendMinigame(new PlayArcadeDanceRequest(code)),
            Context = () => Net.LiveSession.Instance?.CoupleDanceValue.Get() is { } e ? (e.EventId, e.Dances.Count) : ((int, int)?)null,
            Round = () => player != null && IsInstanceValid(player) && player.Dance.Active
                ? player.Dance.Stage
                : microgame?.State == MicrogameManager.StateDance ? microgame.DanceRound : null,
            OffsetX = ActionTooltip?.OffsetX ?? ActionTooltipController.DefaultOffsetX,
            OffsetY = ActionTooltip?.OffsetY ?? ActionTooltipController.DefaultOffsetY,
            UnloadMovie = () => FreeMovie(ref microDanceMovie),
        };
        c.Unloaded += () => FreeMovie(ref microDanceMovie);
        return microDance = c;
    }

    void OpenMicroDance() { if (microDanceMovie == null) OpenMovie(microDance, ref microDanceMovie); }

    MicroGameCoupleDanceMessageController EnsureMicroDanceMessage()
    {
        if (microDanceMessage != null) return microDanceMessage;
        var c = new MicroGameCoupleDanceMessageController { UnloadMovie = () => FreeMovie(ref microDanceMessageMovie) };
        c.Unloaded += () => FreeMovie(ref microDanceMessageMovie);
        return microDanceMessage = c;
    }

    /// <summary>The stage text dialog, opened on its first message.</summary>
    public MicroGameCoupleDanceMessageController OpenMicroDanceMessage()
    {
        var c = EnsureMicroDanceMessage();
        if (microDanceMessageMovie == null) OpenMovie(c, ref microDanceMessageMovie);
        return c;
    }

    /// <summary>The own PC is in the micro game state the manager entered; true without a PC, whose dialogs work alone.</summary>
    bool MicroGameEntered(int state) => player == null || !IsInstanceValid(player) || state switch
    {
        MicrogameManager.StateRps => player.Rps.Active,
        MicrogameManager.StateDance => player.Dance.Active,
        _ => player.Banner.Active,
    };

    /// <summary>FUN_140b73bc0 (<see cref="BannerState.CanJoinMicroGame"/>) of the own player.</summary>
    bool MicroGameStateOk() => player == null || !IsInstanceValid(player) || Net.LiveSession.Instance is not { } live
        || BannerState.CanJoinMicroGame(live.OwnCurStateIdNow, player.Craft.CubeMode1, player.OnWater, MovieLayerHost.Layers.CurrentSubScene == Ms2.Ui.SubSceneId.BeautyShop);

    /// <summary>FUN_140b884e0 (@0x140b884e0, statemicrogame.cpp:633-662) of the own player's position (vfunc_18): the body of the couple
    /// emotion's FUN_140b84dc0 (<see cref="Ms2.Ui.Skills.CoupleEmotionCast.Placeable"/>).</summary>
    bool MicroGamePlaceOk()
    {
        if (player == null || !IsInstanceValid(player)) return true;
        var g = player.GlobalPosition;
        return Ms2.Ui.Skills.CoupleEmotionCast.Placeable(new CouplePlaceProbe(player.GetWorld3D().DirectSpaceState), new System.Numerics.Vector3(g.X, -g.Z, g.Y));
    }

    CoupleDanceEventDialogController EnsureCoupleDanceEvent()
    {
        if (coupleDanceEvent != null) return coupleDanceEvent;
        var c = new CoupleDanceEventDialogController
        {
            Send = p => Net.LiveSession.Instance?.SendMicrogame(p),
            Event = () => Net.LiveSession.Instance?.CoupleDanceValue.Get(),
            StepStates = () => Net.LiveSession.Instance?.UserValues.GetString(0, CoupleDanceEventDialogController.StepsValueType,
                Net.LiveSession.Instance.CoupleDanceValue.Get()?.EventId ?? 0),
            Notice = key => SystemNoticeText(MicroText(key)),
            StateOk = MicroGameStateOk,
            NoAction = NoCurrentAction,
            PositionOk = MicroGamePlaceOk,
            BannerOpenFlag = () => microgame?.State == MicrogameManager.StateBanner && microgame.BannerId == MicrogameManager.BannerDance,
            CloseInBannerState = () => { if (microgame?.State == MicrogameManager.StateBanner) microgame.ToIdle(); },
            CloseBannerBox = () => ShowMicrogameBox(new MicrogameBox(MicrogameManager.BannerCloseTag, MicroText("s_microgame_couple_dance_close"), "", 0, 0L, 0, 0)),
            CountChanged = () => gameMenu?.UpdateNotifyCount(CoupleDanceEventDialogController.UiId),
        };
        c.Unloaded += () =>
        {
            FreeMovie(ref coupleDanceEventMovie);
            gameMenu?.OnDialogClosed(CoupleDanceEventDialogController.UiId);
        };
        return coupleDanceEvent = c;
    }

    /// <summary>FUN_14193d320 (@0x14193d320, uigamemenudialog.cpp:2147): no couple dance event shows the
    /// s_microgame_couple_dance_event_invalid_event notice (FUN_1412752d0); else ToggleDialog(0x4f71): an open window closes after
    /// vfunc_71's ask-close box, a closed one opens.</summary>
    void CoupleDanceMenu()
    {
        if (Net.LiveSession.Instance?.CoupleDanceValue.Get() == null) { SystemNotice("s_microgame_couple_dance_event_invalid_event"); return; }
        if (coupleDanceEventMovie != null) { if (!coupleDanceEvent.RequestClose()) coupleDanceEvent.Close(); return; }
        if (GuideRefusesOpen(CoupleDanceEventDialogController.Name)) return;
        OpenCoupleDanceEvent();
    }

    /// <summary>UICoupleDanceEventDialog's open (the game menu's couple dance button).</summary>
    public CoupleDanceEventDialogController OpenCoupleDanceEvent()
    {
        var c = EnsureCoupleDanceEvent();
        if (coupleDanceEventMovie == null)
        {
            OpenMovie(c, ref coupleDanceEventMovie);
            gameMenu?.OnDialogOpened(CoupleDanceEventDialogController.UiId);
        }
        return c;
    }
}
