using System;
using System.Collections.Generic;
using System.Numerics;
using Ms2.Net.Packets;

namespace Ms2.Ui.Skills;

/// <summary>
/// GameObject::GenerateSerialId @0x14123cec0 (gameobject.cpp:703): the object id in the high 32 bits over one counter shared by
/// every object (a function static, counted up before use).
/// </summary>
public sealed class SerialIds
{
    uint counter;

    public long Next(int objectId) => (long)(((ulong)(uint)objectId << 32) | ++counter);
}

/// <summary>An own cast's attacks as its motion reaches their points, and the damage send each one makes.</summary>
public static class SkillAttackFire
{
    /// <summary>CSkillRecord::GetAttackDataAt (skillrecord.cpp:370): SkillLevelData::GetAttack of the record's motion; null past the end.</summary>
    public static SkillAttackData AttackAt(CastRecord r, int attack)
    {
        var motions = r?.Level?.Motions;
        if (motions == null || r.Motion >= motions.Count || attack < 0) return null;
        var list = motions[r.Motion].Attacks;
        return attack < list.Count ? list[attack] : null;
    }

    /// <summary>
    /// StateSkill::FireFirstAttack @0x1417ea920 (stateskill.cpp:1844), which MyPC::vfunc_102 (mypc.cpp:1219-1226) runs for a
    /// started cast whose level has no sequence (no skill state): with the record's current attack (GetCurrentAttackData, its
    /// m_nAttackIndex) FUN_1417ecce0 fires attack 0. The attack to fire, -1 for a level with a sequence or no current attack.
    /// </summary>
    public static int FirstAttack(CastRecord r)
    {
        if (r?.Level == null || r.Level.HasSequenceName || AttackAt(r, r.AttackIndex) == null) return -1;
        return 0;
    }

    /// <summary>
    /// StateSkill::FireAttacksAtPoint @0x1417f0f10 (stateskill.cpp:2272): from the current attack, every attack in a row whose
    /// point is set and equal to the first's fires (FireCurrentAttack, m_nAttack++). The count it fires; 0 without a point.
    /// The caller has already checked the text key against the current attack's point (StateSkill::TextKeyEvent,
    /// stateskill.cpp:980). The record's m_n9c stop (:2276) is the caller's (<see cref="SkillCast.QueuedCharge"/>), and the loop
    /// flags m_b111 / m_bLoop set before it (:981-985) are <see cref="SkillLoop.OnAttackPoint"/>'s.
    /// </summary>
    public static int AttacksAtPoint(CastRecord r, int attack)
    {
        string point = null;
        int n = 0;
        for (;;)
        {
            var a = AttackAt(r, attack + n);
            if (a == null || string.IsNullOrEmpty(a.Point) || (point != null && point != a.Point)) return n;
            point = a.Point;
            n++;
        }
    }

    /// <summary>
    /// StateSkill::FUN_1417e93a0 (stateskill.cpp:1447) as the global client's cast check calls it (n60 1, attack 0) for a skill
    /// whose &lt;beginCondition target&gt; is set: over the level's motions, the area of attack 0 holds an object the caster may
    /// target by its "castTarget" kind (FUN_1417e95a0 :1477 with m_n60 set, no z offset).
    /// </summary>
    public static bool HasCastTarget(SkillLevelData level, Vector3 ownerPos, float ownerRotZ, ReadOnlySpan<HitCandidate> objects,
        Func<int> rand, List<HitCandidate> queried, List<int> hits, bool pkMode = false)
    {
        for (int m = 0; m < level.Motions.Count; m++)
        {
            if (level.Motions[m].Attacks.Count == 0) continue;
            var a = level.Motions[m].Attacks[0];
            if (a.Range.Shape is < 1 or > 4) continue;
            SkillHit.AreaPose(a, ownerPos, new Vector3(0, 0, ownerRotZ), out var pos, out var areaRot);
            var shape = SkillHitShape.Pose(a.Range, 0f, pos, areaRot);
            SkillHit.Query(objects, a.Range.CastTarget, a.Range.IgnoreNpcRanks, queried, pkMode);
            SkillHit.Detect(shape, pos, areaRot, a.Direction, a.Range.IncludeCaster != 0, false,
                System.Runtime.InteropServices.CollectionsMarshal.AsSpan(queried), rand, hits, a.Range, SkillHit.OwnerOf(objects));
            if (hits.Count != 0) return true;
        }
        return false;
    }

    /// <summary>
    /// StateSkill::FUN_1417ecce0 @0x1417ecce0 (stateskill.cpp:1326) for an own attack: the direction
    /// (GameObject::RotationToDirection of the record's rotation, gameobject.cpp:669), the area pick
    /// (StateSkill::PickAttackTargets @0x1417f3180 then FUN_1417e95a0, the caster at <paramref name="ownerPos"/> facing
    /// <paramref name="ownerRotZ"/>) and the mode 1 sub-mode 0 send with the record's cast id, position and send count.
    /// The area's z offset is the record's (CSkillRecord::FUN_141759ad0, PickAttackTargets stateskill.cpp:2580,
    /// <see cref="CastRecord.AreaZOffset"/>). Null when the attack is past the motion's end.
    /// The area pick first queries the objects the caster may target (<see cref="SkillHit.Query"/>, kind applyTarget, npc
    /// kinds applyTargetIgnoreNpcRanks: FUN_1417e95a0, stateskill.cpp:1176-1185) into <paramref name="queried"/>; an attack
    /// whose range is no shape 1-4 has no collision (CSkillCollisionManager::GetCached @0x141754580), so PickAttackTargets
    /// returns before any record and the send goes without targets. <paramref name="pkMode"/> is the field's pk mode
    /// (PC::vfunc_122's hostility).
    /// The record keeps the attack as its m_nAttackIndex (FireCurrentAttack, stateskill.cpp:2264).
    /// The castTarget kind (FUN_1417e95a0's m_n60) and the context's extra kind flags are 0 on this path, as here.
    /// Camera mode 10's direction (FUN_141489940: -UNIT_X through the record's full euler rotation) is left out: the FPS camera
    /// mode (CFPSCameraMode, camera.cpp:2039) is entered only by the developer camera keys and camera cubes no item installs
    /// (see <see cref="Ms2.Ui.Hud.OwnTagMagics"/>.Add).
    /// <paramref name="targetLimit"/> gives the attack's number of targets for the skill id (<see cref="SkillHit.TargetCount"/>);
    /// without it the row's count holds.
    /// STILL-OPEN: the magic models,
    /// SetTargetStartTicks and the record's attack ticks (m_mapC0) are not ported; the send is made whenever the caller is the
    /// own player (vfunc_108).
    /// </summary>
    public static SkillDamageRequest Fire(CastRecord r, int attack, Vector3 ownerPos, float ownerRotZ,
        ReadOnlySpan<HitCandidate> objects, Func<int> rand, Func<long> serial, List<HitCandidate> queried, List<int> hits,
        bool pkMode = false, Func<SkillAttackData, int, int> targetLimit = null)
    {
        var a = AttackAt(r, attack);
        if (a == null) return null;
        r.AttackIndex = attack;
        SkillHit.Axes(r.Rotation.Z, out var dir, out _);
        // the request keeps its target list: a new one per send
        var tags = new List<SkillDamageTarget>();
        List<int> picked = null;
        bool collision = true;
        if (!a.Arrow.IsNonTargetOne)
        {
            collision = a.Range.Shape is >= 1 and <= 4;
            if (collision)
            {
                var rot = new Vector3(0, 0, ownerRotZ);
                SkillHit.AreaPose(a, ownerPos, rot, out var pos, out var areaRot);
                var shape = SkillHitShape.Pose(a.Range, r.AreaZOffset(), pos, areaRot);
                SkillHit.Query(objects, a.Range.ApplyTarget, a.Range.IgnoreNpcRanks, queried, pkMode);
                SkillHit.Detect(shape, pos, areaRot, a.Direction, a.Range.IncludeCaster != 0, false,
                    System.Runtime.InteropServices.CollectionsMarshal.AsSpan(queried), rand, hits, a.Range, SkillHit.OwnerOf(objects));
                picked = hits;
            }
        }
        if (collision)
            SkillHit.PickTargets(a, AttackAt(r, r.AttackIndex)?.ArrowRecord ?? false, picked, rand, serial, tags, objects, pkMode,
                targetLimit?.Invoke(a, (int)r.Skill.Id));
        return new SkillDamageRequest(r.CastId, (byte)attack, r.Position, dir, r.SendCount, tags);
    }
}
