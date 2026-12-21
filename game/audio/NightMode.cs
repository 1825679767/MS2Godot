using Godot;
using Ms2.Formats.Options;

namespace Ms2Godot;

/// <summary>
/// Port extension, the Sound tab's night mode (<see cref="NightModeOptions"/>): an AudioEffectCompressor first on the
/// Master bus while <see cref="Settings.NightMode"/> is on, none while off (the sound before the option). Our effect is
/// found by reference, so other Master effects keep their places. A toggle never clicks: the compressor goes on at
/// Mix 0 (its output is then exactly its input) and fades in over <see cref="NightModeOptions.RampSeconds"/>; turning off
/// fades it out and takes it off the bus at Mix 0. The threshold follows the main volume
/// (<see cref="NightModeOptions.ThresholdFor"/>), which the category buses carry before Master. Set when the option or the
/// volumes change and by a tween during a ramp, never per frame otherwise; the compressor runs on the audio thread only.
/// </summary>
public static class NightMode
{
    static AudioEffectCompressor compressor;
    static Tween ramp;
    static float appliedThreshold = float.NaN;

    /// <summary>Starts the compressor's fade in or out for <see cref="Settings.NightMode"/>. Main thread only.</summary>
    public static void Apply()
    {
        bool on = Settings.NightMode;
        int at = Index();
        if (on && at < 0)
        {
            compressor ??= new AudioEffectCompressor
            {
                Ratio = NightModeOptions.Ratio,
                Gain = NightModeOptions.MakeupDb,
                AttackUs = NightModeOptions.AttackUs,
                ReleaseMs = NightModeOptions.ReleaseMs,
            };
            compressor.Mix = 0f;
            appliedThreshold = float.NaN;
            SyncThreshold();
            AudioServer.AddBusEffect(0, compressor, 0);
        }
        else if (!on && at < 0) { StopRamp(); return; }
        float target = on ? 1f : 0f;
        if (ramp != null && ramp.IsValid() && ramp.IsRunning() && rampTarget == target) return;
        StopRamp();
        if (compressor.Mix == target) { if (!on) Remove(); return; }
        if (Engine.GetMainLoop() is not SceneTree tree)
        {
            compressor.Mix = target;
            if (!on) Remove();
            return;
        }
        rampTarget = target;
        float seconds = NightModeOptions.RampSeconds * System.MathF.Abs(target - compressor.Mix);
        ramp = tree.CreateTween();
        ramp.SetPauseMode(Tween.TweenPauseMode.Process);
        ramp.SetIgnoreTimeScale(true);
        ramp.TweenProperty(compressor, MixProperty, target, seconds);
        if (!on) ramp.TweenCallback(Callable.From(Remove));
    }

    static readonly NodePath MixProperty = "mix";
    static float rampTarget;

    static void StopRamp()
    {
        if (ramp != null && ramp.IsValid()) ramp.Kill();
        ramp = null;
    }

    static void Remove()
    {
        ramp = null;
        int at = Index();
        if (at >= 0) AudioServer.RemoveBusEffect(0, at);
    }

    /// <summary>Puts the threshold for the main volume of <see cref="SoundMix.Shared"/> on the compressor when it changed
    /// (<see cref="SoundBuses.Sync"/> calls this after a volume change). The engine reads it every mix block, so nothing is
    /// rebuilt.</summary>
    public static void SyncThreshold()
    {
        if (compressor == null) return;
        float t = NightModeOptions.ThresholdFor(SoundMix.Shared.MainVolume);
        if (t == appliedThreshold) return;
        compressor.Threshold = t;
        appliedThreshold = t;
    }

    /// <summary>True while the compressor is on the Master bus (also during a fade out, until it is removed).</summary>
    public static bool On => Index() >= 0;

    /// <summary>True while a fade in or out runs.</summary>
    public static bool Ramping => ramp != null && ramp.IsValid() && ramp.IsRunning();

    /// <summary>The compressor's Mix now (0 when there is none).</summary>
    public static float Mix => compressor?.Mix ?? 0f;

    /// <summary>The compressor's threshold now (NaN when there is none).</summary>
    public static float Threshold => compressor?.Threshold ?? float.NaN;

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
