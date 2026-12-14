using System.Numerics;
using Ms2.Net.Packets;

namespace Ms2.Ui.Skills;

/// <summary>What the own PC's hit records read of the field.</summary>
public interface IOwnHitField
{
    /// <summary>The attack's damage data (SkillAttackData m_damage); null for an unknown skill, level, motion or attack.</summary>
    SkillAttackDamage AttackDamage(int skillId, short level, int motion, int attack);
    /// <summary>The attack's <see cref="SkillAttackData.ArrowRecord"/> (FUN_14175acc0).</summary>
    bool ArrowRecord(int skillId, short level, int motion, int attack);
    /// <summary>The owner's position and forward (FUN_141bd1200), when it is in the field.</summary>
    (Vector3 Pos, Vector3 Forward)? Owner(int objectId);
    /// <summary>The region skill object's skill and level (GetRegionSkillObject), when the field holds it.</summary>
    (int Skill, short Level)? RegionSkill(int regionId);
    /// <summary>
    /// PC::FUN_1416538d0's grabber (pc.cpp:2795-2826): the owner (FUN_141bd1200) when it is in the field, not dead
    /// (IsDead) and not stunned (FUN_1409709b0), and has grab nodes (HasGrabNodes); then its grab node nearest to
    /// <paramref name="pos"/> (PCBase::FindNearestGrabNode, pcbase.cpp:3126-3141: m_unk_bb8 in key order, the strictly
    /// nearest world translation). Null when any of it fails.
    /// </summary>
    string NearestGrabNode(int ownerId, Vector3 pos);
    /// <summary>PC::FUN_141660120's holder test (pc.cpp:2973-2987): the actor of <paramref name="holderId"/>
    /// (FUN_141bd1200) is a PC that rides a mount (GetRidee) and whose buffs have an enabled effect of event buff type 2
    /// (HasEnabledWithEventBuffType(2), <see cref="Ms2.Net.Replay.StunState.HeldByRidingPc"/>).</summary>
    bool HolderRidesWithEventBuff2(int holderId);
}

/// <summary>The damage record the client builds for one target of an OnSkillDamage packet that lands on the own PC.</summary>
/// <param name="Attack">GetAttackData's damage.</param>
/// <param name="Pos">m_ptPos.</param>
/// <param name="Dir">m_ptDir.</param>
/// <param name="HitRotZ">m_ptHit z.</param>
/// <param name="OwnerId">m_nOwnerId.</param>
/// <param name="Splash">A CSplashDamageRecord (modes 5 and 6), which the PC takes in vfunc_35, not vfunc_33.</param>
public readonly record struct OwnHitRecord(SkillAttackDamage Attack, Vector3 Pos, Vector3 Dir, float HitRotZ, int OwnerId,
    bool Splash = false);

/// <summary>
/// The own PC's hit records of an OnSkillDamage packet (CSceneStateGame::OnSkillDamage @0x14171c0b0) and the reaction each
/// gives. Mode 1 (FUN_14171cdf0, scenestategame.cpp:5607) builds a CDamageRecord for PC::vfunc_33
/// (<see cref="HitReaction.OnSkillHit"/>). Mode 5 (OnRegionSkillDamage @0x14171dc40) and mode 6 (OnSplashDamage
/// @0x14171e440, :5730) build a CSplashDamageRecord for PC::vfunc_35 (<see cref="HitReaction.OnSplashHit"/>).
/// Mode 3 (the dot record, PC::vfunc_34) takes no push and makes no record here: its state change is
/// <see cref="HitReaction.DotEntersHit"/> with the hit PC's buff (<see cref="HitReaction.DotHitImmuneBreak"/>).
/// </summary>
public static class OwnHitRecords
{
    /// <summary>CDamageRecord::GetTotalDamage (skillrecord.cpp:565): the sum of the record's hits.</summary>
    public static long Total(HitTarget t)
    {
        long total = 0;
        foreach (var h in t.Hits) total += h.Damage;
        return total;
    }

    /// <summary>
    /// The record of target <paramref name="t"/> of <paramref name="d"/>; false when the client builds none that reaches the
    /// PC. Mode 1: the packet's skill, level, motion and attack, its position, its direction only for an arrow record
    /// (FUN_14175acc0, SkillAttackData.ArrowRecord; otherwise FUN_14145e1a0 aims a local copy and the record's stays zero),
    /// its direction short as the hit facing (Init's ptHit, :5624) and its owner.
    /// Mode 5: none when the field has no region skill object of the packet's id (GetRegionSkillObject null: the handler
    /// returns); else the region's skill and level, motion 0 and the packet's attack, with the packet's owner.
    /// Mode 6: the packet's skill and level, motion 0 and attack 0, with owner 0 (Init's second argument).
    /// For both, the target's short vector is m_ptPos and its float vector m_ptDir; CSplashDamageRecord::Init
    /// (skillrecord.cpp:677) does not set m_ptHit, so the hit facing is the CDamageRecord ctor's zero.
    /// </summary>
    public static bool TryRecord(SkillDamage d, HitTarget t, IOwnHitField field, out OwnHitRecord record)
    {
        record = default;
        switch (d.Mode)
        {
            case 1:
            {
                var attack = field.AttackDamage(d.SkillId, d.Level, d.Motion, d.AttackPoint);
                if (attack == null) return false;   // CDamageRecord::Init failed
                var dir = field.ArrowRecord(d.SkillId, d.Level, d.Motion, d.AttackPoint) ? d.DirectionShort.ToVector3() : Vector3.Zero;
                record = new OwnHitRecord(attack, d.Position.ToVector3(), dir, d.DirectionShort.Z, d.OwnerId);
                return true;
            }
            case 5:
            {
                if (field.RegionSkill(d.RegionId) is not { } region) return false;
                var attack = field.AttackDamage(region.Skill, region.Level, 0, d.AttackPoint);
                if (attack == null) return false;   // CSplashDamageRecord::Init failed
                record = new OwnHitRecord(attack, t.Origin.ToVector3(), t.Direction, 0f, d.OwnerId, true);
                return true;
            }
            case 6:
            {
                var attack = field.AttackDamage(d.SkillId, d.Level, 0, 0);
                if (attack == null) return false;   // CSplashDamageRecord::Init failed: the handler returns
                record = new OwnHitRecord(attack, t.Origin.ToVector3(), t.Direction, 0f, 0, true);
                return true;
            }
        }
        return false;
    }

    /// <summary>The reaction of the PC (<paramref name="body"/>) to <paramref name="record"/>: PC::vfunc_35 for a
    /// splash record, else PC::vfunc_33. For <see cref="HitReaction.Change.Grab"/>, <paramref name="grabNode"/> is the
    /// grabber's node (StateDataGrabTarget's m_strNode) and the record's owner the grabber (m_nTarget).
    /// Being held by a riding PC (PC::FUN_141660120, @0x141660120, pc.cpp:2967-2988) is <see cref="HeldByRidingPc"/>.</summary>
    public static HitReaction.Change React(in OwnHitRecord record, long total, IHitBody body, IOwnHitField field, uint armor,
        bool invincible, bool ground, int resistLevel, StateHitData data, out string grabNode)
    {
        bool held = HeldByRidingPc(body, field);
        grabNode = HitReaction.GrabGates(record.Attack, body.ClientStateId, body.Riding, held)
            ? field.NearestGrabNode(record.OwnerId, body.FieldPosition) : null;
        var change = record.Splash
            ? HitReaction.OnSplashHit(body, record.Attack, total, armor, invincible, ground, resistLevel, record.Pos,
                record.Dir, field.Owner(record.OwnerId), data, grabNode, held)
            : HitReaction.OnSkillHit(body, record.Attack, total, armor, invincible, ground, resistLevel, record.Pos,
                record.Dir, record.HitRotZ, field.Owner(record.OwnerId), data, grabNode, held);
        if (change != HitReaction.Change.Grab) grabNode = null;
        return change;
    }

    /// <summary>PC::FUN_141660120 (@0x141660120, pc.cpp:2967-2988): the PC is in StateHold (0x20) and its holder
    /// (StateHold::FUN_1417cd0d0, the hold data's target) is a riding PC with an enabled event buff of type 2.</summary>
    public static bool HeldByRidingPc(IHitBody body, IOwnHitField field) =>
        body.ClientStateId == HitReaction.StateHold && body.HoldTargetId != 0
        && field.HolderRidesWithEventBuff2(body.HoldTargetId);
}
