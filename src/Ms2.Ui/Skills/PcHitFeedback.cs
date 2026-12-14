using System;

namespace Ms2.Ui.Skills;

/// <summary>
/// What a hit on a PC shows besides its state change: the colour flash (PC::vfunc_33 @0x141652080, pc.cpp:953-954; vfunc_35
/// @0x141652e20, :1074-1075) and the hit action's random name (PCActionList::RandomIndex, actioncontainer.cpp:146).
/// </summary>
public static class PcHitFeedback
{
    /// <summary>The flash's CColorBoostData: scale DAT_1439f8210, duration DAT_1439f8214, accumulation ratio DAT_1439f8218
    /// (0.7, 0.1, 0.1), added with PCBase::AddColorBoost (pcbase.cpp:2947), which also adds it to the ridee.</summary>
    public const float BoostScale = 0.7f, BoostDuration = 0.1f, BoostAccumRatio = 0.1f;

    /// <summary>
    /// Whether a skill or splash record on a PC adds the flash: inside the reaction's block, a total below 0 or a push
    /// (the StateGrabTarget push of <see cref="HitReaction.Decide"/>), whether the PC reacts or not (the super armor and
    /// the invincible time do not stop it). A dot's flash (vfunc_34, pc.cpp:990-992) has no test.
    /// </summary>
    public static bool Flashes(SkillAttackDamage attack, long totalDamage, int state, bool ground)
    {
        if (totalDamage < 0) return true;
        return GrabPush(attack, state, ground);
    }

    /// <summary>
    /// bPush of PC::vfunc_33 (pc.cpp:900-906) and vfunc_35 (:1022-1029): the PC is in StateGrabTarget (0x2b) and the attack
    /// pushes without grabTargetType 1, or has grabTargetType 2. Read off the state before the record's change.
    /// </summary>
    public static bool GrabPush(SkillAttackDamage attack, int state, bool ground) =>
        attack != null && state == HitReaction.StateGrabTarget
        && ((attack.GetPush(ground) != 0 && attack.GrabTargetType != 1) || attack.GrabTargetType == 2);

    /// <summary>PCActionList::RandomIndex: -1 for a list with no names, else rand() % count.</summary>
    public static int RandomIndex(int count, Func<int> rand) => count <= 0 ? -1 : rand() % count;
}
