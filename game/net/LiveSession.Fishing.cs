using Godot;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;

namespace Ms2Godot.Net;

/// <summary>
/// CFishingManager's session side (fishingmanager.cpp): the Fishing packet's modes (FUN_140cd9840 @0x140cd9840, :546) go to
/// <see cref="Fishing"/> and to the HUD (<see cref="FishingMessageReceived"/>); the per-frame Update (@0x140cdb920, :928) is
/// <see cref="TickFishing"/>; the casts and stops are the sends of FUN_140cdae30 / SendFishingMode1 / SendFishingMode10 and the float
/// game's result (OnCastingFinished @0x140cdab60). Fishing guides (type 1) for both local and remote PCs are tracked in
/// <see cref="Fishing"/> and rendered with lines and rod equip by <see cref="LiveFishingVisuals"/>.
/// </summary>
public partial class LiveSession
{
    /// <summary>The own fishing state (CFishingManager's flags, cubes and bite).</summary>
    public readonly Ms2.Ui.FishingState Fishing = new();
    /// <summary>Every Fishing packet mode the client reads, after <see cref="Fishing"/> and the book took it (the HUD's notices, rewards, result).</summary>
    public event Action<FishingMessage> FishingMessageReceived;
    /// <summary>A great bite ended with a cube at the float's cell: the HUD opens the float game over it (Update :960-1003).</summary>
    public event Action<FishingMessage.Cube> FishingFloatRequested;
    /// <summary>The own pc left StateFishing: StateFishing::vfunc_5 (statefishingdata.cpp:241-244) closes the float dialog (0x4ee7).</summary>
    public event Action FishingFloatCloseRequested;
    /// <summary>The float dialog's getResult while it is open; null while it is closed (OnCastingFinished sends only when open).</summary>
    public Func<bool?> FishingFloatResult;
    /// <summary>StateFishingData (OnStateFishingData @0x14173b080): the object id, the state and the sub state of a known player.</summary>
    public event Action<StateFishingDataPacket> StateFishingDataReceived;
    /// <summary>The state each known player was last put in by StateFishingData (object id to state, sub state).</summary>
    public readonly Dictionary<int, (int State, int SubState)> FishingPlayerStates = new();

    /// <summary>The cast bar's listener of the float game: OnCastingFinished sends mode 8 with the game's result, OnCastingCancelled nothing.</summary>
    public ICastingEventListener FishingCaster => fishingCaster ??= new FishingCastListener(this);
    FishingCastListener fishingCaster;

    sealed class FishingCastListener : ICastingEventListener
    {
        readonly LiveSession s;
        public FishingCastListener(LiveSession s) => this.s = s;
        public void OnCastingFinished() => s.FishingCastFinished();
        public void OnCastingCancelled() { }
    }

    long fishingStartAt;   // the Environment.TickCount64 a cast was sent at; 0 while no start timer runs
    long fishingStopSentFor;
    long fishingWaitStart;     // the clock the float was put down or changed cell at (the fish line's wait timer); 0 without a float
    long fishingResultStart;   // the clock of the last result (m_resultTimer); 0 when none
    long fishingBaitTick;      // CFishingManager::m_tick (fishingmanager.cpp:985, 1000 ms auto-fishing bait check)
    int fishingWaitCell;
    readonly LiveFishingVisuals fishingVisuals = new();
    readonly List<int> fishingCubeMarkEffects = new();
    bool fishingEndingLocal;

    /// <summary>CFishingManager::Update (:985-995): HUD hook that checks the bait buff, validates CanUseBait, and uses the
    /// bait item's skill when auto-fishing.</summary>
    public Action<int> AutoFishingBaitCheck;

    /// <summary>The fishing map's poll (FishingAction::vfunc_1 @0x14095cf80 → FUN_140cdb250): the cast key applies.</summary>
    public bool PollFishingCast()
    {
        int pcSub = player != null && IsInstanceValid(player) && player.State == Player.MoveState.Fishing
            ? player.FishingSub
            : (Fishing.PcSub == 0 ? Ms2.Ui.FishingState.SubIdle : Fishing.PcSub);
        int guideSub = Fishing.GuideSub == 0 ? Ms2.Ui.FishingState.FloatIdle : Fishing.GuideSub;
        return Fishing.CanCast(System.Environment.TickCount64, fishingWaitStart, fishingResultStart, pcSub, guideSub);
    }

    /// <summary>CFishingManager::FUN_140cdc9d0 (@0x140cdc9d0, fishingmanager.cpp:1237-1250): transitions local PC and guide sub-states.</summary>
    public void SetFishingStates(int pcSub, int guideSub)
    {
        Fishing.SetSubStates(pcSub, guideSub);
        if (player != null && IsInstanceValid(player) && player.State == Player.MoveState.Fishing && pcSub != 0)
            player.SetFishingSub(pcSub);
        if (Fishing.FindGuideByOwner(CharacterId) is { } g && guideSub != 0)
            g.SubState = guideSub;
    }

    void WirePlayerFishing(Player p)
    {
        p.FishingGuidePosition = () => Fishing.FloatPosition;
        p.FishingStateExited = OnPlayerFishingExited;
        p.FishingSequenceEnded = OnPlayerFishingSequenceEnded;
    }

    void OnPlayerFishingExited()
    {
        FishingFloatCloseRequested?.Invoke();
        if (fishingEndingLocal) return;
        // StateFishing::vfunc_5 (@0x140dda770, statefishingdata.cpp:228-246): leaving StateFishing while fishing sends mode 1
        if (Fishing.Fishing) FishingStop();
        CastingBar?.Cancel();
        FishingReelSound?.Invoke(false);
    }

    void OnPlayerFishingSequenceEnded(int endedSub)
    {
        if (endedSub == Ms2.Ui.FishingState.SubStart)
        {
            Fishing.SetSubStates(Ms2.Ui.FishingState.SubIdle, 0);
            if (Fishing.FindGuideByOwner(CharacterId) is { } g) g.Visible = true;
            if (OwnEventBuff(1) && Fishing.Fishing) Send(FishingRequest.Start(Fishing.FloatCell));
        }
        else if (endedSub == Ms2.Ui.FishingState.SubEnd)
        {
            SetFishingStates(Ms2.Ui.FishingState.SubIdle, Ms2.Ui.FishingState.FloatIdle);
            if (Fishing.Fishing && (Fishing.AutoFishing || OwnEventBuff(1))) Send(FishingRequest.Start(Fishing.FloatCell));
        }
        else if (endedSub == Ms2.Ui.FishingState.SubBore)
        {
            Fishing.SetSubStates(Ms2.Ui.FishingState.SubIdle, 0);
        }
    }

    /// <summary>CFishingManager::SendFishingMode9 (@0x140cdb1e0, fishingmanager.cpp:857): mode 9 with the float's cell key.</summary>
    public void SendFishingMode9() => Send(FishingRequest.Start(Fishing.FloatCell));

    /// <summary>FishingAction::vfunc_2 (@0x14095cfb0 → SendFishingMode9 @0x140cdb1e0): mode 9 with the float's cell key.</summary>
    public void UseFishingCast()
    {
        if (!PollFishingCast()) return;
        SendFishingMode9();
    }

    /// <summary>The float's cell changed: the wait timer starts again (Unk_FishLine :292, :361).</summary>
    void FishingFloatMoved()
    {
        int cell = Fishing.FloatCell;
        if (Fishing.FloatPosition == null) { fishingWaitStart = 0; fishingWaitCell = 0; return; }
        if (fishingWaitStart != 0 && cell == fishingWaitCell) return;
        fishingWaitCell = cell;
        fishingWaitStart = System.Environment.TickCount64;
    }

    /// <summary>The start timer's length after a cast (FUN_140cdae30 :883-889).</summary>
    public const int FishingStartTimerMs = 1000;

    /// <summary>OnCastingFinished (@0x140cdab60): with the float dialog open mode 8 carries its result; the reel sound stops either way.</summary>
    void FishingCastFinished()
    {
        if (FishingFloatResult?.Invoke() is { } result) Send(FishingRequest.Catch(result));
        FishingReelSound?.Invoke(false);
    }

    /// <summary>The reel sound's stop (FUN_1411a6060 on m_nReelSound: OnCastingFinished, SendFishingMode10, Update's bite step, FUN_140cdd030);
    /// the bite's start (FUN_140cdd1f0) is the HUD's. Only false is raised.</summary>
    public event Action<bool> FishingReelSound;

    /// <summary>CFishingManager::PlaySplashEffect (@0x140cdcc70, fishingmanager.cpp:1272-1288): plays FISHING_WATER_SPLASH at
    /// FloatCell * 150 + (0, 0, 150) with caster kind 0 (CasterSystem).</summary>
    void PlayFishingSplashEffect()
    {
        if (remote == null || Fishing.FloatPosition == null) return;
        string path = CommonEffectPath(Ms2.Ui.FishingState.SplashEffectKey);
        if (string.IsNullOrEmpty(path)) return;
        var p = Ms2.Ui.FishingState.SplashPosition(Fishing.FloatCell);
        var xf = new Ms2.Formats.Model.Xform(new Ms2.Formats.Model.Vec3(p.X, p.Y, p.Z), Ms2.Formats.Model.Xform.Identity.R, 1f);
        remote.InsertEffectAt(path, xf, Ms2.Audio.SoundMusicEffectState.CasterSystem);
    }

    /// <summary>CFishingManager::AddCubeMark (@0x140cdcaa0, :1254-1269): spawns FISH_GUIDE_CUBE_EFFECT for each cube.</summary>
    void SpawnFishingCubeMarks(IReadOnlyList<FishingMessage.Cube> items)
    {
        ClearFishingCubeMarks();
        if (remote == null || items == null || items.Count == 0) return;
        string path = CommonEffectPath(Ms2.Ui.FishingState.CubeMarkEffectKey);
        if (string.IsNullOrEmpty(path)) return;
        for (int i = 0; i < items.Count; i++)
        {
            int h = remote.SpawnKeptEffectAt(path, Ms2.Ui.FishingState.CubeMarkPosition(items[i].Id));
            if (h != 0) fishingCubeMarkEffects.Add(h);
        }
    }

    /// <summary>CFishingManager::FUN_140cdcde0 (@0x140cdcde0, :1291-1297): stops all fishing cube mark effects.</summary>
    void ClearFishingCubeMarks()
    {
        if (remote != null)
            for (int i = 0; i < fishingCubeMarkEffects.Count; i++)
                remote.StopKeptEffect(fishingCubeMarkEffects[i]);
        fishingCubeMarkEffects.Clear();
    }

    /// <summary>The field is left (WorldService::FUN_141bbc580, worldservice_1.cpp:10132 → FUN_140cdac20 @0x140cdac20, :747): fishing ends
    /// as FUN_140cdd030 ends it, without a send. All guides, lines, cube marks and equipped rod clear with the field.</summary>
    void FishingFieldLeft()
    {
        Fishing.FloatPosition = null;
        Fishing.ClearGuides();
        fishingVisuals.Clear();
        ClearFishingCubeMarks();
        fishingWaitStart = 0; fishingWaitCell = 0;
        fishingStopSentFor = 0;
        if (player != null && IsInstanceValid(player) && player.State == Player.MoveState.Fishing)
        {
            fishingEndingLocal = true;
            try { player.LeaveFishing(); }
            finally { fishingEndingLocal = false; }
        }
        if (!Fishing.Fishing) return;
        Fishing.End();
        CastingBar?.Cancel();
        FishingReelSound?.Invoke(false);
    }

    /// <summary>The Fishing packet (0xC4): feature 0xb is tested before the mode is read; the book keeps modes 7 and 8, the state and the HUD the rest.</summary>
    void OnFishing(Maple2.PacketLib.Tools.ByteReader reader)
    {
        bool feature = FishingFeature();
        var m = FishingBook.Receive(reader, feature, out var changed);
        if (m == null) return;
        // FUN_140cdce70 (:1300): a rod the bag does not hold (FindItemByUid) starts nothing
        Ms2.Net.Packets.EquipItem rodItem = null;
        if (m is FishingMessage.Prepare prep && (rodItem = Items.Get(prep.RodUid)) == null) return;
        bool wasFishing = Fishing.Fishing;
        Fishing.Apply(m);
        if (changed) FishingReceived?.Invoke(m);
        switch (m)
        {
            case FishingMessage.Prepare:
                if (rodItem != null)
                {
                    Fishing.EnterState(rodItem.Id);
                    if (player != null && IsInstanceValid(player))
                    {
                        WirePlayerFishing(player);
                        float boreSec = 10f;
                        try { boreSec = World.FieldContents.Constants(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir)).Float("fisherBoreDuration", 10000f) / 1000f; } catch { }
                        player.EnterFishing(rodItem.Id, boreSec);
                    }
                }
                break;
            case FishingMessage.Cubes cubes when !cubes.Append:
                SpawnFishingCubeMarks(cubes.Items);                                                // FUN_140cd9840 :575-588
                break;
            case FishingMessage.Bite:
                SetFishingStates(Ms2.Ui.FishingState.SubIdle, Ms2.Ui.FishingState.FloatFishing);   // FUN_140cdd1f0 :1349
                break;
            case FishingMessage.Result res:
                fishingResultStart = System.Environment.TickCount64;   // OnFishingResult :1384, m_resultTimer.Start(2000)
                SetFishingStates(Ms2.Ui.FishingState.SubEnd, Ms2.Ui.FishingState.FloatEnd);        // OnFishingResult :1387
                if (res.Success) guide?.AddTrigger(Ms2.Ui.Guide.GuideTrigger.HookUpFish, (int)res.FishId, 0);   // OnFishingResult :1391
                PlayFishingSplashEffect();                                                          // OnFishingResult :1421
                break;
            case FishingMessage.Stop:
                fishingStopSentFor = 0;
                ClearFishingCubeMarks();                                                            // FUN_140cdd030 :1332
                if (player != null && IsInstanceValid(player) && player.State == Player.MoveState.Fishing)
                {
                    fishingEndingLocal = true;
                    try { player.LeaveFishing(); }
                    finally { fishingEndingLocal = false; }
                }
                else
                {
                    player?.FishingModels.Exit();
                }
                CastingBar?.Cancel();
                FishingReelSound?.Invoke(false);   // FUN_140cdd030 :1333
                break;
            case FishingMessage.Error e:
                if (Ms2.Ui.FishingState.ErrorStringId(e.Code) is var id and not 0) SystemNoticeSink?.Invoke(Ms2.Ui.Hud.MessageBoxData.Common(id));
                break;
            case FishingMessage.AutoFishing { On: true }:
                Send(FishingRequest.Start(Fishing.FloatCell));   // mode 10: the float is already in the water, tell the server its cell
                break;
        }
        FishingMessageReceived?.Invoke(m);
        if (LiveCheck) GD.Print($"live: fishing {m.GetType().Name} fishing={Fishing.Fishing}{(wasFishing != Fishing.Fishing ? " (changed)" : "")}");
    }

    /// <summary>OnStateFishingData (@0x14173b080): updates the fishing state/sub on the local or remote PC when known.</summary>
    void OnStateFishingData(StateFishingDataPacket m)
    {
        bool isSelf = m.ObjectId == selfObject || m.ObjectId == (int)CharacterId;
        bool known = isSelf || remote?.HasCharacter(m.ObjectId) == true;
        if (!known) return;
        FishingPlayerStates[m.ObjectId] = (m.State, m.SubState);
        // OnStateFishingData (scenestategame.cpp:8510-8520): vfunc_59(state, new StateFishingData(rod), sub) for any state,
        // so a state 1 puts the own pc back in StateIdle (its StateFishing::vfunc_5 runs)
        if (isSelf && m.State == Ms2.Ui.FishingState.StateFishingId) SetFishingStates(m.SubState, 0);
        else if (isSelf && m.State == 1 && player != null && IsInstanceValid(player)) player.LeaveFishing();
        else if (!isSelf) remote?.SetRemoteFishingState(m.ObjectId, m.State, m.SubState, StateFishingDataPacket.RodItemId);
        StateFishingDataReceived?.Invoke(m);
        if (LiveCheck) GD.Print($"live: state fishing data {m.ObjectId} state {m.State} sub {m.SubState}");
    }

    /// <summary>The float game's end by the player (SendFishingMode10 @0x140cdb2d0): mode 10, states 0x76/0x7a, cast bar off, reel sound off.</summary>
    public void FishingFailMinigame()
    {
        Send(FishingRequest.FailMinigame());
        SetFishingStates(Ms2.Ui.FishingState.SubIdle, Ms2.Ui.FishingState.FloatIdle);   // fishingmanager.cpp:719
        CastingBar?.Cancel();
        FishingReelSound?.Invoke(false);
    }

    /// <summary>SendFishingMode1 (@0x140cdb0a0): only while fishing.</summary>
    public void FishingStop()
    {
        if (!Fishing.Fishing) return;
        Send(FishingRequest.Stop());
    }

    /// <summary>The FishingRod item function (unit_140d1ae30_itemfunctiondispatch.cpp:1326): not fishing casts with the rod, fishing stops.</summary>
    public void ToggleFishing(Ms2.Ui.Items.Item rod)
    {
        if (!Fishing.Fishing) FishingCast(rod);
        else FishingStop();
    }

    /// <summary>FUN_140cdae30 (@0x140cdae30, fishingmanager.cpp:792-831): local player, not fishing, start timer expired,
    /// then the prechecks in client order (no-fishing field 0xbe6, rod 0xbdf, state + ground ray 0xbdd, fluid spot 0xbde,
    /// dismount 0xbe4). Sends mode 0 with the rod's uid and starts the 1000 ms start timer.</summary>
    public void FishingCast(Ms2.Ui.Items.Item rod)
    {
        if (game == null || Fishing.Fishing) return;
        if (player == null || !IsInstanceValid(player)) return;
        long now = System.Environment.TickCount64;
        if (fishingStartAt != 0 && now - fishingStartAt < FishingStartTimerMs) return;
        bool noFishingField = CurrentFieldData()?.MapType == Ms2.Ui.FishingState.NoFishingMapType;
        bool riding = player.Mount != null;
        int curState = riding ? 0x21 : player.ClientStateId;
        int curSub = player.MoveSubStateId;
        int rideeState = riding ? player.MoveStateId : 0;
        bool stateAllows = Ms2.Ui.FishingState.CanFishInState(curState, curSub, rideeState);
        bool groundAllows = stateAllows && StandingGroundAllowsFishing();
        var g = player.GlobalPosition;
        var ms2Pos = new System.Numerics.Vector3(g.X, -g.Z, g.Y);
        var cells = player.Cubes.Cells;
        bool hasSpot = stateAllows && groundAllows && Ms2.Ui.FishingState.HasFishingSpot(
            ms2Pos, player.FacingRotZ, cell => cells.TryCubeAtCell(cell, out var t) ? t.Kind : null);
        int notice = Ms2.Ui.FishingState.CastPrecheckNotice(
            noFishingField, rod != null, stateAllows, groundAllows, hasSpot, riding, SendRideOffNoAction);
        if (notice != 0)
        {
            SystemNoticeSink?.Invoke(Ms2.Ui.Hud.MessageBoxData.Common(notice));
            return;
        }
        Send(FishingRequest.Cast(rod.Uid));
        fishingStartAt = now;
    }

    /// <summary>CPhysXHelper::RayCastFixedDirection (physxhelper.cpp:454) casts on the down-ray groups 0x389.</summary>
    readonly RayQuery fishingGroundRay = RayQuery.CastRay(Movement.MoveConfig.DownRayGroups);

    /// <summary>CFishingManager::FUN_140cdc520 (@0x140cdc520, fishingmanager.cpp:1157-1183): downward ray from 10 cm above the
    /// player's feet must hit an entity that is not water (WaterGroup / CubeType 0x40); the decision is
    /// <see cref="Ms2.Ui.FishingState.StandingGroundAllows"/>.</summary>
    bool StandingGroundAllowsFishing()
    {
        if (player == null || !IsInstanceValid(player) || !player.IsInsideTree()) return false;
        if (player.OnWater) return false;
        var world = player.GetWorld3D();
        if (world == null) return false;
        var from = player.GlobalPosition + new Vector3(0f, 10f, 0f);
        var q = fishingGroundRay.Query;
        q.From = from;
        q.To = from + new Vector3(0f, -200f, 0f);
        if (!RayQuery.Cast(world.DirectSpaceState, q, out var hit, out _)) return false;
        // the field's colliders are FieldBody objects, not nodes: the hit shape's PropCollisionGroup comes from its tag
        var collider = GodotObject.InstanceFromId(hit.ColliderId);
        var tag = ColliderTags.Of(collider, hit.Shape);
        var hitPos = hit.Position;
        var hitNormal = hit.Normal;
        int? cubeKind = player.Cubes.CubeAt(hitPos - hitNormal) is { } cell && player.Cubes.Cells.TryCubeAtCell(cell, out var traits)
            ? traits.Kind : null;
        // kHit.m_hitEntity (:1165): the hit shape belongs to a field entity
        return Ms2.Ui.FishingState.StandingGroundAllows(true, tag.Ground != null, ColliderTags.EntityGroup(collider, tag), cubeKind);
    }

    /// <summary>pPC->SendRequestRideMode1(0) when mounted: before casting (CFishingManager::FUN_140cdae30, :821) and before the
    /// build mode request (MyPC::FUN_14152feb0, mypc.cpp:4168). False when the ride-off is refused.</summary>
    bool SendRideOffNoAction()
    {
        if (player?.Mount == null) return true;
        var ride = player.Mount.Data;
        var outcome = Ms2.Ui.RideOff.Request(true, ride != null, ride?.Type ?? 0, ride?.EnableRideOffUI ?? false,
            0, false, new RideOffSkillRequest(new RideOffAction(0, 0)), Send);
        if (outcome == Ms2.Ui.RideOff.Outcome.CantRide)
        {
            SystemNoticeSink?.Invoke(Ms2.Ui.Hud.MessageBoxData.Common(Ms2.Ui.RideOff.CantRideNoticeId));
            return false;
        }
        return outcome is Ms2.Ui.RideOff.Outcome.Sent or Ms2.Ui.RideOff.Outcome.NotRiding;
    }

    /// <summary>Unk_FishLine::FUN_140cd8740 (@0x140cd8740, fishingmanager.cpp:392-423): replaces the active fish size
    /// bound effect at <paramref name="cursorPos"/> - (0, 0, 75) with m_nKind 0 (CasterSystem).</summary>
    void UpdateFishingBoundEffect(System.Numerics.Vector3 cursorPos)
    {
        fishingVisuals.StopBoundEffect();
        if (remote == null) return;
        var below = new System.Numerics.Vector3(cursorPos.X, cursorPos.Y, cursorPos.Z - Ms2.Ui.FishingState.FloatDrop);
        if (!Fishing.Cubes.TryGetValue(Ms2.Ui.CubeCell.Key(below), out var cube) || cube.FishId == 0) return;
        var fish = Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage).Fish.Get((uint)cube.FishId);
        if (fish == null) return;
        string key = Ms2.Ui.FishingCursorPose.BoundEffectKey(fish.GetSizeClass((uint)cube.Size));
        if (string.IsNullOrEmpty(key)) return;
        string boundPath = CommonEffectPath(key);
        if (string.IsNullOrEmpty(boundPath)) return;
        int boundH = remote.SpawnKeptEffectAt(boundPath, below);
        if (boundH != 0) fishingVisuals.SetBoundEffect(remote, boundH);
    }

    /// <summary>PC::GetMasteryGrade(1) of a fishing guide's owner (CFishingGuideObject::vfunc_124, cubecraft_1.cpp:972): the own grade, or
    /// the grade of the field user's mastery block (0 when the user is not in the field).</summary>
    int FishingGradeOfOwner(long ownerUid)
    {
        if (ownerUid == CharacterId) return MasteryGradeOf(Ms2.Ui.FishingFloatModel.MasteryType);
        return Ms2.Ui.FishingFloatModel.GradeOfBlock(MasteryRecipesNow, OtherUserInField(ownerUid)?.Mastery);
    }

    /// <summary>Update (:928) once per frame, plus zero-allocation sync of fishing guides, lines, tile preview cursor and auto-fishing bait.</summary>
    void TickFishing()
    {
        fishingVisuals.FishingGradeOf ??= FishingGradeOfOwner;
        fishingVisuals.LineEffect ??= CommonEffectPath("FISHING_LINE_EFFECT");
        fishingVisuals.CommonResource ??= CommonEffectPath;
        if (Fishing.Guides.Count > 0 || fishingVisuals.ActiveVisualCount > 0 || fishingVisuals.CursorActive)
        {
            fishingVisuals.Sync(triggerField, Fishing, CharacterId, player, remote, fieldBuilder,
                (long)Time.GetTicksMsec(), out bool playCursorSound, out bool landed, out var landedPos);
            if (playCursorSound) FieldAudio.Instance?.PlayUi(Ms2.Ui.FishingCursorPose.CursorSound);
            if (landed) UpdateFishingBoundEffect(landedPos);
        }
        if (Fishing.Fishing && Fishing.AutoFishing && Fishing.BaitId != 0
            && Fishing.ShouldAutoUseBait(System.Environment.TickCount64, ref fishingBaitTick, false))
        {
            AutoFishingBaitCheck?.Invoke(Fishing.BaitId);
        }
        if (Fishing.BiteEnd == 0 && Fishing.RodUid == 0) return;
        bool rodThere = Fishing.RodUid == 0 || Items.Get(Fishing.RodUid) != null;
        switch (Fishing.Tick(ServerTick, rodThere, out var cube))
        {
            case Ms2.Ui.FishingState.Step.OpenFloat:
                SetFishingStates(Ms2.Ui.FishingState.SubReelIn, Ms2.Ui.FishingState.FloatFishing);   // Update :937
                FishingReelSound?.Invoke(false);
                FishingFloatRequested?.Invoke(cube);
                break;
            case Ms2.Ui.FishingState.Step.BiteMissed:
                CastingBar?.Cancel();
                Send(FishingRequest.Catch(true));
                FishingReelSound?.Invoke(false);
                break;
            case Ms2.Ui.FishingState.Step.StopFishing:
                if (Fishing.Fishing && fishingStopSentFor != Fishing.RodUid)
                {
                    fishingStopSentFor = Fishing.RodUid;
                    Send(FishingRequest.Stop());
                }
                break;
        }
    }

    /// <summary>OnGuideObject type 1 (the fishing guide) for local and remote PCs: tracks all fishing guides in
    /// <see cref="Fishing"/>, updates the float position/wait timer for our own guide, and returns true for a create of type 1.</summary>
    bool OnFishingGuide(GuideObjectMessage m)
    {
        bool matched = Fishing.ApplyGuide(m, CharacterId, out bool ownChanged);
        if (ownChanged) FishingFloatMoved();
        return matched && m is GuideObjectMessage.Create;
    }
}
