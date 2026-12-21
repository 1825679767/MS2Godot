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
    /// <summary>0.2 ms attack: the gain is down within a hit's first transient, so the make-up gain does not land on it
    /// first (1 ms let a near full-scale hit through louder than it came in for ~2 ms).</summary>
    public const float AttackUs = 200f;
    /// <summary>200 ms release: the gain comes back between hits without pumping speech.</summary>
    public const float ReleaseMs = 200f;

    /// <summary>The fade in and out of a toggle (the compressor's Mix from 0 to 1 and back), so turning it on or off
    /// changes the gain smoothly instead of clicking.</summary>
    public const float RampSeconds = 0.1f;

    /// <summary>The longest frame one ramp step counts (1/60 s): a long frame right after a toggle (the options dialog's
    /// own save and close) would otherwise take most of the ramp in one step and click, so a ramp is always at least
    /// RampSeconds * 60 = 6 frames, and longer in time below 60 fps.</summary>
    public const float MaxRampStepSeconds = 1f / 60f;

    /// <summary>The compressor's Mix one frame of <paramref name="deltaSeconds"/> later on its way from
    /// <paramref name="mix"/> to <paramref name="target"/>: moves at most 1 / RampSeconds per second of the frame, the frame
    /// clamped to <see cref="MaxRampStepSeconds"/>, and never past the target.</summary>
    public static float RampStep(float mix, float target, double deltaSeconds)
    {
        float step = (float)Math.Clamp(deltaSeconds, 0.0, MaxRampStepSeconds) / RampSeconds;
        return mix < target ? MathF.Min(target, mix + step) : MathF.Max(target, mix - step);
    }

    /// <summary>The lowest threshold <see cref="ThresholdFor"/> gives (the main volume at 0 or near it).</summary>
    public const float MinThresholdDb = -60f;

    /// <summary>The threshold for the main volume <paramref name="mainVolume"/> (0..1, the main step over 10). The main
    /// volume scales every category bus, which come before Master's effects, so the compressor hears the mix that much
    /// quieter: the threshold moves down with it and a quiet main volume compresses the same content as a full one.</summary>
    public static float ThresholdFor(float mainVolume)
    {
        if (!(mainVolume > 1e-3f)) return MinThresholdDb;
        return MathF.Max(MinThresholdDb, ThresholdDb + 20f * MathF.Log10(MathF.Min(mainVolume, 1f)));
    }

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
