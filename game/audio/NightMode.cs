using Godot;
using Ms2.Formats.Options;

namespace Ms2Godot;

/// <summary>
/// Port extension, the Sound tab's night mode (<see cref="NightModeOptions"/>): an AudioEffectCompressor first on the
/// Master bus while <see cref="Settings.NightMode"/> is on, none while off (the sound before the option). Our effect is
/// found by reference, so other Master effects keep their places. Set when the option changes, never per frame; the
/// compressor runs on the audio thread only.
/// </summary>
public static class NightMode
{
    static AudioEffectCompressor compressor;

    /// <summary>Adds or removes the compressor for <see cref="Settings.NightMode"/>. Main thread only.</summary>
    public static void Apply()
    {
        int at = Index();
        if (Settings.NightMode)
        {
            if (at >= 0) return;
            compressor ??= new AudioEffectCompressor
            {
                Threshold = NightModeOptions.ThresholdDb,
                Ratio = NightModeOptions.Ratio,
                Gain = NightModeOptions.MakeupDb,
                AttackUs = NightModeOptions.AttackUs,
                ReleaseMs = NightModeOptions.ReleaseMs,
            };
            AudioServer.AddBusEffect(0, compressor, 0);
        }
        else if (at >= 0) AudioServer.RemoveBusEffect(0, at);
    }

    /// <summary>True while the compressor is on the Master bus.</summary>
    public static bool On => Index() >= 0;

    /// <summary>The compressor's place on the Master bus, -1 when absent.</summary>
    public static int Index()
    {
        if (compressor == null) return -1;
        int n = AudioServer.GetBusEffectCount(0);
        for (int i = 0; i < n; i++)
            if (AudioServer.GetBusEffect(0, i) == compressor) return i;
        return -1;
    }
}
