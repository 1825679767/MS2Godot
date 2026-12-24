using Godot;
using Ms2.Formats.Options;

namespace Ms2Godot;

/// <summary>
/// The loud sound limiter (<see cref="MasterLimiterOptions"/>): an AudioEffectHardLimiter last on the Master bus while
/// <see cref="Settings.MasterLimiter"/> is on, taken off again when it is off. The night mode compressor (first) and the mono downmix of
/// <see cref="AudioOutput"/> (put before it) come ahead of it, so it limits what those leave.
/// </summary>
public static class MasterLimiter
{
    static AudioEffectHardLimiter limiter;

    public static void Apply()
    {
        int at = Index();
        if (!Settings.MasterLimiter)
        {
            if (at >= 0) AudioServer.RemoveBusEffect(0, at);
            return;
        }
        if (at >= 0) return;
        limiter ??= new AudioEffectHardLimiter
        {
            PreGainDb = MasterLimiterOptions.PreGainDb,
            CeilingDb = MasterLimiterOptions.CeilingDb,
            Release = MasterLimiterOptions.ReleaseSeconds,
        };
        AudioServer.AddBusEffect(0, limiter);
    }

    public static bool On => Index() >= 0;

    /// <summary>The limiter's place in Master's effects, -1 when it is not there.</summary>
    public static int Index()
    {
        if (limiter == null) return -1;
        int n = AudioServer.GetBusEffectCount(0);
        for (int i = 0; i < n; i++)
            if (AudioServer.GetBusEffect(0, i) == limiter) return i;
        return -1;
    }
}
