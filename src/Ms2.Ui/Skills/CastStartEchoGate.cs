namespace Ms2.Ui.Skills;

/// <summary>
/// Which SkillUse packets of one caster insert a no-sequence level's cast-start effect (StateSkill::PlayCastStartEffect,
/// stateskill.cpp:1820-1838).
/// The client inserts it on every SkillUse and every SkillSync: CSceneStateGame::OnSkillUse (scenestategame.cpp:3297-3341)
/// builds a record from each packet and calls PCBase::FUN_141673b40 with no check, and PlayCastStartEffect's only gate,
/// FUN_1417f4bc0 (stateskill.cpp:2790-2808), is a sight-range cull. Retail and the KMS fork send one SkillUse per cast.
/// Keeping one insert per cast id and motion is a deliberate deviation from the client for the upstream GMS2 server, which
/// broadcasts every player cast twice (Actor.CastSkill, then SkillHandler): without it the effect and its sound play twice.
/// A sync always inserts, as the client does, and leaves the stored key alone.
/// </summary>
public struct CastStartEchoGate
{
    long castId;
    int motion;
    bool any;

    /// <summary>True when this packet inserts the effect: always for a sync; for a SkillUse unless the previous SkillUse of
    /// the caster carried the same cast id and motion.</summary>
    public bool Take(long id, int m, bool sync)
    {
        if (sync) return true;
        if (any && id == castId && m == motion) return false;
        castId = id; motion = m; any = true;
        return true;
    }
}
