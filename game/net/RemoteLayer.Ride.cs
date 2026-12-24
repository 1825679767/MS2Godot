using Godot;
using Ms2.Net.Packets;
using Ms2.Net.Replay;

namespace Ms2Godot.Net;

/// <summary>
/// The other players' mounts: PCBase::vfunc_120 / vfunc_121 (pcbase.cpp:3289-3420) of a remote PC. The mount is a PC body
/// of its own (<see cref="RemotePc.CreateRidee"/>) that replays the PC's RideSync records (CSceneStateGame::OnRideSync,
/// scenestategame.cpp:2472: the PC's ridee, nothing without one) through its own states; the rider sits in StateRide on its
/// seat and plays StateRide::vfunc_9's sequence by the mount's state (<see cref="StateRideAnim"/>).
/// The ride-on and ride-off effects (CommonResource +0x2b0 / +0x2b8) and an UnRideSkill ride off's rideOffBySkillEffect play
/// at the PC (<see cref="PlayRideEffect"/>); a hideRider row hides the rider (<see cref="RemotePc.SetHideReason"/>).
/// The ridee takes the rider's stats and their changes (<see cref="SetStat(Remote, int, int, long)"/>).
/// The ridee has its own simple shadow (the row's &lt;shadow scale&gt;); in StateRide the rider's is off.
/// The ride off's StateFallData (the ridee's fall start) only reaches MyPC::FUN_141676060 (statefall.cpp:104-106), so a
/// remote PC's fall ignores it.
/// A remote ridee never sets m_unk_b80 (the RunX SP idle): only Ridee::UpdateRunEffects sets it, from StateRide::vfunc_8
/// (statemanager.cpp:1108-1116), and State::vfunc_8 runs only from MyPC's update (mypc.cpp:2966) and the own ridee's
/// (ridee.cpp:712).
/// The mount's step keys play through <see cref="RemotePc.TextKeys"/> from <see cref="Mount.TextKeys"/>. Mode 6 also writes
/// the kept ride-on action's m_b28, which only a later PCBase::vfunc_120 of that action reads; a remote PC's ride is re-sent
/// with it.
/// The ride off gives the rider the ridee's touched entity (pcbase.cpp:3364-3366, <see cref="RemotePc.TakeHitReport"/>).
/// When that entity is a field object's marker (WorldService::FindMarkerByEntity) the rider goes to the marker's top + 10 if
/// the ridee stood on the ground and takes the ridee's moving platform anchor (<see cref="RemotePc.TakeMarkerAnchor"/>,
/// pcbase.cpp:3367-3376).
/// </summary>
public sealed partial class RemoteLayer
{
    /// <summary>OnResponseRide (scenestategame.cpp:12026) for another player's PC: modes 0-2 (<see cref="Ms2.Ui.OwnRide.ForActor"/>),
    /// the owner's passenger map of modes 3-5 (<see cref="Ms2.Ui.RidePassengers"/>) and mode 6's PC::FUN_1416642c0 (m_b1224).</summary>
    public bool OnRide(ResponseRide r)
    {
        if (r == null || !TakeUser(r.ObjectId, out var u)) return false;
        if (Ms2.Ui.RidePassengers.Apply(r, u.Passengers)) return true;
        if (r.Mode == 6) { u.NoBoarding = r.Flag; return true; }   // and GetRideOnAction()->m_b28 (:12119-12122)
        switch (Ms2.Ui.OwnRide.ForActor(r, u.Ridee != null))
        {
            case Ms2.Ui.OwnRide.Step.RideOn: RideOn(u, r.RideOn); break;
            case Ms2.Ui.OwnRide.Step.RideOff: RideOff(u, r.RideOff); break;
        }
        return true;
    }

    /// <summary>ResponseRide mode 3 (scenestategame.cpp:12076-12082): the owner's ridee's GetData()->GetPassenger(seat)
    /// m_strRideBone, "" without a ridee or that seat.</summary>
    public string SeatBone(int ownerId, int seat) =>
        users.TryGetValue(ownerId, out var u) ? u.Ridee?.Mount?.Data.Passenger(seat)?.RideBone ?? "" : "";

    /// <summary>
    /// PCBase::vfunc_120 (@0x141676b90): nothing for a null action or with a ridee set; Ridee::FUN_1417043a0 loads the row
    /// (an unknown riding id makes no ridee); the ridee takes the rider's position and direction, Ridee::vfunc_10 raises it by
    /// 25 and asks the rider's vfunc_59(0x21), which PC::vfunc_124 refuses for a dead or 0-health pc (the ridee is made
    /// all the same).
    /// </summary>
    void RideOn(Remote r, RideOnAction a)
    {
        if (a == null || r.Ridee != null) return;
        r.Baked?.Unbake();   // a rider's pose is the seat's, on the skeleton route
        Mount m;
        try { m = Mount.Load(packs, builder, a.RideId, r.Gender); }
        catch (Exception ex) { GD.PushWarning($"live: riding {a.RideId} of {r.Name}: {ex.Message}"); return; }
        var ridee = RemotePc.CreateRidee($"Ridee{r.ObjectId}", m, gravity, r.Pc.Body.Position + Vector3.Up * 25f, r.Pc.RotationZ, faceGrids);
        ridee.Platforms = LiveSession.Instance?.Breakables;   // Ridee is a PCBase (ridee.h:39): its frame rides a moving marker too (vfunc_68)
        ridee.WorldBox = WorldBoxNow;                          // and moves in the world box
        AddChild(ridee.Body);
        // Ridee::vfunc_49 (ridee.cpp:848-858): its own CObjectShadow of the PC row, the row's shadow scale, lifted 1
        FieldShadows.Character(ridee.Body, m.Visual, Ms2.Formats.Options.GraphicOptionTable.PC, m.Data.ShadowScale, 1f);
        ridee.Spawn();
        // the rider's stats, every kind and id (pcbase.cpp:3317-3320): the ridee's move-speed rate reads its mount speed
        for (int k = 0; k < 3; k++)
            for (int s = 0; s < MoveSpeedRate.StatCount; s++) ridee.SetStat(k, s, r.Pc.Stat(k, s));
        // Ridee::GetRunSpeed's and FUN_1417075e0's rider (PC::GetEquipment, FUN_1416749a0)
        ridee.RiderAbilityRate = type => RiderAbilityRate(r, type);
        ridee.RiderEventBuff = type => SurvivalKind() == 0 && r.Buffs?.HasEnabledWithEventBuffType(type) == true;   // not on a global survival field
        ridee.FixedZBuffs = r.Buffs;      // Ridee::vfunc_21 (ridee.cpp:575-584): the rider's fixed Z rotation
        // the mount sequence's effect keys (PCBase::TextKeyEvent on the Ridee, pcbase.cpp:1009-1031): at the ridee, with the
        // rider's kind 3 (Ridee::vfunc_58, ridee.cpp:539-545)
        ridee.EffectKeys.Insert = fx => ReleaseKeptEffect(SpawnKeptEffect(fx, m.Visual, Ms2.Audio.SoundMusicEffectState.CasterOtherPc));
        ridee.EffectKeys.Spawn = fx => SpawnKeptEffect(fx, m.Visual, Ms2.Audio.SoundMusicEffectState.CasterOtherPc);
        ridee.EffectKeys.Remove = StopKeptEffect;
        ridee.EffectKeys.Layer = () => KeptEffectScope;
        r.Ridee = ridee;
        r.Pc.Ridee = ridee;
        ridee.ApplyOptimal(r.Pc.OptimalHidden, r.Pc.OptimalModelHidden);   // Ridee::vfunc_10's vfunc_24(0) (ridee.cpp:485, :549-573)
        HookRideeSkill(r, ridee);          // the rider's casts run the ridee's StateSkill (PCBase::vfunc_59)
        r.RideeObjectId = a.ObjectId;
        ApplyRideLook(r, a);
        r.Pc.States.RideOn(ridee.States, r.HpCur, r.HpMax);
        if (!r.Pc.OptimalHidden) PlayRideEffect(r, CommonPath(ref rideOnPath, LiveSession.RideOnEffectKey));   // vfunc_25() == 0 (pcbase.cpp:3324-3330)
        if (m.Data.HideRider) r.Pc.SetHideReason(RemotePc.HideReasonRide, true);       // :3331-3333
        if (r.Pc.IsHidden) r.Pc.HideRidee();     // a player hidden before it got on
        tags.Ride(r.Root, m.Data);        // the tag refresh (vfunc_82()->FUN_140f48d80, pcbase.cpp:3335-3339)
        bars.Ride(r.Root, m.Data);
        if (SurvivalKind() != 0 && m.Data.Type == Ms2.Ui.RideOff.TypeBattle)
            r.RideeBar = bars.AddRidee(ridee.Body, () => m.EffectPoint("Eff_UI") ?? ridee.Body.GlobalPosition, r.ObjectId, m.Data.HpBarOffsetY, r.HpCur, r.HpMax);
        SyncTargetBar(r);                 // PC::vfunc_77: the mount's name for a row with showRideeNameTag
        FeedHud(r);                       // a rider is culled only with its ridee (uihudentity.cpp:200-209)
        r.NoBoarding = a.Flag;            // PC::FUN_1416642c0(m_b28), pcbase.cpp:3341-3343
        // Ridee::vfunc_12 (ridee.cpp:527-534), from the ridee's spawn: the row's loopEffect at the ridee, kept as m_nIdleFx
        // until the ridee goes (FreeRidee)
        m.LoopFx.Start(m.Data.LoopEffect, RegionFx, path => SpawnKeptEffect(path, m.Visual, Ms2.Audio.SoundMusicEffectState.CasterOtherPc), StopKeptEffect);
    }

    /// <summary>
    /// PCBase::vfunc_121 (@0x1416773f0): the rider takes the ridee's position and direction, the ridee is released, the
    /// jump stopped, then vfunc_59 of StateIdle when the ridee stood on the ground (FUN_141671a30) or StateFall, through
    /// PC::vfunc_124; then the ride-off effect, and for an UnRideSkill action (type 24) the row's rideOffBySkillEffect.
    /// </summary>
    void RideOff(Remote r, RideOffAction action)
    {
        var ridee = r.Ridee;
        if (ridee == null) return;
        string skillEffect = action?.Type == UnRideSkillType ? ridee.Mount?.Data?.RideOffBySkillEffect : null;
        if (ridee.Mount?.Data?.HideRider == true) r.Pc.SetHideReason(RemotePc.HideReasonRide, false);   // pcbase.cpp:3402-3404
        Dismount(r.Pc, r.Visual, ridee, r.HpCur, r.HpMax);
        FreeRidee(r);
        tags.Ride(r.Root, null);
        bars.Ride(r.Root, null);
        SyncTargetBar(r);
        FeedHud(r);
        if (r.Pc?.OptimalHidden != true) PlayRideEffect(r, CommonPath(ref rideOffPath, LiveSession.RideOffEffectKey));   // vfunc_25() == 0 (pcbase.cpp:3416-3422)
        PlayRideEffect(r, skillEffect);                                                  // no vfunc_25 test (:3423-3429)
    }

    /// <summary>
    /// CEquipment::GetAbilityRate (equipment.cpp:731-746) of another player: the worn items' part (kept like m_abilities,
    /// <see cref="Ms2.Ui.Items.WornEquipment.Abilities"/> of its level and worn items, usable at the server time), its
    /// buffs' and the hot time sum (with the PC bang events for a PC bang grade above 0), over 1000. The worn part holds the
    /// set items' and the pet item's terms.
    /// An item in the slot its buffs disable adds nothing (IsItemSlotDisabled, equipment.cpp:3005); the worn part is taken
    /// again when that slot changes (the sum's equipment refresh, additionalcli_2.cpp:1111-1112).
    /// </summary>
    /// <summary>The special ability StateGlide::GetVerticalVelocity takes the PC's rate of (FUN_141662930(0x73), stateglide.cpp:331).</summary>
    const int GlideVerticalAbility = 0x73;

    float RiderAbilityRate(Remote r, int type) => Ms2.Ui.Items.WornEquipment.AbilityRate(AbilityTotal(r, type));

    /// <summary>CEquipment::GetAbilityTotal of another player (the sum <see cref="RiderAbilityRate"/> takes over 1000): the worn
    /// items' part, its buffs' and the hot time sum.</summary>
    /// <summary>The worn ability sum's usable test: the PC's own PC::CanUseItem (<see cref="Remote.CanUse"/>, pc.cpp:4683) on the
    /// item's packet record; the expiry alone for a PC with no add record state.</summary>
    static Func<Ms2.Ui.Items.Item, bool> CanUseItem(Remote r, long now) => r.CanUse is { } canUse
        ? it => it.Record != null && canUse(it.Record)
        : it => Ms2.Ui.Items.ItemLevels.Usable(it, now);

#if MS2_TESTHOOKS
    /// <summary>The worn ability total (<see cref="AbilityTotal(Remote, int)"/>) of the PC with the object id, for the live checks.</summary>
    public int WornAbilityTotalOf(int objectId, int type) => users.TryGetValue(objectId, out var r) ? AbilityTotal(r, type) : 0;
#endif

    int AbilityTotal(Remote r, int type)
    {
        int slotDisable = r.Buffs?.ItemSlotDisable ?? 0;
        if (r.WornAbilities == null || r.WornSlotDisable != slotDisable)
        {
            var t = Ms2.Ui.GameTables.Shared(packs, Ms2Godot.GameOptions.StringLanguage);
            long now = ServerNow();
            r.WornSlotDisable = slotDisable;
            r.WornAbilities = Ms2.Ui.Items.WornEquipment.Abilities(new Ms2.Net.Packets.PcInfo { Level = (ushort)r.Level, Equips = r.Equips },
                t.Items, t.ItemModels, CanUseItem(r, now), r.Buffs != null ? r.Buffs.IsItemSlotDisabled : null, t.SetItems,
                LiveSession.Instance?.FieldIsPvp == true, Ms2.Ui.Items.WornEquipment.PetTerm.Of(r.PetItem, r.PetObjectId, t.Items, t.Pets))
                ?? new Dictionary<int, int>();
        }
        int worn = r.WornAbilities.TryGetValue(type, out int v) ? v : 0;
        return Ms2.Ui.Items.WornEquipment.AbilityTotal(worn, type, r.Buffs, HotTimes, r.PcBangGrade > 0);
    }

    /// <summary>
    /// The attackMaterial of the weapon a hit's owner wears (CDamageRecord::GetAttackMaterial's CEquipment::FUN_1411e1860(5, 6, 0),
    /// skillrecord.cpp:593-595): the own PC's from the worn refresh (<see cref="FieldAudio.OwnWeaponMaterial"/>), another
    /// player's from its worn items (usable at the server time, kept until its items or level change), 0 for a weapon-less PC;
    /// -1 for an owner that is no PC here. A record of an attack with material 0 takes it (<see cref="NpcHitSound.AttackMaterial"/>).
    /// </summary>
    int OwnerWeaponMaterial(int ownerId, bool byLocal)
    {
        if (byLocal) return FieldAudio.OwnWeapon;
        if (!users.TryGetValue(ownerId, out var r)) return -1;
        if (r.WornWeapon is { } kept) return kept;
        var t = Ms2.Ui.GameTables.Shared(packs, Ms2Godot.GameOptions.StringLanguage);
        long now = ServerNow();
        var info = new Ms2.Net.Packets.PcInfo { Level = (ushort)r.Level, Equips = r.Equips };
        r.WornWeapon = Ms2.Ui.Items.WornEquipment.Of(info, t.Items)?.WeaponMaterial(it => Ms2.Ui.Items.ItemLevels.Usable(it, now)) ?? 0;
        return r.WornWeapon.Value;
    }

    /// <summary>The game rule's special ability hot times (CGameRule::FUN_1404774a0); null adds none.</summary>
    public Ms2.Ui.SpecialAbilityHotTimes HotTimes;

    /// <summary>OnLevelUp (scenestategame.cpp:9511) for another player: its level, and its worn abilities again.</summary>
    /// <summary>OnLevelUp for another PC: vfunc_131(level). Returns its old level (vfunc_78), null when it is not here.</summary>
    public int? LevelUp(int objectId, int level)
    {
        if (!TakeUser(objectId, out var r)) return null;
        int old = r.Level;
        r.Level = (short)level;
        r.WornAbilities = null; r.WornWeapon = null;
        tags.SetLevels(r.Root, r.Level, r.AdventureLevel);     // vfunc_131 refreshes the name tag (FUN_141a60f00)
        return old;
    }

    /// <summary>OnPrestige kind 2 for another PC (scenestategame.cpp:8833-8836): its old adventure level (vfunc_141), then the
    /// new (vfunc_140); null when no PC of the id is here (FindPCById).</summary>
    public int? AdventureLevelUp(int objectId, int level)
    {
        if (!TakeUser(objectId, out var r)) return null;
        int old = r.AdventureLevel;
        r.AdventureLevel = level;
        tags.SetLevels(r.Root, r.Level, r.AdventureLevel);     // vfunc_140 refreshes the name tag (FUN_141a60f00)
        return old;
    }

    /// <summary>
    /// The effect query of OnLevelUp (scenestategame.cpp:9520-9540) and OnPrestige kind 2 (:8838-8849) for another PC: the
    /// actor is its ridee while it rides (GetRidee), else the PC, the kind the PC's (3); the effect is inserted on it and
    /// left to play out. False when no PC of the id is here or the path is empty. <paramref name="onRidee"/> false keeps the
    /// PC itself as the actor (an effect whose actor is FindPCById's PC, as CInstrumentManager::OnPacket type 14 sets it).
    /// </summary>
    public bool PlayActorEffect(int objectId, string path, bool onRidee = true)
    {
        if (string.IsNullOrEmpty(path) || !TakeUser(objectId, out var r) || r.Pc == null) return false;
        var actor = (onRidee ? r.Ridee ?? r.Pc : r.Pc).Visual;
        if (actor == null) return false;
        ActorEffectsPlayed?.Invoke(objectId, path);
        ReleaseKeptEffect(SpawnKeptEffect(path, actor, Ms2.Audio.SoundMusicEffectState.CasterOtherPc));
        return true;
    }

    /// <summary>The object id and effect xml of each <see cref="PlayActorEffect"/> (for the checks).</summary>
    public Action<int, string> ActorEffectsPlayed;

    /// <summary>RideOffAction type 24, UnRideSkill.</summary>
    public const int UnRideSkillType = 24;

    string rideOnPath, rideOffPath;
    string CommonPath(ref string path, string key) =>
        path ??= Ms2.Ui.GameTables.Shared(packs, Ms2Godot.GameOptions.StringLanguage).CommonResource(key) ?? "";

    /// <summary>
    /// CEffectService::InsertEffect with the PC as its actor (SetActor, its object kind): inserted on the rider's model and let
    /// go of (InsertEffect keeps no id), so its attach type 1 parts follow the rider and the rest play out in the world.
    /// PCBase::vfunc_120 / vfunc_121 play their common effect only when vfunc_25 reads 0 (GameObject m_unk_40, set by
    /// PC::vfunc_24's optimal hide, pc.cpp:2735: <see cref="RemotePc.OptimalHidden"/>); the rideOffBySkillEffect has no test.
    /// </summary>
    void PlayRideEffect(Remote r, string path)
    {
        if (string.IsNullOrEmpty(path) || r.Pc?.Body == null) return;
        RideEffectsPlayed?.Invoke(r.ObjectId, path);
        ReleaseKeptEffect(SpawnKeptEffect(path, r.Visual, Ms2.Audio.SoundMusicEffectState.CasterOtherPc));   // PCBase 3 (pcbase.cpp:1092)
    }

    /// <summary>The riding row of a remote PC's ridee, null without one.</summary>
    /// <summary>The ridee another player rides, or null.</summary>
    public RemotePc RideeOf(int objectId) => users.TryGetValue(objectId, out var u) ? u.Ridee : null;

    /// <summary>Another player's PC by its object id (WorldService::FindPCById), or null.</summary>
    public RemotePc PcOf(int objectId) => users.TryGetValue(objectId, out var u) ? u.Pc : null;

    /// <summary>
    /// PC::FUN_141660120's test of a PC's holder (pc.cpp:2967-2988): FUN_141bd1200's actor of the id is a PC (class
    /// 0x6200003 / 0x6200004, either another player or the local player), it rides (GetRidee) and its buffs have an enabled
    /// effect of event buff type <paramref name="eventBuffType"/> (HasEnabledWithEventBuffType). All false for an id that is
    /// no player here; a player held for its gear prep is here and rides as its add says, with no buff list yet.
    /// </summary>
    public (bool IsPc, bool Rides, bool EventBuff) HolderOf(int objectId, int eventBuffType)
    {
        if (users.TryGetValue(objectId, out var u))
            return (true, u.Ridee != null, u.Buffs?.HasEnabledWithEventBuffType(eventBuffType) == true);
        if (HeldAdd(objectId) is { } held)
            return (true, held.Ride != null, false);
        if (objectId != 0 && LiveSession.Instance is { } live && objectId == live.SelfObjectId)
            return (true, live.Me.RidesRidee?.Invoke() == true, live.OwnBuffList?.HasEnabledWithEventBuffType(eventBuffType) == true);
        return (false, false, false);
    }

    /// <summary>WorldService::FindNpcById's npc row: the field npc of the object id, null when none is here.</summary>
    public Ms2.Formats.World.NpcRow NpcRowOf(int objectId) => npcs.Placed(objectId)?.Row;

    public Ms2Godot.Movement.RideData RideeRow(int objectId) => users.TryGetValue(objectId, out var u) ? u.Ridee?.Mount?.Data : null;

    /// <summary>The move-speed rate (vfunc_96) of a remote PC, or of its ridee; null without that body.</summary>
    public float? MoveSpeedRateOf(int objectId, bool ridee) =>
        users.TryGetValue(objectId, out var u) ? (ridee ? u.Ridee : u.Pc)?.MoveSpeedRate : null;

    /// <summary>The object id and effect xml of each ride effect played at a remote PC (for the checks).</summary>
    public Action<int, string> RideEffectsPlayed;

    /// <summary>The rider's side of <see cref="RideOff"/>, before the ridee is freed; <paramref name="hp"/> and
    /// <paramref name="hpMax"/> are the rider's health for PC::vfunc_124.</summary>
    public static void Dismount(RemotePc rider, Node3D riderVisual, RemotePc ridee, long hp, long hpMax)
    {
        bool ground = ridee.OnGround;
        rider.Body.Position = ridee.Body.Position;
        rider.TakeHitReport(ridee);
        rider.TakeMarkerAnchor(ridee, ground);   // pcbase.cpp:3367-3376
        riderVisual.Transform = new Transform3D(Basis.FromScale(riderVisual.Scale), Vector3.Zero);   // the body keeps its (buff) scale
        rider.RotationZ = ridee.RotationZ;
        rider.States.TargetYaw = ridee.RotationZ;
        rider.StopJump();
        rider.States.RideOff(ground, hp, hpMax);
    }

    /// <summary>PCBase::SetStat for a remote PC: FUN_1416708a0, FUN_1416705c0 and SetCurrentStat each go on to the ridee
    /// (m_spB10, pcbase.cpp:2369-2394), which holds the value to its own total, the same as the PC's.</summary>
    static void SetStat(Remote r, int kind, int stat, long value)
    {
        r.Pc.SetStat(kind, stat, value);
        r.Ridee?.SetStat(kind, stat, value);
    }

    bool rideLookHooked;

    /// <summary>
    /// PCBase::vfunc_120 (pcbase.cpp:3296-3301), Ridee::FUN_1417072b0 (@0x1417072b0, ridee.cpp:1050-1064) and
    /// CUgcManager::FUN_141887810 (@0x141887810, ugcmanager_4.cpp:2244-2274) for another player's mount: applies a
    /// type-1 ride item's UGC look texture to the mount's cubeTextureName mesh, or starts a kind-7 download through
    /// <see cref="ProfileImageService.Looks"/> when not yet cached. A missing or failed download keeps the base template texture.
    /// </summary>
    void ApplyRideLook(Remote r, RideOnAction a)
    {
        r.RideLookKey = null;
        r.RideLookMesh = null;
        if (r.Ridee?.Mount == null || Ms2.Ui.CubeLooks.KeyOf(a) is not { } key) return;
        string uccMesh = Ms2.Ui.GameTables.Shared(packs, Ms2Godot.GameOptions.StringLanguage).Items.Get(a.ItemId)?.UccMesh;
        if (string.IsNullOrEmpty(uccMesh)) return;
        r.RideLookKey = key;
        r.RideLookMesh = uccMesh;
        if (!rideLookHooked)
        {
            ProfileImageService.Looks.Ready += OnRideLookReady;
            rideLookHooked = true;
        }
        var tex = ProfileImageService.LookTexture(Ms2.Ui.CubeLooks.FileName(key));
        if (tex != null) r.Ridee.Mount.ApplyUgcLook(uccMesh, tex);
        else ProfileImageService.Looks.Download(key, a.ObjectId);
    }

    // CUgcDownloadRidee::ProcessResult (@0x141872ac0, ugcmanager_2.cpp:1005-1022): apply to every riding remote PC waiting on this key
    void OnRideLookReady(string key, IReadOnlyList<long> ids)
    {
        var tex = ProfileImageService.LookTexture(Ms2.Ui.CubeLooks.FileName(key));
        if (tex == null) return;
        foreach (var r in users.Values)
            if (r.Ridee?.Mount != null && r.RideLookKey == key && !string.IsNullOrEmpty(r.RideLookMesh))
                r.Ridee.Mount.ApplyUgcLook(r.RideLookMesh, tex);
    }

    /// <summary>Unsubscribes the static look-ready callback when the field's remote layer leaves the tree.</summary>
    void UnhookRideLook()
    {
        if (!rideLookHooked) return;
        ProfileImageService.Looks.Ready -= OnRideLookReady;
        rideLookHooked = false;
    }

    /// <summary>The ridee released: ~Ridee stops its loop effect (ridee.cpp:402-406), then the body goes.</summary>
    void FreeRidee(Remote r)
    {
        r.RideLookKey = null;
        r.RideLookMesh = null;
        if (r.Ridee == null) return;
        r.Ridee.Mount?.LoopFx.Stop(RegionFx, StopKeptEffect);
        if (r.RideeBar != null) { bars.Remove(r.Ridee.Body); r.RideeBar = null; }
        r.Ridee.Free();
        r.Ridee = null;
        r.RideeObjectId = 0;
        if (r.Pc != null) r.Pc.Ridee = null;
        r.Passengers.Clear();               // PCBase::vfunc_121's ClearPassengers (pcbase.cpp:3430)
    }

    /// <summary>
    /// Ridee::vfunc_53 (@0x1417079f0): the ridee's own frame, then the rider at its position and direction; RideeInterpolator
    /// puts the rider's model on the seat, and StateRide::vfunc_9 plays the rider's sequence at the ridee's AnimSpeed.
    /// </summary>
    static void TickRide(Remote r, float dt) => TickRide(r.Pc, r.Visual, r.Ridee, dt);

    public static void TickRide(RemotePc rider, Node3D riderVisual, RemotePc ridee, float dt)
    {
        ridee.Tick(dt);
        rider.Body.Position = ridee.Body.Position;
        rider.RotationZ = ridee.RotationZ;
        riderVisual.GlobalTransform = ridee.Mount.Seat().ScaledLocal(riderVisual.Scale);   // translation and rotation only (rideeinterpolator.cpp:94-95)
        var st = ridee.States;
        rider.PlaySequence(StateRideAnim.For(st.Cur, st.Sub, ridee.Mount.Data.Rider), ridee.AnimSpeed);
    }
}
