using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;

namespace Ms2Godot.Net;

// The other actors' casts from the field's skill packets, played live: the cast's motion sequence on the body and its motion
// effect through the CombatLayer (the replay's OnSkillUse, ReplayField.cs).
public sealed partial class RemoteLayer : Ms2.Ui.Skills.NpcCastLoop.IKeys
{
    Ms2.Formats.World.SkillTable skillMotions;
    readonly Dictionary<(byte, string), (Godot.Animation an, string name)> skillAnims = new();
    public int CastsPlayed, CastsSynced, CastsCancelled;

    /// <summary>
    /// OnSkillUse @0x141717b40 (scenestategame.cpp:3297): the actor's new record of the uid and motion (CSkillRecord::Init,
    /// FUN_141673b40 -> StateSkill::PlayCastStartEffect plays its motion). The packet's speed (a short / 10, :3339) goes to the
    /// record's +0x74, the motion controller's rate and arc distance override (<see cref="CastMove.TargetDistance"/>: <see cref="PlayCast"/>);
    /// only a PC's cast moves by it, an npc's controller move goes to CNpc::vfunc_68, which does nothing.
    /// The record's extra (an actor id and its node) is StateSkill's m_nB0 / m_strB8: the cast's end holds that actor
    /// (StateHold, 0x20) instead of going to StateIdle.
    /// With the actor found (FUN_141bd1200: MyPC, PC, CNpc or CPet; a field pet is in the npc layer), CEffectService::SetTick(serial) (:3340) before the cast plays: the seed of its random parts' pick
    /// (<see cref="Ms2.Formats.World.EffectRandom.Tick"/>).
    /// After the cast, the packet's pet flag (bEffect, :3343-3347) plays the PetEffectSkill constant on the PC's summoned pet
    /// (<see cref="PlayPetSkillEffect"/>). SetTick waits for CSkillRecord::Init, which is taken to pass.
    /// </summary>
    void OnSkillUse(SkillUse u)
    {
        if (users.ContainsKey(u.ActorId) || u.ActorId == Tracker.SelfObjectId || npcs.Has(u.ActorId)) Ms2.Formats.World.EffectRandom.Tick = unchecked((uint)u.Serial);
        if (users.TryGetValue(u.ActorId, out var r)) r.Cast.Use(u.CastUid, u.Motion);
        PlayCast(u.ActorId, u.SkillId, u.Level, u.Motion, new System.Numerics.Vector3(u.Position.X, u.Position.Y, u.Position.Z), u.Rotation.Z,
            new System.Numerics.Vector3(u.Direction.X, u.Direction.Y, u.Direction.Z), u.Speed, u.HasExtra ? u.Extra : 0, u.HasExtra ? u.ExtraText ?? "" : "", u.CastUid);
        if (u.PetEffect) PlayPetSkillEffect(u.ActorId);
    }

    /// <summary>The own PC's summoned pet object id (MyPC's m_unk_b70, the session's).</summary>
    public Func<int> OwnPetObjectId = static () => LiveSession.Instance?.Me?.PetObjectId ?? 0;
    /// <summary>The PetEffectSkill constant (clientconstants.h:501), read once.</summary>
    string petSkillEffect;
    /// <summary>Pet effects OnSkillUse played (<see cref="PlayPetSkillEffect"/>).</summary>
    public int PetSkillEffects;
    /// <summary>The own pet's SKILL sequences (<see cref="NpcLayer.PetSkillReactions"/>), for the checks.</summary>
    public int PetSkillReactions => npcs.PetSkillReactions;

    /// <summary>
    /// OnSkillUse's pet part (scenestategame.cpp:3343-3347): PCBase::FUN_141676a10 (pcbase.cpp:3255-3258) is the PC's
    /// summoned pet (DynamicCast&lt;CPet&gt; of the object m_unk_b70 names), and CPet::PlayEffect (unit_140b0f4c0_petactor.cpp:744-751)
    /// plays the PetEffectSkill file on that pet actor, of the pet's caster kind (vfunc_58), then gives the pet the sub-state
    /// 0x10 (FUN_14166cc40(0x10), <see cref="NpcLayer.PetSkillSub"/>: the own idle pet's SKILL action and the pet voice 0x5e).
    /// </summary>
    void PlayPetSkillEffect(int actorId)
    {
        int pet = actorId == Tracker.SelfObjectId ? OwnPetObjectId() : users.TryGetValue(actorId, out var r) ? r.PetObjectId : 0;
        if (pet == 0 || npcs.PetOwnerOrNone(pet) < 0) return;
        petSkillEffect ??= Ms2.Ui.GameTables.Shared(packs, Ms2Godot.GameOptions.StringLanguage).PetEffectSkill;
        int petKind = npcs.CasterKind(pet);
        if (PlayEffectOnObject(petSkillEffect, pet, petKind, OpacityGroupOf(pet, petKind))) PetSkillEffects++;
        npcs.PetSkillSub(pet);
    }

    /// <summary>CPetManager::OnPetSummoned for another PC (FUN_141676a50, petmanager.cpp:797): its summoned pet's object id.</summary>
    public void SetPcPet(int objectId, bool replaceItem, Ms2.Net.Packets.EquipItem item, int petObjectId)
    {
        if (!TakeUser(objectId, out var r)) return;
        if (replaceItem) r.PetItem = item;
        r.PetObjectId = petObjectId;
        r.WornAbilities = null;   // CEquipment::FUN_1411e7660 (petmanager.cpp:800, :826): the pet term is taken again
    }

    /// <summary>The player's pet object id and pet item (<see cref="SetPcPet"/>); (0, null) for a player not here.</summary>
    public (int PetObjectId, Ms2.Net.Packets.EquipItem Item) PcPet(int objectId) =>
        TakeUser(objectId, out var r) ? (r.PetObjectId, r.PetItem) : (0, null);

    /// <summary>
    /// OnSkillSync @0x141718150 (:3361): another cast than the actor's running one is started as OnSkillUse starts it (serial 0,
    /// the packet's float speed in the new record's +0x74, :3391); the
    /// running one takes the record rotation (m_kRot), PCBase::vfunc_22(move) and, in StateSkill, FUN_1417ec630(A, B) (<see cref="RemotePcStates.SkillSync"/>).
    /// An npc's sync goes through <see cref="PlayCast"/>, which plays nothing for a cast the npc has recorded; the held-cast update
    /// is not ported for npcs, as retail never sends an npc SkillSync (NpcSkillSyncCensusTests: none in the KMS2 and GMS2 sniffs,
    /// and both servers send it only from a player's own skill packet).
    /// </summary>
    void OnSkillSync(SkillSync s)
    {
        CastsSynced++;
        if (users.TryGetValue(s.ActorId, out var r))
        {
            InSkill(r);
            if (r.Cast.Sync(s) == CastSyncResult.Update)
            {
                r.Pc.States.SkillSync(s.Rotation.Z, new System.Numerics.Vector2(s.Move.X, s.Move.Y), s.A, s.B);
                return;
            }
        }
        else if (npcs.Info(s.ActorId) == null) return;
        PlayCast(s.ActorId, s.SkillId, s.Level, s.Motion, new System.Numerics.Vector3(s.Position.X, s.Position.Y, s.Position.Z), s.Rotation.Z,
            new System.Numerics.Vector3(s.Direction.X, s.Direction.Y, s.Direction.Z), s.Speed, castUid: s.CastUid, sync: true);
    }

    /// <summary>OnSkillCancel @0x141718680 (:3409): the cast of the uid in the skill state leaves it for StateIdle
    /// (State::vfunc_7(1)), whose sequence takes the body back. WorldService::FUN_141bd1200 (worldservice_1.cpp:6153) finds
    /// npcs too: an npc's record leaves StateSkill for StateIdleNPC (<see cref="NpcLayer.CancelCast"/>) and its state's
    /// effects end at once (<see cref="EndNpcSkill"/>, next state 1).</summary>
    void OnSkillCancel(SkillCancelledEvent c)
    {
        if (!users.TryGetValue(c.ActorId, out var r))
        {
            if (!npcs.CancelCast(c.ActorId, c.CastUid)) return;
            if (npcSkillEffects.Remove(c.ActorId, out var e)) EndNpcSkill(c.ActorId, e, 1);
            CastsCancelled++;
            return;
        }
        InSkill(r);
        if (!r.Cast.Cancel(c.CastUid)) return;
        r.Pc.States.CancelSkill();
        CastsCancelled++;
    }

    /// <summary>The packets' GetCurStateId() == 0x10: the remote's state machine, which leaves StateSkill by itself too.</summary>
    static void InSkill(Remote r) => r.Cast.InSkillState = r.Pc.States.Cur == RemotePcStates.StateSkill;

    /// <summary>
    /// FUN_141673b40 -> StateSkill::PlayCastStartEffect for a user: a motion with a sequence the body has enters StateSkill
    /// (RemotePc.PlaySkill) at the record's position <paramref name="pos"/> (MS2 axes) and rotation <paramref name="rotZ"/>,
    /// with the motion index and the level's motion count that decide whether the sequence end leaves the state, and what
    /// the motion controller reads (<see cref="CastMove"/>: the motion's move data, the skill's stateAttr and magicControl,
    /// the packet's direction <paramref name="dir"/>, the record's m_kStart, and its speed <paramref name="speed"/>, the record's
    /// +0x74: CSkillRecord::FUN_141759b60 (skillrecord.cpp:281-283) takes a nonzero one over keyMove / movedistance as the linear,
    /// move and blink controllers' rate, with the rotation's forward for the direction (CMotionController::vfunc_5,
    /// motioncontroller.cpp:129-131), and CArcMotionController::vfunc_2 over movedistance as the arc's length (:227-228)).
    /// PlayCastStartEffect returns at once for a dead owner (stateskill.cpp:1821-1822, PCBase::IsDead: the user's
    /// <see cref="RemotePcStates.Dead"/>, the npc's <see cref="NpcLayer.IsDead"/>, set by CNpc::vfunc_125).
    /// A user's cast record of <paramref name="castUid"/> and the motion is the one its magics join
    /// (<see cref="Ms2.Ui.Hud.RemoteTagMagics.BeginCast"/>).
    /// </summary>
    void PlayCast(int actorId, int skillId, int level, int motionIndex, System.Numerics.Vector3 pos, float rotZ,
        System.Numerics.Vector3 dir, float speed, int holdId = 0, string holdNode = "", long castUid = 0, bool sync = false)
    {
        skillMotions ??= Ms2.Formats.World.SkillTable.For(packs);
        var motion = skillMotions.Motion(skillId, level, motionIndex);
        if (motion == null) return;
        if (users.TryGetValue(actorId, out var r))
        {
            if (r.Pc.States.Dead) return;
            // vfunc_59(0x10) of a riding PC goes to its ridee (PCBase::vfunc_59, pcbase.cpp:1107-1110): the mount enters
            // StateSkill and plays the sequence of that name from its own kfm (FUN_1417f0940, stateskill.cpp:2206-2251)
            var body = r.Pc.CastBody;
            if (!string.IsNullOrEmpty(motion.SequenceName) && CastKey(r, body, motion.SequenceName) is { } seqKey)
            {
                var st = skillMotions.StateMove(skillId);
                var move = new CastMove(motion.MoveType, motion.KeyMove, motion.MoveDistance, motion.MoveAngle,
                    st.MoveType, st.MovingInMovekey, st.MagicControl, dir, motion.IgnoreCollisionGroups, speed);
                // FUN_141673ce0 before the state is entered: the record list replaced unless the uid and motion are there,
                // and then no state is entered (PlayCastStartEffect, stateskill.cpp:1825-1827): a riding PC, which stays in
                // StateRide, takes each SkillSync of its running cast as a new one (OnSkillSync's GetCurStateId test,
                // scenestategame.cpp:3379), and that one enters nothing
                if (!remoteMagics.BeginCast(actorId, castUid, motionIndex)) return;
                // the sequence start (FUN_1417f0940, stateskill.cpp:2248): m_fSpeed is GetMotionSpeedScale of the owner, the
                // user's own CalcPcAsiR of its current attack speed (the ridee's, which takes the rider's stats), not the
                // packet's speed
                float play = Ms2.Net.Replay.AttackSpeedRate.Motion(r.Pc.Stat(2, Ms2.Net.Replay.AttackSpeedRate.AttackSpeedStat),
                    motion.SequenceSpeed, motion.MoveType, Ms2.Net.Replay.AttackSpeedRate.PcCap(r.Pc.Gms2Data, HitMapType()));
                body.PlaySkill(seqKey, play, skillId, skillMotions.ChargingSkill(skillId, level), pos, rotZ, holdId, holdNode,
                    motionIndex, skillMotions.MotionCount(skillId, level), motion.LoopCount, motion.AttackPoints, move, motion.TagEffects,
                    skillMotions.NotKeepEffect(skillId), EffectsOf(motion), motion.WeaponSequenceName, motion,
                    skillMotions.ImmediateActive(skillId));
                CastsPlayed++;
            }
            else if (string.IsNullOrEmpty(motion.SequenceName) && !string.IsNullOrEmpty(motion.MotionEffect))
            {
                // PlayCastStartEffect for a level without a sequence (stateskill.cpp:1829-1838): InsertEffect on the caster,
                // which nothing keeps, past the sight test (:1837). One insert per cast on a server that sends each SkillUse twice
                // (Ms2.Ui.Skills.CastStartEchoGate states the deviation from the client)
                if (r.CastStartEcho.Take(castUid, motionIndex, sync)) InsertOnRemote(r, motion.MotionEffect, skillId, motion.IgnoreOptimalHideCastEffect);
            }
            return;   // a sequence the body lacks never activates, so AnimActivated plays no motion effect
        }
        else if (npcs.Info(actorId) is { } n)
        {
            // GetObjectKind of the npc (CNpc::vfunc_58): 6 for a boss, else 5; a pet's CPet::vfunc_58, 2 or 4
            int kind = npcs.CasterKind(actorId);
            bool hostile = npcs.IsHostileNpc(actorId);
            bool support = IsSupportSkill(skillId, level);
            var og = OpacityGroupOf(actorId, kind, support);
            if (npcs.IsDead(actorId)) return;
            if (!string.IsNullOrEmpty(motion.SequenceName))
            {
                // FUN_141673ce0 first: a cast already in the record list enters no state, so its sequence is not played again
                if (npcs.CastRecorded(actorId, castUid, motionIndex)) return;
                string anim = npcs.PlayCastSequence(actorId, motion, skillMotions.ImmediateActive(skillId));
                if (FxTrace) GD.Print($"fx: npc cast {actorId} skill {skillId} motion {motionIndex} {motion.SequenceName} -> {anim ?? "no anim"}, effect {motion.MotionEffect} at {Time.GetTicksMsec()}");
                // FUN_141673ce0 then vfunc_59(0x10): the record (its magics' too, FUN_141673bf0 finds it for a mode 0 of
                // the npc) and the skill state the force zones read. No CastMove: the npc's StateSkill runs the motion
                // controller with the record's +0x74 too, but FUN_1417edc20 (stateskill.cpp:2844-2876) hands its step to
                // CNpc::vfunc_68 (@0x141092d20, unit_14108e1e0_npcactorandvibrate.cpp:1050-1053), which returns at once:
                // an npc's cast never moves it (the server's npc control does)
                npcMagics.BeginCast(actorId, castUid, motionIndex);
                if (npcs.BeginCast(actorId, castUid, motionIndex, motionIndex + 1 >= skillMotions.MotionCount(skillId, level), motion, anim, rotZ,
                        skillMotions.ChargingSkill(skillId, level), skillMotions.Battle(skillId)))
                    NpcSkillEntered(actorId, n.root, kind, hostile, support, og, skillMotions.NotKeepEffect(skillId), EffectsOf(motion), motion.TagEffects,
                        anim != null, kind != Ms2.Audio.SoundMusicEffectState.CasterBoss && NpcCastSuperArmor(skillId) != 0);
            }
            else if (!string.IsNullOrEmpty(motion.MotionEffect))
                ReleaseKeptEffect(SpawnKeptEffect(motion.MotionEffect, n.root, kind, danger: hostile, opacityGroup: og));   // :1829-1838
        }
    }

    /// <summary>The cast sequence's AnimationPlayer key on <paramref name="body"/>: the mount kfm's sequence of that name for
    /// a ridee (<see cref="Mount.SequenceKey"/>), else the PC body's (<see cref="SkillAnim"/>); null when the model lacks it.</summary>
    string CastKey(Remote r, RemotePc body, string sequence) =>
        body.Mount != null ? body.Mount.SequenceKey(sequence) : SkillAnim(r.Gender, sequence) is { an: not null } sk ? sk.name : null;

    /// <summary>The effect files StateSkill plays for a motion (<see cref="SkillTagEffects.MotionEffects"/>).</summary>
    public static SkillTagEffects.MotionEffects EffectsOf(Ms2.Formats.World.SkillMotion m) =>
        new(m.MotionEffect, m.LoopEffect, m.EndEffect, m.LoopKeepEffect, m.LoopEndEffect,
            m.IgnoreOptimalHideCastEffect, m.IgnoreOptimalHideEndEffect);

    /// <summary>
    /// StateSkill::FUN_1417f4bc0 (@0x1417f4bc0, stateskill.cpp:2790-2807), the test before each of the state's effects on
    /// another PC (object kind 3; the own PC and npcs are never tested): true, so nothing is played, when the field has a
    /// sight range (WorldService::GetSightRange, the field property 6) and the PC is farther than it from the local player.
    /// </summary>
    bool OutOfSight(Remote r) => OutOfSight(r.Pc);

    /// <summary><see cref="OutOfSight(Remote)"/> for the effect's owner <paramref name="owner"/> (the PC, or its ridee whose
    /// object kind is its rider's, Ridee::vfunc_58, ridee.cpp:539-545).</summary>
    bool OutOfSight(RemotePc owner)
    {
        if (SightRange?.Invoke() is not { } range) return false;
        if (npcs.OwnPosition?.Invoke() is not { } me) return false;
        return System.Numerics.Vector3.Distance(owner.Position, me) > range;
    }

    /// <summary>An effect of another PC's skill state kept on it (FUN_1411a49c0, SetActor, object kind 3) past the sight test;
    /// its id, 0 for none.</summary>
    int KeepOnRemote(Remote r, string fx, int skillId = 0) => KeepOnRemote(r.ObjectId, r.Pc, r.Visual, fx, skillId, false);

    /// <summary><see cref="KeepOnRemote(Remote, string, int)"/> on the skill state's owner <paramref name="owner"/> and its node
    /// <paramref name="actor"/> (a riding PC's casts: its ridee, the mount's visual). While the optimizer hides
    /// the PC, the effect's parts without their own ignoreOptimize are refused unless <paramref name="ignoreHide"/> (the
    /// request's m_b31, NoticeMessage::CanShow, effectservice.cpp:249).</summary>
    int KeepOnRemote(int ownerId, RemotePc owner, Node3D actor, string fx, int skillId, bool ignoreHide)
    {
        bool support = IsSupportSkill(skillId);
        var og = OpacityGroupOf(ownerId, Ms2.Audio.SoundMusicEffectState.CasterOtherPc, support);
        int h = OutOfSight(owner) ? 0 : SpawnKeptEffect(fx, actor, Ms2.Audio.SoundMusicEffectState.CasterOtherPc,
            ownerHidden: !ignoreHide && OptimalHidden(ownerId), opacityGroup: og);
        RegionFx?.TagOpacityOwner(h, ownerId, Ms2.Audio.SoundMusicEffectState.CasterOtherPc, support);
        if (FxTrace) { GD.Print($"fx: remote keep {fx} -> {h} at {Time.GetTicksMsec()}, {RegionFx?.PartsOutOfView ?? 0} part(s) out of view so far"); RemoteEffectKept?.Invoke(fx); }
        return h;
    }

    /// <summary>MS2_LIVE_FX_TRACE=1: each effect another PC's skill state keeps or inserts, and each hit effect, goes to the
    /// log with the parts refused out of view so far (a live run's record; nothing is printed otherwise).</summary>
    static readonly bool FxTrace = TestHooks.Env(Hook.LIVE_FX_TRACE) == "1";
    /// <summary>With the trace on: each effect file another PC's skill state kept (the live harness's shot of it).</summary>
    internal static event Action<string> RemoteEffectKept;

    /// <summary>An effect of another PC's skill state inserted on it and kept by nothing (InsertEffect, SetActor) past the
    /// sight test; <paramref name="ignoreHide"/> as <see cref="KeepOnRemote(int, RemotePc, Node3D, string, int, bool)"/>.</summary>
    void InsertOnRemote(Remote r, string fx, int skillId, bool ignoreHide) => InsertOnRemote(r.ObjectId, r.Pc, r.Visual, fx, skillId, ignoreHide);

    void InsertOnRemote(int ownerId, RemotePc owner, Node3D actor, string fx, int skillId, bool ignoreHide)
    {
        bool far = OutOfSight(owner);
        var og = OpacityGroupOf(ownerId, Ms2.Audio.SoundMusicEffectState.CasterOtherPc, IsSupportSkill(skillId));
        if (!far) ReleaseKeptEffect(SpawnKeptEffect(fx, actor, Ms2.Audio.SoundMusicEffectState.CasterOtherPc,
            ownerHidden: !ignoreHide && OptimalHidden(ownerId), opacityGroup: og));
        if (FxTrace) GD.Print($"fx: remote insert {fx}{(far ? " (out of sight)" : "")} at {Time.GetTicksMsec()}, {RegionFx?.PartsOutOfView ?? 0} part(s) out of view so far");
    }

    /// <summary>An npc's skill state's effects: the record's kept ids, the motion's effect files and the skill's
    /// notKeepEffect.</summary>
    sealed class NpcSkillEffects
    {
        public readonly SkillTagEffects.Handles Ids = new();
        public SkillTagEffects.MotionEffects Fx;
        /// <summary>The motion's tag effects (m_mapTagEffects), null for none.</summary>
        public IReadOnlyDictionary<string, string> Tags;
        public bool NotKeepEffect;
        public Node3D Root;
        public int Kind;
        public bool Danger;
        public bool Support;
        public Ms2.Formats.Options.EffectOpacityGroup OpacityGroup;
        /// <summary>StateSkill m_nEffectId: the NPC_SuperArmor effect kept on the npc for the record, 0 for none.</summary>
        public int SuperArmor;
    }
    readonly Dictionary<int, NpcSkillEffects> npcSkillEffects = new();
    Action<int> stopKept, releaseKept;
    Action<string> insertNpcEffect;
    Func<string, int> keepNpcEffect;
    Node3D insertNpcRoot;
    int insertNpcOwner;
    int insertNpcKind;
    bool insertNpcDanger;
    bool insertNpcSupport;
    Ms2.Formats.Options.EffectOpacityGroup insertNpcOpacityGroup;

    /// <summary>
    /// An npc's new record entered StateSkill (<see cref="NpcLayer.BeginCast"/>): the running record's state is left first
    /// (<see cref="EndNpcSkill"/>, the next state 0x10), then AnimActivated (stateskill.cpp:750-761) keeps the motion
    /// effect on the npc once the sequence plays (<paramref name="activated"/>: the body has it). Object kind
    /// <paramref name="kind"/>: 5, or 6 for a boss (CNpc::vfunc_58); a pet's 2 or 4 (CPet::vfunc_58).
    /// The entry's record is the one its magics join (<see cref="Ms2.Ui.Hud.RemoteTagMagics.SkillEntered"/>). The played
    /// sequence's keys, as the body throws them at the cast's speed (<see cref="Ms2.Ui.Skills.NpcCastLoop.IKeys"/>), fire the
    /// motion's attacks at their points (FireAttacksAtPoint) and play its tag effects <paramref name="tags"/> and its loop and
    /// loop keep effects on the npc; a sequence the body lacks throws no key, so its attacks wait for the state's exit as in
    /// the client.
    /// <paramref name="superArmor"/>: the state's entry (vfunc_4, stateskill.cpp:489-490) of a non-boss npc
    /// (CNpcData::IsBoss) whose record has a super armor (CSkillRecord::GetSuperArmor, <see cref="NpcCastSuperArmor"/>)
    /// keeps the common resource's NPC_SuperArmor effect on it (PlaySuperArmorEffect @0x1417f4d20, :1669-1677: kind 0, at the
    /// actor, no sight test) until the state is left (<see cref="EndNpcSkill"/>).
    /// </summary>
    void NpcSkillEntered(int id, Node3D root, int kind, bool danger, bool support, Ms2.Formats.Options.EffectOpacityGroup opacityGroup, bool notKeepEffect, SkillTagEffects.MotionEffects fx,
        IReadOnlyDictionary<string, string> tags, bool activated, bool superArmor = false)
    {
        if (npcSkillEffects.TryGetValue(id, out var e)) EndNpcSkill(id, e, 0x10);
        else npcSkillEffects[id] = e = new NpcSkillEffects();
        npcMagics.SkillEntered(id);
        e.Fx = fx; e.Tags = tags; e.NotKeepEffect = notKeepEffect; e.Root = root; e.Kind = kind; e.Danger = danger; e.Support = support; e.OpacityGroup = opacityGroup;
        if (activated && !string.IsNullOrEmpty(fx.Motion))
        {
            e.Ids.Motion = SpawnKeptEffect(fx.Motion, root, kind, danger: danger, opacityGroup: opacityGroup);
            RegionFx?.TagOpacityOwner(e.Ids.Motion, id, kind, support);
        }
        if (superArmor && (npcSuperArmorFx ??= Ms2.Ui.GameTables.Shared(packs, Ms2Godot.GameOptions.StringLanguage).CommonResource("NPC_SuperArmor") ?? "") is { Length: > 0 } armorFx)
            e.SuperArmor = SpawnKeptEffect(armorFx, root, Ms2.Audio.SoundMusicEffectState.CasterSystem);
    }

    /// <summary>CSkillRecord::GetSuperArmor (skillrecord.cpp:410-415) of an npc's cast of <paramref name="skillId"/>: the skill
    /// row's stateAttr armor when it counts in the field (map type 9 or not), else 0; 0 for an unknown skill.</summary>
    uint NpcCastSuperArmor(int skillId) => SkillRows.GetSkillData((uint)skillId)?.CastSuperArmor(HitMapType() == 9) ?? 0;

    string npcSuperArmorFx;   // CommonResource m_strNpcSuperArmor, read on the first armored cast ("" for none)

    /// <summary>
    /// StateSkill::vfunc_5 (stateskill.cpp:515-567) for an npc leaving the state for <paramref name="next"/>: the motion
    /// effect stops at once when the npc is dead, its buffs stun it (AdditionalCliList::IsStunned, :517, the npc list's
    /// latch, <see cref="TickNpcBuffs"/>), the next state is StateHit (0xd) or the skill keeps no effect
    /// (<see cref="SkillTagEffects.ExitStops"/>), else it is released; then the end effect is inserted on the npc
    /// (<see cref="SkillTagEffects.Handles.End"/>); then StopSuperArmorEffect (@0x1417f4dc0, :566) stops the NPC_SuperArmor
    /// effect at once.
    /// </summary>
    void EndNpcSkill(int id, NpcSkillEffects e, byte next)
    {
        // RemoveCasterModels of the record's cast and the waiting models' ticks (:524-532)
        npcMagics.SkillExited(id, (int)Time.GetTicksMsec());
        NpcEffectDelegates();
        releaseKept ??= ReleaseStateEffect;
        bool gone = e.Root == null || !GodotObject.IsInstanceValid(e.Root);
        insertNpcRoot = gone ? null : e.Root; insertNpcOwner = id; insertNpcKind = e.Kind; insertNpcDanger = e.Danger; insertNpcSupport = e.Support; insertNpcOpacityGroup = e.OpacityGroup;
        e.Ids.End(gone || SkillTagEffects.ExitStops(npcs.IsDead(id), npcBuffs.TryGetValue(id, out var l) && l.IsStunned, next,
            e.NotKeepEffect), stopKept, releaseKept,
            gone ? null : e.Fx.End, insertNpcEffect);
        insertNpcRoot = null;
        if (e.SuperArmor != 0) { StopKeptEffect(e.SuperArmor); e.SuperArmor = 0; }
    }

    // TextKeyEvent's effects for an npc's cast sequence's keys (NpcLayer's NpcCastLoop walks them): each plays at the npc's
    // root at its object kind (5, a boss 6) with no sight test (FUN_1417f4bc0 tests object kind 3 only), kept by the
    // state's record (m_map138, m_n88, the loop keep slot) for the state's exit (EndNpcSkill). A key of an npc whose state
    // record is gone plays nothing.
    void Ms2.Ui.Skills.NpcCastLoop.IKeys.TagEffect(int owner, string key)
    {
        if (!NpcKeyEffects(owner, out var e) || e.Tags == null || !e.Tags.TryGetValue(key, out var fx)) return;
        int h = SpawnKeptEffect(fx, e.Root, e.Kind, danger: e.Danger, opacityGroup: e.OpacityGroup);
        RegionFx?.TagOpacityOwner(h, owner, e.Kind, e.Support);
        e.Ids.Set(key, h);
        if (FxTrace) GD.Print($"fx: npc {owner} tag {key} {fx} at {Time.GetTicksMsec()}");
    }

    void Ms2.Ui.Skills.NpcCastLoop.IKeys.LoopEffect(int owner, bool start)
    {
        if (!NpcKeyEffects(owner, out var e)) return;
        BindNpcEffects(owner, e);
        if (start) e.Ids.LoopStart(e.Fx.Loop, keepNpcEffect, stopKept);   // :846-859
        else e.Ids.LoopEnd(stopKept);   // :867-873
        insertNpcRoot = null;
        if (FxTrace) GD.Print($"fx: npc {owner} loop effect {(start ? "start " + e.Fx.Loop : "end")} at {Time.GetTicksMsec()}");
    }

    void Ms2.Ui.Skills.NpcCastLoop.IKeys.LoopKeep(int owner, int key)
    {
        if (!NpcKeyEffects(owner, out var e)) return;
        BindNpcEffects(owner, e);
        if (key == 1) e.Ids.StartLoopKeep(e.Fx.LoopKeep, keepNpcEffect);   // StartLoopEffect
        else e.Ids.EndLoopKeep(e.Fx.LoopEnd, stopKept, insertNpcEffect);   // StopLoopEffect, PlayLoopEndEffect
        insertNpcRoot = null;
        if (FxTrace) GD.Print($"fx: npc {owner} loop keep {(key == 1 ? "start " + e.Fx.LoopKeep : "end " + e.Fx.LoopEnd)} at {Time.GetTicksMsec()}");
    }

    // FireAttacksAtPoint's FireCurrentAttack (stateskill.cpp:2255-2266) of the state's record at the frame's time
    // (RemoteTagMagics.AttackFired, FUN_1417ecce0 for an owner other than MyPC); none once the state's record is gone
    void Ms2.Ui.Skills.NpcCastLoop.IKeys.Attack(int owner, int attack)
    {
        if (!npcSkillEffects.ContainsKey(owner)) return;
        ulong now = Time.GetTicksMsec();
        npcMagics.AttackFired(owner, attack, (int)now);
        if (FxTrace) GD.Print($"fx: npc {owner} attack {attack} at {now}");
    }

    bool NpcKeyEffects(int owner, out NpcSkillEffects e) =>
        npcSkillEffects.TryGetValue(owner, out e) && e.Root != null && GodotObject.IsInstanceValid(e.Root);

    // the npc a key's effects play on, with the cached delegates (no allocation per key)
    void BindNpcEffects(int owner, NpcSkillEffects e)
    {
        NpcEffectDelegates();
        insertNpcRoot = e.Root; insertNpcOwner = owner; insertNpcKind = e.Kind; insertNpcDanger = e.Danger; insertNpcSupport = e.Support; insertNpcOpacityGroup = e.OpacityGroup;
    }

    // the npc state's effect delegates, made once: they play on insertNpcRoot at insertNpcKind, set by the caller
    void NpcEffectDelegates()
    {
        stopKept ??= StopKeptEffect;
        keepNpcEffect ??= fx => { int h = SpawnKeptEffect(fx, insertNpcRoot, insertNpcKind, danger: insertNpcDanger, opacityGroup: insertNpcOpacityGroup); RegionFx?.TagOpacityOwner(h, insertNpcOwner, insertNpcKind, insertNpcSupport); return h; };
        insertNpcEffect ??= fx => ReleaseKeptEffect(SpawnKeptEffect(fx, insertNpcRoot, insertNpcKind, danger: insertNpcDanger, opacityGroup: insertNpcOpacityGroup));
    }

    /// <summary>Each frame: an npc whose skill state was left (another state, or the npc gone) ends the state's effects
    /// (<see cref="EndNpcSkill"/>). No allocation.</summary>
    void TickNpcSkillEffects()
    {
        if (npcSkillEffects.Count == 0) return;
        foreach (var (id, e) in npcSkillEffects)
        {
            byte state = npcs.StateOf(id);
            if (state == 0x10) continue;
            EndNpcSkill(id, e, state);
            npcSkillEffects.Remove(id);
        }
    }

    /// <summary>
    /// The body's &lt;sequence&gt;.kf as an animation (the replay's SkillAnim), cached per gender and name and added
    /// once, under its own name, to the body's library that every PC of the gender shares.
    /// </summary>
    internal (Godot.Animation an, string name) SkillAnim(byte gender, string seq)
    {
        if (skillAnims.TryGetValue((gender, seq), out var sk)) return sk;
        sk = default;
        string low = seq.ToLowerInvariant(), entry = $"{BodyDir(gender)}/{low}.kf";
        try
        {
            bool have = bodies.TryGetValue(gender, out var body);
            if (have && body.anims?.TakePrefetched(low, out var ready) == true)
            {
                // read, parsed and sampled on a worker at the spawn (PrefetchCasts): the clip is made from its tracks
                var an = ClipCache.Build(ready, body.md);
                string name = "cast_" + low;
                if (!body.lib.HasAnimation(name)) body.lib.AddAnimation(name, an);
                if (!body.anims.Kf.ContainsKey(name)) body.anims.AddSortedKeys(name, ready.Kf);
                sk = (an, name);
            }
            else if (have && packs.Exists(ModelBuilder.ModelArchive, entry))
            {
                var kf = builder.LoadKf(entry, seq);
                var an = ClipCache.Build(kf, body.md);   // by its kf's cycle; a looping one ends at its next pass (RemotePc)
                string name = "cast_" + low;
                if (!body.lib.HasAnimation(name)) body.lib.AddAnimation(name, an);
                if (body.anims != null && !body.anims.Kf.ContainsKey(name)) body.anims.AddSequenceKeys(name, low, kf);
                sk = (an, name);
            }
        }
        catch (Exception ex) { GD.PushWarning($"skill kf {entry}: {ex.Message}"); }
        return skillAnims[(gender, seq)] = sk;
    }
}
