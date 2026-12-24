using System;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2Godot.Ui;

/// <summary>
/// CInstrumentManager (client/ms2/instrumentmanager.cpp) and UIPlayInstrumentDialog (0x4eec, <see cref="PlayInstrumentDialogController"/>): the
/// item function OpenInstrument (@0x140d23c50) puts the player into the play instrument state and opens the dialog; the PlayInstrument packets
/// (every mode) go to the manager, whose General MIDI audio runs through <see cref="InstrumentAudio"/> with distance rolloff and music ducking.
/// Live only; <see cref="WatchInstrument"/> subscribes once while the HUD lives.
/// </summary>
public partial class HudScene
{
    InstrumentManager instrumentManager;

    /// <summary>
    /// FUN_140c8dab0 (petmanager.cpp:141): CInstrumentManager +0x28 m_scoreUid, the uid of the score the local player plays
    /// (<see cref="InstrumentManager.ScoreUid"/>; 0 before the manager is made). The bag's destroy and trade checks
    /// (invenslot.cpp:1428, :1697), the pet bag's (petmanager.cpp:515), the storage deposit (store.cpp:595) and the shop sell
    /// (uishopdialog.cpp:2100) refuse that score item.
    /// </summary>
    long PlayingScoreUid() => instrumentManager?.ScoreUid ?? 0;
    InstrumentAudio instrumentAudio;
    PlayInstrumentDialogController instrumentDialog;     // from open until the close
    MovieDialog instrumentMovie;                         // the movie, from open until the unload
    static readonly PlayInstrumentDialogController.KeptState instrumentKept = new();     // the client's dialog lives for the process
    bool instrumentWatched;
    Action unwatchInstrument;

    bool InstrumentOpen => instrumentDialog != null && !instrumentDialog.IsClosed;

    void WatchInstrument()
    {
        if (instrumentWatched || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        instrumentWatched = true;
        var mgr = EnsureInstrumentManager(live);
        Action<InstrumentMessage> got = mgr.OnPacket;
        // IWorldServiceCallback: vfunc_4 (map left) runs at the field's leave (FUN_141bcf8d0, worldservice_1.cpp:5757-5763),
        // vfunc_1 (map entered) at its load complete (:6920), both before the field enter movie (:6942). The map left's volume
        // reapply (instrumentmanager.cpp:283-291) so comes before the movie's sound fade out, not after it.
        Action<Ms2.Net.Packets.RequestFieldEnter> leaving = _ => mgr.OnMapLeft();
        Action<int, long> entered = (_, _) =>
        {
            if (InstrumentOpen) instrumentDialog.Close();
            live.LeaveOwnPlayInstrument();
            mgr.OnMapEntered();
        };
        Action<int> pcLeft = mgr.OnActorRemoved;
        Action<bool> mute = muted => { if (muted) mgr.Mute(); else mgr.Unmute(); };
        FieldAudio.InstrumentPlaying = () => mgr.Refs > 0;   // the cut scene fade's saved volumes (FUN_14125fe20's instrument refs)
        live.InstrumentReceived += got;
        live.FieldMoveStarted += leaving;
        live.FieldEntered += entered;
        live.FieldPcLeft += pcLeft;
        SoundBuses.InstrumentMuteChanged += mute;
        Action otherVolume = () => mgr.UpdateVolume(true);
        SoundBuses.OtherPlayersVolumeChanged += otherVolume;
        var unhookBuddies = Ms2.Ui.Hud.InstrumentBuddyHooks.Attach(live.Buddies, () => mgr.UpdateVolume(false), live.RefreshInstrumentEffectsByCharacter);
        unwatchInstrument = () =>
        {
            unhookBuddies();
            live.InstrumentReceived -= got; live.FieldMoveStarted -= leaving; live.FieldEntered -= entered; live.FieldPcLeft -= pcLeft; SoundBuses.InstrumentMuteChanged -= mute; SoundBuses.OtherPlayersVolumeChanged -= otherVolume; instrumentWatched = false;
            FieldAudio.InstrumentPlaying = static () => false;
            if (InstrumentOpen) instrumentDialog.Close();
            live.LeaveOwnPlayInstrument();
            mgr.OnMapLeft();
            if (instrumentAudio != null && IsInstanceValid(instrumentAudio))
            {
                instrumentAudio.StopPlayback();
                instrumentAudio.QueueFree();
            }
            instrumentAudio = null;
            instrumentManager = null;
            Ms2.Ui.InputBlock.InstrumentEnsemble = () => false;
        };
    }

    InstrumentManager EnsureInstrumentManager(Ms2Godot.Net.LiveSession live)
    {
        if (instrumentManager != null) return instrumentManager;
        var tables = hudModel.Tables;
        if (instrumentAudio == null || !IsInstanceValid(instrumentAudio))
        {
            instrumentAudio = new InstrumentAudio { Name = "InstrumentAudio" };
            instrumentAudio.BindClock(() => live.ClientTick);
            AddChild(instrumentAudio);
        }
        InstrumentManager mgr = null;
        mgr = new InstrumentManager
        {
            Sound = instrumentAudio,
            LocalObjectId = () => live.Me.ObjectId,
            HasLocalPlayer = () => live.HasOwnPlayer,
            LocalPosition = () => live.OwnPositionMs2,
            FindItem = uid => live.Items.Get(uid) is { } e ? InventoryController.ToItem(e, tables.Items) : null,
            CategoryOfInstrument = id => tables.Instruments.CategoryOfInstrument(id),
            FindCategory = tables.Instruments.FindCategory,
            Send = live.SendInstrument,
            Notice = key => SystemNoticeText(tables.Common(key) ?? ""),
            NoticeById = id => SystemNoticeText(tables.Common(id) ?? ""),
            NotThisPlaceSound = () => FieldAudio.Instance?.PlayUi("system_notice_error_warningNotThisPlace"),
            PlaceBlocked = () => live.CubeMap.PermissionApplies(3, live.OwnAccountId, hudModel.HasLocalPlayer, live.Party.IsMemberByAccountId),
            Box = key => MessageBoxQueue.Show(MessageBoxQueue.Create(0, tables.Common(key) ?? "", null, "")),
            FeatureEnabled = hudModel.IsFeatureEnabled,
            InParty = () => live.Party.IsInParty,
            CanPlayEnsemble = () => live.OwnEventBuff(4),
            OpenAutoPlayPane = () => { if (!SystemShopDialogOpen) OpenSystemShopDialog(5); },
            RefreshAutoPlayPane = () => { if (SystemShopDialogOpen && systemShop.Mode == 5) systemShop.RefreshInstrument(); },
            IsBlocked = live.IsActorBlockedBuddy,
            OffBgmWhilePlayInstrument = () => GameOptions.Current.SoundOption.OffBgmWhilePlayInstrument,
            ReapplySoundVolumes = () => FieldAudio.ApplyVolumes(Ms2.Formats.Options.SoundVolumes.From(GameOptions.Current.SoundOption, mgr.Refs > 0, Ms2.Formats.Options.SoundMix.Shared.AppActive)),
            MusicDuck = on =>
            {
                if (on) FieldAudio.Fades.StartFadeOut(2, 300);
                else
                {
                    FieldAudio.Fades.StartFadeIn(2, 5000);
                    FieldAudio.FadeStarted();   // the reapply before it put the full volume on the bus: the fade's first frame is 0
                }
            },
            BaseInstrumentVolume = () => InstrumentManager.MidiVolumeFromOptions(
                GameOptions.Current.SoundOption.MuteAll,
                GameOptions.Current.SoundOption.InstrumentSoundStep,
                GameOptions.Current.SoundOption.MainSoundStep),
            OtherPlayersScale = () => Ms2.Formats.Options.SoundMix.Shared.OtherPlayersScale,
            InMusicConcert = () => Ms2.Formats.World.EffectPart.IsMusicConcert(live.CurrentMapId, hudModel.IsFeatureEnabled(0x60)),
            ListenInRadius = tables.MusicListenInRadius,
            ListenOutRadius = tables.MusicListenOutRadius,
            ReadScoreXml = ReadMusicScoreXml,
            ConcertFirework = (id, _) => live.PlayConcertFirework(id),
            ActorExists = live.InstrumentActorExists,
            ActorInPlayState = live.InstrumentActorInPlayState,
            SetActorAnimSpeed = live.SetInstrumentActorAnimSpeed,
            SetActorMotionLevel = live.SetInstrumentActorMotionLevel,
            ServerTime = () => live.ServerTime,
            ClientTick = () => live.ClientTick,
            ServerTick = () => live.ServerTick,
        };
        mgr.OnMapEntered();
        mgr.PcStateChanged += sub => live.SetOwnPlayInstrumentSub(sub);
        mgr.Closed += () =>
        {
            if (InstrumentOpen) instrumentDialog.Close();
        };
        instrumentManager = mgr;
        // CInputKeyHandler::FUN_14116d7a0(0xf) bit 4 (inputkeyhandler.cpp:130-141): keyboard play blocks action/quickslot keys
        Ms2.Ui.InputBlock.InstrumentEnsemble = () => instrumentManager is { Ensemble: true };
        return mgr;
    }

    string ReadMusicScoreXml(string name)
    {
        if (string.IsNullOrEmpty(name) || assets?.Packs == null) return null;
        string path = "musicscore/" + name.Replace('\\', '/').TrimStart('/');
        if (!assets.Packs.Exists("Xml", path)) return null;
        byte[] raw = assets.Packs.Read("Xml", path);
        int offset = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF ? 3 : 0;
        return System.Text.Encoding.UTF8.GetString(raw, offset, raw.Length - offset);
    }

    /// <summary>OpenInstrument's checks (@0x140d23c50, <see cref="InstrumentOpenCheck.Decide"/>) in the client's order: the feature, the
    /// player's state, sub-state and held item, the blocked action 0xf (its box), the map's limit, the write music and play dialogs, the pre-listening, the house
    /// permission 3 and the concert registration. Each notice is ShowSystemNotice(text, 1, 1).</summary>
    bool CanOpenInstrument(InventoryController inv, Item item)
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) { GD.Print("instrument: needs the live session"); return false; }
        var mgr = EnsureInstrumentManager(live);
        int state = live.OwnCurStateIdNow;
        var f = new InstrumentOpenCheck.Facts
        {
            FeatureOn = mgr.FeatureEnabled(10),
            ShutDown = live.ContentShutdown.IsShutdown(ContentShutdownState.Instrument),
            HasPlayer = state >= 0,
            Dead = inv.LocalPlayerDead(),
            StateId = state,
            SubState = live.OwnCurSubStateNow,
            HoldsItem = live.HeldItem.Held,
            ActionBlocked = live.Blocks.FindBlockedAction(InstrumentOpenCheck.BlockedAction) != null,
            HasFieldData = live.HasFieldData,
            LimitContent8 = live.FieldHasLimitContent(8),
            WriteMusicOpen = WriteMusicOpen,
            PreListening = mgr.HasOtherFlags(0),
            PlayDialogOpen = InstrumentOpen,
            HouseForbids = live.CubeMap.PermissionApplies(3, live.OwnAccountId, hudModel.HasLocalPlayer, live.Party.IsMemberByAccountId),
            ConcertAllows = live.ConcertAllowsOwnPc(hudModel.IsFeatureEnabled(0x60)),
        };
        var r = InstrumentOpenCheck.Decide(f);
        if (r.Blocked) live.Blocks.BlockedBox(InstrumentOpenCheck.BlockedAction);
        else if (!r.Open) ShowCastNotice(r.Notice, 0, preGate: true);
        if (Ms2Godot.Net.LiveSession.LiveCheck && !r.Open) GD.Print($"instrument: open refused ({r.Notice.Key ?? r.Notice.StringId.ToString()})");
        return r.Open;
    }

    /// <summary>OpenInstrument after the use request: the player's state 0x2f with sub-state 0x7d (StatePlayInstrument::vfunc_4 calls
    /// SetInstrument with the item's instrument id, StatePlayInstrumentData::GetInstrumentId @0x140dde200 (stateplayinstrumentdata.cpp:200-205):
    /// the item's property param1, <see cref="ItemData.InstrumentId"/>) and the play dialog.</summary>
    void OpenInstrumentItem(Item item)
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        var mgr = EnsureInstrumentManager(live);
        var inst = hudModel.Tables.Instruments.FindInstrument(item.Data.InstrumentId);
        var anims = inst is { } d
            ? new Ms2.Net.Replay.InstrumentAnimations(d.AnimationReady, d.AnimationPlayIdle, d.AnimationPlayLevel1, d.AnimationPlayLevel2, d.AnimationPlayLevel3, d.AnimationPlayLevel4)
            : default;
        if (!live.EnterOwnPlayInstrument(item.Data.Id, item.Data.InstrumentId, anims, () =>
        {
            // StatePlayInstrument::vfunc_5 (@0x140ddf110, stateplayinstrumentdata.cpp:380-381): leaves state 0x2f -> Stop()
            if (mgr.InstrumentSelected || InstrumentOpen) mgr.Stop();
        }, inst is { } row ? new Ms2.Net.Replay.InstrumentEffectRow(row.IsExpensive, row.ReadyEffect, row.PlayEffect) : null)) return;
        mgr.EnterPcState();
        int bagTab = -1;
        var c = new PlayInstrumentDialogController
        {
            Kept = instrumentKept,
            Manager = mgr,
            Table = hudModel.Tables.Instruments,
            FindItem = mgr.FindItem,
            Notice = key => mgr.Notice(key),
            IsPartyLeader = () => live.Party.IsLeader(live.CharacterId),
            Tick = () => live.ClientTick,
            LeavePlayState = live.LeaveOwnPlayInstrument,
            GetMasteryExp = () => live.Mastery.Loaded ? live.Mastery.Get(2) : (live.Me.User?.Mastery.Length > 2 ? (uint)live.Me.User.Mastery[2] : 0u),
            GetMasteryGrade = () => live.MasteryGradeOf(2),
            MasteryGradeValue = g => hudModel.Tables.MasteryRecipes.Value(2, g),
            IsAutoPlayPaneOpen = () => SystemShopDialogOpen && systemShop.Mode == 5,
            CloseAutoPlayPane = () => { if (SystemShopDialogOpen && systemShop.Mode == 5) systemShop.Close(); },
            KeyName = k => hudModel.Keys?.GetKeyName(k) ?? "",
            KeyDisplayName = k => hudModel.Keys?.GetKeyDisplayName(k) ?? "",
            WasKeyPressed = InstrumentKeyPressed,
            WasKeyReleased = InstrumentKeyReleased,
            IsTextFieldFocused = () => UiFocus.IsTyping || Ms2.Ui.InputBlock.TextFieldFocused(),
            SlotItemUid = key => inventory?.FindSlotItem(key)?.Uid ?? 0,
            InventoryClosed = () => !InventoryOpen,
            // asked for inside the load below: the bag is made after this window is in the tree
            OpenInventoryAtTab = tab => bagTab = tab,
        };
        c.Unloaded += () =>
        {
            instrumentMovie?.Host.Unload(); instrumentMovie?.QueueFree(); instrumentMovie = null;
        };
        if (instrumentMovie != null) { instrumentMovie.Host.Unload(); instrumentMovie.QueueFree(); instrumentMovie = null; }
        instrumentDialog = c;
        // CInstrumentManager::SetInstrument @0x140d07130 stores the id and the uid, then calls OpenDialog(0x4eec): the load
        // (OnLoadComplete @0x14100a470) takes the slot count from the set instrument, and opens the bag only when it finds one
        mgr.SetInstrument(item.Data.InstrumentId, item.Uid);
        instrumentMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        GD.Print($"instrument: open item {item.Data.Id} instrument {item.Data.InstrumentId} load={instrumentMovie.Loaded}");
        uiRoot.AddChild(instrumentMovie);
        if (bagTab >= 0) OpenInstrumentBag(bagTab);
    }

    /// <summary>The bag beside the instrument window: OpenDialog(0x4e2d), then UIInventoryDialog::FUN_141999d40(tab), the bar's index, or
    /// m_194 (the bag's tab the load binds).</summary>
    void OpenInstrumentBag(int tab)
    {
        OpenInventory();
        if (inventory is { IsClosed: false } inv && !inv.ShowTab(tab)) inv.View?.SelectTab(tab);
    }

    readonly bool[] instrumentKeyPressed = new bool[KeyIdEnd];
    readonly bool[] instrumentKeyReleased = new bool[KeyIdEnd];
    bool instrumentKeysDirty;

    bool InstrumentKeyPressed(int key) => (uint)key < (uint)instrumentKeyPressed.Length && instrumentKeyPressed[key];
    bool InstrumentKeyReleased(int key) => (uint)key < (uint)instrumentKeyReleased.Length && instrumentKeyReleased[key];

    /// <summary>Records non-echo key press/release edges for UIPlayInstrumentDialog::vfunc_72's keyboard scan (0 allocations).</summary>
    void InstrumentKeyEvent(InputEvent e)
    {
        if (!InstrumentOpen || instrumentManager is not { Ensemble: true }) return;
        if (e is not InputEventKey { Echo: false } k) return;
        int id = IdOfKey(k);
        if ((uint)id >= (uint)instrumentKeyPressed.Length) return;
        if (k.Pressed) instrumentKeyPressed[id] = true;
        else instrumentKeyReleased[id] = true;
        instrumentKeysDirty = true;
    }

    /// <summary>CInstrumentManager::Update (instrumentmanager.cpp:511) and UIPlayInstrumentDialog::vfunc_72, per frame.</summary>
    void InstrumentTick()
    {
        instrumentManager?.Update();
        if (InstrumentOpen) instrumentDialog.Update();
        if (instrumentKeysDirty)
        {
            Array.Clear(instrumentKeyPressed);
            Array.Clear(instrumentKeyReleased);
            instrumentKeysDirty = false;
        }
    }

    // the live run's steps
    internal bool InstrumentIsOpen => InstrumentOpen;
    internal string InstrumentState => instrumentManager == null ? "none"
        : $"open={InstrumentOpen} instrument={instrumentManager.InstrumentId} pc={instrumentManager.PcState:x}/{instrumentManager.PcSub:x} mode={instrumentDialog?.Mode} loaded={instrumentMovie?.Loaded} voices={instrumentAudio?.ActiveVoices ?? 0} notes={instrumentAudio?.NotesStarted ?? 0} peak={instrumentAudio?.PeakHeld ?? 0f:F3} refs={instrumentManager.Refs}";
    internal float InstrumentAudioPeak => instrumentAudio?.PeakHeld ?? 0f;
    internal long InstrumentAudioNotes => instrumentAudio?.NotesStarted ?? 0;
    internal void InstrumentResetPeak() => instrumentAudio?.ResetPeak();
    internal bool InstrumentNote(int key) => InstrumentOpen && instrumentManager.NoteOn(instrumentDialog.NoteOf(key));
    internal bool InstrumentNoteOff(int key) => InstrumentOpen && instrumentManager.NoteOff(instrumentDialog.NoteOf(key));
    internal void InstrumentCloseScripted() { if (InstrumentOpen) instrumentDialog.RequestClose(); }
    /// <summary>The play dialog's score play (CInstrumentManager::PlayScore) of the bag score <paramref name="scoreUid"/>.</summary>
    internal bool InstrumentPlayScoreScripted(long scoreUid) => InstrumentOpen && instrumentManager.PlayScore(scoreUid);
    internal long PlayingScoreUidScripted => PlayingScoreUid();
    /// <summary>The play dialog's party ensemble (CInstrumentManager::PlayEnsemble) of the bag score <paramref name="scoreUid"/>.</summary>
    internal bool InstrumentPlayEnsembleScripted(long scoreUid) => InstrumentOpen && instrumentManager.PlayEnsemble(scoreUid);
    internal bool InstrumentPerformingScripted => instrumentManager is { Performing: true };
    /// <summary>The bag's destroy check (InvenSlot::vfunc_26, <see cref="InventoryController.CanDragOut"/>) of the item <paramref name="uid"/>.</summary>
    internal int BagCanDragOutScripted(long uid) =>
        inventory != null && Ms2Godot.Net.LiveSession.Instance?.Items.Get(uid) is { } e ? inventory.CanDragOut(InventoryController.ToItem(e, hudModel.Tables.Items)) : -1;
}
