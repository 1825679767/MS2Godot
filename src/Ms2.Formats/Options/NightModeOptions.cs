namespace Ms2.Formats.Options;

/// <summary>
/// Port extension, the Sound tab's night mode: a compressor on the Master bus, so a loud hit or boss cry does not drown
/// speech and quiet sounds at a low volume. Off is the sound before the option. The engine's compressor
/// (AudioEffectCompressor) measures each frame's peak over the threshold, scales that dB excess by 2.08136898 before the
/// ratio, and smooths it with the attack and release times; <see cref="SteadyGainDb"/> is that gain for a held level, so
/// the parameters below are chosen for the curve the engine plays, not for the ratio's name.
/// </summary>
public static class NightModeOptions
{
    /// <summary>The settings key (<c>[render] night_mode</c>, <c>MS2_NIGHT_MODE</c>).</summary>
    public const string Key = "night_mode";

    /// <summary>Peaks above -18 dBFS are turned down.</summary>
    public const float ThresholdDb = -18f;
    /// <summary>The engine ratio 1.5, which plays as about 3.3:1 above the threshold (<see cref="EffectiveRatio"/>).</summary>
    public const float Ratio = 1.5f;
    /// <summary>Make-up gain: what stays under the threshold (speech, ambience) comes back 6 dB louder.</summary>
    public const float MakeupDb = 6f;
    /// <summary>1 ms attack, short enough to catch a hit's first transient.</summary>
    public const float AttackUs = 1000f;
    /// <summary>200 ms release: the gain comes back between hits without pumping speech.</summary>
    public const float ReleaseMs = 200f;

    /// <summary>The engine's factor on the dB excess before the ratio (audio_effect_compressor.cpp).</summary>
    public const float EngineOverFactor = 2.08136898f;

    /// <summary>The output level for a held input level <paramref name="inputDb"/> (dBFS) once attack and release settled:
    /// the input plus make-up gain, minus the engine's reduction of the excess over the threshold.</summary>
    public static float SteadyGainDb(float inputDb, float thresholdDb = ThresholdDb, float ratio = Ratio, float makeupDb = MakeupDb)
    {
        float over = MathF.Max(0f, EngineOverFactor * (inputDb - thresholdDb));
        return inputDb - over * (ratio - 1f) / ratio + makeupDb;
    }

    /// <summary>The input-to-output slope above the threshold as a ratio (input dB per output dB) for the engine
    /// ratio <paramref name="ratio"/>; infinite or negative slopes (engine ratio ~1.93 and up) return
    /// <see cref="float.PositiveInfinity"/>.</summary>
    public static float EffectiveRatio(float ratio = Ratio)
    {
        float slope = 1f - EngineOverFactor * (ratio - 1f) / ratio;
        return slope <= 0f ? float.PositiveInfinity : 1f / slope;
    }
}
