using System.Numerics;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;

namespace Ms2.Ui.Hud;

/// <summary>
/// An object of the field as the damage's hit effect reads it, in client space: its position (vf18), its rotation z in degrees
/// (vf20, GameObject::GetForwardDirection), its extent (PCBase::vfunc_37 @0x14166bcc0, pcbase.cpp:958: vfunc_51's offset plus
/// half its box collision's height in z, CBoxCollision::vfunc_6 m_ptBox.z; see <see cref="DamageHitEffects.NpcExtent"/>) and
/// its kind (WorldService::GetObjectKind, vfunc_58; <see cref="DamageHitEffects.KindOf"/>); <paramref name="FixedBig"/> is an
/// npc's property tag 0x11 (fixed_big_monster).
/// </summary>
public readonly record struct DamageHitObject(Vector3 Position, float RotZ, Vector3 Extent, int Kind, bool FixedBig = false);

/// <summary>
/// The switches the hit effects read besides the record (CMagicService::FUN_14146b440, FUN_14146bc80, FUN_14146c990):
/// <paramref name="Shutdown"/> is CContentShutdown content 0x73 (the server's shut-down flags), which takes the branch without
/// the hit effect throttle; <paramref name="UpdateOff"/> is COptimizer::IsUpdateEnabled 0 (optimizer.cpp:639-650), with which
/// the effectHit plays only for an owner or a hit object of kind 1 (the own PC); <paramref name="OwnerHidden"/> is
/// COptimizer::FUN_14161ce60 (optimizer.cpp:559-573: the owner PC's vfunc_25 while the optimizer has flags), with which a cast
/// record plays neither effect (null: no owner is hidden); the hit PC of an effectRemain is asked with it too. The default is the client's with no shut-down, the update on and
/// the optimizer off.
/// </summary>
public readonly record struct HitEffectSwitches(bool Shutdown = false, bool UpdateOff = false, Func<int, bool> OwnerHidden = null);

/// <summary>
/// One effect the damage's hit inserts (CEffectService::InsertEffect from CMagicService::FUN_14146b440): the file at
/// <paramref name="At"/> turned by the columns <paramref name="AxisX"/>, <paramref name="AxisY"/>, <paramref name="AxisZ"/>
/// (client space) when <paramref name="ActorId"/> is 0, else on that actor (SetActor, no transform). Its object kind
/// (m_nObject) is <paramref name="CasterKind"/>. <paramref name="OwnerHidden"/>: the optimizer hides the object the effect's
/// request names (its lookup id) and the damage's ignore flag is not set, so the effect's parts without ignoreOptimize are not
/// made (<see cref="Ms2.Formats.World.EffectOwner.OptimalHidden"/>).
/// </summary>
public readonly record struct DamageHitEffect(string File, int ActorId, Vector3 At, Vector3 AxisX, Vector3 AxisY, Vector3 AxisZ,
    int CasterKind, bool OwnerHidden = false);

/// <summary>Finds the field's object <paramref name="id"/> (WorldService::FindObjectById).</summary>
public delegate bool DamageHitFind(int id, out DamageHitObject o);

/// <summary>
/// GameObject::vfunc_38 @0x14123d250 (gameobject.cpp:800-836) on the field's object <paramref name="id"/>: a pick of its drawn
/// model from <paramref name="pos"/> less <paramref name="dir"/> times <paramref name="range"/> along <paramref name="dir"/>;
/// the record nearest <paramref name="pos"/> among those within the range of that start, else the first record; with no
/// record (no object, no model, no direction) <paramref name="pos"/> itself, unchanged. Client space.
/// </summary>
public delegate Vector3 DamageHitTrace(int id, Vector3 dir, Vector3 pos, float range);

/// <summary>
/// True when the object <paramref name="id"/> is an npc with property tag 0x1d "collision_position" (CNpcData::HasPropertyTag,
/// npcdata.cpp:1387); then <paramref name="into"/> (cleared first) gets the centers of its anchor boxes in client space
/// (CNpc::vfunc_27, m_arrE68: one per &lt;nodeCollisions&gt; row; see <see cref="DamageHitEffects.NodeBoxCenter"/>).
/// </summary>
public delegate bool DamageHitAnchors(int id, List<Vector3> into);

/// <summary>
/// The hit effects of a mode 1 skill damage (CSceneStateGame::FUN_14171cdf0 @0x14171cdf0, scenestategame.cpp:5606). Per target
/// a CDamageRecord; when the target is an object, the hit point and direction start as the packet's, FUN_14145e1a0 aims them
/// unless the attack is an arrow record (FUN_14175acc0: SkillAttackData.ArrowRecord of the same attack), FUN_141467f60 turns them into the transform
/// (<see cref="OwnTagMagics.AlongAxes"/>), and CMagicService::FUN_14146b440 (magicdata.cpp:2736) with bTracked 1 and
/// CContentShutdown 0x73 off plays them: for a record with hits, FUN_14146c990 (magicdata.cpp:2991) gives the pair
/// (first, second) and the owner's kind; first plays the damage's effectHit at the transform, second its effectRemain on
/// the target (the same kind).
/// FUN_14146c990 (pCaster the hit object; the owner need not be in the field, its kind is then 0): second always; first when the effectHit has a number (an empty name has none) and the
/// object's hit effect throttle lets it through (<see cref="HitEffectThrottle"/>, the target's state).
/// With an owner of a kind other than 1 and a point outside the field's sight range (<paramref name="sight"/>,
/// IsOutsideSightRange), FUN_14146c990 returns (false, false) before the throttle: neither effect plays.
/// <paramref name="switches"/>: an owner the optimizer hides (FUN_14161ce60, tested first) plays neither effect; with the
/// update off (IsUpdateEnabled 0, tested after the effectHit's number and before the throttle) the effectHit plays only when
/// the owner or the hit object is of kind 1, the effectRemain still plays. With CContentShutdown 0x73 on, b440's other branch
/// (magicdata.cpp:2790-2828) makes the same hide, sight and update tests but no throttle: the effectHit plays on every hit.
/// The damage's IgnoreOptimalHideDamageHitEffect / IgnoreOptimalHideDamageRemainEffect (m_bFlag31) keep the parts of an effect
/// whose owner the optimizer hides (<see cref="DamageHitEffect.OwnerHidden"/>). The effectHit's owner is the attacker, never
/// hidden once it plays. The effectRemain is hidden with its hit PC only when no effectHit was inserted before it (the request
/// is reused and keeps the attacker) and 0x73 is off (the other branch always names the attacker).
/// </summary>
public static class DamageHitEffects
{
    /// <summary>The CContentShutdown content b440 and bc80 test (0x73): on, the hit effects take the branch without the throttle.</summary>
    public const int ShutdownContent = 0x73;

    /// <summary>
    /// The effects of <paramref name="d"/> into <paramref name="into"/> (in the client's order), at <paramref name="nowMs"/>.
    /// <paramref name="damage"/> is the packet's attack damage (null: CDamageRecord::Init fails or the attack is missing,
    /// nothing plays); <paramref name="direction"/> the attack's "direction" (m_n38) and <paramref name="moveDistance"/> its
    /// motion's "movedistance" (m_fB8), the aim's inputs. <paramref name="rand"/> is the CRT rand (0..32767) the aim's
    /// FUN_14109ace0 reads. <paramref name="trace"/> is the hit object's model pick (vfunc_38); null: no model, every pick
    /// keeps its point. <paramref name="played"/> marks the targets (bit = index in the packet, the first 64) whose feedback
    /// already played at the local hit check (<see cref="Predicted"/>): they are aimed for their number's point and play
    /// nothing; 0 (the default, and always with the option off) is the original path. Returns the number added.
    /// </summary>
    public static int Records(SkillDamage d, SkillAttackDamage damage, bool arrowRecord, int direction, float moveDistance, DamageHitFind find,
        HitEffectThrottle throttle, uint nowMs, Func<int> rand, List<DamageHitEffect> into, FieldSight sight = default,
        Dictionary<int, Vector3> hitPoints = null, HitEffectSwitches switches = default, DamageHitTrace trace = null, ulong played = 0)
    {
        if (d.Mode != 1 || damage == null || d.Targets == null) return 0;
        int n = into.Count;
        var packetPos = d.Position.ToVector3();
        var packetDir = d.DirectionShort.ToVector3();
        for (int ti = 0; ti < d.Targets.Count; ti++)
        {
            var t = d.Targets[ti];
            bool already = ti < 64 && (played & (1UL << ti)) != 0;
            Target(d.OwnerId, t.TargetId, t.Hits != null && t.Hits.Length != 0, packetPos, packetDir, damage, arrowRecord, direction,
                moveDistance, find, throttle, nowMs, rand, into, sight, hitPoints, switches, trace, !already);
        }
        return into.Count - n;
    }

    /// <summary>
    /// One own hit's effects at its local hit check ("Instant hit feedback", not in the original client): the record
    /// <see cref="Records"/> runs for <paramref name="targetId"/> when the server's mode 1 SkillDamage comes back, run now from
    /// the hit send's start point and rotation (what the server echoes as the packet's position and direction, whole units), as
    /// a record with a hit. No hit point is kept (the numbers take the reply's). Returns the number added.
    /// </summary>
    public static int Predicted(int ownerId, int targetId, Vector3 start, Vector3 rotation, SkillAttackDamage damage, bool arrowRecord,
        int direction, float moveDistance, DamageHitFind find, HitEffectThrottle throttle, uint nowMs, Func<int> rand,
        List<DamageHitEffect> into, FieldSight sight = default, HitEffectSwitches switches = default, DamageHitTrace trace = null)
    {
        if (!PredictedHits.Predicts(damage)) return 0;
        int n = into.Count;
        Target(ownerId, targetId, true, Whole(start), Whole(rotation), damage, arrowRecord, direction, moveDistance, find, throttle,
            nowMs, rand, into, sight, null, switches, trace, true);
        return into.Count - n;
        static Vector3 Whole(Vector3 v) => new((short)v.X, (short)v.Y, (short)v.Z);
    }

    /// <summary>One record of <see cref="Records"/>: the aim and the kept hit point, then (with <paramref name="effects"/>) the
    /// effectHit through the throttle and the effectRemain. A record whose feedback already played at its hit check
    /// (<see cref="Predicted"/>) is aimed for its number's point and plays nothing.</summary>
    static void Target(int ownerId, int targetId, bool hasHits, Vector3 packetPos, Vector3 packetDir, SkillAttackDamage damage,
        bool arrowRecord, int direction, float moveDistance, DamageHitFind find, HitEffectThrottle throttle, uint nowMs, Func<int> rand,
        List<DamageHitEffect> into, FieldSight sight, Dictionary<int, Vector3> hitPoints, HitEffectSwitches switches, DamageHitTrace trace,
        bool effects)
    {
        if (!find(targetId, out var target)) return;
        // a played record keeps only a fixed big target's number point: no second aim (its rand draws and model pick ran at
        // the hit check)
        if (!effects && (!target.FixedBig || hitPoints == null)) return;
        var pos = packetPos;
        var dir = packetDir;
        bool hasOwner = find(ownerId, out var owner);
        if (!arrowRecord)
            Aim(targetId, target, hasOwner, owner, direction, moveDistance, rand, trace, ref pos, ref dir);
        // scenestategame.cpp:5645: a hit npc with tag 0x11 keeps the aimed point as the record's m_kPos (its damage number's point)
        if (target.FixedBig && hitPoints != null) hitPoints[targetId] = pos;
        // FUN_14146b440: the record keeps every hit (AddDamage); none, nothing
        if (!hasHits || !effects) return;
        // FUN_14146c990 null-tests only the hit object; the kind is FUN_141bd19d0(owner), 0 without one
        int kind = hasOwner ? owner.Kind : 0;
        // FUN_14161ce60 (magicdata.cpp:2998, :2791): an owner the optimizer hides, neither effect
        if (switches.OwnerHidden?.Invoke(ownerId) == true) return;
        if (kind != 1 && sight.IsOutside(pos)) return;   // the point is kXform.m_Translate, the aimed hit point
        // IsUpdateEnabled 0 (:3009-3014, :2806-2814): the effectHit only for an owner or a hit object of kind 1
        bool hitShown = !switches.UpdateOff || kind == 1 || target.Kind == 1;
        // 0x73 on (:2790): no throttle (an empty name inserts nothing); off: c990's number and throttle (:3006, :3016-3022),
        // with own/pet hits isolated from other casters so party hits do not starve local hit effects
        bool hit = switches.Shutdown ? hitShown && damage.EffectHit.Length != 0
            : hitShown && throttle.TryPlay(targetId, damage.EffectHit, nowMs, HitEffectThrottle.IsOwn(kind));
        if (hit)
        {
            OwnTagMagics.AlongAxes(dir, out var ax, out var ay, out var az);
            into.Add(new DamageHitEffect(damage.EffectHit, 0, pos, ax, ay, az, kind));
        }
        if (damage.EffectRemain.Length != 0)
            into.Add(new DamageHitEffect(damage.EffectRemain, targetId, target.Position, Vector3.UnitX, Vector3.UnitY,
                Vector3.UnitZ, kind, !switches.Shutdown && RemainHidden(targetId, hit, damage, switches)));
    }

    /// <summary>With 0x73 off the effectRemain's request names the hit object, unless the effectHit's request (the attacker's)
    /// was made and is used again: hidden with a hit PC the optimizer hides, but for the damage's ignore flag.</summary>
    static bool RemainHidden(int targetId, bool hit, SkillAttackDamage damage, HitEffectSwitches switches) =>
        !hit && !damage.IgnoreOptimalHideDamageRemainEffect && switches.OwnerHidden?.Invoke(targetId) == true;

    /// <summary>
    /// The hit effects of a splash (mode 6, CSceneStateGame::OnSplashDamage, scenestategame.cpp:5728) or region skill
    /// (mode 5, OnRegionSkillDamage, scenestategame.cpp:7768) damage: per record whose hit object is in the field,
    /// CMagicService::FUN_14146bc80 @0x14146bc80 (magicdata.cpp:2844) with CContentShutdown 0x73 off. The record's caster is the
    /// object hit and its owner the packet's (mode 6 has none: 0); FUN_14146c990 gives (first, second) and the owner's kind
    /// (FUN_141bd19d0, 0 without an object). first plays the effectHit at the hit object's position with no rotation (scale 1,
    /// DAT_143a09600), through the object's throttle; second the effectRemain on the object. A record without hits plays
    /// alike (bc80 does not read them). The caller drops a mode 5 packet whose region skill object is gone.
    /// An npc with property tag 0x1d (<paramref name="anchors"/>) has the effectHit at the record's point (+0x78, bc80 at
    /// 0x14146be67) instead. Mode 5 sets it to the anchor box center nearest the record's origin (scenestategame.cpp:7800,
    /// 0x14171e3ba), and an npc with no anchors ends the whole packet there (the targets after it play nothing). Mode 6's
    /// CSplashDamageRecord::Init (0x14175b1c0) fills only +0x60 and +0x6c, so the point stays the ctor's Point3::ZERO: the
    /// effect plays at the world origin. That is a client quirk, kept as is.
    /// Outside the sight range (<paramref name="sight"/>) at the effectHit's point with an owner kind other than 1, the record
    /// plays nothing (FUN_14146c990), and its throttle is not touched. <paramref name="switches"/> as for
    /// <see cref="Records"/> (the hide, then the sight, then the update test). With CContentShutdown 0x73 on, bc80's other
    /// branch (magicdata.cpp:2881-2918) has no owner hide, sight or throttle test: a hit PC the optimizer hides (its vfunc_25) plays
    /// nothing, else the effectHit plays (with the update off only for an owner or a hit object of kind 1) and the effectRemain,
    /// both named after the owner, so a hidden owner takes their parts (<see cref="DamageHitEffect.OwnerHidden"/>).
    /// Not here: the region object's own PlayHitEffect plays as the packet is read (RegionSkills.PlayHit), and the hit object's
    /// vf35_End after the effects is the combat layer's (CNpc::vfunc_35's death push and tag 0x1d point, PC::vfunc_35's hit
    /// state: <see cref="Ms2.Ui.OwnCallHits"/>).
    /// </summary>
    public static int SplashRecords(SkillDamage d, SkillAttackDamage damage, DamageHitFind find, HitEffectThrottle throttle,
        uint nowMs, List<DamageHitEffect> into, DamageHitAnchors anchors = null, List<Vector3> anchorScratch = null,
        FieldSight sight = default, HitEffectSwitches switches = default)
    {
        if (d.Mode is not (5 or 6) || damage == null || d.Targets == null) return 0;
        int n = into.Count;
        int kind = d.Mode == 5 && find(d.OwnerId, out var owner) ? owner.Kind : 0;
        foreach (var t in d.Targets)
        {
            if (!find(t.TargetId, out var target)) continue;
            var at = target.Position;
            if (anchors != null)
            {
                anchorScratch ??= new List<Vector3>();
                if (anchors(t.TargetId, anchorScratch))
                {
                    if (d.Mode == 6) at = Vector3.Zero;
                    else if (!Nearest(anchorScratch, t.Origin.ToVector3(), out at)) break;
                }
            }
            bool hitShown = !switches.UpdateOff || kind == 1 || target.Kind == 1;
            bool hit, ownerHidden = false;
            if (switches.Shutdown)
            {
                if (switches.OwnerHidden?.Invoke(t.TargetId) == true) continue;   // the hit PC's vfunc_25 (:2882-2884)
                ownerHidden = switches.OwnerHidden?.Invoke(d.OwnerId) == true;
                hit = hitShown && damage.EffectHit.Length != 0;
            }
            else
            {
                if (switches.OwnerHidden?.Invoke(d.OwnerId) == true) continue;   // c990 :2998 (the owner 0 is no PC)
                if (kind != 1 && sight.IsOutside(at)) continue;
                hit = hitShown && throttle.TryPlay(t.TargetId, damage.EffectHit, nowMs, HitEffectThrottle.IsOwn(kind));
            }
            if (hit)
                into.Add(new DamageHitEffect(damage.EffectHit, 0, at, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, kind,
                    ownerHidden && !damage.IgnoreOptimalHideDamageHitEffect));
            if (damage.EffectRemain.Length != 0)
                into.Add(new DamageHitEffect(damage.EffectRemain, t.TargetId, target.Position, Vector3.UnitX, Vector3.UnitY,
                    Vector3.UnitZ, kind, switches.Shutdown ? ownerHidden && !damage.IgnoreOptimalHideDamageRemainEffect
                        : RemainHidden(t.TargetId, hit, damage, switches)));
        }
        return into.Count - n;
    }

    /// <summary>The point of <paramref name="points"/> nearest <paramref name="from"/> (the first of equals); false when empty.</summary>
    internal static bool Nearest(List<Vector3> points, Vector3 from, out Vector3 best)
    {
        best = from;
        float bestSq = float.MaxValue;
        for (int i = 0; i < points.Count; i++)
        {
            float sq = Vector3.DistanceSquared(points[i], from);
            if (sq < bestSq) { bestSq = sq; best = points[i]; }
        }
        return points.Count != 0;
    }

    /// <summary>
    /// The center of a &lt;nodeCollisions&gt; box (CNpc::BuildCollision, CBoxCollision with bounds (-vx/2, -vy/2, 0) to
    /// (vx/2, vy/2, vz) moved by the row's offset) placed by vfunc_50 at its node's world transform, rotation only and scale 1
    /// (vfunc_2): <paramref name="nodeRotation"/> * (offset + (0, 0, vz/2)) + <paramref name="nodePosition"/>, client space.
    /// </summary>
    public static Vector3 NodeBoxCenter(Vector3 volume, Vector3 offset, Quaternion nodeRotation, Vector3 nodePosition) =>
        Vector3.Transform(offset + new Vector3(0, 0, volume.Z * 0.5f), nodeRotation) + nodePosition;

    /// <summary>
    /// FUN_14145e1a0 @0x14145e1a0 (magicdata.cpp:848) from the target (nFrom) to the owner (nTo): the point starts at the
    /// target's position plus its extent. With the owner: the height is the smaller extent z times 1 + FUN_14109ace0() * 0.2
    /// (a CRT rand in [-1, 1]) above the target's position, and the direction by the attack's "direction": 3 the packet's
    /// when movedistance is not 0, else the owner's forward, unit; 4 the same negated; 2 -((target - owner) x up), unit; 1
    /// (target - owner) x up, unit; else the owner's forward. Then the target's vf38_Trace (<paramref name="trace"/>,
    /// GameObject::vfunc_38, a pick of its own model along the direction within 2000, magicdata.cpp:896) moves the point
    /// onto its model; without a hit it stays.
    /// An npc hit object with property tag 0x11 (<see cref="DamageHitObject.FixedBig"/>, bAttach) starts at the packet's point
    /// instead (the incoming <paramref name="pos"/>): with the owner the direction is the owner's forward, unit, and the point
    /// goes up by the owner's extent z times 1 + FUN_14109ace0() * 0.2, then vf38_Trace runs with range 0: every pick hit fails
    /// its distance check but the best point starts as the first hit, so a hit returns that point; only when the trace
    /// returns its start (no hit) does the point go 100 along the direction (:900-905). Without the owner the point stays the
    /// packet's.
    /// </summary>
    internal static void Aim(int targetId, in DamageHitObject target, bool hasOwner, in DamageHitObject owner, int direction,
        float moveDistance, Func<int> rand, DamageHitTrace trace, ref Vector3 pos, ref Vector3 dir)
    {
        if (target.FixedBig)
        {
            if (!hasOwner) return;
            SkillHit.Axes(owner.RotZ, out var fwd, out _);
            dir = SkillHit.Unitize(fwd);
            pos += new Vector3(0, 0, owner.Extent.Z * (1f + (-1f + 2f * rand() / 32767f) * 0.2f));
            var hit = trace != null ? trace(targetId, dir, pos, 0f) : pos;
            if (hit == pos) hit += dir * 100f;
            pos = hit;
            return;
        }
        pos = target.Position + target.Extent;
        if (!hasOwner) return;
        float height = MathF.Min(target.Extent.Z, owner.Extent.Z);
        height *= 1f + (-1f + 2f * rand() / 32767f) * 0.2f;
        pos = target.Position + new Vector3(0, 0, height);
        dir = AimDirection(target, hasOwner, owner, direction, moveDistance, dir);
        if (trace != null) pos = trace(targetId, dir, pos, 2000f);
    }

    /// <summary><see cref="Aim(int, in DamageHitObject, bool, in DamageHitObject, int, float, Func{int}, DamageHitTrace, ref Vector3, ref Vector3)"/>
    /// with no trace (it returns its start).</summary>
    internal static void Aim(in DamageHitObject target, bool hasOwner, in DamageHitObject owner, int direction, float moveDistance,
        Func<int> rand, ref Vector3 pos, ref Vector3 dir) =>
        Aim(0, target, hasOwner, owner, direction, moveDistance, rand, null, ref pos, ref dir);

    /// <summary>
    /// The direction part of <see cref="Aim"/> (no draws): the record's direction after FUN_14145e1a0 from the packet's
    /// <paramref name="packetDir"/>. Without the owner it stays; a fixed big monster takes the owner's forward, unit; else by
    /// the attack's direction as Aim says. CNpc::vfunc_33 builds the npc's hit basis from it (<see cref="NpcDeathPush.Basis"/>).
    /// </summary>
    public static Vector3 AimDirection(in DamageHitObject target, bool hasOwner, in DamageHitObject owner, int direction,
        float moveDistance, Vector3 packetDir)
    {
        if (!hasOwner) return packetDir;
        SkillHit.Axes(owner.RotZ, out var forward, out _);
        if (target.FixedBig) return SkillHit.Unitize(forward);
        return direction switch
        {
            3 => SkillHit.Unitize(moveDistance != 0f ? packetDir : forward),
            4 => SkillHit.Unitize(moveDistance != 0f ? -packetDir : -forward),
            2 => -UnitCross(target.Position - owner.Position, Vector3.UnitZ),
            1 => UnitCross(target.Position - owner.Position, Vector3.UnitZ),
            _ => SkillHit.Unitize(forward),
        };
    }

    /// <summary>
    /// WorldService::GetObjectKind (FUN_141bd19d0, vfunc_58) of a field object: MyPC::vfunc_58 1 (mypc.cpp:1247), PCBase::vfunc_58 3
    /// for another PC (pcbase.cpp:1092), CNpc::vfunc_58 6 for a boss (CNpcData::IsBoss) else 5
    /// (unit_14108e1e0_npcactorandvibrate.cpp:654), CPet::vfunc_58 (unit_140b0f4c0_petactor.cpp:375-381) 2 for a pet whose
    /// owner is MyPC (<paramref name="petOfSelf"/>, class 0x6200004) else 4. No object is 0.
    /// </summary>
    public static int KindOf(bool self, HitKind kind, bool boss, bool petOfSelf = false) =>
        self ? 1 : kind switch { HitKind.Pc => 3, HitKind.Npc => boss ? 6 : 5, _ => petOfSelf ? 2 : 4 };

    /// <summary>
    /// An npc's vfunc_37 (PCBase's, pcbase.cpp:958, CNpc keeps it): CNpc::vfunc_51 (unit_14108e1e0_npcactorandvibrate.cpp:2215),
    /// with all three collision offsets 0 GameObject::vfunc_51's (0, 0, vfunc_43's height, 0 here), else (width, depth,
    /// height offset) turned by MakeZRotation(DirectionToNegYawRadians(forward) + pi), counter-clockwise by rotZ - 180 degrees;
    /// then plus <paramref name="halfBox"/> (half the box's height) in z. An npc bound to an owner whose actor is here
    /// (m_nF20, :2217-2222) has <paramref name="bound"/>, the owner's position minus its own, as the offset, unturned.
    /// <paramref name="lift"/> is vfunc_43's height (m_unk_108, <see cref="HitCandidate.Lift"/>): GameObject::vfunc_51's z
    /// (gameobject.cpp:1044-1049) and added to the height offset (:2231); the bound offset does not take it.
    /// </summary>
    public static Vector3 NpcExtent(Vector3 offset, float rotZ, float halfBox, Vector3? bound = null, float lift = 0f)
    {
        if (bound is { } b) return new Vector3(b.X, b.Y, b.Z + halfBox);
        if (offset == Vector3.Zero) return new Vector3(0, 0, lift + halfBox);
        float a = (rotZ - 180f) * 3.1415927f / 180f, s = MathF.Sin(a), c = MathF.Cos(a);
        return new Vector3(c * offset.X - s * offset.Y, s * offset.X + c * offset.Y, offset.Z + lift + halfBox);
    }

    /// <summary>
    /// vfunc_37 of a hit candidate (GameObject's zero; PCBase::vfunc_37 @0x14166bcc0, pcbase.cpp:958-965, which CNpc keeps):
    /// vfunc_51's offset plus half the height of vfunc_26's box. An npc's offset is <see cref="NpcExtent"/>'s at
    /// <paramref name="rotZ"/>; a PC's is (0, 0, m_unk_108). A riding PC's vfunc_26 is its ridee's box (PCBase::vfunc_26
    /// @0x14166bd70), so the half height is the ridee's (<see cref="HitCandidate.RideeHeight"/>), and none while the ridee
    /// has no box.
    /// </summary>
    public static Vector3 Extent(in HitCandidate o, float rotZ)
    {
        float half = (o.Riding ? o.RideeHeight : o.Body.MaxZ - o.Body.MinZ) * 0.5f;
        if (o.Kind != HitKind.Npc) return new Vector3(0, 0, o.Lift + half);
        return NpcExtent(o.CollisionOffset, rotZ, half, o.BoundOffset, o.Lift);
    }

    /// <summary>efd::Point3::UnitCross: the cross product, unit (zero stays zero).</summary>
    static Vector3 UnitCross(Vector3 a, Vector3 b) => SkillHit.Unitize(Vector3.Cross(a, b));
}
