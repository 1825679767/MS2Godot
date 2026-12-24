namespace Ms2.Formats.Options;

/// <summary>
/// Port extension, the Sound tab's loud sound limiter: the engine's hard limiter (AudioEffectHardLimiter) last on the Master
/// bus. The original sums every sound linearly, so a boss cry, a crowd's skills and a fanfare together go over full scale and
/// clip. The limiter looks ahead and turns the gain down smoothly only where a peak would cross the ceiling; sound that stays
/// under it passes with no change of level (its look-ahead delays it by <see cref="DelayMs"/>). On by default; off is the
/// original's raw mix. The engine's older AudioEffectLimiter is deprecated (its soft clip bends the level well below the
/// threshold), so it is not used.
/// </summary>
public static class MasterLimiterOptions
{
    /// <summary>The settings key (<c>[render] master_limiter</c>, <c>MS2_MASTER_LIMITER</c>).</summary>
    public const string Key = "master_limiter";

    /// <summary>The highest level the output reaches, in dB (the engine's range -24 to 0; its default -0.3 keeps an
    /// inter-sample peak under full scale as well).</summary>
    public const float CeilingDb = -0.3f;

    /// <summary>No gain before the limiter: a sound's level is untouched below the ceiling.</summary>
    public const float PreGainDb = 0f;

    /// <summary>Seconds the gain reduction takes to release (the engine's range 0.01 to 3; its default 0.1).</summary>
    public const float ReleaseSeconds = 0.1f;

    /// <summary>The look-ahead delay the limiter adds to everything on Master, in milliseconds (measured with
    /// game/tests/master_limiter.tscn, printed by the check).</summary>
    public const float DelayMs = 2f;
}
