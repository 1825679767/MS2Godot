using Godot;
using System;
using Ms2.Formats.Model;
using Ms2.Net.Packets;
using Ms2.Ui;

namespace Ms2Godot.Net;

/// <summary>
/// TaxiStationAction (action key 8, <see cref="Ms2.Ui.TaxiStationAction"/>) over the live field: its poll runs in the
/// interact poll between gathering and the interact npc, and the key runs <see cref="TaxiKey"/>.
/// The can-move check is Unk_PCMove::FUN_141683ef0 (<see cref="MoveGatePasses"/>).
/// A house station (0xe725ea17) takes the key only with the house-taxi privilege (<see cref="HasHomeTaxiPrivilege"/>).
/// </summary>
public partial class LiveSession
{
    /// <summary>The taxi action, its requested list (DAT_143ab3098) and the field's stations.</summary>
    public readonly TaxiStationAction TaxiAction = new();
    /// <summary>TaxiStationAction::vfunc_2 (@0x14095bef0, actionkeyobject.cpp:811-821): the HUD opens the world map (0x4e42)
    /// when closed, calls SetTaxiMode(1) and adds guide trigger 0x11. Unset: the key does nothing.</summary>
    public Action TaxiKey;
    bool taxiPolled;
    /// <summary>The last interact poll gave the key to the taxi action (m_nCur 8).</summary>
    public bool TaxiPolled => taxiPolled;
    Vec3 taxiAt;
    Func<bool> taxiPoll;

    /// <summary>CHomePrivilege::FUN_14050da30 (@0x14050da30, homeprivilege.cpp:113-128): a home (!HasNoHome) on this field
    /// (m_n20 == GetFieldId) whose group (FUN_1408a0d30 on m_n24) has privilegeTaxi.</summary>
    public bool HasHomeTaxiPrivilege()
    {
        if (Home.HasNoHome) return false;
        var info = Home.Info;
        return info.Field20 == FieldId && UgcMaps()?.HasTaxiPrivilege(info.Field20, info.Field24) == true;
    }

    /// <summary>OnResponseCube 0x14's last step (scenestategame.cpp:10240-10241): in a house-privilege taxi field
    /// (CTaxiManager::FUN_14085f730) FUN_141739450 runs again, revealing when the result byte is 0. The field's stations
    /// check the field themselves.</summary>
    public event Action<bool> HomeTaxiRerun;

    /// <summary>vfunc_1 at the last polled point: the current field is DAT_143ab2870, the found list DAT_143ab3078.</summary>
    bool PollTaxi()
    {
        TaxiAction.Send ??= Send;
        bool hasPlayer = selfObject >= 0 && player != null && IsInstanceValid(player);
        return TaxiAction.Poll(hasPlayer, Me.Dead, hasPlayer && MoveGatePasses(), InteractPlayerStateId(), taxiAt, HasHomeTaxiPrivilege(), Portals?.FieldId ?? 0,
                               Ms2Godot.Ui.StubHudData.Instance.FoundTaxis);
    }

    void UseTaxi()
    {
        if (selfObject < 0 || player == null || !IsInstanceValid(player)) return;   // vfunc_2: no player, return
        TaxiKey?.Invoke();
    }

    // ---- the ride: the world map's TakeTaxi (@0x141b5a550) enters StateTaxiCall (0x25) with the field ----

    /// <summary>Client::Constants TaxiCallDuration / TaxiCallBestDriverDuration (ms) and TaxiCallBestDriverLevel (the HUD sets
    /// them from the constants table).</summary>
    public int TaxiCallDurationMs = 3000, TaxiBestDriverDurationMs = 3000, TaxiBestDriverLevel = 25;
    TaxiCallState taxiCall;
    int taxiStateAtBegin;

    /// <summary>GetCurStateId() is 0x25: a call is running.</summary>
    public bool TaxiCalling => taxiCall is { Finished: false };
    /// <summary>StateTaxiCall::vfunc_8 (@0x1417d9e0, statetaxicalldata.cpp:302-304) returns before State::vfunc_8 (state.cpp:~632, where
    /// the queued skill is cast) while m_n10 is not 0x65: in phases 0x66-0x6a no skill fires. In 0x65 one does, and the cast's state
    /// change ends the call (<see cref="TaxiSkillCast"/>). No allocation.</summary>
    public bool TaxiHoldsSkill => taxiCall is { HoldsSkill: true };

    /// <summary>A skill's cast in phase 0x65 sends the owner to the skill state (ChangeState): the call ends.</summary>
    public void TaxiSkillCast(bool entersSkillState) { if (entersSkillState) EndTaxiCall(); }

    /// <summary>The local player is in the field (WorldService::GetLocalPlayer).</summary>
    public bool TaxiPlayerReady => selfObject >= 0 && player != null && IsInstanceValid(player);
    public bool TaxiPlayerDead => Me.Dead;
    public int TaxiPlayerStateId => InteractPlayerStateId();
    public bool TaxiPlayerRiding => player != null && IsInstanceValid(player) && player.Mount != null;
    /// <summary>The own ridee's data for SendRequestRideMode1 (mypc.cpp:3566): none without a ride or without its data.</summary>
    public (bool HasData, int Type, bool EnableRideOffUI) OwnRideeData
    {
        get
        {
            var ride = player != null && IsInstanceValid(player) ? player.Mount?.Data : null;
            if (LogPackets) GD.Print($"live: own ridee for the taxi ride off: {(ride != null ? $"type {ride.Type}, enableRideOffUI {ride.EnableRideOffUI}" : "none")}");
            return (ride != null, ride?.Type ?? 0, ride?.EnableRideOffUI ?? false);
        }
    }
    /// <summary>The world map's RequestRide mode 1 send (<c>RideOffActionTaxi</c>).</summary>
    public void SendRideOffRequest(Ms2.Net.Wire.IOutPacket packet) { if (LogPackets) GD.Print($"live: taxi ride off sent, {packet}"); if (game != null) Send(packet); }
    /// <summary>MyPC::vfunc_121's case 3 (mypc.cpp:3414-3419): the world map starts the call after the dismount (set by the HUD).</summary>
    public Action<RideOffAction> TaxiAfterRideOff;
    /// <summary>WorldService::FUN_141bcfd30(0x85359406, the player's point, TaxiStationFindDistance, 1, 0) != 0.</summary>
    public bool TaxiStationNear => TaxiAction.FindStation(taxiAt) >= 0;

    /// <summary>The roll of vfunc_4's m_bSurprise (FUN_140768090, a float in [0,1)); replaceable for the checks.</summary>
    public Func<float> TaxiRandom01 = () => Random.Shared.NextSingle();
    /// <summary>The taxi effect xml and its client space transform each SpawnTaxiEffect made (for the checks).</summary>
    public Action<string, Xform> TaxiEffectSpawned;

    /// <summary>
    /// vfunc_59(0x25, new StateTaxiCallData(field)): vfunc_4 starts phase 0x65 for TaxiCallDuration, or
    /// TaxiCallBestDriverDuration from TaxiCallBestDriverLevel; vfunc_3 sends RequestTaxi mode 1 at 0x69 and
    /// spawns the call / arrive / leave effects (<see cref="SpawnTaxiEffect"/>); the bar, the call animation, the idle and face and
    /// the voice are <see cref="TaxiCallState"/>'s hooks.
    /// A mounted player's call goes through RideOffActionTaxi first (mypc.cpp:3414-3419, the world map's
    /// RideOffForTaxi, <see cref="TaxiAfterRideOff"/>).
    /// The on-foot branch turns the player first (<see cref="TurnForTaxiCall"/>).
    /// </summary>
    public void StartTaxiCall(int field, int level)
    {
        taxiCall = new TaxiCallState
        {
            Send = Send,
            CastText = Ms2.Ui.Hud.MessageBoxData.Common(0x64b),
            StartCasting = (text, ms) => CastingBar?.StartCastingText(null, text ?? "", ms, showTime: false, activeBar: true, endText: ""),
            CancelCasting = () => CastingBar?.Cancel(),
            PlaySound = key => FieldAudio.Instance?.PlayUi(key),
            ReleaseHeldItem = () => HeldItem.EnterState(HeldItemState.TaxiCall, Send),
            PlayAnimation = name =>
            {
                if (!TaxiPlayerReady) return;
                var played = player.PlayStateAnimation(name);
                if (LiveCheck) GD.Print($"live: taxi call animation {name} -> {played?.Key ?? "none"}{(played is { Holds: true } ? " (held to the idle)" : "")}, prefix '{player.WeaponPrefix}'");
            },
            PlayIdle = () => { if (TaxiPlayerReady) player.StopInteractAnim(); },
            PlayFace = name => { if (TaxiPlayerReady) player.PlayFace(name, false); },
            // StateIdle::vfunc_4 (stateidle.cpp:167-191): the idle sub state ends the held Object_React_B, then the rest face
            EnterIdle = () => { if (TaxiPlayerReady) { player.StopInteractAnim(); player.RestFace(); } },
            SetShown = shown => { if (TaxiPlayerReady) player.ShowBody(shown); },
        };
        taxiStateAtBegin = Me.State;
        taxiCall.Begin(true, field, TaxiCallState.Duration(level, TaxiBestDriverLevel, TaxiCallDurationMs, TaxiBestDriverDurationMs), true);
        taxiCall.Surprise = 0.9f < TaxiRandom01();                                  // vfunc_4 :201
        var (call, arrive, leave) = TaxiCallState.EffectKeys(level >= TaxiBestDriverLevel);   // :188-199
        taxiCall.CallEffect = TaxiEffectPath(call);
        taxiCall.ArriveEffect = TaxiEffectPath(arrive);
        taxiCall.LeaveEffect = TaxiEffectPath(leave);
        taxiCall.SpawnEffect = SpawnTaxiEffect;
    }

    /// <summary>The player's rotation (PCBase::vfunc_20) for TakeTaxi's turn: the facing's z, MS2 degrees.</summary>
    public Vec3 TaxiPlayerRotation => TaxiPlayerReady ? new Vec3(0, 0, player.FacingRotZ) : default;

    /// <summary>TakeTaxi's SetRotationAndTargetYaw(kRot) (uiworldmapdialog.cpp:1421, pcbase.cpp:1448) before the call: the player
    /// faces kRot.z at once (<see cref="TaxiStationAction.CallRotation"/>), on foot only.</summary>
    public void TurnForTaxiCall(Vec3 rotation)
    {
        if (!TaxiPlayerReady) return;
        float before = player.FacingRotZ;
        player.FaceRotZ((float)rotation.Z);
        if (LiveCheck) GD.Print($"live: taxi call yaw {before:0.0} -> {(float)rotation.Z:0} (facing {player.FacingRotZ:0.0}), {TaxiAction.StationRotations.Count} station(s), state {OwnCurStateIdNow}");
    }

    string TaxiEffectPath(string key)
    {
        try { return Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage).CommonResource(key); }
        catch (Exception ex) { GD.PushWarning($"taxi effect {key}: {ex.Message}"); return ""; }
    }

    /// <summary>StateTaxiCall::SpawnTaxiEffect (@0x1417fdc00, :345-379): the effect at <see cref="TaxiEffectPlacement"/>'s transform, from
    /// the nearest taxi station within TaxiStationFindDistance + 100 of the owner, else in front of the owner. Caster kind 1 (the local
    /// player). The position is client space (<c>FieldPortals.ToMs2</c> of the godot point).</summary>
    void SpawnTaxiEffect(string effect)
    {
        if (player == null || !IsInstanceValid(player)) return;
        SpawnTaxiEffectAt(effect, Ms2Godot.World.FieldPortals.ToMs2(player.GlobalPosition), player.FacingRotZ, taxiCall?.Surprise ?? false,
                          Ms2.Audio.SoundMusicEffectState.CasterMyPc);
    }

    /// <summary>SpawnTaxiEffect from the owner's position and rotation (FUN_1417b8370's vfunc_18 / vfunc_20), the object kind 1 for
    /// the own player and 3 for another (:376).</summary>
    void SpawnTaxiEffectAt(string effect, Vec3 own, float rotZ, bool surprise, int casterKind)
    {
        int st = TaxiAction.FindStation(own, TaxiAction.FindDistance + TaxiEffectPlacement.SearchExtra);
        bool has = st >= 0;
        var xf = TaxiEffectPlacement.Compute(has, has ? TaxiAction.Stations[st] : own, has ? TaxiAction.StationRotations[st] : new Vec3(0, 0, 0),
                                             own, new Vec3(0, 0, rotZ), surprise);
        GD.Print($"live: taxi effect {effect} at {xf.T.X:0.0} {xf.T.Y:0.0} {xf.T.Z:0.0}, station {(has ? st.ToString() : "none")}, caster {casterKind}");
        TaxiEffectSpawned?.Invoke(effect, xf);
        remote?.InsertEffectAt(effect, xf, casterKind);
    }

    /// <summary>StateTaxiCall on another player (statetaxicalldata.cpp:167-379; FUN_1417b8370 is the state's owner, so the body
    /// hides and shows on that player): the own call's phases (<see cref="TaxiCallState"/> with Local false, so no bar, voice,
    /// held item or RequestTaxi), the duration and effect set from the player's level (vfunc_78, FUN_141b71c00), its own
    /// surprise roll, and the effects at the station near that player as object kind 3. The phases end with Idle.</summary>
    internal TaxiCallState RemoteTaxiCall(Ms2.Net.Replay.RemotePcStates st, RemotePc owner, int level)
    {
        TaxiCallState call = null;
        call = new TaxiCallState
        {
            PlayAnimation = name => owner.PlayNamed(name, 1f),
            // PlayAnimationById(0): IDLE at the body's rate, no restart
            PlayIdle = () => owner.PlayAction(Ms2.Net.Replay.RemotePcStates.ActIdle, owner.AnimSpeed, false),
            PlayFace = owner.Face,
            EnterIdle = () => st.ChangeState(Ms2.Net.Replay.RemotePcStates.StateIdle),
            SetShown = owner.SetBodyShown,
            SpawnEffect = effect =>
            {
                var at = owner.Position;
                SpawnTaxiEffectAt(effect, new Vec3(at.X, at.Y, at.Z), owner.RotationZ, call.Surprise,
                                  Ms2.Audio.SoundMusicEffectState.CasterOtherPc);
            },
        };
        bool best = level >= TaxiBestDriverLevel;
        var (callKey, arrive, leave) = TaxiCallState.EffectKeys(best);
        call.CallEffect = TaxiEffectPath(callKey);
        call.ArriveEffect = TaxiEffectPath(arrive);
        call.LeaveEffect = TaxiEffectPath(leave);
        call.Surprise = 0.9f < TaxiRandom01();
        call.Begin(true, 0, TaxiCallState.Duration(level, TaxiBestDriverLevel, TaxiCallDurationMs, TaxiBestDriverDurationMs), false);
        return call;
    }

    /// <summary>The own state is set (CStateManager::ChangeState, statemanager.cpp:291, through PCBase::vfunc_59, pcbase.cpp:1098): the
    /// old state's vfunc_5 runs and the state is swapped in every phase, so the call ends and no RequestTaxi goes out, 0x69 included
    /// (<see cref="TaxiCallState.LeaveState"/>). Run for the server's UserState, OnDeadUser's vfunc_137, a ride and a skill's cast.
    /// A hit that changes the state ends it the same way (<see cref="OwnCallHits.LeaveByHit"/>, ReactToHits); a damage hit that keeps
    /// the state is <see cref="TaxiCallState.Cancel"/> (<see cref="OwnCallHits.Kept"/>).</summary>
    void EndTaxiCall()
    {
        if (taxiCall == null) return;
        taxiCall.LeaveState();
        taxiCall = null;
    }

    /// <summary>The Player's per-frame ask (<see cref="Player.TaxiHold"/>). StateTaxiCall::vfunc_8 (@0x1417d9e0, :302-315): in 0x65
    /// the move direction sends the owner to state 2 (the call ends); in the other phases the state holds the body.</summary>
    bool TaxiHoldsMove(bool moveInput)
    {
        if (treeWatering != null) return TreeWateringHoldsMove(moveInput);    // StateTreeWatering::vfunc_8 (LiveSession.TreeWatering.cs)
        if (cashCall != null) return CashCallHoldsMove(moveInput);    // StateCashCall::vfunc_8, the same hold (LiveSession.CashCall.cs)
        if (homeCall != null) return HomeCallHoldsMove(moveInput);    // StateHomeConvenient::vfunc_8 (LiveSession.HomeConvenient.cs)
        if (taxiCall == null) return false;
        bool held = taxiCall.HoldsMove(moveInput);
        if (taxiCall.Finished) taxiCall = null;
        return held;
    }

    /// <summary>The call is no longer the own state: a state other than the one the call began in (the server's UserState),
    /// death, a ride, or a skill's cast. A hit's reaction is <see cref="OwnCallHits"/>, from ReactToHits.</summary>
    bool TaxiStateLeft() =>
        selfObject < 0 || player == null || !IsInstanceValid(player) || Me.Dead || Me.State != taxiStateAtBegin
        || player.Mount != null || player.DeathHoldsMove || player.SkillSequence != null;

    void TickTaxi(double delta)
    {
        TickCashCall(delta);      // StateCashCall::vfunc_3 (LiveSession.CashCall.cs)
        TickHomeCall(delta);      // StateHomeConvenient::vfunc_3 (LiveSession.HomeConvenient.cs)
        TickOwnTaxiCall(delta);
        SetIdleStateRecord();     // the own records' state (LiveSession.CashCall.cs)
    }

    void TickOwnTaxiCall(double delta)
    {
        if (taxiCall == null) return;
        if (TaxiStateLeft()) { EndTaxiCall(); if (taxiCall == null) return; }
        taxiCall.Tick(delta);
        if (taxiCall.Finished) taxiCall = null;
    }
}
