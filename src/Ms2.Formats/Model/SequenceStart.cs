namespace Ms2.Formats.Model;

/// <summary>
/// How a body's new sequence starts, as NiActorManager changes its target animation (Player.PlaySequence): a cut, or the KFM's
/// transition from the current sequence (NiKFMTool::GetTransition, NiActorManager.cpp:624), whose BLEND holds the destination's
/// first frame for its duration (NiControllerSequence::StartBlend, m_bHoldDestFrame, NiControllerSequence.cpp:1096-1117) while
/// the source eases out.
/// </summary>
public static class SequenceStart
{
    /// <summary>The start takes no transition: forced (PlayAnimation's bForce, NiActorManager::SetTargetAnimation's Reset at
    /// exe 0x1409a20a0, so the next Update activates the sequence at once), the body's first sequence, or the one playing
    /// again.</summary>
    public static bool Cuts(string current, string name, bool forced) => forced || string.IsNullOrEmpty(current) || name == current;

    /// <summary>The crossfade a remote PC's cast takes (RemotePc.PlaySkill).</summary>
    public const double RemoteCastBlend = 0.05;

    /// <summary>A remote PC's or ridee's cast start (StateSkill::FUN_1417f0940, stateskill.cpp:2241-2250, the same state as the
    /// own PC's): no blend when it <see cref="Cuts"/> (bNoBlend forced, the first sequence or the one playing again), else
    /// <see cref="RemoteCastBlend"/>.</summary>
    public static double RemoteCast(string current, string name, bool forced) => Cuts(current, name, forced) ? 0 : RemoteCastBlend;

    /// <summary>The seconds the destination holds its first frame under <paramref name="transition"/> (null: a cut, 0).</summary>
    public static float Hold(KfmFile.Transition transition) =>
        transition is { Type: KfmFile.TransitionType.Blend } ? transition.Duration : 0f;
}
