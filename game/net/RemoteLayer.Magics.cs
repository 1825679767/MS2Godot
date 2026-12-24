using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;

namespace Ms2Godot.Net;

// The other players' magics (SkillDamage mode 0, RemoteTagMagics): made from the packet, started by the owner's skill state,
// ticked once per frame over the field's objects, their end effects played in the field.
public sealed partial class RemoteLayer
{
    readonly RemoteTagMagics remoteMagics = new() { Guides = new SkillMagicGuides() };
    /// <summary>The field's skill magic guides (CSkillMagicControlGuide, WorldService's ref objects): the field's, so a new
    /// field starts with none. Every player's magic control magics follow them.</summary>
    public SkillMagicGuides MagicGuides => remoteMagics.Guides;
    readonly List<HitCandidate> magicObjects = new();
    readonly List<MagicEndEffect> magicEndEffects = new();
    // CMagic::FUN_141464d00's RayCastFromPoint mask (magicdata.cpp:1786): groups 0 and 9
    readonly RayQuery remoteMagicRay = RayQuery.CastRay(0x201);
    MagicRayCast remoteMagicRayCast;
    // STILL-OPEN: the client's CRT rand (FUN_14109a9e0); Random.Shared gives the same range (0..32767) from another generator
    static readonly Func<int> magicRand = () => Random.Shared.Next(0x8000);

    /// <summary>CReactorDataTable::GetReactorData and the sub's random animation (ReactorData::GetCreateAnimation /
    /// GetReactAnimation, reactordata.cpp:223-238) for another PC's StateReact: null for an unknown reactor.</summary>
    string ReactorAnimation(int reactorId, int sub)
    {
        var data = LiveSession.Instance?.Reactors?.DataOf(reactorId);
        if (data == null) return null;
        var list = sub == Ms2.Ui.ReactState.KindCreate ? data.CreateAnimations : sub == Ms2.Ui.ReactState.KindReact ? data.ReactAnimations : null;
        return list != null && list.Count > 0 ? list[Random.Shared.Next(list.Count)] : "";
    }
    /// <summary>CInteractObjectData::Get(row) for another PC's StateInteraction (stateinteractdata.cpp:256-319): 0x8a a random
    /// ReactAnis name (FUN_1417d25e0), 0x8b SuccessAni, 0x8c FailAni; null for an unknown row.</summary>
    string InteractAnimation(int row, int sub)
    {
        var data = Ms2.Formats.World.InteractObjectTable.Shared(packs).Get(row);
        if (data == null) return null;
        return sub switch
        {
            0x8a => data.ReactAnis is { Length: > 0 } a ? a[Random.Shared.Next(a.Length)] ?? "" : "",
            0x8b => data.SuccessAni ?? "",
            0x8c => data.FailAni ?? "",
            _ => "",
        };
    }
    static readonly StringName PlayerGroup = Player.Group;
    Player magicPlayer;
    System.Numerics.Vector3? magicPlayerPos;   // client space, FillMagicObjects; null without a local player
    /// <summary>The field's sight range (LiveSession.FieldProperties, field property 6), null without one.</summary>
    public Func<float?> SightRange;
    // after FillMagicObjects: IsOutsideSightRange's range and local player (worldservice_1.cpp:7956)
    FieldSight MagicSight() => new(SightRange?.Invoke(), magicPlayerPos);
    public int MagicsMade;
    // the scene effect takes its magic owner's object kind (CMagic, magicdata.cpp:927-931; MyPC 1, PCBase 3)
    readonly MagicSceneEffects remoteSceneEffects = new(Ms2.Audio.SoundMusicEffectState.CasterOtherPc),
        ownSceneEffects = new(Ms2.Audio.SoundMusicEffectState.CasterMyPc);
    readonly MagicTargetKeepEffects remoteTargetKeepEffects = new(Ms2.Audio.SoundMusicEffectState.CasterOtherPc),
        ownTargetKeepEffects = new(Ms2.Audio.SoundMusicEffectState.CasterMyPc);
    /// <summary>The target keep effects shown now (own, other players'; for the checks).</summary>
    public (int Own, int Remote) TargetKeepEffectsShown => (ownTargetKeepEffects.Count, remoteTargetKeepEffects.Count);

    /// <summary>
    /// The bare scene nodes the magics' effects hang on: CMagic's m_spScene, a NiNode of its own, is the effect request's node
    /// (CMagic::FUN_14145e960 @0x14145e960, magicdata.cpp:914-935; the path segments' requests the same), so an attachToNode
    /// part ("Scene Root", or a node it does not have) hangs on that node itself (CNifEffect::AttachToModelNode @0x14154bdd0,
    /// nifeffectparam.cpp:1079-1113) and flies with the magic. Marked <see cref="EffectAttach.PlainNodeMeta"/>; a holder
    /// whose magic went is kept (up to <see cref="Keep"/>) and taken again from the next frame on, once the effect parts
    /// freed with it are gone, so a cast's magics make no node in a busy fight.
    /// </summary>
    sealed class MagicHolders
    {
        const int Keep = 32;
        readonly Queue<(Node3D Node, ulong Frame)> free = new();

        /// <summary>A holder under <paramref name="fx"/> posed at <paramref name="pose"/> (world).</summary>
        public Node3D Take(World.RegionSkills fx, in Transform3D pose)
        {
            Node3D node = null;
            ulong frame = Engine.GetProcessFrames();
            while (free.Count > 0 && free.Peek().Frame < frame)
            {
                var n = free.Dequeue().Node;
                if (!GodotObject.IsInstanceValid(n) || n.IsQueuedForDeletion()) continue;
                // a holder of a field that went, or one still carrying a part its effect's handle did not hold, goes
                // a holder hidden by its last magic's cull (MagicSceneEffect.Hidden) is shown again
                if (n.GetParent() == fx && n.GetChildCount() == 0) { node = n; node.Visible = true; break; }
                n.QueueFree();
            }
            if (node == null)
            {
                node = new Node3D();
                node.SetMeta(EffectAttach.PlainNodeMeta, true);
                fx.AddChild(node);
            }
            node.GlobalTransform = pose;
            return node;
        }

        /// <summary>Gives back a holder whose effect was stopped (null and freed ones are skipped).</summary>
        public void Give(Node3D node)
        {
            if (node == null || !GodotObject.IsInstanceValid(node) || node.IsQueuedForDeletion()) return;
            if (free.Count < Keep) free.Enqueue((node, Engine.GetProcessFrames()));
            else node.QueueFree();
        }

        /// <summary>Frees the holders given back: their layer goes and the effect service stays.</summary>
        public void Free()
        {
            foreach (var (node, _) in free)
                if (GodotObject.IsInstanceValid(node)) node.QueueFree();
            free.Clear();
        }
    }

    /// <summary>
    /// The magics' scene effects in the field (CMagic m_nEffectId, <see cref="MagicSceneEffect"/>): a holder node per magic
    /// posed at its scene each frame, the effect kept on it by the effect service (FUN_1411a49c0 with the magic scene as the
    /// request's node: <see cref="World.RegionSkills.SpawnOn"/>), stopped with the node once the magic is gone (FUN_1411a6060).
    /// A spawn that failed is not tried again. 0 B per frame past the lists' growth.
    /// The scene's app-culled flag (<see cref="MagicSceneEffect.Hidden"/>, CMagic::UpdateCulling) hides the holder and so the
    /// effect's parts under it (FUN_1411a68f0, the effects' vfunc_10); the node is set only when the flag changes.
    /// </summary>
    sealed class MagicSceneEffects(int casterKind, bool danger = false)
    {
        public readonly List<MagicSceneEffect> Now = new();
        readonly List<(int Key, Node3D Node, int Handle, bool Hidden)> shown = new();
        readonly MagicHolders holders = new();
        public int Count => shown.Count;

        public void Sync(World.RegionSkills fx, RemoteLayer layer = null)
        {
            for (int i = shown.Count - 1; i >= 0; i--)
            {
                if (IndexOf(Now, shown[i].Key) >= 0) continue;
                var (_, node, h, _) = shown[i];
                if (h != 0 && fx != null) fx.FadeOut(h, 0);
                holders.Give(node);
                shown.RemoveAt(i);
            }
            foreach (var e in Now)
            {
                var pose = new Transform3D(ClientBasis(e.AxisX, e.AxisY, e.AxisZ), new Vector3(e.At.X, e.At.Z, -e.At.Y));
                int k = -1;
                for (int i = 0; i < shown.Count; i++) if (shown[i].Key == e.Key) { k = i; break; }
                if (k >= 0)
                {
                    var n = shown[k].Node;
                    if (n != null && GodotObject.IsInstanceValid(n))
                    {
                        n.GlobalTransform = pose;
                        if (shown[k].Hidden != e.Hidden) { n.Visible = !e.Hidden; shown[k] = shown[k] with { Hidden = e.Hidden }; }
                    }
                    continue;
                }
                if (fx == null) continue;
                var node = holders.Take(fx, pose);
                bool support = layer != null && layer.IsSupportSkill(e.SkillId);
                var og = layer != null ? layer.OpacityGroupOf(e.OwnerId, casterKind, support) : Ms2.Formats.Options.EffectOpacityGroup.Full;
                int h = fx.SpawnOn(e.File, node, casterKind, danger: danger, opacityGroup: og);
                if (h == 0) { holders.Give(node); node = null; }
                else
                {
                    fx.TagOpacityOwner(h, e.OwnerId, casterKind, support);
                    if (e.Hidden) node.Visible = false;
                }
                shown.Add((e.Key, node, h, node != null && e.Hidden));
            }
            Now.Clear();
        }

        /// <summary>All of them stopped, their holders gone.</summary>
        public void End(World.RegionSkills fx)
        {
            Now.Clear();
            Sync(fx);
            holders.Free();
        }

        static int IndexOf(List<MagicSceneEffect> list, int key)
        {
            for (int i = 0; i < list.Count; i++) if (list[i].Key == key) return i;
            return -1;
        }
    }

    /// <summary>
    /// The magics' target keep effects (CMagic m_nEffectId2, <see cref="MagicTargetKeepEffect"/>): played on the target's node
    /// by the effect service (FUN_1411a49c0 with the target as the request's actor: <see cref="World.RegionSkills.SpawnOn"/>)
    /// the first frame the magic has one, stopped once the magic is gone (FUN_1411a6060, magicdata.cpp:409). A target not here
    /// then gets none and is not tried again (FUN_141464b40 runs once, at CMagic::Init). 0 B per frame past the list's growth.
    /// </summary>
    sealed class MagicTargetKeepEffects(int casterKind, bool danger = false)
    {
        public readonly List<MagicTargetKeepEffect> Now = new();
        readonly List<(int Key, int Handle)> shown = new();
        public int Count => shown.Count;

        public void Sync(World.RegionSkills fx, RemoteLayer layer)
        {
            for (int i = shown.Count - 1; i >= 0; i--)
            {
                bool still = false;
                foreach (var e in Now) if (e.Key == shown[i].Key) { still = true; break; }
                if (still) continue;
                if (shown[i].Handle != 0 && fx != null) fx.FadeOut(shown[i].Handle, 0);
                shown.RemoveAt(i);
            }
            foreach (var e in Now)
            {
                bool known = false;
                foreach (var (key, _) in shown) if (key == e.Key) { known = true; break; }
                if (known || fx == null) continue;
                bool support = layer.IsSupportSkill(e.SkillId);
                var og = layer.OpacityGroupOf(e.OwnerId, casterKind, support);
                int h = fx.SpawnOn(e.File, layer.NodeOf(e.TargetId), casterKind, danger: danger, opacityGroup: og);
                fx.TagOpacityOwner(h, e.OwnerId, casterKind, support);
                shown.Add((e.Key, h));
            }
            Now.Clear();
        }

        /// <summary>All of them stopped.</summary>
        public void End(World.RegionSkills fx)
        {
            Now.Clear();
            Sync(fx, null);
        }
    }

    /// <summary>
    /// The magics' path segment effects in the field (CMagic m_slots, <see cref="MagicRaySegment"/>): per slot a holder node
    /// posed at the magic's scene each frame (the request's node) and the slot's point list
    /// (<see cref="LightningPoints"/>, the request's m_pIds) written each frame, the effect kept on it by the effect service
    /// (FUN_1411a49c0, <see cref="World.RegionSkills.SpawnOn"/> with the points), stopped with the node once the slot stops
    /// (FUN_1411a6060). A spawn that failed is not tried again while the slot plays. 0 B per frame past the lists' growth.
    /// </summary>
    sealed class MagicRayEffects(int casterKind, bool danger = false)
    {
        public readonly List<MagicRaySegment> Now = new();
        readonly List<(long Key, Node3D Node, int Handle, LightningPoints Points)> shown = new();
        readonly MagicHolders holders = new();
        public int Count => shown.Count;
        /// <summary>The segments spawned so far (for the checks).</summary>
        public int Spawned;

        static long KeyOf(in MagicRaySegment e) => ((long)e.Key << 5) | (uint)e.Slot;

        public void Sync(World.RegionSkills fx, RemoteLayer layer = null)
        {
            for (int i = shown.Count - 1; i >= 0; i--)
            {
                if (IndexOf(Now, shown[i].Key) >= 0) continue;
                var (_, node, h, _) = shown[i];
                if (h != 0 && fx != null) fx.FadeOut(h, 0);
                holders.Give(node);
                shown.RemoveAt(i);
            }
            foreach (var e in Now)
            {
                var pose = new Transform3D(ClientBasis(e.AxisX, e.AxisY, e.AxisZ), new Vector3(e.At.X, e.At.Z, -e.At.Y));
                long key = KeyOf(e);
                int k = -1;
                for (int i = 0; i < shown.Count; i++) if (shown[i].Key == key) { k = i; break; }
                if (k >= 0)
                {
                    var (_, n, _, pts) = shown[k];
                    if (n != null && GodotObject.IsInstanceValid(n)) n.GlobalTransform = pose;
                    pts.From = e.From;
                    pts.To = e.To;
                    continue;
                }
                if (fx == null) continue;
                var points = new LightningPoints { From = e.From, To = e.To };
                var node = holders.Take(fx, pose);
                bool support = layer != null && layer.IsSupportSkill(e.SkillId);
                var og = layer != null ? layer.OpacityGroupOf(e.OwnerId, casterKind, support) : Ms2.Formats.Options.EffectOpacityGroup.Full;
                int h = fx.SpawnOn(e.File, node, casterKind, points: points, danger: danger, opacityGroup: og);
                if (h == 0) { holders.Give(node); node = null; }
                else
                {
                    fx.TagOpacityOwner(h, e.OwnerId, casterKind, support);
                    Spawned++;
                    if (LiveSession.LiveCheck) GD.Print($"live: ray {e.File} slot {e.Slot} kind {casterKind} from {e.From} to {e.To}");
                }
                shown.Add((key, node, h, points));
            }
            Now.Clear();
        }

        /// <summary>All of them stopped, their holders gone.</summary>
        public void End(World.RegionSkills fx)
        {
            Now.Clear();
            Sync(fx);
            holders.Free();
        }

        static int IndexOf(List<MagicRaySegment> list, long key)
        {
            for (int i = 0; i < list.Count; i++) if (KeyOf(list[i]) == key) return i;
            return -1;
        }
    }

    readonly MagicRayEffects remoteRayEffects = new(Ms2.Audio.SoundMusicEffectState.CasterOtherPc),
        ownRayEffects = new(Ms2.Audio.SoundMusicEffectState.CasterMyPc);
    /// <summary>The path segment effects spawned for the own and the other players' magics (for the checks).</summary>
    public int OwnRaysSpawned => ownRayEffects.Spawned;
    public int RemoteRaysSpawned => remoteRayEffects.Spawned;
    /// <summary>The path segment effects shown now (own, other players').</summary>
    public (int Own, int Remote) RaysShown => (ownRayEffects.Count, remoteRayEffects.Count);

    /// <summary>The own player's magics' scene effects and path segment effects this frame (<see cref="MagicSceneEffects"/>,
    /// <see cref="MagicRayEffects"/>), after their tick.</summary>
    public void SyncOwnSceneEffects(OwnTagMagics own)
    {
        own.SceneEffects(ownSceneEffects.Now);
        if (ownSceneEffects.Now.Count != 0 || ownSceneEffects.Count != 0) ownSceneEffects.Sync(RegionFx);
        own.TargetKeepEffects(ownTargetKeepEffects.Now);
        if (ownTargetKeepEffects.Now.Count != 0 || ownTargetKeepEffects.Count != 0) ownTargetKeepEffects.Sync(RegionFx, this);
        own.RaySegments(ownRayEffects.Now);
        if (ownRayEffects.Now.Count != 0 || ownRayEffects.Count != 0) ownRayEffects.Sync(RegionFx);
    }

    /// <summary>The effects of the magics in flight, of every owner (<see cref="IKeepsFieldEffects"/>).</summary>
    public void EndFieldEffects()
    {
        var fx = RegionFx;
        ownSceneEffects.End(fx);
        remoteSceneEffects.End(fx);
        ownTargetKeepEffects.End(fx);
        remoteTargetKeepEffects.End(fx);
        ownRayEffects.End(fx);
        remoteRayEffects.End(fx);
        foreach (var rays in linkRayEffects.Values) rays.End(fx);
        foreach (var (scene, rays) in npcMagicEffects.Values) { scene.End(fx); rays.End(fx); }
        foreach (var keep in npcTargetKeepEffects.Values) keep.End(fx);
    }

    HitEffectThrottle hitEffects = new();
    readonly List<DamageHitEffect> damageHitEffects = new();
    DamageHitFind findHitObject;
    DamageHitTrace traceHitObject;

    /// <summary>GameObject::vfunc_38 on the object's drawn model (<see cref="ActorPick.Trace"/>): a shown player's or an
    /// npc's node; the local player's body model of the one <see cref="FillMagicObjects"/> placed it by (its mount's
    /// model hangs under the player node too, and is another object: Ridee::AttachSeatNodes, ridee.cpp:640-665).</summary>
    System.Numerics.Vector3 TraceHitObject(int id, System.Numerics.Vector3 dir, System.Numerics.Vector3 pos, float range) =>
        ActorPick.Trace(id == Tracker.SelfObjectId ? magicPlayer?.Visual : NodeOf(id), dir, pos, range);
    DamageHitAnchors hitAnchors;   // NpcLayer.CollisionAnchors, made once
    readonly List<System.Numerics.Vector3> anchorScratch = new();
    public int DamageHitEffectsPlayed;

    /// <summary>The objects' hit effect throttle, shared with the own magics (<see cref="LiveSession.HitEffects"/>).</summary>
    public HitEffectThrottle HitEffects
    {
        get => hitEffects;
        set { hitEffects = value; remoteMagics.HitEffects = value; npcMagics.HitEffects = value; }
    }

    /// <summary>CContentShutdown 0x73 for the remote and npc magics' bounce-off effect (<see cref="OwnTagMagics.BounceEffectShutdown"/>).</summary>
    public Func<bool> BounceEffectShutdown
    {
        get => remoteMagics.BounceEffectShutdown;
        set { remoteMagics.BounceEffectShutdown = value; npcMagics.BounceEffectShutdown = value; }
    }

    /// <summary>The remote's skill state drives its magics' cast records: the entry takes the current record, each fired attack
    /// sets its tick (FUN_1417ecce0 for an owner other than MyPC), the exit cancels and starts the rest.</summary>
    void HookMagics(Remote r)
    {
        var st = r.Pc.States;
        HookSkillState(r, st, r.Pc, r.Visual);
        // PlayEventVoice for the other PC: its gender and job group, not the local player (the table's rows for it)
        st.EventSound = key => FieldAudio.Instance?.PlayEventVoice(Ms2.Audio.EventSoundTable.TextKeyType(key), r.Gender,
            r.Pc.JobGroup, false, Ms2.Audio.SoundMusicEffectState.CasterOtherPc, r.Visual.GlobalPosition, npcs.Viewer?.Invoke(), r.Buffs?.SoundPitch ?? 0);   // GetObjectKind 3 (effectservice.cpp:1381)
        // StateSwim's and StateIdle's kept swim effects, for any PC (FUN_1417b8370): PC::GetSwimEffectName of that PC (its
        // swim gem, else its gender's tube) at it (SetActor), with no sight test (stateswim.cpp:330-334, stateidle.cpp:690-694)
        st.SwimTubes.Start = a => SpawnSwimEffect(r, a);
        st.SwimTubes.Stop = StopKeptEffect;
        st.SwimTubes.Scope = () => KeptEffectScope;
    }

    /// <summary>
    /// The ridee's skill state, which a riding PC's casts enter (<see cref="RemotePcStates.CastOwner"/>): the record and its
    /// magics are the rider's (Ridee::vfunc_103 and the record's vfunc_104 / 102 / 105 forward to the rider, ridee.cpp:1000-1006,
    /// 827-868), the effects' actor is the mount (SetActor(m_pOwner)) with its rider's object kind (Ridee::vfunc_58,
    /// ridee.cpp:539-545), and no event voice plays (TextKeyEvent's DynamicCast&lt;PC&gt; of the mount is null,
    /// stateskill.cpp:834-836).
    /// </summary>
    void HookRideeSkill(Remote r, RemotePc ridee)
    {
        HookSkillState(r, ridee.States, ridee, ridee.Visual);
        ridee.States.StateEffectScope = () => KeptEffectScope;   // the layer its cast's effects are kept in (FreeStateEffects)
    }

    string dashEffect;   // GetCommonResource()->m_strDashEffect, read once
    string talkSuccessEffect, talkFailEffect;   // GetCommonResource() +0x290 / +0x298, read once

    /// <summary>A skill state's hooks for a cast record of the PC <paramref name="r"/>: its magics (by the PC's id), the cast's
    /// effects on <paramref name="actor"/>, the node of the state's owner <paramref name="owner"/>.</summary>
    void HookSkillState(Remote r, Ms2.Net.Replay.RemotePcStates st, RemotePc owner, Node3D actor)
    {
        int id = r.ObjectId;
        if (remoteMagics.NodePosition == null) remoteMagics.NodePosition = RemoteNodePosition;
        st.SkillEntered = () => remoteMagics.SkillEntered(id);
        st.SkillExited = () => remoteMagics.SkillExited(id, (int)Time.GetTicksMsec());
        st.CastControlled = () => Gms2Data && MagicGuides.Current(r.CharacterId) is { } g && g.Magic?.SkillId == st.SkillId;
        st.AttackFired = a => remoteMagics.AttackFired(id, a, (int)Time.GetTicksMsec());
        // the cast's tag effects kept on the caster (an actor target, SetActor) and ended with its skill state
        // (object kind 3, PCBase::vfunc_58), each past the sight test (FUN_1417f4bc0); its other effects too
        st.TagEffect = (_, fx) => KeepOnRemote(id, owner, actor, fx, st.Cur == Ms2.Net.Replay.RemotePcStates.StateSkill ? st.SkillId : 0, st.EffectIgnoresHide);
        st.KeepEffect = fx => KeepOnRemote(id, owner, actor, fx, st.Cur == Ms2.Net.Replay.RemotePcStates.StateSkill ? st.SkillId : 0, st.EffectIgnoresHide);
        st.InsertEffect = fx => InsertOnRemote(id, owner, actor, fx, st.Cur == Ms2.Net.Replay.RemotePcStates.StateSkill ? st.SkillId : 0, st.EffectIgnoresHide);
        // StateTalk's and StateTransform's effects kept on the state's owner (SetActor) with no sight test: object kind 0 or
        // the owner's
        st.ActorEffect = (fx, kind) => SpawnKeptEffect(fx, actor, kind == 0 ? Ms2.Audio.SoundMusicEffectState.CasterSystem : Ms2.Audio.SoundMusicEffectState.CasterOtherPc);
        st.SetEmotion = e => SetEmotion(r, e);   // StateWaitingSelect's poses
        st.PvpTeam = () => r.Pvp.Team;   // StatePvPWinLose's MODEPVP entry
        st.ReactorAnimation = ReactorAnimation;   // StateReact's animation
        // StateWeddingEmotion's row: WeddingEmotionTable::FindByCode, read at the state's enter only
        st.WeddingEmotionNames = code => Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage).WeddingEmotions?.FindByCode(unchecked((uint)code));
        // StateTriggerFollowNpc's npc (FindNpcById) and the sequence of its key on the rider's body (a ridee's GetRider)
        st.FollowNpcPose = npcs.FollowPoseOf;
        st.FollowSequenceName = key => r.Pc?.Anims?.SequenceName(key);
        // StateNurturing's sequence and the nearest nurturing cube's pet (m_spTarget, kept on the PC until the state ends)
        st.NurturingAnimation = Ms2.Ui.NurturingState.ActionAnimation;
        st.NurturingEntered = (sub, pos) => owner.NurturingTarget = LiveSession.Instance?.RemoteNurturingEntered(pos, sub);
        st.NurturingExited = () =>
        {
            LiveSession.RemoteNurturingExited(owner.NurturingTarget);
            owner.NurturingTarget = null;
        };
        // StateTaxiCall's phases (the own call's state with no bar, voice or request), by the player's level at the enter
        st.TaxiCallEntered = () => owner.TaxiCall = LiveSession.Instance?.RemoteTaxiCall(st, owner, r.Level);
        st.TaxiCallFrame = dt =>
        {
            var call = owner.TaxiCall;
            if (call == null) return;
            call.Tick(dt);
            if (call.Finished && owner.TaxiCall == call) owner.TaxiCall = null;
        };
        st.TaxiCallLeft = () =>
        {
            var call = owner.TaxiCall;
            owner.TaxiCall = null;
            call?.LeaveState();
        };
        // StateTaxiCall::vfunc_6 (statetaxicalldata.cpp:319-326): a hit sends a running call outside 0x69 to Idle, whose
        // exit (TaxiCallLeft) shows the body
        st.TaxiCallHurt = () => owner.TaxiCall is { Finished: false } call && call.Phase != Ms2.Ui.TaxiCallState.Leave;
        // StateCashCall's phases (the own call's state with no bar, request or notice) by the record's kind
        st.CashCallEntered = kind => owner.CashCall = LiveSession.Instance?.RemoteCashCall(st, owner, kind);
        st.CashCallFrame = dt =>
        {
            var call = owner.CashCall;
            if (call == null) return;
            call.Tick(dt);
            if (call.Finished && owner.CashCall == call) owner.CashCall = null;
        };
        st.CashCallLeft = () =>
        {
            var call = owner.CashCall;
            owner.CashCall = null;
            call?.LeaveState();
        };
        // StateInteraction's row animations and StateHomeConvenient's kind (the held item goes as the state's enter drops it)
        st.InteractAnimation = InteractAnimation;
        st.HeldItemDropped = () => r.Held.Release();
        st.HomeConvenientAnimation = LiveSession.HomeCallAnimation;
        st.HomeConvenientDuration = LiveSession.HomeCallDuration;
        st.ShowOnlyMyPet = () => GameOptions.Current?.StatusOption?.DisplayShowOnlyMyPet ?? false;   // StateSummon's pet-on effect
        st.DashEffect = dashEffect ??= Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage).CommonResource("jump_Dash") ?? "";
        st.TalkSuccessEffect = talkSuccessEffect ??= Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage).CommonResource("enchant_Success") ?? "";
        st.TalkFailEffect = talkFailEffect ??= Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage).CommonResource("enchant_Fail") ?? "";
        st.StopEffect = FxTrace ? h => { GD.Print($"fx: remote stop {h} at {Time.GetTicksMsec()}"); StopKeptEffect(h); } : StopKeptEffect;
        st.ReleaseEffect = FxTrace ? h => { GD.Print($"fx: remote release {h} at {Time.GetTicksMsec()}"); ReleaseStateEffect(h); } : ReleaseStateEffect;
    }

    /// <summary>The live run's count of the kept swim effects started on other PCs, and the last name (for the checks).</summary>
    internal int RemoteSwimEffects;
    internal string LastRemoteSwimEffect;

    int SpawnSwimEffect(Remote r, int action)
    {
        string name = Ms2.Ui.SwimGems.EffectName(action, LiveSession.Instance?.SwimGemOf(r.ObjectId), r.Gender);
        if (string.IsNullOrEmpty(name) || r.Visual == null) return 0;
        RemoteSwimEffects++;
        LastRemoteSwimEffect = name;
        int h = SpawnKeptEffect(name, r.Visual, Ms2.Audio.SoundMusicEffectState.CasterOtherPc);
        if (FxTrace) GD.Print($"fx: remote swim {name} -> {h} at {Time.GetTicksMsec()}");
        return h;
    }

    /// <summary>A swim gem put on another PC of the field: its current state's vfunc_29 (OnBadgeEquip mode 0).</summary>
    public void SwimGemEquipped(int objectId)
    {
        if (TakeUser(objectId, out var r) && r.Pc != null) r.Pc.States.SwimGemEquipped();
    }

    /// <summary>A kept effect on an actor (FUN_1411a49c0, SetActor): its id, 0 when it did not spawn. <paramref name="noCull"/>
    /// is the target's m_b30 (<see cref="RegionSkills.SpawnOn"/>).</summary>
    public int SpawnKeptEffect(string effect, Node3D actor, int casterKind, bool noCull = false, bool ownerHidden = false, bool danger = false, Ms2.Formats.Options.EffectOpacityGroup opacityGroup = Ms2.Formats.Options.EffectOpacityGroup.Full, RibbonPoints ribbon = null) =>
        RegionFx?.SpawnOn(effect, actor, casterKind, noCull, ownerHidden: ownerHidden, danger: danger, opacityGroup: opacityGroup, ribbon: ribbon) ?? 0;
    /// <summary>FUN_1411a49c0 with no actor at a client space point (the identity rotation, scale 1), kept: its id, 0 when it
    /// did not spawn (the couple effect system's SpawnEffect).</summary>
    public int SpawnKeptEffectAt(string effect, System.Numerics.Vector3 at) =>
        RegionFx?.Spawn(effect, new Ms2.Formats.Model.Xform(new Ms2.Formats.Model.Vec3(at.X, at.Y, at.Z), Ms2.Formats.Model.Xform.Identity.R, 1), true, 0) ?? 0;
    /// <summary>InsertEffect at a client space transform (one shot, the effect's own life), the caster kind as its sound state:
    /// StateTaxiCall's SpawnTaxiEffect (@0x1417fdc00).</summary>
    public void InsertEffectAt(string effect, Ms2.Formats.Model.Xform at, int casterKind) =>
        RegionFx?.Insert(effect, at, true, 0, casterKind);
    /// <summary>CEffectService::FUN_1411a6060: a kept effect stops at once.</summary>
    public void StopKeptEffect(int id) => RegionFx?.FadeOut(id, 0);
    /// <summary>A kept effect let go of, as the client's InsertEffect keeps no id (<see cref="RegionSkills.Release"/>).</summary>
    public void ReleaseKeptEffect(int id) => RegionFx?.Release(id);
    /// <summary>CEffectService::FUN_1411a69e0 from a skill state's end (StateSkill::vfunc_5, stateskill.cpp:521-524): a kept
    /// effect released, its attach type 1 parts left in the world (<see cref="RegionSkills.ReleaseFromState"/>).</summary>
    public void ReleaseStateEffect(int id) => RegionFx?.ReleaseFromState(id);
    /// <summary>The field's region skill node the kept effect ids belong to (a new field's node numbers them again).</summary>
    public object KeptEffectScope => RegionFx;
    /// <summary>Whether a kept effect of the field's effect layer is still in (for the live checks).</summary>
    public bool IsKeptEffect(int id) => RegionFx?.IsKept(id) == true;
    /// <summary>Whether a kept effect still has a part that draws (<see cref="RegionSkills.IsKeptLive"/>).</summary>
    public bool IsKeptEffectLive(int id) => RegionFx?.IsKeptLive(id) == true;

    /// <summary>The local player's own bServer mode 0 packets handed to its magics (for the checks).</summary>
    public int OwnServerPackets { get; private set; }

    /// <summary>
    /// CSceneStateGame::FUN_14171c1d0 (scenestategame.cpp:5511) for a mode 0: its skill level's attack, the objects now, then
    /// <see cref="RemoteTagMagics.OnDamage"/>. The handler does not tell owners apart: WorldService::FUN_141bd1200 finds any
    /// PCBase, so another player (here, with its ridee's casts as the rider's) and an npc or pet (<see cref="OnNpcMagics"/>)
    /// have their cast record, and an owner it does not find (an object, an id not in the field) has none, its magics made
    /// from a bServer packet only. The local player's own go with its cast's (<see cref="LiveSession.OwnServerMagics"/>,
    /// <see cref="OwnTagMagics.AddServer"/>): from a bServer packet only, as its attack has made the others.
    /// </summary>
    /// <remarks>The local player's bServer packets handed on are counted in <see cref="OwnServerPackets"/>.</remarks>
    void OnRemoteMagics(SkillDamage d)
    {
        if (d.Mode != 0 || d.Projectiles == null) return;
        bool own = d.OwnerId == Tracker.SelfObjectId;
        if (own && !d.FromServer) return;
        bool user = users.ContainsKey(d.OwnerId);
        var tables = Ms2.Ui.GameTables.Shared(packs, Ms2Godot.GameOptions.StringLanguage);
        var skill = tables.Skills.GetSkillData((uint)d.SkillId);
        var motions = skill?.GetLevelData(d.Level)?.Motions;
        var attack = motions != null && d.Motion < motions.Count && d.AttackPoint < motions[d.Motion].Attacks.Count
            ? motions[d.Motion].Attacks[d.AttackPoint] : null;
        if (own)
        {
            OwnServerPackets++;
            LiveSession.Instance?.OnOwnServerMagics(d, skill, attack);
            return;
        }
        FillMagicObjects();
        if (!user)
        {
            OnNpcMagics(d, skill, attack, tables);
            return;
        }
        MagicsMade += remoteMagics.OnDamage(d, skill, attack, tables.MagicPaths, (int)Time.GetTicksMsec(),
            remoteMagicRayCast ??= RemoteMagicRayCast, OwnerObjects(d.OwnerId));
    }

    /// <summary>
    /// The skill guide create (OnGuideObject mode 0, type 2) of another player, found by its character id
    /// (WorldService::FUN_141bd1530): CSkillMagicControlGuide::vfunc_127's magic models at the guide's point
    /// (<see cref="RemoteTagMagics.OnGuideCreate"/>). False when the owner is not on the field (the packet is dropped, :12268).
    /// </summary>
    public bool OnMagicGuideCreate(long characterId, SkillData skill, GuideMagic magic, System.Numerics.Vector3 at,
        System.Numerics.Vector3 dir, MagicPathTable paths)
    {
        int ownerId = 0;
        TakeHeldByCharacter(characterId);
        foreach (var (id, r) in users)
            if (r.CharacterId == characterId) { ownerId = id; break; }
        if (ownerId == 0) return false;
        FillMagicObjects();
        MagicsMade += remoteMagics.OnGuideCreate(ownerId, skill, magic, at, dir, paths, (int)Time.GetTicksMsec(),
            remoteMagicRayCast ??= RemoteMagicRayCast, OwnerObjects(ownerId));
        return true;
    }

    /// <summary>Whether a player of that character id other than the local one is on the field (shown, or its add held).</summary>
    public bool HasCharacter(long characterId)
    {
        foreach (var r in users.Values)
            if (r.CharacterId == characterId) return true;
        return HeldOfCharacter(characterId) != null;
    }

    /// <summary>A leaving PC's magic guide goes with it and ends its magics (PC::vfunc_14, <see cref="SkillMagicGuides.OwnerLeft"/>).</summary>
    void DropMagicGuide(Remote gone)
    {
        if (MagicGuides.OwnerLeft(gone.CharacterId) is { } g) RemoveMagicCaster(g.TagId);
    }

    /// <summary>The skill guide remove's RemoveCasterModels(tag, 1, 1) on the other players' magics.</summary>
    public int RemoveMagicCaster(long tagId) => remoteMagics.RemoveCaster(tagId);

    /// <summary>One frame of every other player's magics (CMagic::FUN_14145de80 for an owner other than MyPC: no send, no
    /// registration, no hit sound), posed from the owner now; the end effects play in the field as another's
    /// (CEffectService::InsertEffect), then the magics' scene effects (<see cref="MagicSceneEffects"/>).</summary>
    void TickRemoteMagics(uint now)
    {
        TickNpcSkillEffects();
        bool filled = false;
        if (npcMagics.Any || npcMagicEffects.Count != 0)
        {
            if (npcMagics.Any) { FillMagicObjects(); filled = true; }
            remoteMagicRayCast ??= RemoteMagicRayCast;
            TickNpcMagics(now, MagicSight());
        }
        if (linkMagics.Any || linkRayEffects.Count != 0)
        {
            if (!filled && linkMagics.Any) { FillMagicObjects(); filled = true; }
            TickLinkMagics(MagicSight());
        }
        if (!remoteMagics.Any)
        {
            if (remoteSceneEffects.Count != 0) remoteSceneEffects.Sync(RegionFx);   // the last ones went
            if (remoteTargetKeepEffects.Count != 0) remoteTargetKeepEffects.Sync(RegionFx, this);
            if (remoteRayEffects.Count != 0) remoteRayEffects.Sync(RegionFx);
            return;
        }
        if (!filled) FillMagicObjects();
        remoteMagicRayCast ??= RemoteMagicRayCast;
        var sight = MagicSight();
        foreach (var (id, r) in users)
        {
            if (remoteMagics.Count(id) == 0) continue;
            var st = r.Pc.States;
            // CMagic's owner tests (magicdata.cpp:1228-1231): IsDead and the owner's buffs' IsStunned (TickBuffEffects' latch)
            var owner = new MagicOwner(r.Pc.Position, r.Pc.RotationZ, false, st.Dead, r.Buffs?.IsStunned ?? false, Pc: true, Sight: sight,
                MyPcId: Tracker.SelfObjectId);
            magicEndEffects.Clear();
            remoteMagics.Tick(id, st.Cur == Ms2.Net.Replay.RemotePcStates.StateSkill, (int)now, owner, OwnerObjects(id), magicRand,
                remoteMagicRayCast, magicEndEffects);
            foreach (var fx in magicEndEffects)
                combat.PlayEffect(fx.File, new Vector3(fx.At.X, fx.At.Z, -fx.At.Y), MagicEffectBasis(fx),
                    Ms2.Audio.SoundMusicEffectState.CasterOtherPc,
                    opacityGroup: OpacityGroupOf(id, Ms2.Audio.SoundMusicEffectState.CasterOtherPc, IsSupportSkill(fx.SkillId)));   // PCBase::vfunc_58 (pcbase.cpp:1092)
        }
        magicEndEffects.Clear();
        remoteMagics.SceneEffects(remoteSceneEffects.Now);
        if (remoteSceneEffects.Now.Count != 0 || remoteSceneEffects.Count != 0) remoteSceneEffects.Sync(RegionFx, this);
        remoteMagics.TargetKeepEffects(remoteTargetKeepEffects.Now);
        if (remoteTargetKeepEffects.Now.Count != 0 || remoteTargetKeepEffects.Count != 0) remoteTargetKeepEffects.Sync(RegionFx, this);
        remoteMagics.RaySegments(remoteRayEffects.Now);
        if (remoteRayEffects.Now.Count != 0 || remoteRayEffects.Count != 0) remoteRayEffects.Sync(RegionFx, this);
    }

    /// <summary>The other player's vf36_GetNodePosition (client space) for its path segment magics; the owner's position
    /// without a model, zero once it left (its magics go with it).</summary>
    System.Numerics.Vector3 RemoteNodePosition(int ownerId, string node) =>
        users.TryGetValue(ownerId, out var r) ? r.NodePosition?.Invoke(node) ?? r.Pc.Position : default;

    /// <summary>
    /// FUN_14171cdf0's hit effects (<see cref="DamageHitEffects.Records"/>) over the field's objects now: the effectHit at its
    /// transform, the effectRemain on the target (SetActor: it follows the target and goes with its node).
    /// </summary>
    void OnDamageHitEffects(SkillDamage d, bool filled = false, ulong played = 0)
    {
        damageHitPoints.Clear();
        if (d.Mode is 5 or 6)
        {
            OnSplashHitEffects(d);
            return;
        }
        if (d.Mode != 1 || d.Targets.Count == 0) return;
        var attack = AttackDamage(d.SkillId, d.Level, d.Motion, d.AttackPoint);
        if (attack == null) return;
        var tables = Ms2.Ui.GameTables.Shared(packs, Ms2Godot.GameOptions.StringLanguage);
        var motions = tables.Skills.GetSkillData((uint)d.SkillId)?.GetLevelData(d.Level)?.Motions;
        var motion = motions != null && d.Motion < motions.Count ? motions[d.Motion] : null;
        var data = motion != null && d.AttackPoint < motion.Attacks.Count ? motion.Attacks[d.AttackPoint] : null;
        if (!filled) FillMagicObjects();   // HitPushOf filled them for this packet (positions and facings unchanged since)
        damageHitEffects.Clear();
        DamageHitEffects.Records(d, attack, data?.ArrowRecord ?? false, data?.Direction ?? 3, motion?.MoveDistance ?? 0f, findHitObject ??= FindHitObject,
            hitEffects, (uint)Time.GetTicksMsec(), magicRand, damageHitEffects, MagicSight(), damageHitPoints, HitSwitches(),
            traceHitObject ??= TraceHitObject, played);
        bool danger = IsHostileOwner(d.OwnerId);
        bool support = IsSupportSkill(d.SkillId, d.Level);
        foreach (var fx in damageHitEffects)
        {
            if (HitLatencyTrace.On && d.OwnerId == Tracker.SelfObjectId) HitLatencyTrace.Row("replyfx", d.CastUid, d.AttackPoint, fx.ActorId);
            PlayDamageHitEffect(fx, danger, OpacityGroupOf(d.OwnerId, fx.CasterKind, support));
        }
        damageHitEffects.Clear();
    }

    /// <summary>The own hits whose feedback played at the local hit check (<see cref="PredictOwnHit"/>), until their reply.</summary>
    readonly Ms2.Ui.Skills.PredictedHits predictedHits = new();

    /// <summary>The own hit targets whose feedback played at the hit check (<see cref="PredictOwnHit"/>), and the replies that
    /// found theirs (<see cref="PredictedOf"/>); for the checks.</summary>
    public int HitsPredicted { get; private set; }
    public int PredictedReplies { get; private set; }

    /// <summary>
    /// "Instant hit feedback" (not in the original client, which plays these at the reply): one own hit send's feedback on each
    /// of its targets that is a living npc, at once: the npc's damage effect, flash and shake (<see cref="NpcLayer.PredictHit"/>)
    /// and the record's effectHit and effectRemain (<see cref="DamageHitEffects.Predicted"/>). The hit sound already played at
    /// the fill, as in the client. Each target is kept by the send's serial and attack (<see cref="Ms2.Ui.Skills.PredictedHits"/>)
    /// so its reply (<see cref="PredictedOf"/>) plays none of it again. The wire, HP and damage numbers are the reply's as before.
    /// </summary>
    public void PredictOwnHit(SkillHitRequest req, in Ms2.Ui.Hud.TagIdentity tag)
    {
        if (req.Targets.Count == 0 || npcs == null) return;
        var attack = AttackDamage(tag.SkillId, tag.Level, tag.Motion, req.Attack);
        if (!Ms2.Ui.Skills.PredictedHits.Predicts(attack)) return;   // no damage: the reply plays no flash, shake or record
        var tables = Ms2.Ui.GameTables.Shared(packs, Ms2Godot.GameOptions.StringLanguage);
        var motions = tables.Skills.GetSkillData((uint)tag.SkillId)?.GetLevelData(tag.Level)?.Motions;
        var motion = motions != null && tag.Motion < motions.Count ? motions[tag.Motion] : null;
        var data = motion != null && req.Attack < motion.Attacks.Count ? motion.Attacks[req.Attack] : null;
        uint now = (uint)Time.GetTicksMsec();
        bool filled = false;
        damageHitEffects.Clear();
        for (int i = 0; i < req.Targets.Count; i++)
        {
            int id = req.Targets[i].Id;
            if (!npcs.PredictHit(id, attack)) continue;
            predictedHits.Add(req.Serial, req.Attack, id, now);
            HitsPredicted++;
            HitLatencyTrace.Row("predict", req.Serial, req.Attack, id);
            if (!filled) { FillMagicObjects(); filled = true; }
            DamageHitEffects.Predicted(Tracker.SelfObjectId, id, req.Start, req.Rotation, attack, data?.ArrowRecord ?? false,
                data?.Direction ?? 3, motion?.MoveDistance ?? 0f, findHitObject ??= FindHitObject, hitEffects, now, magicRand,
                damageHitEffects, MagicSight(), HitSwitches(), traceHitObject ??= TraceHitObject);
        }
        foreach (var fx in damageHitEffects)
        {
            HitLatencyTrace.Row("predfx", req.Serial, req.Attack, fx.ActorId);
            PlayDamageHitEffect(fx);
        }
        damageHitEffects.Clear();
    }

    /// <summary>The targets (bit = index, the first 64) of an own mode 1 reply whose feedback played at the hit check: each
    /// found key is used up. 0 when nothing was predicted (the option off): the reply plays as before.</summary>
    ulong PredictedOf(SkillDamage d)
    {
        ulong played = 0;
        uint now = (uint)Time.GetTicksMsec();
        for (int i = 0; i < d.Targets.Count && i < 64; i++)
            if (predictedHits.Take(d.CastUid, d.AttackPoint, d.Targets[i].TargetId, now)) played |= 1UL << i;
        if (played != 0) PredictedReplies++;
        return played;
    }

    /// <summary>An effect played on an object as a hit's effectRemain is (<see cref="PlayDamageHitEffect"/>); false when the
    /// object is not here. The live harness's playfx step.</summary>
    internal bool PlayEffectOnObject(string xmlPath, int objectId, int casterKind,
        Ms2.Formats.Options.EffectOpacityGroup opacityGroup = Ms2.Formats.Options.EffectOpacityGroup.Full)
    {
        var node = NodeOf(objectId);
        if (node == null) return false;
        combat.PlayEffectOn(xmlPath, node, casterKind, opacityGroup: opacityGroup);
        return true;
    }

    /// <summary>One hit effect: on its actor when it has one (Records found that object, so a node is
    /// missing only if the layers disagree; then nothing plays), else at its transform.</summary>
    void PlayDamageHitEffect(in DamageHitEffect fx, bool danger = false, Ms2.Formats.Options.EffectOpacityGroup opacityGroup = Ms2.Formats.Options.EffectOpacityGroup.Full)
    {
        if (fx.ActorId != 0)
            combat.PlayEffectOn(fx.File, NodeOf(fx.ActorId), fx.CasterKind, danger, opacityGroup, fx.OwnerHidden);
        else
            combat.PlayEffect(fx.File, new Vector3(fx.At.X, fx.At.Z, -fx.At.Y), ClientBasis(fx.AxisX, fx.AxisY, fx.AxisZ),
                fx.CasterKind, danger, opacityGroup, fx.OwnerHidden);
        DamageHitEffectsPlayed++;
        if (FxTrace)
        {
            var place = fx.ActorId != 0 ? NodeOf(fx.ActorId)?.GlobalPosition : new Vector3(fx.At.X, fx.At.Z, -fx.At.Y);
            float away = place is { } p && EffectView.Viewer is { } eye ? System.Numerics.Vector3.Distance(EffectView.Client(p), eye) : -1;
            GD.Print($"fx: hit {fx.File} kind {fx.CasterKind} at {Time.GetTicksMsec()}, viewer {away:F0} away, {combat.PartsOutOfView} nif part(s) out of view so far");
        }
    }

    /// <summary>
    /// OnSplashDamage (mode 6) and OnRegionSkillDamage (mode 5)'s hit effects (<see cref="DamageHitEffects.SplashRecords"/>):
    /// the records' attack damage is the packet's skill at motion 0, attack 0 (mode 6), or the region skill object's skill and
    /// level at motion 0 and the packet's attack (mode 5, nothing without the object). The region's own hit effect, which
    /// mode 5 plays first, plays when the packet is read (<see cref="Ms2Godot.World.RegionSkills.PlayHit"/>).
    /// The region is looked up at the drain, in packet order: its removal waits in the same queue behind the damage read
    /// before it (<see cref="Ms2.Net.Replay.RegionSkillRemovedEvent"/>), as the client's packet switch reads both in order.
    /// </summary>
    void OnSplashHitEffects(SkillDamage d)
    {
        if (d.Targets.Count == 0) return;
        int skillId = d.SkillId, attackPoint = 0;
        short level = d.Level;
        if (d.Mode == 5)
        {
            if (RegionSkillOf?.Invoke(d.RegionId) is not { } region) return;
            (skillId, level) = region;
            attackPoint = d.AttackPoint;
        }
        var attack = AttackDamage(skillId, level, 0, attackPoint);
        if (attack == null) return;
        FillMagicObjects();
        damageHitEffects.Clear();
        DamageHitEffects.SplashRecords(d, attack, findHitObject ??= FindHitObject, hitEffects, (uint)Time.GetTicksMsec(),
            damageHitEffects, hitAnchors ??= npcs.CollisionAnchors, anchorScratch, MagicSight(), HitSwitches());
        bool danger = IsHostileOwner(d.OwnerId);
        bool support = IsSupportSkill(skillId, level);
        foreach (var fx in damageHitEffects)
        {
            PlayDamageHitEffect(fx, danger, OpacityGroupOf(d.OwnerId, fx.CasterKind, support));
        }
        damageHitEffects.Clear();
    }

    /// <summary>The hit effects' switches (<see cref="HitEffectSwitches"/>): CContentShutdown 0x73 from the server's flags,
    /// COptimizer::IsUpdateEnabled from the field's <see cref="Optimizer"/> and the owner the "optimalHide" option hides
    /// (FUN_14161ce60, <see cref="OptimalHidden"/>).</summary>
    HitEffectSwitches HitSwitches() =>
        new(DamageHitEffects.WithoutThrottle(LiveSession.Instance?.ContentShutdown.IsShutdown(DamageHitEffects.ShutdownContent) == true, Gms2Data), !Optimizer.Enabled,
            ownerHiddenCheck ??= OptimalHidden);
    System.Func<int, bool> ownerHiddenCheck;

    /// <summary>
    /// What one record gives an npc target's death push (CNpc::vfunc_33 :1873-1890 for a cast, vfunc_35 :1983-1984 for a
    /// splash): the record's skill level's push (the skill and level of the packet, of the region skill object for mode 5;
    /// no row when the table lacks them), the attack's direction (motion 0 for modes 5 and 6, attack 0 for mode 6), and for
    /// a cast the record's direction after FUN_14145e1a0 (<see cref="DamageHitEffects.AimDirection"/>; an arrow record keeps
    /// the packet's). <paramref name="filled"/> says <see cref="magicObjects"/> is filled for this packet already.
    /// </summary>
    Ms2.Ui.Skills.NpcHitPush HitPushOf(SkillDamage d, int targetId, ref bool filled)
    {
        int skill = d.SkillId, level = d.Level, motion = d.Motion, attack = d.AttackPoint;
        if (d.Mode == 5)
        {
            if (RegionSkillOf?.Invoke(d.RegionId) is not { } region) return default;
            (skill, level, motion) = (region.Skill, region.Level, 0);
        }
        else if (d.Mode == 6) (motion, attack) = (0, 0);
        var lv = SkillRows.GetSkillData((uint)skill)?.GetLevelData(level);
        if (lv == null) return default;
        var m = (uint)motion < (uint)lv.Motions.Count ? lv.Motions[motion] : null;
        var a = m != null && (uint)attack < (uint)m.Attacks.Count ? m.Attacks[attack] : null;
        var hit = System.Numerics.Vector3.Zero;
        if (d.Mode == 1)
        {
            hit = d.DirectionShort.ToVector3();
            if (a?.ArrowRecord != true)
            {
                if (!filled) { FillMagicObjects(); filled = true; }
                if (FindHitObject(targetId, out var target))
                    hit = DamageHitEffects.AimDirection(target, FindHitObject(d.OwnerId, out var owner), owner, a?.Direction ?? 3,
                        m?.MoveDistance ?? 0f, hit);
            }
        }
        return new Ms2.Ui.Skills.NpcHitPush(lv.Push, a?.Direction, hit);
    }

    /// <summary>WorldService::FindObjectById over <see cref="magicObjects"/>: the position, the facing (the local player's or
    /// <see cref="PoseOf"/>), vfunc_37's extent (half the body box's height, an npc's collision offset turned,
    /// <see cref="DamageHitEffects.NpcExtent"/>) and the object kind (<see cref="DamageHitEffects.KindOf"/>).
    /// With vfunc_43's height (<see cref="HitCandidate.Lift"/>) and a riding PC's ridee box (<see cref="DamageHitEffects.Extent"/>).</summary>
    bool FindHitObject(int id, out DamageHitObject o)
    {
        foreach (var c in magicObjects)
        {
            if (c.Id != id) continue;
            bool self = id == Tracker.SelfObjectId;
            float rot = self ? magicPlayer.FacingRotZ : PoseOf(id)?.RotZ ?? 0f;
            var extent = DamageHitEffects.Extent(c, rot);
            o = new DamageHitObject(c.Position, rot, extent, DamageHitEffects.KindOf(self, c.Kind, c.Boss, c.PetOfSelf), c.FixedBig);
            return true;
        }
        o = default;
        return false;
    }

    /// <summary>The field's players and npcs and the local player last, in client space; no one is the owner yet. The local
    /// player's party id, guild name and buff list are the range filter's (a party or guild heal of another player's magic; a
    /// buff filter reads the target's list, basecollision.cpp:327-336). The local player's ground point (PCBase::FUN_141678710)
    /// is its height over the ground below it; the npcs' is the ground under them (NpcLayer.HitCandidates); the other
    /// players' are not known (zero: their position).
    /// Its hp pair, buff list's hidden / invincible / pvp on/off / forceApplyTarget, state id and death are its own
    /// (<see cref="Ms2.Ui.Skills.SkillHit.OwnPcStats"/>), as the other players' are theirs.</summary>
    void FillMagicObjects()
    {
        magicObjects.Clear();
        HitCandidates(magicObjects);
        if (UpdateMagicPlayerPos() is not System.Numerics.Vector3 pos) return;
        var live = LiveSession.Instance;
        var own = live?.OwnPvp ?? default;   // PC::vfunc_116 and HasPvPPoint of the own CPvPInfo
        int ownTeam = live?.OwnPcTeam ?? 1;
        float above = OwnGroundDistance();
        var me = new HitCandidate { Id = Tracker.SelfObjectId, Position = pos, Body = magicPlayer.HitBody(pos),
            Ground = above == float.MaxValue ? default : pos - new System.Numerics.Vector3(0, 0, above), Kind = HitKind.Pc, Team = ownTeam, PvPPoint = own.HasPoint,
            PartyId = live?.Party?.PartyId ?? 0, GuildName = live?.Me.GuildName, Survival = live?.GlobalSurvivalKind ?? 0,
            Lift = magicPlayer.SequenceLift, Riding = magicPlayer.Riding, RideeHeight = magicPlayer.Mount?.Data?.Height ?? 0f };
        var stat = Ms2Godot.Ui.StubHudData.Instance.Player;   // the own Stat's hp pair (LiveSession.ApplyStat)
        SkillHit.OwnPcStats(ref me, stat.HpCurrent, stat.HpMax, live?.OwnBuffList, live?.OwnCurStateIdNow ?? 0, live?.Me.Dead ?? false);
        magicObjects.Add(me);
    }

    /// <summary>The local player's position in client space into <see cref="magicPlayerPos"/>; null without a local player.</summary>
    System.Numerics.Vector3? UpdateMagicPlayerPos()
    {
        magicPlayerPos = null;
        if (magicPlayer == null || !IsInstanceValid(magicPlayer)) magicPlayer = GetTree().GetFirstNodeInGroup(PlayerGroup) as Player;
        if (magicPlayer == null) return null;
        var g = magicPlayer.GlobalPosition;
        magicPlayerPos = new System.Numerics.Vector3(g.X, -g.Z, g.Y);
        return magicPlayerPos;
    }

    /// <summary>The objects with <paramref name="ownerId"/>'s the <see cref="HitCandidate.IsOwner"/> one (a player's, or of
    /// <paramref name="kind"/>; none when the owner is not among them).</summary>
    ReadOnlySpan<HitCandidate> OwnerObjects(int ownerId, HitKind kind = HitKind.Pc)
    {
        var span = CollectionsMarshal.AsSpan(magicObjects);
        for (int i = 0; i < span.Length; i++) span[i].IsOwner = span[i].Id == ownerId && span[i].Kind == kind;
        return span;
    }

    /// <summary>CPhysXHelper::RayCastFromPoint(from, out hit, dir, length, 0x201) in client space, past the local player's
    /// body (the map's groups only, as the own magics' ray).</summary>
    bool RemoteMagicRayCast(System.Numerics.Vector3 from, System.Numerics.Vector3 dir, float length, out System.Numerics.Vector3 hit)
    {
        hit = default;
        var to = from + dir * length;
        var a = new Vector3(from.X, from.Z, -from.Y);
        var b = new Vector3(to.X, to.Z, -to.Y);
        var self = magicPlayer != null && IsInstanceValid(magicPlayer) ? magicPlayer.GetRid() : default;
        if (remoteMagicRay.Nearest(GetWorld3D().DirectSpaceState, a, b, self, 0x201) is not { } h) return false;
        hit = new System.Numerics.Vector3(h.Position.X, -h.Position.Z, h.Position.Y);
        return true;
    }

    /// <summary>An end effect's client rotation columns as a godot basis (client (x, y, z) is godot (x, z, -y)).</summary>
    static Basis MagicEffectBasis(in MagicEndEffect fx) => ClientBasis(fx.AxisX, fx.AxisY, fx.AxisZ);

    /// <summary>Client rotation columns as a godot basis.</summary>
    static Basis ClientBasis(System.Numerics.Vector3 x, System.Numerics.Vector3 y, System.Numerics.Vector3 z)
    {
        static Vector3 G(System.Numerics.Vector3 v) => new(v.X, v.Z, -v.Y);
        return new Basis(G(x), G(z), G(-y));
    }
}
