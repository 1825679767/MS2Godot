using System;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Net;

/// <summary>
/// CSceneStateGame::OnResponseRide (0x79, @0x14172a8f0, scenestategame.cpp:12026) for the own pc: modes 0, 1 and 2
/// (<see cref="OwnRide"/>), other players' in <see cref="Net.RemoteLayer.OnRide"/>; the own pc's passenger map and
/// no-boarding flag of modes 3-6 (<see cref="RidePassengers"/>), mode 3's own StateHold on another player's mount
/// (<see cref="Player.HoldOn"/>). RecvOp NpcRide (CSceneStateGame::OnNpcRide) binds an npc to an owner actor
/// (<see cref="Net.NpcLayer.Ride"/>). The ridee's forced sync on a non-sequence skill use (Ridee::FUN_141706650,
/// mypc.cpp:1219-1226) is <see cref="Player.ForceSyncStep"/>. The ridee's skill set is <see cref="OwnSkillSets"/>.
/// The own pc's ride-off-first cast (IsUnrideOnUse, mypc.cpp:2447-2470) is <see cref="RideOffForSkill"/>, and its follow-up
/// cases 1 (UseSkill), 6 (TakeLR) and 0x19 (UseGlideItem) run in <see cref="OnResponseRide"/> (mypc.cpp:3374-3445).
/// </summary>
public partial class LiveSession
{
    /// <summary>CommonResource +0x2b0 and +0x2b8 (commonresource.cpp:164-165): PCBase::vfunc_120 and vfunc_121's effects.</summary>
    public const string RideOnEffectKey = "item_Ride_Use", RideOffEffectKey = "item_Ride_UnUse";

    /// <summary>
    /// MyPC::FUN_141525580's ride off before a skill (mypc.cpp:2447-2470): MyPC::SendRequestRideMode1 with the action
    /// (<see cref="Ms2.Ui.Skills.SkillUseCheck"/>), the battle mount check off (a skill action); a ride that refuses shows notice
    /// 0x655 (FUN_141275260(0x655, 1, 1)). False without the own pc on a ride.
    /// </summary>
    public bool RideOffForSkill(RideOffAction action)
    {
        if (game == null || player == null || !IsInstanceValid(player) || player.Mount == null) return false;
        var ride = player.Mount.Data;
        if (RideOff.Request(true, ride != null, ride?.Type ?? 0, ride?.EnableRideOffUI ?? false, action.Type, false,
                new RideOffSkillRequest(action), Send) == RideOff.Outcome.CantRide)
            SystemNoticeSink?.Invoke(MessageBoxData.Common(RideOff.CantRideNoticeId));
        return true;
    }

    /// <summary>The dismount button of the main player info (<see cref="RideOff.RequestFromUi"/>); false when nothing was sent.</summary>
    public bool SendRideOffFromUi()
    {
        if (game == null || player == null || !IsInstanceValid(player)) return false;
        var mount = player.Mount;
        var ride = mount?.Data;
        long now = System.Environment.TickCount64;
        if (!rideOffButton.MayAsk(mount, now)) return false;
        if (RideOff.RequestFromUi(mount != null, ride != null, ride?.Type ?? 0, ride?.EnableRideOffUI ?? false, Send) != RideOff.Outcome.Sent) return false;
        rideOffButton.Asked(mount, now);
        return true;
    }

    readonly RideOff.UiButtonGate rideOffButton = new();

    /// <summary>The attack key (action 0x49401) as held state, which the HUD's key events set (Unk_PCMove::IsActionKeyDown).</summary>
    public bool AttackKeyHeld;

    /// <summary>The own CEquipment::GetAbilityRate (the HUD keeps the worn part and the buffs); 0 without the HUD.</summary>
    public Func<int, float> OwnAbilityRate = _ => 0f;

    /// <summary>The own buffs' HasEnabledWithEventBuffType (the HUD keeps the buffs); false without the HUD.</summary>
    public Func<int, bool> OwnEventBuff = _ => false;

    /// <summary>The own buffs as a mount asks them (Ridee::FUN_1417075e0, MyPC::FUN_1415271e0): the global client does not count
    /// the event buff on a Mushking Royale field.</summary>
    bool MountEventBuff(int type) => GlobalSurvivalKind == 0 && OwnEventBuff(type);

    /// <summary>String 0x48 and s_strNoticeEp (ridee.cpp:347): Ridee::UpdateRunEffects' RunX without the EP.</summary>
    public const int RunXNoEpNoticeId = 0x48;
    public const string RunXNoEpSound = "system_notice_error_ep";

    /// <summary>The rider's EP the move states read: stat 10's current value (<see cref="Ms2.Ui.Skills.RiderEp.Current"/>), the HUD's
    /// copy only before the first Stat.</summary>
    long OwnStatEp() => Ms2.Ui.Skills.RiderEp.Of(Me, Ms2Godot.Ui.StubHudData.Instance.EpCurrent);

    /// <summary>Ridee::UpdateRunEffects' inputs for the own mount: the attack key, the rider's EP (stat 10), the field's
    /// useEPSkill, the ride effects at the pc (InsertEffect with the ridee as actor), and the no-EP notice
    /// (FUN_141275260(0x48, 1, 0), then PlaySystemSound).</summary>
    void WireRunX(Player p)
    {
        p.AttackKeyDown = () => AttackKeyHeld;   // the level; each reader asks its owner's gate
        p.CurrentEp = OwnStatEp;
        p.FieldUsesEp = FieldUsesEp;
        p.RideAbilityRate = type => OwnAbilityRate(type);
        p.RiderEventBuff = MountEventBuff;
        // the mount's run effects are kept on the ridee (SetActor of the Ridee, ridee.cpp:745-751, :790-796) with the
        // rider's kind (Ridee::vfunc_58, :539-545), so a hideRider row's hidden body does not hide them
        p.PlayRideEffect = path =>
        {
            if (player != null && IsInstanceValid(player)) PlayOwnEffect(path, player.Mount?.Visual);
        };
        p.RideEffectLive = id => remote?.IsKeptEffectLive(id) == true;
        // Ridee::vfunc_12's loop effect (ridee.cpp:527-534) and the repeating sprint effects at the own mount, the actor's kind the own pc's
        p.KeepRideEffect = (path, actor) => SpawnKeptEffect(path, actor, Ms2.Audio.SoundMusicEffectState.CasterMyPc);
        p.StopRideEffect = StopKeptEffect;
        // the body's effect keys on the own PC, object kind 1 (PCBase::TextKeyEvent, pcbase.cpp:1009-1031)
        p.EffectKeys.Insert = path => PlayOwnEffect(path);
        p.EffectKeys.Spawn = path => p.Visual != null ? SpawnKeptEffect(path, p.Visual, Ms2.Audio.SoundMusicEffectState.CasterMyPc) : 0;
        p.EffectKeys.Remove = StopKeptEffect;
        p.EffectKeys.Layer = () => remote?.KeptEffectScope;
        p.RideEffectScope = () => remote?.KeptEffectScope;
        // the instrument state's effects on the own PC, object kind 1 (StatePlayInstrument::FUN_140ddfc00, START_MUSIC / STOP_MUSIC)
        p.PlayInstrumentFx.CommonResource = CommonEffectPath;
        p.PlayInstrumentFx.Insert = path => { if (LiveCheck) GD.Print($"live: instrument own insert {path}"); PlayOwnEffect(path); };
        p.PlayInstrumentFx.Spawn = path =>
        {
            int h = p.Visual != null ? SpawnKeptEffect(path, p.Visual, Ms2.Audio.SoundMusicEffectState.CasterMyPc) : 0;
            if (LiveCheck) GD.Print($"live: instrument own keep {path} -> {h}");
            return h;
        };
        p.PlayInstrumentFx.Remove = h => { if (LiveCheck) GD.Print($"live: instrument own stop {h}"); StopKeptEffect(h); };
        p.PlayInstrumentFx.Layer = () => remote?.KeptEffectScope;
        // the instrument state's models on the own PC (StatePlayInstrument::vfunc_4 / vfunc_5): the row's model on the body,
        // its kfm entity at the PC, the preset item held (MyPC::vfunc_127 / vfunc_128)
        FieldInstrumentModels.Wire(p.InstrumentModels, () => p.Visual, () => remote?.EffectService,
            () => (World.FieldPortals.ToMs2(p.GlobalPosition), p.FacingRotZ), () => FieldInstrumentModels.Actors(p.IsInsideTree() ? p.GetTree() : null),
            () => RedressOwn(), "own");
        FieldFishingModels.Wire(p.FishingModels, () => selfObject, () => p.Visual, () => remote?.EffectService,
            () => (p.GlobalPosition, p.FacingRotZ), Ms2.Audio.SoundMusicEffectState.CasterMyPc, () => RedressOwn());
        // the own mount sequence's effect keys (PCBase::TextKeyEvent on the Ridee, pcbase.cpp:1009-1031): at the mount, with
        // the own PC's kind (Ridee::vfunc_58, ridee.cpp:539-545)
        p.MountEffectKeys.Insert = path => { if (p.Mount?.Visual is { } mv) PlayOwnEffect(path, mv); };
        p.MountEffectKeys.Spawn = path => p.Mount?.Visual is { } mv ? SpawnKeptEffect(path, mv, Ms2.Audio.SoundMusicEffectState.CasterMyPc) : 0;
        p.MountEffectKeys.Remove = StopKeptEffect;
        p.MountEffectKeys.Layer = () => remote?.KeptEffectScope;
        p.RunXNoEp += () =>
        {
            string text = MessageBoxData.Common(RunXNoEpNoticeId);
            if (!string.IsNullOrEmpty(text)) SystemNoticeSink?.Invoke(text);
            FieldAudio.Instance?.PlayUi(RunXNoEpSound);
        };
        // Mounted ladder/rope/wall-climb auto-dismount (stateidle.cpp:249-262, statewalk.cpp:295-303, statejump.cpp:229-261, statefall.cpp:180-215)
        p.RequestRideOffTakeLR = SendRideOffTakeLR;
        p.RequestRideOffAutoClimb = SendRideOffAutoClimb;
        p.ClimbLearnt = () => OwnClimbLearnt?.Invoke() != false;
        p.RequestRideOffWater = SendRideOffWater;
    }

    /// <summary>The ride item that comes back after a ladder, a rope, a climb or water (MyPC m_sp1608).</summary>
    readonly RideReturn rideReturn = new();
    public bool RideReturnPending => rideReturn.Pending;
    /// <summary>The forced ride offs and the ride items asked for again so far (for the checks).</summary>
    public int ForcedRideOffsSent { get; private set; }
    public int RideReturnsSent { get; private set; }

    // RideOffActionTakeLR(1) (stateidle.cpp:251); the 1 is m_nArg (rideonaction.cpp), m_n20 stays 0
    bool SendRideOffTakeLR(byte side, int type) => SendForcedRideOff(new RideOffTakeLR(1, side, type), out _);

    // RideOffActionAutoClimb(1): type 18 (statejump.cpp:260)
    bool SendRideOffAutoClimb() => SendForcedRideOff(new RideOffAction(RideOff.AutoClimbActionType, 1), out _);

    // PCBase::FUN_141677f40 (@0x141677f40, pcbase.cpp:4037-4056): RideOffAction(1), type 0
    bool SendRideOffWater() { SendForcedRideOff(WaterRideOff, out bool refused); return !refused; }
    static readonly RideOffAction WaterRideOff = new(0, 1);   // asked each frame until the mount is off

    /// <summary>A ride off the player did not ask for: its argument 1 (m_nArg) brings the ride item back later. m_n20 is 0 for all
    /// three, so SendRequestRideMode1 (mypc.cpp:3575-3579) refuses them on a battle or object mount with the
    /// s_action_cant_ride notice and sends nothing. One at a time (<see cref="RideReturn.MaySend"/>).</summary>
    bool SendForcedRideOff(RideOffAction action, out bool refused)
    {
        refused = false;
        long now = (long)Time.GetTicksMsec();
        if (!rideReturn.MaySend(now)) return false;
        var ride = player?.Mount?.Data;
        var outcome = RideOff.Request(player?.Mount != null, ride != null, ride?.Type ?? 0, ride?.EnableRideOffUI ?? false,
            action.Type, allowsBattleMount: false, new RideOffSkillRequest(action), Send);
        refused = outcome == RideOff.Outcome.CantRide;
        if (refused) SystemNoticeSink?.Invoke(MessageBoxData.Common(RideOff.CantRideNoticeId));
        if (outcome != RideOff.Outcome.Sent) return false;
        rideReturn.Sent(action, now);
        ForcedRideOffsSent++;
        return true;
    }

    /// <summary>
    /// MyPC::FUN_14152dbc0 (@0x14152dbc0, mypc.cpp:4576-4608), each frame: the kept ride item is asked for once the pc stands or
    /// walks on land. The client sends without a look at the map or the item's time, and an item gone from the bag keeps the
    /// lifts blocked until the field changes; ours drops the kept item where the server must refuse it (the item is gone or
    /// may not be used any more, no mount is allowed here), so no refusal box shows for a request the player did not make. 0 B per frame.
    /// </summary>
    void TickRideReturn()
    {
        if (!rideReturn.Pending || player == null || !IsInstanceValid(player) || player.Mount != null) return;
        if (summonCast is { IsCasting: true }) return;   // StateSummon 0x26, which OwnCurStateId does not name
        if (!RideReturn.StateAllows(OwnCurStateIdNow, OwnCurSubStateNow)) return;
        var item = Items.Get(rideReturn.Take());
        var data = item != null ? ItemDataOf(item.Id) : null;
        if (data == null || !RideReturn.ItemAllows(RideCanUseFacts(item, data))) return;
        int rideeId = data.RideeId;
        var row = rideeId != 0 ? RideeRow(rideeId) : null;
        if (row == null || !RideeMapAllows()) return;
        if (!RideItemUse.SkillUsable(player.OnWater, row.EnableSwim, row.Type, MountEventBuff(3))) return;
        GD.Print($"live: ride {rideeId} comes back");
        RideReturnsSent++;
        Send(new RideOnItemRequest(rideeId, item.Uid, GameOptions.Current.CommunityOption.DisableSingleRiding));
    }

    /// <summary>A change of the own buff list, after the list took it. <paramref name="before"/> and <paramref name="after"/> are its
    /// entry of the key; <paramref name="eventBuffTypeOf"/> reads level 1 of an effect.</summary>
    public void OwnBuffChanged(int mode, Ms2.Ui.Skills.AdditionalBuff before, Ms2.Ui.Skills.AdditionalBuff after, Func<uint, uint> eventBuffTypeOf)
    {
        if (mode == BuffPacket.Remove && before != null && after == null) OwnBuffRemoved((int)(before.LevelData?.EventBuffType ?? 0));
        else if (mode == BuffPacket.Add && after != null && after != before && Fishing.CastsOnBuff(eventBuffTypeOf(after.Id))) SendFishingMode9();
    }

    /// <summary>AdditionalCliList::Remove's own-pc part (FUN_140974130 @0x140974130, additionalcli_2.cpp:1319-1332) after the
    /// buff left the list: without its eventBuffType 3 the mount may not stay on the water.</summary>
    public void OwnBuffRemoved(int eventBuffType)
    {
        if (eventBuffType == 3 && player != null && IsInstanceValid(player)) player.CheckRideOffOnWater();
    }

    /// <summary>MyPC::vfunc_121 case 1 (mypc.cpp:3374-3390): RideOffActionUseSkill follow-up cast on the HUD.</summary>
    public event Action<RideOffUseSkill> UseSkillAfterRideOff;
    /// <summary>MyPC::vfunc_121 case 0x19 (mypc.cpp:3391-3401): RideOffActionUseGlideItem follow-up item use on the HUD.</summary>
    public event Action<RideOffUseGlideItem> UseGlideAfterRideOff;

    Action<RideOffTakeLR> takeLrAfterRideOff;
    Action autoClimbAfterRideOff;

    /// <summary>The own pc's PCBase m_mapB28 (passenger object id to seat) and PC m_b1224 (ResponseRide modes 3-6).</summary>
    public readonly System.Collections.Generic.Dictionary<int, int> OwnPassengers = new();
    public bool OwnNoBoarding { get; private set; }

    /// <summary>The own FieldAddUser's ride-on action (scenestategame.cpp:11204), mounted when MyPC's load runs
    /// (PCBase::vfunc_10 -> vfunc_120(GetRideOnAction()), pcbase.cpp:921) in <see cref="BindPlayer"/> or on a repeat own
    /// FieldAddUser. Cleared by <see cref="DropOwnPc"/>, <see cref="ResetSessionCaches"/>, and a ride-off before bind.</summary>
    RideOnAction pendingOwnRide;

    /// <summary>
    /// CSceneStateGame::OnAddUser (@0x14170fda0, scenestategame.cpp:11200-11213) for the own MyPC: a new PC starts with
    /// m_b1224 false (pc.cpp:646) and an empty passenger map (pcbase.cpp:790); when the packet carries a ride block
    /// (ReadRideOnAction types 0-3, rideonaction.cpp:46-67), its RideOnAction and passengers are recorded for
    /// <see cref="MountPendingOwnRide"/> (PCBase::vfunc_10 -> vfunc_120, pcbase.cpp:921).
    /// </summary>
    void PrepareOwnAddUserRide(FieldAddUser u)
    {
        OwnNoBoarding = false;
        pendingOwnRide = OwnRide.PrepareFieldAdd(u, OwnPassengers);
    }

    /// <summary>PCBase::vfunc_10 (@0x14166b550, pcbase.cpp:921): vfunc_120(GetRideOnAction()) once the own MyPC is bound.</summary>
    void MountPendingOwnRide()
    {
        var ride = pendingOwnRide;
        pendingOwnRide = null;
        if (player != null && IsInstanceValid(player) && OwnRide.ForPending(ride, player.Mount != null) == OwnRide.Step.RideOn)
            OwnRideOn(ride);
    }

    /// <summary>
    /// Repeat own FieldAddUser on the same field: OnAddUser creates a new MyPC (replacing the old one, whose
    /// PCBase::vfunc_14 releases its ridee without an effect, pcbase.cpp:855-859), then vfunc_10 mounts the new
    /// packet's ride block if present. <see cref="OwnPassengers"/> was already replaced by <see cref="PrepareOwnAddUserRide"/>.
    /// </summary>
    void ReapplyOwnRideOnAddedAgain()
    {
        rideReturn.Clear();   // m_sp1608 goes with the old MyPC
        if (player != null && IsInstanceValid(player) && (player.Mount != null || OwnRideAction != null))
        {
            bool wasRiding = player.Mount != null;
            OwnRideAction = null;
            ClearOwnRideLook();
            ReleasePc.Clear();
            OwnSkillSetOff(player.Mount?.Data?.SkillSetId ?? 0);
            DropOwnRideeBuffs();   // the ridee's list goes with it (PCBase::vfunc_15's ClearAll, pcbase.cpp:873)
            player.RideOff();
            if (remote != null) remote.OwnRideeObjectId = 0;
            if (wasRiding) OwnRideChanged?.Invoke(null);
        }
        MountPendingOwnRide();
    }

    void OnResponseRide(ResponseRide r)
    {
        if (r != null && r.Mode >= 3)
        {
            // FindPCById(owner) for modes 3-6: the own pc's map here, another player's in the remote layer; no owner, nothing
            if (r.ObjectId != selfObject) { if (remote == null || !remote.OnRide(r)) return; }
            else if (!RidePassengers.Apply(r, OwnPassengers) && r.Mode == 6)
            {
                OwnNoBoarding = r.Flag;
                // scenestategame.cpp:12120-12122: mode 6 also updates GetRideOnAction()->m_b28
                if (pendingOwnRide != null) pendingOwnRide = pendingOwnRide with { Flag = r.Flag };
            }
            if (player == null || !IsInstanceValid(player)) return;
            // mode 3 with the own pc as the rider: vfunc_59(0x20, StateHoldData{owner, the seat's rideBone}) (:12073-12087)
            if (RidePassengers.BoardsSelf(r, selfObject)) { rideReturn.Chosen(); player.HoldOn(r.ObjectId, remote?.SeatBone(r.ObjectId, r.Seat) ?? ""); }
            // modes 4 / 5: CameraMgr::SetTarget(the own pc) when the own pc holds on to this owner (:12096-12112)
            else if (r.Mode is 4 or 5) player.HoldCameraBack(r.ObjectId);
            return;
        }
        // modes 0-2 find any actor (FUN_141bd1200): another player's PC rides in the remote layer
        if (r != null && r.ObjectId != selfObject) { remote?.OnRide(r); return; }
        bool own = player != null && IsInstanceValid(player);
        switch (OwnRide.For(r, selfObject, own && player.Mount != null))
        {
            case OwnRide.Step.RideOn:
                if (own)
                {
                    pendingOwnRide = null;
                    OwnRideOn(r.RideOn);
                }
                else if (pendingOwnRide == null)
                {
                    // PCBase::vfunc_120 unloaded path (pcbase.cpp:3302-3306): store action for vfunc_10 on bind
                    pendingOwnRide = r.RideOn;
                    OwnRideOn(r.RideOn);
                }
                break;
            case OwnRide.Step.RideOff:
                // MyPC::vfunc_121 (mypc.cpp:3348-3495): RemoveSkillSet of the ridee's skillSetId (OwnSkillSetOff), PC::vfunc_121,
                // NotifyStatusChanged(0xc, 0), then the action's switch: cases 1 (UseSkill), 0x19 (UseGlideItem), 2 (Interact),
                // 3 (Taxi), 4 (CashCall), 6 (TakeLR), 7 (Hold), 8 (Recall), 9/10 (Pet), 0xb (HomeCall), 0x13 (CoupleEmotion).
                // A react ride-off reads null (no case 20 in ReadRideOffAction, rideonaction.cpp:159), so it is a plain ride off.
                pendingOwnRide = null;
                var rodeOn = OwnRideAction;   // the cast before PC::vfunc_121 clears it (mypc.cpp:3352)
                var offAction = rideReturn.Answered(r.RideOff);
                OwnRideAction = null;   // PCBase::vfunc_121's SetRideOnAction(0), ridden or not (pcbase.cpp:3353, :3406)
                ClearOwnRideLook();
                if (!own) { OwnPassengers.Clear(); break; }
                bool wasRiding = player.Mount != null;
                ReleasePc.Clear();
                OwnSkillSetOff(player.Mount?.Data?.SkillSetId ?? 0);
                string skillEffect = r.RideOff?.Type == RemoteLayer.UnRideSkillType ? player.Mount?.Data?.RideOffBySkillEffect : null;
                DropOwnRideeBuffs();   // the ridee's list goes with it (PCBase::vfunc_15's ClearAll, pcbase.cpp:873)
                player.RideOff();
                if (remote != null) remote.OwnRideeObjectId = 0;
                OwnRideChanged?.Invoke(null);           // NotifyStatusChanged(0xc, 0) after PC::vfunc_121 (mypc.cpp:3365)
                rideReturn.Keep(offAction, rodeOn);     // m_sp1608 (mypc.cpp:3366-3369)
                // PCBase::vfunc_121: the ride-off effect only when a ridee was released (the body returns before it
                // otherwise), then an UnRideSkill's rideOffBySkillEffect (pcbase.cpp:3397-3401, :3423-3429). The ride-off
                // effect's vfunc_25 test (:3416, GameObject m_unk_40) always passes for the own pc: MyPC's vfunc_24 clears
                // it, the hide option being another player's (mypc.h:152 against PC::vfunc_24, pc.cpp:2735).
                if (wasRiding) { PlayOwnCommonEffect(RideOffEffectKey); PlayOwnEffect(skillEffect); OwnPassengers.Clear(); }   // and ClearPassengers
                RideOff.DispatchFollowUp(offAction, UseSkillAfterRideOff, UseGlideAfterRideOff,
                    takeLrAfterRideOff ??= lr => { if (player != null && IsInstanceValid(player)) player.TryTakeLadderOrRope(lr.Value28, lr.Value2C); },
                    autoClimbAfterRideOff ??= () => { if (player != null && IsInstanceValid(player)) player.TryAutoClimbAfterRideOff(); });
                if (r.RideOff?.Type == RideOffHoldRequest.ActionType) HoldAfterRideOff();
                InteractAfterRideOff(r.RideOff); // case 2 (mypc.cpp:3402-3412)
                RecallAfterRideOff(r.RideOff);   // case 8 (mypc.cpp:3467-3472)
                if (r.RideOff != null) TaxiAfterRideOff?.Invoke(r.RideOff);   // case 3 (mypc.cpp:3414-3419)
                CashCallAfterRideOff(r.RideOff); // case 4 (mypc.cpp:3420-3425)
                HomeCallAfterRideOff(r.RideOff); // case 0xb (mypc.cpp:3488-3493)
                PetAfterRideOff(r.RideOff);      // cases 9 and 10 (mypc.cpp:3474-3486)
                if (r.RideOff is RideOffCoupleEmotion couple) CoupleAfterRideOff?.Invoke(couple.Value30, couple.Value28);
                if (r.RideOff is RideOffHomemade hm) HomemadeAfterRideOff(hm);
                if (r.RideOff is RideOffNurturing nur) UseNurturing(nur.Text28);
                AutoInteractionAfterRideOff(r.RideOff); // case 0x11 (mypc.cpp:3512-3521)
                if (OwnRide.SummonsAfterRideOff(r, selfObject)) SummonAfterRideOff(r);
                break;
        }
    }

    /// <summary>The own PC's kept ride-on action (PCBase m_spB00, pcbase.h:521; SetRideOnAction / GetRideOnAction,
    /// pcbase.cpp:3159-3168): set by the ride on, cleared by the ride off and with the own PC (<see cref="DropOwnPc"/>).</summary>
    public RideOnAction OwnRideAction { get; private set; }

    // PCBase m_spB18 (RideeItemInfo): type-1 UGC mount look key and cubeTextureName mesh while riding
    string ownRideLookKey, ownRideLookMesh;
    bool ownRideLookHooked;

    /// <summary>PCBase::FUN_1416766b0(0) (pcbase.cpp:3354 and its second call site): clears the own PC's kept RideeItemInfo look state.</summary>
    void ClearOwnRideLook()
    {
        ownRideLookKey = null;
        ownRideLookMesh = null;
    }

    /// <summary>Unsubscribes the static look-ready callback when the session leaves the tree.</summary>
    void UnhookOwnRideLook()
    {
        if (!ownRideLookHooked) return;
        ProfileImageService.Looks.Ready -= OnOwnRideLookReady;
        ownRideLookHooked = false;
    }

    /// <summary>
    /// PCBase::vfunc_120 (pcbase.cpp:3296-3301), Ridee::FUN_1417072b0 (@0x1417072b0, ridee.cpp:1050-1064) and
    /// CUgcManager::FUN_141887810 (@0x141887810, ugcmanager_4.cpp:2244-2274): puts a type-1 ride item's UGC look
    /// texture onto the own mount's cubeTextureName mesh, or starts a kind-7 download through
    /// <see cref="ProfileImageService.Looks"/> when not yet cached. A missing or failed download keeps the base template texture.
    /// </summary>
    void ApplyOwnRideLook(RideOnAction a)
    {
        ClearOwnRideLook();
        if (player?.Mount == null || CubeLooks.KeyOf(a) is not { } key) return;
        string uccMesh = Ms2.Ui.GameTables.Shared(PackSet.Shared(Settings.DataDir), Ms2Godot.GameOptions.StringLanguage).Items.Get(a.ItemId)?.UccMesh;
        if (string.IsNullOrEmpty(uccMesh)) return;
        ownRideLookKey = key;
        ownRideLookMesh = uccMesh;
        if (!ownRideLookHooked)
        {
            ProfileImageService.Looks.Ready += OnOwnRideLookReady;
            ownRideLookHooked = true;
        }
        var tex = ProfileImageService.LookTexture(CubeLooks.FileName(key));
        if (tex != null) player.Mount.ApplyUgcLook(uccMesh, tex);
        else ProfileImageService.Looks.Download(key, a.ObjectId);
    }

    // CUgcDownloadRidee::ProcessResult (@0x141872ac0, ugcmanager_2.cpp:1005-1022): apply once the kind-7 look is cached
    void OnOwnRideLookReady(string key, System.Collections.Generic.IReadOnlyList<long> ids)
    {
        if (ownRideLookKey != key || string.IsNullOrEmpty(ownRideLookMesh) || player == null || !IsInstanceValid(player) || player.Mount == null)
            return;
        var tex = ProfileImageService.LookTexture(CubeLooks.FileName(key));
        if (tex != null) player.Mount.ApplyUgcLook(ownRideLookMesh, tex);
    }

    /// <summary>PCBase::vfunc_120 (pcbase.cpp:3289) and MyPC::vfunc_120 (mypc.cpp:3295) of the own pc.</summary>
    void OwnRideOn(RideOnAction a)
    {
        if (a == null) return;   // PCBase::vfunc_120 (pcbase.cpp:3291)
        // SetRideOnAction(spAction) (pcbase.cpp:3303 unloaded, :3315 after the ridee was made): kept for UseRideeItem
        if (fieldBuilder == null || player == null || !IsInstanceValid(player)) { ClearOwnRideLook(); OwnRideAction = a; return; }
        Mount m;
        // Ridee::FUN_1417043a0 (ridee.cpp:411) returns 0 for an unknown riding id: no ridee, no state change
        try { m = Mount.Load(PackSet.Shared(Settings.DataDir), fieldBuilder, a.RideId, Me?.User?.Gender ?? 1); }
        catch (Exception ex) { GD.PushWarning($"live: ride {a.RideId}: {ex.Message}"); return; }
        autoInteraction?.Cancel();   // PCBase::vfunc_120 enters StateRide (state change runs StateAutoInteraction::vfunc_5)
        InteractKey.LeaveForRide(InteractObjects, InteractNpcs, reactState, summonCast, recallCast);
        player.LeaveHomemade();
        DropOwnRideeBuffs();   // a swap: the old ridee's list goes with it; the new ridee starts with an empty one
        rideReturn.RodeOn();   // before RideOn, which may send a new mount off the water
        player.RideOn(m);
        OwnRideAction = a;
        ApplyOwnRideLook(a);
        if (remote != null) remote.OwnRideeObjectId = a.ObjectId;   // the ridee's id (pcbase.cpp:3308), a damage record's owner
        PlayOwnCommonEffect(RideOnEffectKey);
        OwnNoBoarding = a.Flag;           // PC::FUN_1416642c0(m_b28), pcbase.cpp:3341-3343
        OwnSkillSetOn(m.Data.SkillSetId);
        // Player.RideOn hides the rider of a hideRider row. MyPC::vfunc_120's window closes for hidePCInfo above 1 and its
        // NotifyStatusChanged(0xc, 1) (mypc.cpp:3306-3317) are the HUD's (OwnRideChanged); its ClearRecords (:3298) is
        // Player.RideOn's (MountSyncBegin). CameraMgr::SetTarget(the ridee, 0) (pcbase.cpp:3322-3323) runs no mode
        // vfunc_24 without snap (camera.cpp:882-900), and the ridee is the rider's one body here, so the camera keeps its
        // target. A type-1 action's RideeItemInfo (pcbase.cpp:3296-3301) applies its UGC mount look via ApplyOwnRideLook.
        OwnRideChanged?.Invoke(m.Data.UiRow);
    }

    /// <summary>The own skill system's skill sets (CSkillSystem m_lstSkillSets / m_spSkillSet): a ridden mount's skillSetID.</summary>
    public readonly Ms2.Ui.Skills.SkillSetList OwnSkillSets = new();
    Ms2.Ui.Skills.SkillSetTable skillSetTable;

    /// <summary>CSkillSetTable (Table/skillSet.xml of the data set), loaded on the first skill set.</summary>
    Ms2.Ui.Skills.SkillSetTable SkillSetTable => skillSetTable ??= Ms2.Ui.Skills.SkillSetTable.Load(PackSet.Shared(Settings.DataDir));

    /// <summary>MyPC::vfunc_120 (mypc.cpp:3301-3305): a ridee with a skillSetID adds it (CSkillSystem::AddSkillSet) and the
    /// skill system applies its current set (<see cref="OwnSkillSetApplied"/>).</summary>
    void OwnSkillSetOn(int id)
    {
        if (id == 0) return;
        OwnSkillSets.Add(id, SkillSetTable);
        OwnSkillSetApplied?.Invoke();
    }

    /// <summary>MyPC::vfunc_121 (mypc.cpp:3348-3359), before PC::vfunc_121 releases the ridee: with a current skill set, the
    /// ridee's skillSetID is removed (CSkillSystem::RemoveSkillSet) and the skill system applies what is left.</summary>
    void OwnSkillSetOff(int id)
    {
        if (OwnSkillSets.Current == null || id == 0) return;
        OwnSkillSets.Remove(id, SkillSetTable);
        OwnSkillSetApplied?.Invoke();
    }

    /// <summary>The own effects' skillSetIDs in <see cref="OwnSkillSets"/> (AdditionalCliList::Add / Remove). They wait for the
    /// body while it is not bound, so the mount of the own FieldAddUser gives its set first.</summary>
    public Ms2.Ui.Skills.BuffSkillSets OwnBuffSkillSets => ownBuffSkillSets ??= new(OwnSkillSets, () => SkillSetTable,
        () => OwnSkillSetApplied?.Invoke(), () => bindPending);
    Ms2.Ui.Skills.BuffSkillSets ownBuffSkillSets;

    /// <summary>~CSkillSystem with the old MyPC at a field change or a character's leave (<see cref="Ms2.Ui.Skills.SkillSetList.Drop"/>):
    /// the sets go, the HUD still listening leaves skill set mode, and the key table's lock is lifted before the next field's
    /// pages come.</summary>
    void DropOwnSkillSets()
    {
        ownBuffSkillSets?.Forget();
        OwnSkillSets.Drop(SkillSetTable, KeyTable, OwnSkillSetApplied);
    }

    /// <summary>CSkillSystem::Init @0x141764a80 (skillslot.cpp:1839-1846) of the new MyPC: ApplySkillSet, which without a set
    /// leaves a skill set mode the old field's mount left on (SendKeyTableMode7).</summary>
    void InitOwnSkillSets() => OwnSkillSetApplied?.Invoke();

    /// <summary>CSkillSystem::ApplySkillSet after the own skill sets changed: the quick slots take the current set, or leave
    /// skill set mode (the HUD's <see cref="Ms2.Ui.Hud.MainPlayerInfoController.ApplySkillSet"/>).</summary>
    public event Action OwnSkillSetApplied;

    /// <summary>The own ride on (the mount's row) and off (null), after PCBase::vfunc_120 / vfunc_121: MyPC's window
    /// closes and the riding status event follow it (mypc.cpp:3306-3317, :3365).</summary>
    public event Action<Ms2.Ui.RideeRow> OwnRideChanged;

    /// <summary>The own mount's row, null when the own pc does not ride (MyPC::IsRiding / GetRidee()->GetData()).</summary>
    public Ms2.Ui.RideeRow OwnRidee => player != null && IsInstanceValid(player) ? player.Mount?.Data?.UiRow : null;

    /// <summary>
    /// StateHold::FUN_1417ccd50 for the own pc on another player's mount seat: CameraMgr::SetTarget(the ridee, 1). The ridee
    /// is the owner's mount body (GetRidee); its place, rotation z, turn and FUN_1416781a0 are read through the owner's id each
    /// frame, so a ridee gone leaves the camera where it is until the target is the own pc again.
    /// </summary>
    void HoldCameraOnRidee(int ownerId)
    {
        triggerFieldOf(this)?.SetCameraTarget(new Field.OtherCameraTarget(
            () => remote?.RideeOf(ownerId) is { } r && IsInstanceValid(r.Body) && r.Body.IsInsideTree() ? r.Body.GlobalPosition : null,
            () => remote?.RideeOf(ownerId)?.RotationZ,
            z => remote?.RideeOf(ownerId)?.States.SetRotationAndTargetYaw(z),
            mode => remote?.RideeOf(ownerId)?.States.SetCameraMode(mode)) { Pc = () => remote?.RideeOf(ownerId), Model = () => remote?.RideeOf(ownerId)?.Visual }, true);
    }
}
