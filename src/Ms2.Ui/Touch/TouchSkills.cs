using System.Numerics;
using Ms2.Ui.Skills;

namespace Ms2.Ui.Touch;

/// <summary>How a skill is aimed, from its data.</summary>
public enum TouchAim : sbyte
{
    /// <summary>On the caster (a buff, a party skill, an area around the caster): no direction.</summary>
    Self,
    /// <summary>By direction, and the client's target pick may turn it (autoTargeting).</summary>
    Pick,
    /// <summary>By direction only.</summary>
    Face,
    /// <summary>On the ground at a fixed distance ahead of the caster.</summary>
    Ground,
    /// <summary>The caster moves in the direction.</summary>
    Move,
    /// <summary>Runs while the key is held.</summary>
    Channel,
    /// <summary>Grows while the key is held and goes off when it is let go.</summary>
    Charge,
    /// <summary>Steered by the move input while it runs (magicControlEnable).</summary>
    Guide,
}

/// <summary>What the touch controls need to know of a skill level: its aim and, for a ground skill, the furthest landing spot
/// ahead of the caster and its radius (client units).</summary>
public readonly record struct TouchSkill(TouchAim Aim, float Ahead, float Radius)
{
    /// <summary>The finger's use of a slot with this skill. A drag aims only where a direction changes the cast. A skill that
    /// casts again while its key is held (keyIsDown) stays <see cref="TouchUse.Aim"/>: a finger that rests repeats it, one that
    /// drags aims it.</summary>
    public TouchUse Use => Aim switch
    {
        TouchAim.Channel or TouchAim.Charge => TouchUse.Held,
        TouchAim.Self => TouchUse.Press,
        _ => TouchUse.Aim,
    };
}

/// <summary>
/// Port extension, not in the client: reads a skill's kind for the touch controls out of the client's own skill data. The client
/// has no free ground point: a ground skill lands where its cube magic path's fire offset puts it (<see cref="MagicPathMove.FireOffset"/>),
/// turned with the caster, so aiming one is choosing the direction.
/// </summary>
public static class TouchSkills
{
    /// <summary>The radius shown for a landing spot whose attack has no round range: one cube.</summary>
    public const float CubeRadius = 150f;
    /// <summary>The attack range's applyTarget value for enemies.</summary>
    const int Enemies = 1;

    public static TouchSkill Of(SkillData skill, int level, MagicPathTable paths)
    {
        if (skill?.GetLevelData(level) is not { } l) return default;
        bool moves = false, hostile = false, cube = false;
        float ahead = 0f, radius = 0f;
        foreach (var m in l.Motions)
        {
            moves |= m.MoveDistance != 0f;
            foreach (var a in m.Attacks)
            {
                hostile |= a.Range.ApplyTarget == Enemies;
                if (a.CubeMagicPathId == 0) continue;
                cube = true;
                if (paths?.Get((uint)a.CubeMagicPathId, 0) is not { } p || (radius != 0f && p.FireOffset.Y <= ahead)) continue;
                ahead = p.FireOffset.Y;
                radius = a.Range.Shape == 2 && a.Range.Distance > 0f ? a.Range.Distance : CubeRadius;
            }
        }
        var aim = skill.MagicControlEnable != 0 ? TouchAim.Guide
            : l.Combo.ChargingSkill ? TouchAim.Charge
            : skill.Continue ? TouchAim.Channel
            : moves ? TouchAim.Move
            : hostile ? skill.AutoTargeting != 0 ? TouchAim.Pick : TouchAim.Face
            : cube && ahead > 0f ? TouchAim.Ground : TouchAim.Self;
        return aim == TouchAim.Ground ? new(aim, ahead, radius) : new(aim, 0f, 0f);
    }
}
