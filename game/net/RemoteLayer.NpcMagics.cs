using System.Collections.Generic;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;

namespace Ms2Godot.Net;

// The magics (SkillDamage mode 0) of an owner that is not a player: an npc or a pet (CNpc : PCBase, CPet : CNpc), or an
// owner WorldService::FUN_141bd1200 does not find as a PCBase (an object, an id not in the field). The client's handler
// (CSceneStateGame::FUN_14171c1d0, scenestategame.cpp:5511-5591) takes every owner alike; the players' are RemoteLayer.Magics.
public sealed partial class RemoteLayer
{
    readonly RemoteTagMagics npcMagics = new();
    readonly List<int> npcMagicOwners = new();
    // the magics' scene and path segment effects by their owner's (object kind, hostility) (FUN_141bd19d0: CNpc::vfunc_58's
    // 5 or 6 for a boss, CPet::vfunc_58's 2 or 4, 0 without a PCBase owner; hostileNpc distinguishes Friendly == 0 monsters)
    readonly Dictionary<(int Kind, bool Danger), (MagicSceneEffects Scene, MagicRayEffects Rays)> npcMagicEffects = new();
    // their target keep effects, by (object kind, hostility) too (FUN_141464b40's m_nObject, magicdata.cpp:2150)
    readonly Dictionary<(int Kind, bool Danger), MagicTargetKeepEffects> npcTargetKeepEffects = new();
    /// <summary>The magics made for owners other than players (for the checks).</summary>
    public int NpcMagicsMade;
    /// <summary>The end effects played for owners other than players (for the checks).</summary>
    public int NpcMagicEndEffects;

    /// <summary>
    /// FUN_14171c1d0 for an owner other than a player: an npc or pet (FUN_141bd1200 finds it as a PCBase) has its cast record
    /// (PCBase::FUN_141673bf0 over the records <see cref="PlayCast"/> made), any other owner none, so only a bServer packet
    /// makes its magics. The rest is the players' path (<see cref="RemoteTagMagics.OnDamage"/>).
    /// </summary>
    void OnNpcMagics(SkillDamage d, Ms2.Ui.Skills.SkillData skill, SkillAttackData attack, Ms2.Ui.GameTables tables)
    {
        npcMagics.NodePosition ??= NpcNodePosition;
        if (npcMagics.HitEffects == null && hitEffects != null) npcMagics.HitEffects = hitEffects;
        int made = npcMagics.OnDamage(d, skill, attack, tables.MagicPaths, (int)Time.GetTicksMsec(),
            remoteMagicRayCast ??= RemoteMagicRayCast, OwnerObjects(d.OwnerId, HitKind.Npc));
        NpcMagicsMade += made;
        if (FxTrace) GD.Print($"fx: npc magics {d.OwnerId} skill {d.SkillId} motion {d.Motion} point {d.AttackPoint} made {made} at {Time.GetTicksMsec()}");
    }

    /// <summary>
    /// One frame of the magics of owners other than players (CMagic::FUN_14145de80 for an owner other than MyPC, as
    /// <see cref="TickRemoteMagics"/>): posed from the npc now; the owner tests of FUN_141462900 (magicdata.cpp:1226-1231):
    /// CNpc::IsDead and its buff list's IsStunned (<see cref="NpcBuffStunned"/>), and no owner returns as a dead one does.
    /// The end effects and the scene effects take the owner's object kind (<see cref="NpcLayer.CasterKind"/>, 0 for none).
    /// An owner gone from the field keeps its magics until they end (the models are the magic service's, not the npc's).
    /// </summary>
    void TickNpcMagics(uint now, FieldSight sight)
    {
        if (npcMagics.Any)
        {
            npcMagics.Owners(npcMagicOwners);
            foreach (int id in npcMagicOwners)
            {
                var pose = npcs.PoseOf(id);
                if (npcMagics.Count(id) == 0)
                {
                    if (pose == null) npcMagics.Remove(id);
                    continue;
                }
                int kind = npcs.CasterKind(id);
                var owner = pose is { } p
                    ? new MagicOwner(p.Pos, p.RotZ, false, npcs.IsDead(id), NpcBuffStunned(id), Sight: sight, Pc: false, MyPcId: Tracker.SelfObjectId, OwnPet: kind == 2)
                    : new MagicOwner(default, 0, false, true, false, Sight: sight, Pc: false, MyPcId: Tracker.SelfObjectId, OwnPet: kind == 2);
                magicEndEffects.Clear();
                npcMagics.Tick(id, npcs.StateOf(id) == 0x10, (int)now, owner, OwnerObjects(id, HitKind.Npc), magicRand,
                    remoteMagicRayCast, magicEndEffects);
                bool hostile = npcs.IsHostileNpc(id);
                foreach (var fx in magicEndEffects)
                {
                    combat.PlayEffect(fx.File, new Vector3(fx.At.X, fx.At.Z, -fx.At.Y), MagicEffectBasis(fx), kind, danger: hostile, opacityGroup: OpacityGroupOf(id, kind, IsSupportSkill(fx.SkillId)));
                    NpcMagicEndEffects++;
                    if (FxTrace) GD.Print($"fx: npc magic end {fx.File} of {id} kind {kind} at {Time.GetTicksMsec()}");
                }
                var shown = NpcMagicEffectsOf(kind, hostile);
                npcMagics.SceneEffects(id, shown.Scene.Now);
                if (FxTrace)
                    foreach (var e in shown.Scene.Now) GD.Print($"fx: npc magic scene {e.File} of {id} at {e.At} at {Time.GetTicksMsec()}");
                npcMagics.RaySegments(id, shown.Rays.Now);
                if (!npcTargetKeepEffects.TryGetValue((kind, hostile), out var keep)) npcTargetKeepEffects[(kind, hostile)] = keep = new MagicTargetKeepEffects(kind, hostile);
                npcMagics.TargetKeepEffects(id, keep.Now);
            }
            magicEndEffects.Clear();
        }
        foreach (var (scene, rays) in npcMagicEffects.Values)
        {
            if (scene.Now.Count != 0 || scene.Count != 0) scene.Sync(RegionFx, this);
            if (rays.Now.Count != 0 || rays.Count != 0) rays.Sync(RegionFx, this);
        }
        foreach (var keep in npcTargetKeepEffects.Values)
            if (keep.Now.Count != 0 || keep.Count != 0) keep.Sync(RegionFx, this);
    }

    (MagicSceneEffects Scene, MagicRayEffects Rays) NpcMagicEffectsOf(int kind, bool danger)
    {
        if (!npcMagicEffects.TryGetValue((kind, danger), out var e))
            npcMagicEffects[(kind, danger)] = e = (new MagicSceneEffects(kind, danger), new MagicRayEffects(kind, danger));
        return e;
    }

    /// <summary>The scene effects and path segment effects of non-player owners' magics shown now (for the checks).</summary>
    public (int Scene, int Rays) NpcMagicEffectsShown
    {
        get
        {
            int s = 0, r = 0;
            foreach (var (scene, rays) in npcMagicEffects.Values) { s += scene.Count; r += rays.Count; }
            return (s, r);
        }
    }

    /// <summary>The non-player owner's magics still kept (for the checks).</summary>
    public int NpcMagicCount(int ownerId) => npcMagics.Count(ownerId);

    /// <summary>The non-player owner's magics' scene effects now (where its arrows fly; for the checks).</summary>
    public void NpcMagicScenes(int ownerId, List<MagicSceneEffect> into) => npcMagics.SceneEffects(ownerId, into);

#if MS2_TESTHOOKS
    /// <summary>Harness: every npc magic still alive, scene effect or not.</summary>
    public void AllNpcMagicScenes(List<MagicSceneEffect> into) => npcMagics.LiveMagics(into);
#endif

    /// <summary>An npc gone with FieldRemoveNpc: its cast records go with it; its magics, if any fly, stay to their end
    /// (<see cref="TickNpcMagics"/> drops the owner then).</summary>
    void NpcMagicOwnerRemoved(int id)
    {
        if (npcMagics.Count(id) == 0) npcMagics.Remove(id);
    }

    /// <summary>The npc's vf36_GetNodePosition (client space) for its path segment magics (<see cref="NpcLayer.NodePosition"/>);
    /// zero once it left.</summary>
    System.Numerics.Vector3 NpcNodePosition(int ownerId, string node) => npcs.NodePosition(ownerId, node) ?? default;
}
