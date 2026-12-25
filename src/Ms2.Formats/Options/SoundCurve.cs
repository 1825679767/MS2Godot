namespace Ms2.Formats.Options;

/// <summary>
/// Port extension, the Sound tab's "softer low volume steps". The client's volume of a category is a straight line over the
/// saved steps: step * main step / 100 (CGameOption::GetCategoryVolume, gameoptionstruct.cpp:2757-2783), so step 1 is still
/// -20 dB and the upper half of the slider changes the loudness by only 6 dB. With the option on, that fraction goes through
/// a power curve first: 0 stays silent, 1 (steps 10 and 10) stays exactly as loud, and every step between is quieter than
/// before (step 5 of 10: -6.0 dB before, -10.8 dB now; step 1: -20 dB, -36 dB). The saved steps (0 to 10, GameOption.xml) are
/// the client's own either way. Off (the default) is the straight line, bit for bit.
/// </summary>
public static class SoundCurve
{
    /// <summary>The settings key (<c>[render] soft_volume_steps</c>, <c>MS2_SOFT_VOLUME_STEPS</c>).</summary>
    public const string Key = "soft_volume_steps";

    /// <summary>The power the fraction is raised to.</summary>
    public const float Exponent = 1.8f;

    /// <summary>The player's choice (set from the settings when they load and when the row changes). One value for the
    /// whole game, like <see cref="SoundMix.Shared"/>.</summary>
    public static bool Soft { get; set; }

    /// <summary>The loudness fraction (0..1) the client plays for the same steps: <paramref name="linear"/> itself while
    /// <see cref="Soft"/> is off.</summary>
    public static float Gain(float linear) => Gain(linear, Soft);

    public static float Gain(float linear, bool soft)
    {
        if (!soft || !(linear > 0f)) return soft ? 0f : linear;
        return linear >= 1f ? linear : MathF.Pow(linear, Exponent);
    }
}
